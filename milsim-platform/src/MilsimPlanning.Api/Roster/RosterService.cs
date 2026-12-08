using System.Globalization;
using System.Text.RegularExpressions;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Roster;

/// <summary>
/// CSV roster import (R03/R04; old RosterService). Staff only, on the plan named by the route: the old
/// RosterController checked only a global role, so any faction commander could import into anyone's
/// event (BUILD-PLAN 1.2 "no event check at all").
///
/// What changed on purpose:
///   * no binding at import. A row's <c>AccountId</c> is set only when the person confirms that email
///     with Planning (<see cref="Email.EmailConfirmationService"/>), so pasting an address claims nothing;
///   * no invite email at import. M1 decides when players are emailed (C03 "Email them now" is off by default);
///   * the file is parsed once, and commit re-validates the same rows it writes.
/// </summary>
public sealed class RosterService(AppDbContext db, IPlanAccess access, IActivityLog activity)
{
    /// <summary>The plan cap is at most 5,000 players; a bigger file is a mistake, not a roster.</summary>
    public const int MaxRows = 5000;

    private static readonly Regex EmailShape = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task<CsvValidationResult> ValidateAsync(Guid planId, Stream csv, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return Validate(Parse(csv)).Result;
    }

    /// <summary>
    /// Upserts the rows by (plan, email). Only the CSV's own fields change on an existing row: unit,
    /// role and binding are left as they are, so a re-import never undoes the unit builder. Returns
    /// null counts with the validation result when the file has errors; nothing is written then.
    /// </summary>
    public async Task<(CsvValidationResult Validation, RosterCommitResult? Committed)> CommitAsync(Guid planId, Stream csv, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        (CsvValidationResult result, List<RosterImportRow> rows) = Validate(Parse(csv));
        if (result.FatalError is not null || result.ErrorCount > 0) return (result, null);

        var byEmail = rows.ToDictionary(r => Normalize(r.Email));
        List<string> emails = byEmail.Keys.ToList();
        /* This path matches rows BY EMAIL, so a place to claim cannot take part: it has none, and
         * there is nothing to match it on. Unclaimed places are left exactly as they are (#1000).
         *
         * Not an oversight that they are skipped. The old CSV import has no way to say "this row is
         * the place I made for Dana", and inventing one here would be the import library's job
         * (#1000's commit half), not this path's. */
        Dictionary<string, EventPlayer> existing = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.Email != null && emails.Contains(p.Email))
            .ToDictionaryAsync(p => p.Email!, ct);

        int added = 0, updated = 0;
        foreach ((string email, RosterImportRow row) in byEmail)
        {
            if (existing.TryGetValue(email, out EventPlayer? player))
            {
                player.Name = row.Name.Trim();
                player.Callsign = Blank(row.Callsign);
                player.TeamAffiliation = Blank(row.TeamAffiliation);
                player.PlayWith = Blank(row.PlayWith) ?? player.PlayWith;
                updated++;
            }
            else
            {
                db.EventPlayers.Add(new EventPlayer
                {
                    FactionPlanId = planId,
                    Email = email,
                    Name = row.Name.Trim(),
                    Callsign = Blank(row.Callsign),
                    TeamAffiliation = Blank(row.TeamAffiliation),
                    PlayWith = Blank(row.PlayWith),
                });
                added++;
            }
        }

        activity.Record(planId, "roster.imported", $"added {added}, updated {updated}");
        await db.SaveChangesAsync(ct);
        return (result, new RosterCommitResult(added, updated));
    }

    private sealed record Parsed(string? Fatal, List<(int Row, RosterImportRow? Data, string? Error)> Rows);

    private static Parsed Parse(Stream stream)
    {
        // Case-insensitive headers; a missing callsign or team column is fine.
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            PrepareHeaderForMatch = args => args.Header.Trim().ToLowerInvariant(),
        };
        using var reader = new StreamReader(stream);
        using var csv = new CsvReader(reader, config);
        try
        {
            if (!csv.Read()) return new Parsed("The file is empty.", []);
            csv.ReadHeader();
            csv.ValidateHeader<RosterImportRow>();
        }
        catch (HeaderValidationException)
        {
            return new Parsed("The first row must name the columns: name, email (and optionally callsign, team).", []);
        }
        catch (CsvHelperException ex)
        {
            return new Parsed($"CSV header could not be read: {ex.Message}", []);
        }

        var rows = new List<(int, RosterImportRow?, string?)>();
        int rowNum = 1;
        // Row by row, so every bad row is reported, not just the first.
        while (csv.Read())
        {
            rowNum++;
            if (rows.Count >= MaxRows) return new Parsed($"The file has more than {MaxRows} rows.", []);
            try { rows.Add((rowNum, csv.GetRecord<RosterImportRow>(), null)); }
            catch (CsvHelperException ex) { rows.Add((rowNum, null, ex.Message)); }
        }
        return new Parsed(null, rows);
    }

    private static (CsvValidationResult Result, List<RosterImportRow> Valid) Validate(Parsed parsed)
    {
        if (parsed.Fatal is not null) return (new CsvValidationResult { FatalError = parsed.Fatal }, []);

        var errors = new List<CsvRowError>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<RosterImportRow>();

        foreach ((int row, RosterImportRow? data, string? parseError) in parsed.Rows)
        {
            if (parseError is not null)
            {
                errors.Add(new CsvRowError(row, "parse", parseError, Severity.Error));
                continue;
            }

            bool bad = false;
            void Error(string field, string message) { errors.Add(new CsvRowError(row, field, message, Severity.Error)); bad = true; }

            string email = Normalize(data!.Email);
            if (email.Length == 0 || email.Length > 320 || !EmailShape.IsMatch(email)) Error("email", "Invalid or missing email");
            else if (!seen.Add(email)) Error("email", "Duplicate email in this CSV");

            string name = (data.Name ?? "").Trim();
            if (name.Length == 0) Error("name", "Name is required");
            else if (name.Length > 100) Error("name", "Name is longer than 100 characters");

            if ((data.Callsign?.Trim().Length ?? 0) > 50) Error("callsign", "Callsign is longer than 50 characters");
            if ((data.TeamAffiliation?.Trim().Length ?? 0) > 100) Error("team", "Team is longer than 100 characters");
            if ((data.PlayWith?.Trim().Length ?? 0) > 200) Error("playWith", "Play with is longer than 200 characters");

            // Warnings never block a commit (ROST-03).
            if (string.IsNullOrWhiteSpace(data.Callsign))
                errors.Add(new CsvRowError(row, "callsign", "Callsign is missing", Severity.Warning));

            if (!bad) valid.Add(data);
        }

        return (new CsvValidationResult
        {
            ValidCount = valid.Count,
            ErrorCount = errors.Count(e => e.Severity == Severity.Error),
            WarningCount = errors.Count(e => e.Severity == Severity.Warning),
            Errors = errors,
        }, valid);
    }

    /// <summary>Emails are the natural key, stored lowercase (unique per plan).</summary>
    private static string Normalize(string? email) => (email ?? "").Trim().ToLowerInvariant();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
