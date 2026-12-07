using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Accounts;

/// <summary>
/// S02's "This year" tiles (#1012). The numbers are real counts from the person's own sides, so each
/// is asserted against seeded data rather than trusted.
/// </summary>
public class AccountBillingTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task The_summary_counts_the_persons_own_sides_players_and_files()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(sideName: "Task Force Raven");
        await _f.AddRosterRowAsync(planId, "a@example.com", "A");
        await _f.AddRosterRowAsync(planId, "b@example.com", "B");
        await _f.AddRosterRowAsync(planId, "c@example.com", "C");

        await _f.DbAsync(async db =>
        {
            db.UploadSlots.Add(new UploadSlot
            {
                Id = Guid.NewGuid(), FactionPlanId = planId, ResourceId = Guid.NewGuid(), IssuedToAccountId = owner.Id,
                FileName = "map.pdf", ContentType = "application/pdf", DeclaredBytes = 2_000_000,
                IssuedAt = DateTimeOffset.UtcNow, UsedAt = DateTimeOffset.UtcNow, Bytes = 2_000_000,
            });
            return await db.SaveChangesAsync();
        });

        JsonElement view = await owner.Client.GetFromJsonAsync<JsonElement>("api/account/billing");
        view.GetProperty("sidesPlanned").GetInt32().Should().Be(1);
        view.GetProperty("largestSidePlayers").GetInt32().Should().Be(3);
        view.GetProperty("largestSideName").GetString().Should().Be("Task Force Raven");
        view.GetProperty("filesStoredBytes").GetInt64().Should().Be(2_000_000);
    }

    [Fact]
    public async Task A_person_with_no_sides_sees_zeroes_and_no_largest_side()
    {
        Person me = await _f.PersonAsync();

        JsonElement view = await me.Client.GetFromJsonAsync<JsonElement>("api/account/billing");
        view.GetProperty("sidesPlanned").GetInt32().Should().Be(0);
        view.GetProperty("largestSidePlayers").GetInt32().Should().Be(0);
        view.GetProperty("largestSideName").ValueKind.Should().Be(JsonValueKind.Null);
        view.GetProperty("filesStoredBytes").GetInt64().Should().Be(0);
    }
}
