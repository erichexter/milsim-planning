using System.Text.RegularExpressions;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Files;

/// <summary>An upload slot handed to the browser: PUT the bytes to <see cref="PresignedPutUrl"/>, then confirm <see cref="R2Key"/>.</summary>
/// <remarks>The names match the old R2 flow, so a client written for it keeps working; R2 stays possible later (BUILD-PLAN 1.2).</remarks>
public sealed record UploadUrlResponse(Guid UploadId, string PresignedPutUrl, string R2Key);

/// <summary>
/// Briefing attachments and map files on wolf-prime's disk, backed up with the database (BUILD-PLAN 1.2:
/// "Reuse LocalFileService"; the R2 FileService and the AWS SDK are gone).
///
/// A file's key is <c>plans/{planId}/{resourceId}/{uploadId}/{fileName}</c>. Keys are built here and
/// parsed back with one strict pattern, and every disk path is checked to stay under <c>Files:Root</c>,
/// so no key a client sends can name a file outside its plan's folder (the old dev upload proxy wrote
/// wherever <c>../</c> pointed, with no sign-in). Who may read or write which plan's files is decided by
/// the callers through <see cref="IPlanAccess"/>; this class only keeps the bytes.
/// </summary>
public sealed class LocalFileService
{
    public const long MaxFileBytes = 25L * 1024 * 1024;

    /// <summary>
    /// The field-map trace upload (a PDF page or an image that a worker rasterises) stays at 10 MB. The
    /// general file limit above rose to 25 MB for briefing attachments (B01, #1023: BLUFOR Tracking's limit
    /// per attachment), and the trace worker's memory and time were sized for 10 MB, so it keeps its own.
    /// </summary>
    public const long MaxTraceFileBytes = 10L * 1024 * 1024;

    private static string LimitText => $"A file can be at most {MaxFileBytes / (1024 * 1024)} MB.";

    /// <summary>The API's public path base (Program.cs <c>UsePathBase</c>). Upload URLs are root-relative.</summary>
    public const string PathBase = "/plan";

