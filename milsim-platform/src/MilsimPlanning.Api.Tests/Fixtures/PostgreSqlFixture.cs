using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// ONE Postgres for the whole test assembly, with a fresh database per test class.
///
/// WHY. Every test class declares <c>IClassFixture&lt;PostgreSqlFixture&gt;</c>, and this used to
/// start a container each. At twenty classes that is twenty Postgres containers, and on 2026-12-06 it
/// stopped working: 153 of 183 tests failed on the self-hosted runner with Docker.DotNet exceptions —
/// Testcontainers could not reach the daemon. Not assertions, and not transient; a clean re-run did
/// the same while the identical commit passed on a developer box. Eighteen classes had been close to
/// the edge; two more went over.
///
/// The ceiling had to go rather than the tests, because the rest of the M0 lane adds test classes too,
/// and the next one would have hit this and looked like that issue's fault.
///
/// WHY A DATABASE PER CLASS AND NOT AN XUNIT COLLECTION. Putting every class in one collection would
/// share the container by SERIALISING the suite, trading a Docker limit for a wall-clock one. Classes
/// stay in their own collections and keep running in parallel; isolation comes from each fixture
/// creating its own database on the shared server. Proved rather than asserted: see
/// <c>DatabaseIsolationTests</c>, where two classes write the same natural key at the same time and
/// neither sees the other's row.
///
/// Teardown: the database is dropped here, and Ryuk removes the container when the run ends. Ryuk is
/// left on deliberately — without it a crashed run would leave Postgres behind on a box that also
/// runs live services.
/// </summary>
public class PostgreSqlFixture : IAsyncLifetime
{
    /// <summary>
    /// The shared server. Started once, by whichever class asks first; everyone else waits on that
    /// same start rather than racing to begin a second one.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static PostgreSqlContainer? _server;

    private static async Task<PostgreSqlContainer> ServerAsync()
    {
        if (_server is not null) return _server;
        await Gate.WaitAsync();
        try
        {
            if (_server is null)
            {
                // Never a fixed port: this runs on a box that shares itself with live services.
                // Data in RAM (tmpfs), not a Docker volume: the box's Docker volumes live on a slow RAID shared with
                // live services, and every killed CI job left one orphaned volume behind (1,576 in 5 days, 2026-12-08).
                // max_connections 300: every test class has its own connection pool on this one shared server, and on
                // a 24-core box xUnit runs enough classes at once to pass Postgres's default 100 ("53300: sorry, too
                // many clients already", 2026-12-08 Alienware pilot: 6-17 failures per run; 0 with 300).
                PostgreSqlContainer created = new PostgreSqlBuilder("postgres:17-alpine")
                    .WithTmpfsMount("/var/lib/postgresql/data")
                    .WithCommand("-c", "max_connections=300")
                    .Build();
                await created.StartAsync();
                _server = created;
            }
            return _server;
        }
        finally { Gate.Release(); }
    }

    private string? _database;

    /// <summary>Points at this class's own database on the shared server.</summary>
    public string ConnectionString { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        PostgreSqlContainer server = await ServerAsync();
        _database = "t_" + Guid.NewGuid().ToString("N");

        await using (var admin = new NpgsqlConnection(server.GetConnectionString()))
        {
            await admin.OpenAsync();
            await using NpgsqlCommand cmd = admin.CreateCommand();
            // The name is a GUID this file generated, so there is nothing here to quote against.
            cmd.CommandText = $"CREATE DATABASE \"{_database}\"";
            await cmd.ExecuteNonQueryAsync();
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(server.GetConnectionString())
        {
            Database = _database,
            // 60 s, not Npgsql's 15 s. The CI runners share wolf-prime with airsoft-app's Android Gradle builds;
            // at load ~21 on 20 cores (2026-12-07) whole runs failed with hundreds of NpgsqlTimeout opens and
            // passed on a re-run with no change. A slow open is not a bug this suite tests for.
            Timeout = 60,
        }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (_database is null || _server is null) return;
        try
        {
            // EF keeps pooled connections open and Postgres refuses to drop a database that still has
            // any, so clearing the pool first is what makes the drop succeed instead of throwing.
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(_server.GetConnectionString());
            await admin.OpenAsync();
            await using NpgsqlCommand cmd = admin.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)";
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // A database left behind is not worth failing a run over: Ryuk takes the whole container
            // when the run ends, so nothing survives either way.
        }
    }
}
