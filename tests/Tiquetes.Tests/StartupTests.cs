using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Seed;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Persons.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Seed;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;
using Tiquetes.Tests.Support;
using CatalogSeed = sistema_gestor_de_tiquetes_aereos.Src.Shared.Seed.CatalogSeed;

namespace Tiquetes.Tests;

[Collection(MySqlCollection.Name)]
public sealed class StartupTests(MySqlFixture fixture)
{
    [Fact]
    public async Task Una_instalacion_nueva_tiene_vuelos_que_se_pueden_reservar()
    {
        await using var db = await FreshDatabaseAsync("instalacion_nueva");
        await CatalogSeed.SeedAsync(db);
        await using var scenario = new Scenario(db.Database.GetConnectionString()!);

        var flights = await scenario.Bookings.GetBookableFlightsAsync();

        Assert.Equal(18, flights.Count); // Seis rutas, tres salidas de cada una en los próximos nueve días.
        Assert.All(flights, f => Assert.True(f.MilesPerPassenger > 0));
        foreach (var flight in flights)
        {
            var cabins = await scenario.Bookings.GetCabinOffersAsync(flight.Id, passengerTypeId: 3);
            Assert.NotEmpty(cabins);
            Assert.All(cabins, c => Assert.True(c.Price > 0 && c.Available == c.Total));
            Assert.Equal(flight.AvailableSeats, cabins.Sum(c => c.Available));
        }
    }

    [Fact]
    public async Task Arrancar_otra_vez_no_repite_vuelos_y_al_dia_siguiente_agrega_los_que_faltan()
    {
        await using var db = await FreshDatabaseAsync("arranques");
        var now = DateTime.UtcNow;
        await CatalogSeed.SeedAsync(db);
        var firstDay = await db.Flights.CountAsync();

        await UpcomingFlightsSeed.SeedAsync(db, now);
        Assert.Equal(firstDay, await db.Flights.CountAsync());

        await UpcomingFlightsSeed.SeedAsync(db, now.AddDays(1));
        Assert.Equal(firstDay + 2, await db.Flights.CountAsync());
    }

    [Fact]
    public async Task Los_clientes_de_demostracion_entran_como_clientes()
    {
        await using var db = fixture.CreateContext();
        var demo = await db.Users.AsNoTracking()
            .Where(u => u.Person!.DocumentNumber!.StartsWith("CC-DEMO-"))
            .Select(u => new { u.PasswordHash, Role = u.SystemRole!.Name })
            .ToListAsync();

        Assert.Equal(5, demo.Count);
        Assert.All(demo, u => Assert.Equal("Cliente", u.Role));
        Assert.All(demo, u => Assert.Equal(PasswordCheck.Correct, PasswordHasher.Check("12345", u.PasswordHash!)));
    }

    [Fact]
    public async Task Root_se_crea_una_sola_vez_y_conserva_su_clave()
    {
        await using var db = await FreshDatabaseAsync("cuenta_root");

        Assert.Equal("clave-inicial", await RootUserSeed.EnsureAsync(db, "clave-inicial"));
        var changed = PasswordHasher.Hash("la-que-eligio-despues");
        await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, changed));

        Assert.Null(await RootUserSeed.EnsureAsync(db, "clave-inicial"));
        Assert.Equal(changed, await db.Users.AsNoTracking().Select(u => u.PasswordHash).SingleAsync());

        var recovered = await RootUserSeed.ResetPasswordAsync(db, configuredPassword: null);
        Assert.Equal(14, recovered.Length);
        Assert.Equal(
            PasswordCheck.Correct,
            PasswordHasher.Check(recovered, (await db.Users.AsNoTracking().SingleAsync()).PasswordHash!)
        );
    }

    [Fact]
    public async Task Las_claves_legibles_de_versiones_anteriores_se_cifran_y_siguen_sirviendo()
    {
        await using var db = await FreshDatabaseAsync("claves_viejas");
        await RootUserSeed.EnsureAsync(db, "clave-inicial");
        await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, "12345"));

        Assert.Equal(1, await LegacyPasswords.HashPlainTextAsync(db));
        Assert.Equal(0, await LegacyPasswords.HashPlainTextAsync(db));

        var stored = await db.Users.AsNoTracking().Select(u => u.PasswordHash).SingleAsync();
        Assert.DoesNotContain("12345$", stored);
        Assert.Equal(PasswordCheck.Correct, PasswordHasher.Check("12345", stored!));
    }

    [Fact]
    public async Task Actualizar_una_base_anterior_corrige_las_millas_y_el_rol_de_demostracion()
    {
        await using var db = await FreshDatabaseAsync("version_anterior", upTo: "UpdateExistingRouteMiles");
        await CatalogSeed.SeedAsync(db);
        await db.Routes.ExecuteUpdateAsync(s => s.SetProperty(r => r.Miles, 0m));
        await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.SystemRoleId, 2)); // «Agente».
        db.Users.Add(new UserEntity
        {
            Username = "agente.real",
            PasswordHash = "x",
            SystemRoleId = 2,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Person = new PersonEntity
            {
                DocumentTypeId = 1,
                DocumentNumber = "1000",
                FirstName = "Alba",
                LastName = "Real",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }
        });
        await db.SaveChangesAsync();

        await db.Database.MigrateAsync();

        Assert.All(await db.Routes.AsNoTracking().ToListAsync(), r => Assert.Equal(r.DistanceKm * 10m, r.Miles));
        var agents = await db.Users.AsNoTracking().Where(u => u.SystemRole!.Name == "Agente").Select(u => u.Username).ToListAsync();
        Assert.Equal("agente.real", Assert.Single(agents));
    }

    private async Task<AppDbContext> FreshDatabaseAsync(string name, string? upTo = null)
    {
        var db = DbContextFactory.Create(await fixture.CreateEmptyDatabaseAsync(name));
        await db.GetService<IMigrator>().MigrateAsync(upTo);
        return db;
    }
}
