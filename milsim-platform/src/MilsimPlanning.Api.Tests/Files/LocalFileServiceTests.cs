using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Files;
using Moq;

namespace MilsimPlanning.Api.Tests.Files;

/// <summary>
/// The disk store on its own. The old dev upload proxy joined whatever key the client sent onto the
/// storage folder, so <c>../</c> wrote anywhere the process could. Keys are now one strict shape and
/// every path is checked to stay under <c>Files:Root</c>.
/// </summary>
public sealed class LocalFileServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "planning-files-unit-" + Guid.NewGuid().ToString("N"));
    private readonly LocalFileService _files;

    public LocalFileServiceTests()
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Files:Root"] = _root }).Build();
        _files = new LocalFileService(config, Mock.Of<IHostEnvironment>(e => e.ContentRootPath == "/nonexistent"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("..", "file")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\boot.ini", "boot.ini")]
    [InlineData(".htaccess", "htaccess")]
    [InlineData("AO map (final).png", "AO_map__final_.png")]
    [InlineData("", "file")]
    public void File_names_are_made_safe(string input, string expected) =>
        LocalFileService.SafeFileName(input).Should().Be(expected);

    [Fact]
    public void Only_well_formed_keys_parse()
    {
        Guid plan = Guid.NewGuid(), res = Guid.NewGuid(), up = Guid.NewGuid();
        LocalFileService.ParseKey($"plans/{plan}/{res}/{up}/a.png").Should().Be((plan, res));
        LocalFileService.ParseKey($"plans/{plan}/{res}/{up}/..").Should().BeNull();
        LocalFileService.ParseKey($"plans/{plan}/{res}/{up}/../../x").Should().BeNull();
        LocalFileService.ParseKey($"plans/{plan}/{res}/a.png").Should().BeNull();
        LocalFileService.ParseKey($"/plans/{plan}/{res}/{up}/a.png").Should().BeNull();
        LocalFileService.ParseKey(null).Should().BeNull();
    }

    [Fact]
    public async Task A_bad_key_is_refused_before_touching_the_disk()
    {
        Func<Task> act = () => _files.SaveAsync("plans/../../outside.txt", new MemoryStream([1]), CancellationToken.None);
        (await act.Should().ThrowAsync<ApiProblemException>()).Which.Status.Should().Be(400);
        Directory.Exists(_root).Should().BeFalse();
    }

    [Fact]
    public async Task A_file_is_written_once_and_never_past_the_limit()
    {
        string key = LocalFileService.Key(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "a.pdf");
        (await _files.SaveAsync(key, new MemoryStream([1, 2, 3]), CancellationToken.None)).Should().Be(3);
        _files.SizeOf(key).Should().Be(3);

        Func<Task> again = () => _files.SaveAsync(key, new MemoryStream([9]), CancellationToken.None);
        (await again.Should().ThrowAsync<ApiProblemException>()).Which.Status.Should().Be(409);
        _files.SizeOf(key).Should().Be(3);

        string big = LocalFileService.Key(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "big.pdf");
        Func<Task> tooBig = () => _files.SaveAsync(big, new MemoryStream(new byte[LocalFileService.MaxFileBytes + 1]), CancellationToken.None);
        (await tooBig.Should().ThrowAsync<ApiProblemException>()).Which.Status.Should().Be(413);
        _files.SizeOf(big).Should().BeNull("a partial file is removed");
    }

    [Fact]
    public void An_upload_slot_is_a_root_relative_url_inside_the_plan()
    {
        Guid plan = Guid.NewGuid(), section = Guid.NewGuid();
        UploadUrlResponse slot = _files.NewUpload(plan, section, "../AO map.png", "image/png", 100);
        slot.PresignedPutUrl.Should().Be($"/plan/api/plans/{plan}/files/{section}/{slot.UploadId}/AO_map.png");
        LocalFileService.ParseKey(slot.R2Key).Should().Be((plan, section));
    }
}
