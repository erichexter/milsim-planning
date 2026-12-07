using MilsimPlanning.Import.Mapping;
using MilsimPlanning.Import.Readers;
using MilsimPlanning.Import.Rules;

namespace MilsimPlanning.Import;

/// <summary>
/// Turns whatever a faction leader has — a ticket export, a Google Form, or a paste from Facebook — into a
/// roster they can check before anything is stored.
///
/// Nothing here throws on bad input. A leader sees counts and sentences (board R04), because the person
/// holding the file is standing in a field with a phone, not reading a log.
/// </summary>
public static class ImportEngine
{
    /// <summary>Reads the data and returns what would be imported. Nothing is stored.</summary>
    public static ImportPreview Parse(Stream data, string fileName, ImportOptions opts)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(opts);
        fileName ??= string.Empty;

        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        // Read at most MaxBytes, and say so rather than reading a 5 GB upload into memory. One extra byte
        // is requested so a file exactly on the limit can be told apart from one over it.
        var buffered = new MemoryStream();
        var copied = CopyAtMost(data, buffered, opts.MaxBytes + 1);
        if (copied > opts.MaxBytes)
        {
            return FatalPreview(ImportSourceKind.Unknown, fileName,
                $"That file is larger than {opts.MaxBytes / (1024 * 1024)} MB. A roster export of a few "
                + "thousand players is far smaller than that, so please check you picked the right file.");
        }

        buffered.Position = 0;

        if (extension is ".xlsx" or ".xls" or ".xlsm")
        {
            var sheet = ExcelReader.Read(buffered, opts);
            return sheet.FatalMessage is not null
                ? FatalPreview(ImportSourceKind.TicketExport, fileName, sheet.FatalMessage)
                : BuildFromGrid(sheet, ImportSourceKind.TicketExport, fileName, opts);
        }

