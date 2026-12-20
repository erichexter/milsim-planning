using System.Globalization;
using System.Text;

namespace MilsimPlanning.Api.Radio;

/// <summary>A net as the checks see it: a name and its channels, nothing from the database.</summary>
public sealed record NetChannels(Guid Id, string Name, string Primary, string? Alternate);

/// <summary>Two or more nets on one frequency, or a net on the event's marshal net.</summary>
public sealed record RadioConflict(string ChannelLabel, decimal FrequencyMHz, IReadOnlyList<string> Nets, bool Marshal)
{
    /// <summary>The ids of the nets involved. Two nets can share a NAME, so a net is matched by id (#1251, M6).</summary>
    public IReadOnlyList<Guid> NetIds { get; init; } = [];
}

/// <summary>
/// The CM2 checks, as pure functions so they can be tested without a plan (#1032).
///
/// <para>A net's check is the worst thing true of it: <c>conflict</c> (it shares a frequency with
/// another net, or with the event's marshal net), then <c>license</c> (it uses GMRS, which needs an
/// operator license), then <c>ok</c>. A channel that is not in the region's list is <c>notInRegion</c>;
/// the service refuses to save one, so this shows only if the data was put there another way.</para>
/// </summary>
public static class RadioPlanner
{
    public const string Ok = "ok";
    public const string Conflict = "conflict";
    public const string License = "license";
    public const string NotInRegion = "notInRegion";

    private static IEnumerable<RadioChannel> ChannelsOf(RadioRegion region, NetChannels n) =>
        new[] { n.Primary, n.Alternate }
            .Select(id => RadioChannels.Find(region, id))
            .OfType<RadioChannel>();

    /// <summary>Every shared frequency, and every net on the marshal net. Ordered by frequency.</summary>
    public static IReadOnlyList<RadioConflict> Conflicts(RadioRegion region, string? marshalId, IReadOnlyList<NetChannels> nets)
    {
        var byFrequency = nets
            .SelectMany(n => ChannelsOf(region, n).Select(c => (Net: n, Channel: c)))
            .GroupBy(x => x.Channel.FrequencyMHz);

        RadioChannel? marshal = RadioChannels.Find(region, marshalId);
        var found = new List<RadioConflict>();
        foreach (var group in byFrequency)
        {
            /* GROUP BY NET ID, NOT NAME (#1251, M6). Two nets both named "Command" on one channel are two
             * nets talking over each other. Folding by name made them one net and hid the conflict. */
            Guid[] ids = group.Select(x => x.Net.Id).Distinct().ToArray();
            string[] names = group.Select(x => x.Net).DistinctBy(n => n.Id).Select(n => n.Name).ToArray();
            string label = string.Join(" / ", group.Select(x => x.Channel.Label).Distinct());
            bool onMarshal = marshal is not null && marshal.FrequencyMHz == group.Key;
            // One net with the same frequency as its own primary and alternate is a typo, not two nets
            // talking over each other; the service refuses it on save.
            if (ids.Length >= 2 || onMarshal)
                found.Add(new RadioConflict(label, group.Key, names, onMarshal) { NetIds = ids });
        }
        return found.OrderBy(c => c.FrequencyMHz).ToList();
    }

    /// <summary>The CHECK column for one net.</summary>
    public static string Check(RadioRegion region, NetChannels net, IReadOnlyList<RadioConflict> conflicts)
    {
        if (RadioChannels.Find(region, net.Primary) is null
            || (net.Alternate is not null && RadioChannels.Find(region, net.Alternate) is null))
            return NotInRegion;
        if (conflicts.Any(c => c.NetIds.Contains(net.Id))) return Conflict;
        if (ChannelsOf(region, net).Any(c => c.NeedsLicense)) return License;
        return Ok;
    }

    /// <summary>CHIRP's generic CSV columns, in CHIRP's own order (chirp/drivers/generic_csv.py).</summary>
    public const string ChirpHeader =
        "Location,Name,Frequency,Duplex,Offset,Tone,rToneFreq,cToneFreq,DtcsCode,DtcsPolarity,RxDtcsCode,CrossMode,Mode,TStep,Skip,Power,Comment,URCALL,RPT1CALL,RPT2CALL,DVCODE";

    /// <summary>
    /// A CHIRP CSV: one memory for each net's primary, then one for its alternate. Simplex, no tone,
    /// so it matches any radio on the channel. Names are cut to 8 characters, which most handhelds show.
    ///
    /// <para>It is a convenience for radios that CHIRP programs. FRS channels need Part 95 FRS-certified
    /// radios, and a radio programmed from a file is not one: the page says so next to the button.</para>
    /// </summary>
    public static string ChirpCsv(RadioRegion region, IEnumerable<NetChannels> nets)
    {
        var csv = new StringBuilder(ChirpHeader).Append("\r\n");
        int location = 1;
        foreach (NetChannels net in nets)
        {
            foreach ((string? id, string suffix) in new[] { (net.Primary, ""), (net.Alternate, "-A") })
            {
                if (RadioChannels.Find(region, id) is not { } c) continue;
                string name = Clean(net.Name).ToUpperInvariant();
                name = (name.Length > 8 - suffix.Length ? name[..(8 - suffix.Length)] : name) + suffix;
                string mode = c.BandwidthKHz >= 25m ? "FM" : "NFM";
                string step = c.Service == "PMR446" ? "6.25" : "12.50";
                string power = c.LowPower ? "0.5W" : "2.0W";
                string comment = Clean($"{net.Name} {(suffix.Length == 0 ? "primary" : "alternate")} {c.Label}");
                csv.Append(string.Join(',',
                    location++.ToString(CultureInfo.InvariantCulture), name,
                    c.FrequencyMHz.ToString("0.000000", CultureInfo.InvariantCulture), "", "0.000000", "",
                    "88.5", "88.5", "023", "NN", "023", "Tone->Tone", mode, step, "", power, comment, "", "", "", ""))
                    .Append("\r\n");
            }
        }
        return csv.ToString();
    }

    /// <summary>
    /// A CSV cell from a name a leader typed: no commas, quotes or line breaks to break a column, and
    /// no leading = + - @, so a leader who opens the file in a spreadsheet does not run a formula.
    /// </summary>
    private static string Clean(string s) =>
        new string(s.Select(ch => ch is ',' or '"' or '\r' or '\n' || char.IsControl(ch) ? ' ' : ch).ToArray())
            .TrimStart('=', '+', '-', '@', ' ');
}