    /// <summary>
    /// What may be uploaded. Images and PDFs for the briefing, KML/KMZ/zip for maps. No SVG or HTML: a file
    /// is served from Planning's own origin, where either could run script.
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/jpeg",
        "image/png",
        "image/gif",
        "application/vnd.google-earth.kmz",
        "application/vnd.google-earth.kml+xml",
        "application/zip",
    };

    private static readonly Regex SafeName = new("^[A-Za-z0-9_-][A-Za-z0-9._-]{0,119}$", RegexOptions.Compiled);
    private static readonly Regex KeyPattern = new(
        "^plans/(?<plan>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/" +
        "(?<resource>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/" +
        "(?<upload>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/" +
        "(?<name>[A-Za-z0-9_-][A-Za-z0-9._-]{0,119})$",
        RegexOptions.Compiled);

    private readonly string _root;

    public LocalFileService(IConfiguration config, IHostEnvironment env)
    {
        string configured = config["Files:Root"] ?? "";
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Path.Combine(env.ContentRootPath, "uploads") : configured);
    }

    /// <summary>
    /// A new upload slot for a resource (briefing section or map resource) of a plan. Checks the type and
    /// the declared size; the PUT checks the real size again.
    /// </summary>
    public UploadUrlResponse NewUpload(Guid planId, Guid resourceId, string? fileName, string? contentType, long declaredBytes)
    {
        CheckType(contentType);
        if (declaredBytes > MaxFileBytes)
            throw new ApiProblemException(400, "fileTooLarge", LimitText);

        Guid uploadId = Guid.NewGuid();
        string name = SafeFileName(fileName);
        // The PUT route of FilesController. It needs the person's bearer token, like every other API call.
        string url = $"{PathBase}/api/plans/{planId:D}/files/{resourceId:D}/{uploadId:D}/{name}";
        return new UploadUrlResponse(uploadId, url, Key(planId, resourceId, uploadId, name));
    }

    public static void CheckType(string? contentType)
    {
        if (contentType is null || !AllowedContentTypes.Contains(contentType))
            throw new ApiProblemException(400, "fileTypeNotAllowed", $"Files of type '{contentType}' cannot be uploaded. Use PDF, JPEG, PNG, GIF, KML, KMZ or ZIP.");
    }

    public static string Key(Guid planId, Guid resourceId, Guid uploadId, string fileName) =>
        $"plans/{planId:D}/{resourceId:D}/{uploadId:D}/{fileName}";

    /// <summary>Parses a key that a client sent back. Null when it is not a key this service could have made.</summary>
    public static (Guid PlanId, Guid ResourceId)? ParseKey(string? key)
    {
        if (key is null) return null;
        Match m = KeyPattern.Match(key);
        if (!m.Success) return null;
        return (Guid.Parse(m.Groups["plan"].Value), Guid.Parse(m.Groups["resource"].Value));
    }

    public static bool IsSafeFileName(string? name) => name is not null && SafeName.IsMatch(name);

    /// <summary>
    /// The whole of a key, including the upload id, so a stored file can be traced back to the slot that
    /// reserved its bytes. Null when it is not a key this service could have made.
    /// </summary>
    public static (Guid PlanId, Guid ResourceId, Guid UploadId, string FileName)? ParseKeyFull(string? key)
    {
        if (key is null) return null;
        Match m = KeyPattern.Match(key);
        if (!m.Success) return null;
        return (
            Guid.Parse(m.Groups["plan"].Value),
            Guid.Parse(m.Groups["resource"].Value),
            Guid.Parse(m.Groups["upload"].Value),
            m.Groups["name"].Value);
    }

    /// <summary>
    /// Writes an uploaded file. Never overwrites (a confirmed file cannot be swapped under its key) and
    /// stops at <see cref="MaxFileBytes"/> whatever the request claims. Returns the size written.
    /// </summary>
    public async Task<long> SaveAsync(string key, Stream body, CancellationToken ct, long? maxBytes = null)
    {
        // The slot's declared size is a HARD limit on the write, not just something checked afterwards.
        //
        // Checking the size after the bytes are down cannot be done under the reservation's lock, so
        // fifty slots each declaring one byte could all be filled with ten megabytes in parallel and
        // every one of those checks would read a stale total -- about 1.5 GB for an account that had
        // reserved fifty bytes. Bounding the write by what was reserved closes that without a lock,
        // because the quota can no longer be exceeded by writing (pre-release review, major).
        long ceiling = Math.Min(maxBytes ?? MaxFileBytes, MaxFileBytes);
        string path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        FileStream fs;
        try
        {
            fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (IOException) when (File.Exists(path))
        {
            throw new ApiProblemException(409, "fileExists", "This upload slot already has a file. Ask for a new upload URL.");
        }

        long total = 0;
        bool ok = false;
        try
        {
            await using (fs)
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > ceiling)
                    {
                        throw new ApiProblemException(413, "largerThanDeclared",
                            ceiling >= MaxFileBytes
                                ? LimitText
                                : "That file is larger than the size the upload link was issued for. "
                                  + "Ask for a new upload link for the real size.");
                    }
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            ok = true;
            return total;
        }
        finally
        {
            if (!ok) File.Delete(path);
        }
    }

    /// <summary>
    /// Writes a small temporary file into the storage root and reads it back, so the health check can tell
    /// a working release from one where every upload will fail with a 500 (M0 review M4).
    ///
    /// This is the check that was missing: in production the folder is a volume created by the host user
    /// while the container runs as uid 1654, so it can be mounted, present, and not writable. Looking only
    /// at whether the directory exists would have reported a healthy release with uploads entirely broken.
    ///
    /// Returns "ok", or a short reason that names no path.
    /// </summary>
    private readonly object _probeLock = new();
    private string _lastProbe = "unknown";
    private DateTimeOffset _lastProbeAt = DateTimeOffset.MinValue;

    /// <summary>How long a probe result is reused. The health route is anonymous and polled.</summary>
    private static readonly TimeSpan ProbeCache = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The cached answer, probing at most once every <see cref="ProbeCache"/>.
    ///
    /// The health route is anonymous and is polled by the publish check, the heartbeat and the tunnel
    /// check, so writing and deleting a file on every hit let anybody turn a GET into disk work. A
    /// release that cannot write still fails, because the first probe after the cache expires catches it
    /// — and within thirty seconds on a deploy, which is the moment that matters.
    /// </summary>
    public string ProbeWritableCached(DateTimeOffset now)
    {
        lock (_probeLock)
        {
            if (_lastProbeAt != DateTimeOffset.MinValue && now - _lastProbeAt < ProbeCache) return _lastProbe;
            _lastProbe = ProbeWritable();
            _lastProbeAt = now;
            return _lastProbe;
        }
    }

    /// <summary>The probe itself. Prefer <see cref="ProbeWritableCached"/> on any request path.</summary>
    public string ProbeWritable()
    {
        string probe = Path.Combine(_root, ".health", $"probe-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(probe)!);
            File.WriteAllBytes(probe, [1]);
            if (new FileInfo(probe).Length != 1) return "unreadable";
            return "ok";
        }
        catch (UnauthorizedAccessException)
        {
            return "notWritable";
        }
        catch (IOException)
        {
            return "notWritable";
        }
        catch (Exception)
        {
            return "error";
        }
        finally
        {
            try { File.Delete(probe); } catch { /* best effort */ }
        }
    }

    /// <summary>The size of a stored file, or null when nothing was uploaded under the key.</summary>
    public long? SizeOf(string key)
    {
        var info = new FileInfo(PathFor(key));
        return info.Exists ? info.Length : null;
    }

    /// <summary>
    /// Removes a stored file, and prunes the now-empty folders of its upload slot. Used by the orphan
    /// sweeper; a missing file is not an error, because the point is that it should not be there.
    /// </summary>
    public void Delete(string key)
    {
        string path = PathFor(key);
        try
        {
            File.Delete(path);

            // plans/{plan}/{resource}/{upload}/file -> drop the upload folder, and the resource folder if
            // it was the last one. The plan folder stays: the plan still exists.
            DirectoryInfo? uploadDir = new FileInfo(path).Directory;
            if (uploadDir is { Exists: true } && uploadDir.GetFileSystemInfos().Length == 0)
            {
                DirectoryInfo? resourceDir = uploadDir.Parent;
                uploadDir.Delete();
                if (resourceDir is { Exists: true } && resourceDir.GetFileSystemInfos().Length == 0)
                    resourceDir.Delete();
            }
        }
        catch (DirectoryNotFoundException) { /* already gone */ }
        catch (FileNotFoundException) { /* already gone */ }
    }

    /// <summary>
    /// Removes one folder of a resource with everything in it: the trace layer's tiles (#1029), which
    /// are thousands of files under one folder. The path is built from three ids, never from a key a
    /// client sent, and is checked to stay under the root like every other path here.
    /// </summary>
    public void DeleteFolder(Guid planId, Guid resourceId, Guid folderId)
    {
        string dir = Path.GetDirectoryName(PathFor(Key(planId, resourceId, folderId, "x")))!;
        try { Directory.Delete(dir, recursive: true); }
        catch (DirectoryNotFoundException) { /* already gone */ }
        string? resourceDir = Path.GetDirectoryName(dir);
        if (resourceDir is not null && Directory.Exists(resourceDir) && !Directory.EnumerateFileSystemEntries(resourceDir).Any())
            Directory.Delete(resourceDir);
    }

    /// <summary>
    /// Removes every file of a plan, except the keys in <paramref name="keep"/>, then prunes the empty
    /// folders (#1252). A copied plan holds the SAME keys as its source (no bytes are copied), so a file
    /// that another plan still points at must stay. The path is built from the id, never from client input.
    /// </summary>
    public void DeletePlanFiles(Guid planId, IReadOnlySet<string> keep)
    {
        string dir = Path.GetFullPath(Path.Combine(_root, "plans", planId.ToString("D")));
        if (!dir.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !Directory.Exists(dir)) return;
        foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
        {
            string key = Path.GetRelativePath(_root, file).Replace(Path.DirectorySeparatorChar, '/');
            if (keep.Contains(key)) continue;
            try { File.Delete(file); } catch (FileNotFoundException) { /* already gone */ }
        }
        PruneEmpty(new DirectoryInfo(dir));
    }

    private static void PruneEmpty(DirectoryInfo dir)
    {
        foreach (DirectoryInfo sub in dir.GetDirectories()) PruneEmpty(sub);
        if (dir.GetFileSystemInfos().Length == 0) dir.Delete();
    }

    public Stream? OpenRead(string key)
    {
        string path = PathFor(key);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    /// <summary>The disk path of a key, refusing anything that is not a well-formed key or would leave the root.</summary>
    private string PathFor(string key)
    {
        if (ParseKey(key) is null) throw new ApiProblemException(400, "badFileKey", "That is not a file of this plan.");
        string full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ApiProblemException(400, "badFileKey", "That is not a file of this plan.");
        return full;
    }

    /// <summary>Keeps letters, digits, dot, dash and underscore; never a name that is only dots.</summary>
    internal static string SafeFileName(string? fileName)
    {
        string name = Path.GetFileName((fileName ?? "").Replace('\\', '/'));
        name = Regex.Replace(name, "[^A-Za-z0-9._-]", "_");
        name = name.TrimStart('.');
        if (name.Length > 120) name = name[^120..].TrimStart('.');
        return name.Length == 0 ? "file" : name;
    }
}
