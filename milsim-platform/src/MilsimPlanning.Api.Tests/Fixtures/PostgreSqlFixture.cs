using Testcontainers.PostgreSql;
using Xunit;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// A throwaway Postgres for one test class (Testcontainers: random host port, removed afterwards). Never
/// touches a fixed port, so it is safe on the CI runner that shares wolf-prime with live services.
/// </summary>
public class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
