using System.Text.RegularExpressions;
using FluentAssertions;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// A guard for #1312 (AUDIT-OPEN-BETA items 4 and 5). The database outlives each test, so a test that ends while
/// its send still runs leaves a Queued or Running job for the next host to pick up (#1282). Every test file that
/// switches sending on (<c>Send:Enabled</c>) must end each host with <see cref="SendFixture.DisposeSettledAsync"/>
/// or <see cref="SendFixture.Drained"/>, and must never dispose a host bare. The rule is a text scan, so it
/// catches a NEW class the day it is added.
/// </summary>
public class SendDrainGuardTests
{
    private static readonly Regex BareDispose = new(@"\b_?f\.DisposeAsync\(\)|await using var \w+ = _?f;", RegexOptions.Compiled);

    private static string TestsDir()
    {
        string? d = AppContext.BaseDirectory;
        while (d is not null && !File.Exists(Path.Combine(d, "MilsimPlanning.Api.Tests.csproj"))) d = Path.GetDirectoryName(d);
        return d ?? throw new InvalidOperationException("MilsimPlanning.Api.Tests.csproj not found above the test output");
    }

    private static IEnumerable<string> SendingFiles() =>
        Directory.EnumerateFiles(TestsDir(), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(p => !p.EndsWith("SendDrainGuardTests.cs"))
            .Where(p => Regex.IsMatch(File.ReadAllText(p), "\\[\"Send:Enabled\"\\]\\s*=\\s*\"true\""));

    [Fact]
    public void Every_test_class_that_enables_sending_drains_before_it_disposes()
    {
        List<string> files = SendingFiles().ToList();
        // An empty scan passes every assertion below, so pin the count (there are 20 such files today).
        files.Count.Should().BeGreaterThanOrEqualTo(20, "the scan must find the Send test classes");

        List<string> bad = files.Where(p => BareDispose.IsMatch(File.ReadAllText(p))).Select(Path.GetFileName).Cast<string>().ToList();
        bad.Should().BeEmpty("these files dispose a host without SendFixture.DisposeSettledAsync / Drained");

        List<string> undrained = files.Where(p => { string t = File.ReadAllText(p); return !t.Contains("DisposeSettledAsync") && !t.Contains("SendFixture.Drained("); })
            .Select(Path.GetFileName).Cast<string>().ToList();
        undrained.Should().BeEmpty("these files enable sending and never drain");
    }
}
