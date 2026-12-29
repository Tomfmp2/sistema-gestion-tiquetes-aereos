using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Seed;
using Testcontainers.MySql;

namespace Tiquetes.Tests.Support;

/// <summary>Un MySQL real para todas las pruebas, preparado igual que lo deja el programa al arrancar.</summary>
public sealed class MySqlFixture : IAsyncLifetime
{
    private readonly MySqlContainer _container = new MySqlBuilder("mysql:9.7")
        .WithDatabase("tiquetes")
        .WithUsername("root")
        .WithTmpfsMount("/var/lib/mysql") // En memoria: crear las 60 tablas de cada base nueva pasa de 13 s a uno o dos.
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public AppDbContext CreateContext() => DbContextFactory.Create(ConnectionString);

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
        await CatalogSeed.SeedAsync(db);
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Una base vacía aparte, para lo que se prueba desde el primer arranque.</summary>
    public async Task<string> CreateEmptyDatabaseAsync(string name)
    {
        await using var db = CreateContext();
#pragma warning disable EF1002 // El nombre lo escribe la propia prueba.
        await db.Database.ExecuteSqlRawAsync($"CREATE DATABASE `{name}`");
#pragma warning restore EF1002
        return new MySqlConnector.MySqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
    }
}

[CollectionDefinition(Name)]
public sealed class MySqlCollection : ICollectionFixture<MySqlFixture>
{
    public const string Name = "mysql";
}
