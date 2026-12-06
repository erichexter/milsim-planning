using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// #1000: a place to claim is a roster row with no email.
///
/// <para>The unique index is still (FactionPlanId, Email). Postgres allows repeated NULLs in a
/// unique index, so many unclaimed places sit on one plan while two identical addresses still
/// collide. That is the whole reason a nullable column works here, and it is a property of the
/// DATABASE, not of the model, so it is tested against a real one.</para>
/// </summary>
public class PlaceToClaimSchemaTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task Two_places_with_no_email_sit_on_one_plan()
    {
        (_, Guid planId) = await _f.NewPlanAsync();

        await _f.DbAsync(async db =>
        {
            db.EventPlayers.AddRange(
                new EventPlayer { FactionPlanId = planId, Email = null, Name = "Dana Ruiz" },
                new EventPlayer { FactionPlanId = planId, Email = null, Name = "Sam Reed" });
            return await db.SaveChangesAsync();
        });

        int places = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == planId && p.Email == null));

        places.Should().Be(2,
            "a pasted list often has several names with no address, and each is a place on the side");
    }

    [Fact]
    public async Task Two_identical_addresses_on_one_plan_still_collide()
    {
        /* The other half, and the one that matters more. If making the column nullable had also
         * made the index useless, one person could be on a roster twice and the duplicate would
         * only show up on game day. */
        (_, Guid planId) = await _f.NewPlanAsync();

        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Email = "dana@example.com", Name = "Dana" });
            return await db.SaveChangesAsync();
        });

        Func<Task> second = () => _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Email = "dana@example.com", Name = "Dana again" });
            return await db.SaveChangesAsync();
        });

        await second.Should().ThrowAsync<DbUpdateException>("one address is one place on a side");
    }

    [Fact]
    public async Task The_same_address_on_two_plans_is_fine()
    {
        // A player is on several sides across a season. The index is per plan for this reason.
        (_, Guid first) = await _f.NewPlanAsync();
        (_, Guid second) = await _f.NewPlanAsync();

        int saved = await _f.DbAsync(async db =>
        {
            db.EventPlayers.AddRange(
                new EventPlayer { FactionPlanId = first, Email = "dana@example.com", Name = "Dana" },
                new EventPlayer { FactionPlanId = second, Email = "dana@example.com", Name = "Dana" });
            return await db.SaveChangesAsync();
        });

        saved.Should().Be(2);
    }

    [Fact]
    public async Task Two_places_cannot_share_a_claim_token()
    {
        /* A claim looks a place up BY HASH. Two rows sharing one would make which place you claim a
         * matter of row order, so the index is unique and filtered. */
        (_, Guid planId) = await _f.NewPlanAsync();
        string hash = EventPlayerClaim.Hash("a-token");

        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer
            {
                FactionPlanId = planId, Email = null, Name = "Dana Ruiz",
                ClaimTokenHash = hash, ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            });
            return await db.SaveChangesAsync();
        });

        Func<Task> second = () => _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer
            {
                FactionPlanId = planId, Email = null, Name = "Sam Reed",
                ClaimTokenHash = hash, ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            });
            return await db.SaveChangesAsync();
        });

        await second.Should().ThrowAsync<DbUpdateException>("one token opens exactly one place");
    }

    [Fact]
    public async Task Many_real_players_have_no_token_at_all()
    {
        // The token index is filtered, so a NULL hash is not a collision. Nearly every row is one.
        (_, Guid planId) = await _f.NewPlanAsync();

        int saved = await _f.DbAsync(async db =>
        {
            db.EventPlayers.AddRange(
                new EventPlayer { FactionPlanId = planId, Email = "a@example.com", Name = "A", ClaimTokenHash = null },
                new EventPlayer { FactionPlanId = planId, Email = "b@example.com", Name = "B", ClaimTokenHash = null });
            return await db.SaveChangesAsync();
        });

        saved.Should().Be(2);
    }
}