        var text = DelimitedReader.ReadText(buffered);
        return ParseText(text, fileName, opts);
    }

    /// <summary>Reads pasted text. The same rules as <see cref="Parse(Stream,string,ImportOptions)"/>.</summary>
    public static ImportPreview ParseText(string text, string fileName, ImportOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);
        fileName ??= string.Empty;

        if (string.IsNullOrWhiteSpace(text))
            return FatalPreview(ImportSourceKind.Unknown, fileName, "There is nothing to import.");

        if (PasteReader.LooksLikePaste(text))
            return BuildFromPaste(text, fileName, opts);

        var grid = DelimitedReader.Read(text, opts);
        if (grid.FatalMessage is not null)
            return FatalPreview(ImportSourceKind.DelimitedText, fileName, grid.FatalMessage);

        var kind = DetectDelimitedKind(grid, fileName);
        return BuildFromGrid(grid, kind, fileName, opts);
    }

    /// <summary>
    /// Re-reads the same data with the leader's column choices from the "Match columns" screen. The preview is
    /// rebuilt, never patched, so what the leader sees on Check is what the overridden mapping really produces.
    /// </summary>
    public static ImportPreview Apply(ImportPreview preview, MappingOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(overrides);
        if (preview.IsFatal) return preview;

        var columns = new List<ColumnMapping>(preview.Columns.Count);
        var refusedOverrides = new List<RowIssue>();

        foreach (var column in preview.Columns)
        {
            var field = column.Field;
            var isOverride = false;

            if (overrides.ByIndex.TryGetValue(column.Index, out var byIndex))
            {
                field = byIndex;
                isOverride = true;
            }
            else if (overrides.ByName.TryGetValue(column.SourceColumn, out var byName))
            {
                field = byName;
                isOverride = true;
            }

            // A locked column stays locked. Otherwise an override is a way around "payment data is never
            // stored", whether it came from a mistake on R03 or from a caller of the MCP tool
            // (ADVERSARIAL REVIEW M2).
            if (isOverride && column.IsLocked && field != RosterField.DoNotImport)
            {
                refusedOverrides.Add(new RowIssue
                {
                    Kind = RowIssueKind.LockedColumn,
                    SourceRow = 0,
                    Message = $"\"{column.SourceColumn}\" holds payment or private details, so it cannot be "
                              + "imported into a player field. It stays out of the roster.",
                });
                field = RosterField.DoNotImport;
                isOverride = false;
            }

            columns.Add(column with
            {
                Field = field,
                IsOverride = isOverride,
                Confidence = isOverride ? MatchConfidence.High : column.Confidence,
            });
        }

        // The options and the real row numbers come from the preview, so correcting one column on R03 does
        // not quietly drop the side filter or renumber the rows the leader was just shown.
        var rebuilt = Assemble(preview.SourceKind, preview.FileName, columns, preview.RawRows,
            preview.RawHeaders, preview.RawSourceRows, preview.Options);

        return refusedOverrides.Count == 0
            ? rebuilt
            : rebuilt with { Issues = [.. refusedOverrides, .. rebuilt.Issues] };
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes and returns how many were copied.</summary>
    private static long CopyAtMost(Stream from, Stream to, long limit)
    {
        var buffer = new byte[81920];
        long total = 0;
        while (total < limit)
        {
            var want = (int)Math.Min(buffer.Length, limit - total);
            var read = from.Read(buffer, 0, want);
            if (read <= 0) break;
            to.Write(buffer, 0, read);
            total += read;
        }
        return total;
    }

    // ---------------------------------------------------------------------
    // building
    // ---------------------------------------------------------------------

    private static ImportPreview BuildFromGrid(Grid grid, ImportSourceKind kind, string fileName, ImportOptions opts)
    {
        var columns = ColumnMatcher.Match(grid.Headers, grid.Rows);
        var preview = Assemble(kind, fileName, columns, grid.Rows, grid.Headers, grid.SourceRowNumbers, opts);

        if (grid.Warning is null) return preview;

        // A warning about the file as a whole belongs at the top of the list, not against a row.
        var warning = new RowIssue
        {
            Kind = RowIssueKind.FileWarning,
            SourceRow = 0,
            Message = grid.Warning,
        };
        return preview with { Issues = [warning, .. preview.Issues] };
    }

    private static ImportPreview BuildFromPaste(string text, string fileName, ImportOptions opts)
    {
        var people = PasteReader.Read(text, opts.MaxRows);
        var kind = people.Any(p => p.DiscordName is not null) && people.Count(p => p.DiscordName is not null) > people.Count / 2
            ? ImportSourceKind.DiscordList
            : ImportSourceKind.PastedNames;

        var headers = new List<string> { "Name", "Email", "Discord", "Team" };
        var rows = people
            .Select(p => (IReadOnlyList<string>)new List<string>
                { p.Name, p.Email ?? "", p.DiscordName ?? "", p.Team ?? "" })
            .ToList();
        var lines = people.Select(p => p.SourceLine).ToList();

        var columns = new List<ColumnMapping>
        {
            new() { Index = 0, SourceColumn = "Name", Field = RosterField.Name, Confidence = MatchConfidence.High },
            new() { Index = 1, SourceColumn = "Email", Field = RosterField.Email, Confidence = MatchConfidence.High },
            new() { Index = 2, SourceColumn = "Discord", Field = RosterField.DiscordName, Confidence = MatchConfidence.High },
            new() { Index = 3, SourceColumn = "Team", Field = RosterField.Team, Confidence = MatchConfidence.High },
        };

        return Assemble(kind, fileName, columns, rows, headers, lines, opts);
    }

    private static ImportPreview Assemble(
        ImportSourceKind kind,
        string? fileName,
        IReadOnlyList<ColumnMapping> columns,
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<string> headers,
        IReadOnlyList<int> sourceRowNumbers,
        ImportOptions opts)
    {
        var issues = new List<RowIssue>();
        var built = new List<Candidate>();

        var nameColumns = columns.Where(c => c.Field == RosterField.Name).Select(c => c.Index).ToList();
        var sourceRowCount = rows.Count;
        var afterFilter = 0;

        // Whether this file can be filtered by side at all, decided once rather than per row.
        var hasSideColumn = columns.Any(c => c.Field == RosterField.Side);
        var hasTeamColumn = columns.Any(c => c.Field == RosterField.Team);
        var wantsFilter = !string.IsNullOrWhiteSpace(opts.SideFilter);

        /* A COLUMN WITH NOTHING IN IT IS NOT SOMETHING TO FILTER ON.
         *
         * A pasted name list gets a Team column synthesised for it, always empty. That made the
         * filter look possible, so every row was compared against "Raven", every row failed, and
         * the leader got an empty import with NO warning: the "this file has no side column"
         * message only fires when there is no column at all.
         *
         * Pasting a Facebook Going list into a side with a short name imported nothing, silently.
         * That is the whole of C03b (#1002). The column has to carry at least one value before it
         * can decide who is ours. */
        var sideHasValues = rows.Any(row =>
            !string.IsNullOrWhiteSpace(hasSideColumn
                ? Value(row, columns, RosterField.Side)
                : Value(row, columns, RosterField.Team)));

        var canFilter = wantsFilter && (hasSideColumn || hasTeamColumn) && sideHasValues;

        if (wantsFilter && !canFilter)
        {
            issues.Add(new RowIssue
            {
                Kind = RowIssueKind.FileWarning,
                SourceRow = 0,
                Message = $"This file has no side or team column, so the \"{opts.SideFilter!.Trim()}\" "
                          + "filter was not applied and every row is listed. Check the list before you send it.",
            });
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var sourceRow = r < sourceRowNumbers.Count ? sourceRowNumbers[r] : r + 1;

            // The side decides whether the row is ours at all. A dedicated Side column wins; when there is
            // none, the Team column stands in, which is what board C03 means by "Team = Side filter".
            var team = Value(row, columns, RosterField.Team);
            var sideColumn = Value(row, columns, RosterField.Side);
            var side = hasSideColumn ? sideColumn : team;

            // With a side filter but nothing to filter ON, every row failed to match and the leader got an
            // empty list with no explanation. Ignoring the filter and saying so is the only honest answer:
            // the file simply does not record which side anybody is on (re-verification 5).
            if (canFilter && !SideMatcher.Matches(side, opts.SideFilter, opts.SideSynonyms)) continue;
            afterFilter++;

            // With a real Side column present, Team is the club and keeps its own value. Without one, the
            // Team column was just used as the side, so it is NOT also recorded as a club: that is what
            // labelled every player "BLUFOR" in Tracking.
            if (!hasSideColumn && canFilter) team = null;

            var name = JoinNames(row, nameColumns);
            var ownEmail = EmailRules.Normalize(Value(row, columns, RosterField.Email));
            var buyerEmail = EmailRules.Normalize(Value(row, columns, RosterField.BuyerEmail));

            var rawEmail = Value(row, columns, RosterField.Email);
            if (!string.IsNullOrWhiteSpace(rawEmail) && !EmailRules.IsPlausible(rawEmail))
            {
                issues.Add(new RowIssue
                {
                    Kind = RowIssueKind.NotAnEmail,
                    SourceRow = sourceRow,
                    Message = $"\"{rawEmail.Trim()}\" is not an email address, so it was left out.",
                });
                ownEmail = null;
            }

            // The buyer's address is NEVER copied onto an attendee. Board C03 is explicit: "17 with no
            // attendee email become places to claim (we never use the buyer's email for them)".
            //
            // My first version used it as a fallback, which Wolf's brief had also described, and the
            // board overrules both. Copying it is not a small cosmetic difference: it gives three
            // attendees on one order the same address, which collides with Tracking's unique
            // (EventId, Email), folds three players into the person who paid, and lets the payer --
            // who is not a player -- claim all three places. An attendee with no address of their own
            // is a place to claim, and the buyer's address is kept beside the row as a contact hint
            // for the leader only (ADVERSARIAL REVIEW B2; Wolf 2026-12-05).
            var email = ownEmail;

            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(email))
            {
                issues.Add(new RowIssue
                {
                    Kind = RowIssueKind.NothingToKeep,
                    SourceRow = sourceRow,
                    Message = "No name and no email, so there is nothing to keep.",
                    StillImported = false,
                });
                continue;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                issues.Add(new RowIssue
                {
                    Kind = RowIssueKind.MissingName,
                    SourceRow = sourceRow,
                    Message = "No name on this row. The email is kept and the player can fill it in.",
                });
            }

            if (!string.IsNullOrWhiteSpace(team) && team!.Trim().Length > opts.MaxTeamLabelLength)
            {
                issues.Add(new RowIssue
                {
                    Kind = RowIssueKind.TeamLabelTooLong,
                    SourceRow = sourceRow,
                    Message = $"The team name is longer than {opts.MaxTeamLabelLength} characters, "
                              + "which Tracking refuses. Shorten it before the send.",
                    Suggestion = team.Trim()[..opts.MaxTeamLabelLength].Trim(),
                });
            }

            built.Add(new Candidate
            {
                Name = string.IsNullOrWhiteSpace(name) ? null : name,
                Email = email,
                BuyerEmail = buyerEmail,
                Callsign = Trim(Value(row, columns, RosterField.Callsign)),
                DiscordName = Trim(Value(row, columns, RosterField.DiscordName)),
                Team = Trim(team),
                TicketType = Trim(Value(row, columns, RosterField.TicketType)),
                TicketNumber = Trim(Value(row, columns, RosterField.TicketNumber)),
                Phone = Trim(Value(row, columns, RosterField.Phone)),
                SourceRow = sourceRow,
            });
        }

        // A paste is one person's screen, so the same name twice is the same person: the fix for M1 says
        // the paste board "merges duplicate submissions". A FILE is not treated that way, because two
        // different people really can share a name and fusing them loses one of them silently.
        var mergeOnNameAlone = kind is ImportSourceKind.PastedNames or ImportSourceKind.DiscordList;
        var merged = Merge(built, mergeOnNameAlone, out var mergedRepeatCount, issues);
        var players = ApplyCallsignRules(merged, opts, issues);

        var existingEmails = opts.ExistingEmails
            .Select(EmailRules.Normalize)
            .Where(e => e is not null)
            .ToHashSet(StringComparer.Ordinal)!;

        var updates = players.Count(p => p.Email is not null && existingEmails.Contains(p.Email));
        var callsignsToFix = players.Count(p =>
            p.Issues.Any(i => i.Kind is RowIssueKind.DuplicateCallsign or RowIssueKind.UnstorableCallsign));
        var errors = issues.Count(i => i.Kind == RowIssueKind.NothingToKeep);
        var withEmail = players.Count(p => !p.IsPlaceToClaim);

        /* THE NUMBER ON THE "EMAIL THEM THE LINK NOW" BOX (#1001).
         *
         * Not NewPlayers, which counts places to claim as well, and a place to claim has no address
         * to send to. Not WithEmail either, which counts people already on the side who have had
         * the link before. A box that says "email the 164 players" and mails 147 of them is a box
         * nobody can check. */
        var newWithEmail = players.Count(p =>
            !p.IsPlaceToClaim && p.Email is not null && !existingEmails.Contains(p.Email));

        var summary = new ImportSummary
        {
            NewPlayers = players.Count - updates,
            UpdatesAndMergedRepeats = updates + mergedRepeatCount,
            CallsignsToFix = callsignsToFix,
            Errors = errors,
            SourceRowCount = sourceRowCount,
            AfterSideFilter = afterFilter,
            WithEmail = withEmail,
            NewWithEmail = newWithEmail,
            PlacesToClaim = players.Count - withEmail,
        };

        return new ImportPreview
        {
            SourceKind = kind,
            FileName = fileName,
            Columns = columns,
            Players = players,
            Issues = issues,
            Summary = summary,
            RawRows = rows,
            RawHeaders = headers,
            RawSourceRows = sourceRowNumbers,
            Options = opts,
        };
    }

    // ---------------------------------------------------------------------
    // merging
    // ---------------------------------------------------------------------

    /// <summary>
    /// A row on its way to becoming a player. Settable, because merging repeats updates it in place: a
    /// second form submission is usually a CORRECTION, so its values have to be able to win.
    /// </summary>
    private sealed class Candidate
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        /// <summary>Kept only to show the leader; never an identity. See PlayerRow.BuyerEmail.</summary>
        public string? BuyerEmail { get; set; }
        public string? Callsign { get; set; }
        public string? DiscordName { get; set; }
        public string? Team { get; set; }
        public string? TicketType { get; set; }
        public string? TicketNumber { get; set; }
        public string? Phone { get; set; }
        public int SourceRow { get; init; }
        public List<int> Rows { get; } = [];
    }

    /// <summary>
    /// Board R03's rule: rows with the same email, or the same name and Discord, update that player and are
    /// never added twice.
    ///
    /// One exception carries the C03 case. When an email came from the BUYER rather than the attendee, it is
    /// not an identity. Otherwise one order with three attendee tickets would collapse into the one person who
    /// paid, and two players would vanish without a word.
    /// </summary>
    private static List<Candidate> Merge(
        List<Candidate> candidates,
        bool mergeOnNameAlone,
        out int mergedRepeats,
        List<RowIssue> issues)
    {
        var byEmail = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var byNameDiscord = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Candidate>();
        mergedRepeats = 0;

        foreach (var c in candidates)
        {
            Candidate? existing = null;

            if (c.Email is not null && byEmail.TryGetValue(c.Email, out var byMail))
                existing = byMail;

            if (existing is null && c.Name is not null && c.DiscordName is not null)
            {
                var key = NameDiscordKey(c.Name, c.DiscordName);
                if (byNameDiscord.TryGetValue(key, out var byNd)) existing = byNd;
            }

            if (existing is null && mergeOnNameAlone && c.Name is not null
                && byName.TryGetValue(c.Name.Trim(), out var byNameOnly))
            {
                existing = byNameOnly;
            }

            if (existing is not null)
            {
                existing.Rows.Add(c.SourceRow);
                mergedRepeats++;

                // The later row wins, field by field. R03 says a repeat "updates that player", and a second
                // Google Form entry is nearly always somebody fixing something: adding a Discord name,
                // correcting a callsign they mistyped. Keeping the first row and discarding the rest threw
                // away exactly the data the player resubmitted in order to fix (ADVERSARIAL REVIEW M10).
                var changed = new List<string>();

                // The email too. A name-plus-Discord merge used to drop it, so a player who left the field
                // blank the first time and filled it in on the second submission ended up with no address
                // at all -- a place to claim instead of an invitation (re-verification 4).
                var emailBefore = existing.Email;
                existing.Email = Later(existing.Email, c.Email, "email", changed);
                if (existing.Email is not null && !string.Equals(existing.Email, emailBefore, StringComparison.Ordinal))
                {
                    byEmail[existing.Email] = existing;      // so a third row with that address merges too
                }

                existing.Name = Later(existing.Name, c.Name, "name", changed);
                existing.Callsign = Later(existing.Callsign, c.Callsign, "callsign", changed);
                existing.DiscordName = Later(existing.DiscordName, c.DiscordName, "Discord name", changed);
                existing.Team = Later(existing.Team, c.Team, "team", changed);
                existing.TicketType = Later(existing.TicketType, c.TicketType, "ticket type", changed);
                existing.TicketNumber = Later(existing.TicketNumber, c.TicketNumber, "ticket number", changed);
                existing.Phone = Later(existing.Phone, c.Phone, "phone", changed);
                existing.BuyerEmail = Later(existing.BuyerEmail, c.BuyerEmail, "buyer email", changed);

                issues.Add(new RowIssue
                {
                    Kind = RowIssueKind.MergedRepeat,
                    SourceRow = c.SourceRow,
                    Message = changed.Count == 0
                        ? $"Same player as row {existing.SourceRow}, so the rows were merged."
                        : $"Same player as row {existing.SourceRow}, so the rows were merged. "
                          + $"The later row's {Join(changed)} replaced the earlier one.",
                });
                continue;
            }

            c.Rows.Add(c.SourceRow);
            result.Add(c);

            if (c.Email is not null) byEmail[c.Email] = c;
            if (c.Name is not null && c.DiscordName is not null) byNameDiscord[NameDiscordKey(c.Name, c.DiscordName)] = c;
            if (mergeOnNameAlone && c.Name is not null) byName[c.Name.Trim()] = c;
        }

        return result;
    }

    /// <summary>
    /// Returns a storable callsign nobody holds yet, by adding a digit when the plain fold is taken.
    /// The result still fits Tracking's 32 characters, so the suffix eats into the name rather than
    /// pushing past the limit.
    /// </summary>
    private static string? FreeSuggestion(string? suggestion, HashSet<string> held)
    {
        if (suggestion is null) return null;
        if (!held.Contains(CallsignRules.NormalizeForComparison(suggestion))) return suggestion;

        for (var n = 2; n <= 99; n++)
        {
            var suffix = n.ToString();
            var stem = suggestion.Length + suffix.Length > CallsignRules.MaxLength
                ? suggestion[..(CallsignRules.MaxLength - suffix.Length)]
                : suggestion;
            var candidate = stem + suffix;
            if (!held.Contains(CallsignRules.NormalizeForComparison(candidate))) return candidate;
        }

        return null;   // 98 collisions on one callsign: the leader picks.
    }

    /// <summary>
    /// Picks the value a merged player keeps. A later non-empty value wins; a later blank never erases
    /// what the earlier row had, because leaving a field empty on a resubmission is not a request to
    /// delete it. A real change is named in the issue so the leader can see what moved.
    /// </summary>
    private static string? Later(string? earlier, string? later, string field, List<string> changed)
    {
        if (string.IsNullOrWhiteSpace(later)) return earlier;
        if (!string.IsNullOrWhiteSpace(earlier)
            && !string.Equals(earlier.Trim(), later.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            changed.Add(field);
        }
        return later;
    }

    /// <summary>"a", "a and b", or "a, b and c".</summary>
    private static string Join(List<string> parts) => parts.Count switch
    {
        1 => parts[0],
        2 => $"{parts[0]} and {parts[1]}",
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + $" and {parts[^1]}",
    };

    private static string NameDiscordKey(string name, string discord) =>
        $"{name.Trim().ToLowerInvariant()}\u0001{discord.Trim().ToLowerInvariant()}";

    // ---------------------------------------------------------------------
    // callsigns
    // ---------------------------------------------------------------------

    /// <summary>
    /// One rule everywhere (M3, R04): a duplicate or unusable callsign never drops the player. It is marked,
    /// and the send waits until every callsign is unique and storable.
    /// </summary>
    private static List<PlayerRow> ApplyCallsignRules(List<Candidate> candidates, ImportOptions opts, List<RowIssue> issues)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);   // normalized -> owner's name
        foreach (var existing in opts.ExistingCallsigns)
        {
            if (string.IsNullOrWhiteSpace(existing)) continue;
            seen.TryAdd(CallsignRules.NormalizeForComparison(existing), "someone already on the roster");
        }

        /* Whose callsign each of those is, by address. A row that brings a player's own callsign back
         * is that player, not a second claim on it. */
        var ownerEmail = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (callsign, email) in opts.CallsignOwners)
        {
            var normalizedEmail = EmailRules.Normalize(email);
            if (string.IsNullOrWhiteSpace(callsign) || normalizedEmail is null) continue;
            ownerEmail[CallsignRules.NormalizeForComparison(callsign)] = normalizedEmail;
        }

        // First pass: every callsign a real player actually holds, across the WHOLE file.
        //
        // Suggestions have to be checked against this rather than against the rows seen so far, because a
        // suggestion reserved while walking the list could otherwise claim a callsign that a player further
        // down the file genuinely holds. That player was then told their own callsign belonged to somebody
        // who did not hold it, and under the duplicate rule they were the one asked to rename
        // (ADVERSARIAL REVIEW M9).
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var existing in opts.ExistingCallsigns)
        {
            if (!string.IsNullOrWhiteSpace(existing))
                held.Add(CallsignRules.NormalizeForComparison(existing));
        }
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate.Callsign) && CallsignRules.IsStorable(candidate.Callsign))
                held.Add(CallsignRules.NormalizeForComparison(candidate.Callsign));
        }

        var players = new List<PlayerRow>(candidates.Count);

        foreach (var c in candidates)
        {
            var rowIssues = new List<RowIssue>();

            if (!string.IsNullOrWhiteSpace(c.Callsign))
            {
                var normalized = CallsignRules.NormalizeForComparison(c.Callsign);

                /* THE PLAYER'S OWN CALLSIGN IS NOT A DUPLICATE. Same address, same callsign: this
                 * row updates the person who already holds it. */
                var isOwnCallsign = c.Email is not null
                    && ownerEmail.TryGetValue(normalized, out var holder)
                    && string.Equals(holder, c.Email, StringComparison.Ordinal);

                if (!isOwnCallsign && seen.TryGetValue(normalized, out var owner))
                {
                    var issue = new RowIssue
                    {
                        Kind = RowIssueKind.DuplicateCallsign,
                        SourceRow = c.SourceRow,
                        Message = $"Imported. {c.Callsign.Trim()} is {owner}'s; "
                                  + $"{c.Name ?? "this player"} is asked to pick another.",
                    };
                    rowIssues.Add(issue);
                    issues.Add(issue);
                }
                else
                {
                    seen[normalized] = c.Name ?? "another player";
                }

                if (!CallsignRules.IsStorable(c.Callsign))
                {
                    // A suggestion that is already somebody else's callsign just moves the problem, so it is
                    // made free before it is offered (Wolf, 2026-12-05 answer 4).
                    var suggestion = FreeSuggestion(CallsignRules.Suggest(c.Callsign), held);
                    var collided = suggestion is not null
                                   && !string.Equals(suggestion, CallsignRules.Suggest(c.Callsign), StringComparison.Ordinal);

                    var issue = new RowIssue
                    {
                        Kind = RowIssueKind.UnstorableCallsign,
                        SourceRow = c.SourceRow,
                        Message = suggestion is null
                            ? $"Imported. Tracking cannot store {c.Callsign.Trim()}; please pick another."
                            : collided
                                ? $"Imported. Tracking cannot store {c.Callsign.Trim()}; "
                                  + $"{CallsignRules.Suggest(c.Callsign)} is taken, so we suggest {suggestion}."
                                : $"Imported. Tracking cannot store {c.Callsign.Trim()}; we suggest {suggestion}.",
                        Suggestion = suggestion,
                    };
                    rowIssues.Add(issue);
                    issues.Add(issue);

                    // Reserve it, so two unstorable callsigns never get the same suggestion. This goes into
                    // the held set only -- never into `seen`, which decides who is told to rename.
                    if (suggestion is not null)
                        held.Add(CallsignRules.NormalizeForComparison(suggestion));
                }
            }

            players.Add(new PlayerRow
            {
                Name = c.Name,
                Email = c.Email,
                Callsign = c.Callsign,
                DiscordName = c.DiscordName,
                Team = c.Team,
                TicketType = c.TicketType,
                TicketNumber = c.TicketNumber,
                Phone = c.Phone,
                BuyerEmail = c.BuyerEmail,
                SourceRows = c.Rows,
                Issues = rowIssues,
            });
        }

        return players;
    }

    // ---------------------------------------------------------------------
    // helpers
    // ---------------------------------------------------------------------

    private static string? Value(IReadOnlyList<string> row, IReadOnlyList<ColumnMapping> columns, RosterField field)
    {
        foreach (var column in columns)
        {
            if (column.Field != field) continue;
            if (column.Index >= row.Count) continue;
            var value = row[column.Index];
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }

    private static string JoinNames(IReadOnlyList<string> row, List<int> nameColumns)
    {
        var parts = new List<string>(nameColumns.Count);
        foreach (var index in nameColumns)
        {
            if (index >= row.Count) continue;
            var value = row[index];
            if (!string.IsNullOrWhiteSpace(value)) parts.Add(value.Trim());
        }
        return string.Join(' ', parts).Trim();
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ImportPreview FatalPreview(ImportSourceKind kind, string fileName, string message) => new()
    {
        SourceKind = kind,
        FileName = fileName,
        Columns = [],
        Players = [],
        Issues = [],
        Summary = new ImportSummary { NewPlayers = 0, UpdatesAndMergedRepeats = 0, CallsignsToFix = 0, Errors = 0 },
        FatalMessage = message,
    };

    private static ImportSourceKind DetectDelimitedKind(Grid grid, string fileName)
    {
        var headers = grid.Headers.Select(h => h.Trim().ToLowerInvariant()).ToList();

        // Google Forms always writes a timestamp column first and spells out "Email Address".
        if (headers.Count > 0 && headers[0].Contains("timestamp") && headers.Any(h => h.Contains("email address")))
            return ImportSourceKind.GoogleForm;

        if (headers.Any(h => h.Contains("ticket") || h.Contains("order") || h.Contains("attendee") || h.Contains("buyer")))
            return ImportSourceKind.TicketExport;

        return ImportSourceKind.DelimitedText;
    }

}
