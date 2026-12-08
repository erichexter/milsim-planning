using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// #1126: the owner deletes a plan and EVERYTHING in it. The privacy draft promises it: roster (people with no
/// account too), files, announcements and their delivery records, activity, and MCP call records.
///
/// <para>THE QUESTIONS. After the delete, is any row left in any table that holds a plan id? Does a second plan
/// with the same kinds of rows keep every one (the control: "all gone" must not mean "the tables were emptied")?
/// Is a table with a plan id and no cascade caught the day somebody adds it?</para>
/// </summary>
public class PlanErasureTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private const string Confirm = "?confirmName=Task%20Force%20Raven";

    public Task InitializeAsync() { _f = new PlanningApiFactory(pg.ConnectionString); return Task.CompletedTask; }
    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>Every table with a plan id: (table, column). Read from the model, so a new table is included without an edit here.</summary>
    private Task<List<(string Table, string Column)>> PlanTablesAsync() => _f.DbAsync(db => Task.FromResult(
        db.Model.GetEntityTypes()
            .Select(t => (Type: t, Prop: t.GetProperties().FirstOrDefault(p => p.Name is "FactionPlanId" or "PlanId")))
            .Where(x => x.Prop is not null && x.Type.GetTableName() is not null)
            .Select(x => (x.Type.GetTableName()!, x.Prop!.GetColumnName(StoreObjectIdentifier.Table(x.Type.GetTableName()!, x.Type.GetSchema()))!))
            .Distinct().ToList()));

    private Task<Dictionary<string, long>> CountsAsync(Guid planId, List<(string Table, string Column)> tables) => _f.DbAsync(async db =>
    {
        var result = new Dictionary<string, long>();
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
        foreach ((string table, string column) in tables)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM \"{table}\" WHERE \"{column}\" = '{planId}'";
            result[table] = (long)(await cmd.ExecuteScalarAsync())!;
        }
        return result;
    });

    /// <summary>Rows in a few tables with no plan id of their own: a blast's deliveries.</summary>
    private Task<int> DeliveriesAsync(Guid planId) =>
        _f.DbAsync(db => db.EmailDeliveries.CountAsync(d => d.NotificationBlast.FactionPlanId == planId));

    /// <summary>Gives a plan at least one row in each of the tables a delete could miss.</summary>
    private async Task SeedAsync(Person owner, Guid planId)
    {
        await _f.AddUnitsAsync(planId);
        await _f.AddRosterRowAsync(planId, $"{Guid.NewGuid():N}@example.com", "No Account");      // a person with no account
        await _f.NewPlayerAsync(planId, "With Account");
        (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections", new { title = "Situation", bodyMarkdown = "x" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await _f.DbAsync(async db =>
        {
            var blast = new NotificationBlast { Id = Guid.NewGuid(), FactionPlanId = planId, Subject = "Hi", Body = "Body", SentAt = DateTime.UtcNow, RecipientCount = 1 };
            db.NotificationBlasts.Add(blast);
            db.EmailDeliveries.Add(new EmailDelivery { Id = Guid.NewGuid(), NotificationBlastId = blast.Id, ToAddress = "a@example.com", Status = EmailDeliveryStatus.Sent, At = DateTimeOffset.UtcNow });
            db.McpToolCalls.Add(new McpToolCall { Id = Guid.NewGuid(), AccountId = owner.Id, FactionPlanId = planId, Tool = "list_roster", Via = "AI assistant (test)", Ok = true, At = DateTimeOffset.UtcNow });
            db.McpConfirmations.Add(new McpConfirmation
            {
                Id = Guid.NewGuid(), TokenHash = Guid.NewGuid().ToString("N"), AccountId = owner.Id, Tool = "withdraw", FactionPlanId = planId,
                ArgumentsHash = "x", PlanStamp = "x", CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
            });
            db.MapPois.Add(new MapPoi { FactionPlanId = planId, WireId = 1, Name = "Rally", CreatedAt = DateTimeOffset.UtcNow });
            db.RadioNets.Add(new RadioNet { Id = Guid.NewGuid(), FactionPlanId = planId, Name = "Command", PrimaryChannel = "1", CreatedAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task The_owner_deletes_a_plan_with_a_roster_and_nothing_with_its_id_is_left_while_a_second_plan_keeps_all_its_rows()
    {
        List<(string Table, string Column)> tables = await PlanTablesAsync();
        tables.Count.Should().BeGreaterThan(20, "the model must show every table that holds a plan id; an empty list would pass anything");

        (Person owner, Guid doomed) = await _f.NewPlanAsync(confirmOwner: true);
        (Person other, Guid kept) = await _f.NewPlanAsync(confirmOwner: true);
        await SeedAsync(owner, doomed);
        await SeedAsync(other, kept);

        Dictionary<string, long> before = await CountsAsync(doomed, tables);
        Dictionary<string, long> keptBefore = await CountsAsync(kept, tables);
        // The seed worked: these tables hold rows, so "zero after" is a result and not an empty start.
        foreach (string t in new[] { "EventPlayers", "Platoons", "InfoSections", "NotificationBlasts", "McpToolCalls", "McpConfirmations", "MapPois", "RadioNets", "FactionStaff" })
            before[t].Should().BeGreaterThan(0, $"{t} must be seeded");
        before["PlanActivities"].Should().BeGreaterThan(0, "the section was made through the API, which logs it");
        (await DeliveriesAsync(doomed)).Should().Be(1);

        (await owner.Client.DeleteAsync($"api/plans/{doomed}{Confirm}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await CountsAsync(doomed, tables)).Where(kv => kv.Value != 0).Should().BeEmpty("no table may keep a row of the deleted plan");
        (await DeliveriesAsync(doomed)).Should().Be(0);
        (await _f.DbAsync(db => db.EmailDeliveries.CountAsync(d => d.ToAddress == "a@example.com"))).Should().Be(1, "the control plan's delivery stays");
        (await CountsAsync(kept, tables)).Should().BeEquivalentTo(keptBefore, "the other plan loses nothing");
        // The people stay people: a roster row bound to an account does not take the account with it.
        (await _f.DbAsync(db => db.Accounts.CountAsync())).Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task Only_the_owner_can_delete_and_a_refusal_changes_nothing()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);
        await SeedAsync(owner, planId);
        Person coLeader = await _f.NewCoLeaderAsync(planId);
        (Person player, _) = await _f.NewPlayerAsync(planId, "Bystander");
        Person stranger = await _f.PersonAsync();
        List<(string Table, string Column)> tables = await PlanTablesAsync();
        Dictionary<string, long> before = await CountsAsync(planId, tables);

        foreach (Person who in new[] { coLeader, player, stranger })
            (await who.Client.DeleteAsync($"api/plans/{planId}{Confirm}")).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await CountsAsync(planId, tables)).Should().BeEquivalentTo(before);

        // Control: the owner, on the same call, succeeds.
        (await owner.Client.DeleteAsync($"api/plans/{planId}{Confirm}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_table_with_a_plan_id_and_no_cascade_is_listed_as_loose_here_or_the_build_fails()
    {
        // The tables the database removes by cascade: every foreign key to the plan, direct or through a parent.
        // A table with a plan id column that is NOT reached by a cascade must be one that PlanErasure removes by hand.
        string[] byHand = ["McpToolCalls", "McpConfirmations"];
        List<string> notCascaded = await _f.DbAsync(db => Task.FromResult(
            db.Model.GetEntityTypes()
                .Where(t => t.GetProperties().Any(p => p.Name is "FactionPlanId" or "PlanId") && t.GetTableName() is not null)
                .Where(t => !t.GetForeignKeys().Any(fk => fk.PrincipalEntityType.ClrType == typeof(FactionPlan) && fk.DeleteBehavior == DeleteBehavior.Cascade))
                .Select(t => t.GetTableName()!).Distinct().OrderBy(n => n).ToList()));
        notCascaded.Should().BeEquivalentTo(byHand, "a new table with a plan id and no cascade must be added to PlanErasure.RemoveLooseRowsAsync and to this list");
    }
}
