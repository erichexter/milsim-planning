using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// #1270: <c>Planning:PublicBaseUrl</c> means "Planning's pages, with the /plan prefix". The tests use the
/// value that deploy/wolf-prime/compose.yml really sets, read from the file, because the earlier tests used a
/// root address and stayed green while the deployed links read /plan/plan/….
/// </summary>
public class PublicUrlsTests
{
    private static string ComposeValue()
    {
        // Walk up from the test binary to the repo root.
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "deploy", "wolf-prime", "compose.yml"))) dir = Path.GetDirectoryName(dir);
        dir.Should().NotBeNull("the test needs the deploy file");
        string line = File.ReadLines(Path.Combine(dir!, "deploy", "wolf-prime", "compose.yml"))
            .Single(l => l.TrimStart().StartsWith("Planning__PublicBaseUrl:", StringComparison.Ordinal));
        return line.Split(':', 2)[1].Trim();
    }

    private static IConfiguration Config(string? value) => new ConfigurationBuilder()
        .AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { ["Planning:PublicBaseUrl"] = value }).Build();

    [Fact]
    public void The_plan_page_and_join_page_have_one_plan_prefix_with_the_deploy_value()
    {
        string b = PublicUrls.PlanBase(Config(ComposeValue()));
        Guid id = Guid.NewGuid();
        PublicUrls.PlanPage(b, id).Should().Be($"https://blufor.hexception.com/plan/plans/{id}");
        PublicUrls.JoinPage(b, "abc").Should().Be("https://blufor.hexception.com/plan/join/abc");
    }

    [Fact]
    public void The_help_link_sits_at_the_site_root_not_under_plan()
    {
        // The reminder email's link. The old code gave .../plan/airsoft/help/download-map.
        $"{PublicUrls.SiteRoot(Config(ComposeValue()))}/airsoft/help/download-map"
            .Should().Be("https://blufor.hexception.com/airsoft/help/download-map");
    }

    [Fact]
    public void The_first_order_carries_the_help_link_and_without_a_base_it_is_the_lead_line_alone()
    {
        string help = PublicUrls.HelpDownloadMap(Config(ComposeValue()));
        help.Should().Be("https://blufor.hexception.com/airsoft/help/download-map");
        string text = MilsimPlanning.Api.Send.TrackingSendPlan.FirstOrderText(help);
        text.Should().Be("Download the event map before you drive out. Help page: https://blufor.hexception.com/airsoft/help/download-map");
        text.Length.Should().BeLessThanOrEqualTo(MilsimPlanning.Api.Send.TrackingCaps.OrderTextMax);
        // No base: a relative link leads nowhere on a phone, so the order is the lead line alone.
        PublicUrls.HelpDownloadMap(Config(null)).Should().BeEmpty();
        MilsimPlanning.Api.Send.TrackingSendPlan.FirstOrderText("").Should().Be("Download the event map before you drive out.");
    }

    [Theory]
    [InlineData("https://blufor.hexception.com/plan/", "https://blufor.hexception.com/plan", "https://blufor.hexception.com")]
    [InlineData("https://dev.example/", "https://dev.example", "https://dev.example")]
    public void A_trailing_slash_is_dropped_and_a_base_without_plan_is_its_own_root(string cfg, string planBase, string root)
    {
        PublicUrls.PlanBase(Config(cfg)).Should().Be(planBase);
        PublicUrls.SiteRoot(Config(cfg)).Should().Be(root);
    }

    [Fact]
    public void Without_configuration_the_fallback_is_used()
    {
        PublicUrls.PlanBase(Config(null), "http://localhost:3000/plan/").Should().Be("http://localhost:3000/plan");
        PublicUrls.PlanBase(Config(null)).Should().BeEmpty();
    }
}
