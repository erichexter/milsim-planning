using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// The proof that one shared Postgres still isolates test classes (Wolf, review of the infra PR:
/// "if PlanningApiFactory's per-schema migration is the isolation, the proof is that test, not the
/// comment").
///
/// Each class below has its own <see cref="PostgreSqlFixture"/>, so each gets its own database on the
/// one container. They are in DIFFERENT xUnit collections on purpose — that is what lets them run at
/// the same time, which is the condition under which a shared server would leak if it were going to.
///
/// Both write THE SAME natural key: an account with an identical email address. That column is
/// unique, so if the two classes shared a database one of these tests would fail on the constraint,
/// and if they shared rows each would see two. Neither happens.
///
/// A WEAKER VERSION OF THIS TEST WOULD PROVE NOTHING. Writing different keys would pass whether or
/// not the databases were separate; so would writing the same key sequentially, since the first row
/// would be gone. It has to be the same key, at the same time, with each side asserting it sees
/// exactly one row — its own.
/// </summary>
public static class SharedKey
{
    /// <summary>The one address both classes insert. Same value, deliberately.</summary>
    public const string Email = "collision@example.invalid";

    /// <summary>
    /// Both classes must have WRITTEN before either LOOKS. Without this the test passes by luck: if
    /// class A finishes its check before class B inserts, A sees one row whether the databases are
    /// separate or not, and the whole point was the simultaneity.
    ///
    /// The timeout is generous and failure to meet is not fatal, because a filtered run (one class on
    /// its own) has no partner to wait for. The count assertion still holds then; it is simply the
    /// weaker version of the same claim.
    /// </summary>
    private const int Partners = 2;
    private static int _arrived;
    private static readonly TaskCompletionSource AllArrived =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task BothHaveWrittenAsync()
    {
        /* Count arrivals and let everyone through once the last one lands.
         *
         * My first attempt used a semaphore where each side released one permit and then waited for
         * two. With two sides that is two permits for four waits, so both blocked until the timeout
         * and the test took a minute to do nothing -- a deadlock dressed up as a slow test. */
        if (Interlocked.Increment(ref _arrived) >= Partners) AllArrived.TrySetResult();
        try { await AllArrived.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException)
        {
            // Running alone, as in a filtered run. The row count below still means something; it is
            // simply the weaker version of the same claim.
        }
    }

    public static async Task WriteAndCheckAsync(PostgreSqlFixture pg)
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString);
        // Touch the API so the host starts and the migration runs on THIS database.
        (await f.PersonAsync()).Should().NotBeNull();

        Guid id = await f.DbAsync(async db =>
        {
            var a = new MilsimPlanning.Api.Data.Entities.Account
            {
                Id = Guid.NewGuid(),
                Email = Email,
                DisplayName = "Collision",
                CreatedAt = DateTimeOffset.UtcNow,
                LastSeenAt = DateTimeOffset.UtcNow,
            };
            db.Accounts.Add(a);
            await db.SaveChangesAsync();
            return a.Id;
        });

        await BothHaveWrittenAsync();

        // Exactly one row with that address: this database's own. Two would mean the classes share a
        // database; zero would mean the write went somewhere else entirely.
        List<Guid> withEmail = await f.DbAsync(db =>
            db.Accounts.Where(a => a.Email == Email).Select(a => a.Id).ToListAsync());

        withEmail.Should().ContainSingle(
            "each test class gets its own database on the shared server, so the other class's row " +
            "with this same address must not be visible here")
            .Which.Should().Be(id);
    }
}

public class DatabaseIsolationOneTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public Task Writes_the_shared_key_and_sees_only_its_own() => SharedKey.WriteAndCheckAsync(pg);
}

public class DatabaseIsolationTwoTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public Task Writes_the_shared_key_and_sees_only_its_own() => SharedKey.WriteAndCheckAsync(pg);
}
