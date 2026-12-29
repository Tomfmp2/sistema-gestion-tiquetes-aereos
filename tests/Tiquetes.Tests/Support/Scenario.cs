using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Clients.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Fares.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Infrastructure.repository;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Persons.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Dtos;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace Tiquetes.Tests.Support;

/// <summary>
/// Datos y servicios de una prueba. Cada una usa sus propios clientes y vuelos, así que comparten base sin estorbarse.
/// </summary>
public sealed class Scenario : IAsyncDisposable
{
    public const int Economy = 1;
    public const int Business = 3;

    private const int BogotaMedellin = 1; // Ruta con tarifa publicada de económica y ejecutiva.
    private const int AdultId = 3;
    private const int IdentityCardId = 1;

    private static int _sequence;

    private readonly string _connectionString;

    public Scenario(string connectionString)
    {
        _connectionString = connectionString;
        Db = DbContextFactory.Create(connectionString);
        Miles = MilesOf(Db);
        Bookings = BookingsOf(Db, Clock);
        Checkins = new SelfCheckinService(Db, Clock);
    }

    public AppDbContext Db { get; }
    public AdjustableClock Clock { get; } = new();
    public MilesTransactionService Miles { get; }
    public BookingService Bookings { get; }
    public SelfCheckinService Checkins { get; }

    /// <summary>Otra terminal: mismos datos, conexión propia.</summary>
    public BookingService BookingsFromAnotherTerminal() => BookingsOf(DbContextFactory.Create(_connectionString), Clock);

    public async Task<int> AddClientAsync(decimal miles = 0m)
    {
        var client = new ClientEntity
        {
            CreatedAt = DateTime.UtcNow,
            Person = new PersonEntity
            {
                DocumentTypeId = IdentityCardId,
                DocumentNumber = $"C{Next()}",
                FirstName = "Ana",
                LastName = "Prueba",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }
        };
        Db.Clients.Add(client);
        await Db.SaveChangesAsync();

        if (miles > 0m)
            await Miles.AccumulateMilesAsync(client.Id, null, miles);
        return client.Id;
    }

    /// <summary>Un vuelo con esos asientos exactos, en una ruta que da 2.150 millas por tiquete.</summary>
    public async Task<int> AddFlightAsync(
        int economy = 10,
        int business = 0,
        int routeId = BogotaMedellin,
        int statusId = 1,
        TimeSpan? departsIn = null
    )
    {
        var departure = Clock.GetUtcNow().UtcDateTime + (departsIn ?? TimeSpan.FromDays(5));
        var flight = new FlightEntity
        {
            FlightCode = $"T{Next()}",
            AirlineId = 1,
            RouteId = routeId,
            AircraftId = 1,
            DepartureDate = departure,
            EstimatedArrivalDate = departure.AddHours(1),
            TotalCapacity = economy + business,
            AvailableSeats = economy + business,
            FlightStatusId = statusId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        Db.Flights.Add(flight);
        await Db.SaveChangesAsync();

        for (var i = 1; i <= economy + business; i++)
        {
            Db.FlightSeats.Add(new FlightSeatEntity
            {
                FlightId = flight.Id,
                SeatCode = $"{i}A",
                CabinTypeId = i <= business ? Business : Economy,
                LocationTypeId = 1
            });
        }

        await Db.SaveChangesAsync();
        return flight.Id;
    }

    public static BookingRequest Request(
        int clientId,
        int flightId,
        int passengers = 1,
        int cabin = Economy,
        DateTime? expiresAt = null,
        MilesDiscountTier? discount = null
    ) =>
        new(
            clientId,
            flightId,
            IdentityCardId,
            AdultId,
            Enumerable.Range(1, passengers)
                .Select(i => new BookingPassenger("Pasajero", $"{i}", $"P{Next()}", cabin))
                .ToList(),
            expiresAt,
            discount
        );

    /// <summary>Interbloqueos que MySQL ha tenido que romper: si suben, a alguien le tocó volver a intentar.</summary>
    public Task<long> DeadlocksAsync() =>
        Db.Database
            .SqlQuery<long>($"SELECT `COUNT` AS Value FROM information_schema.INNODB_METRICS WHERE NAME = 'lock_deadlocks'")
            .SingleAsync();

    public Task<int> AvailableSeatsAsync(int flightId) =>
        Db.Flights.AsNoTracking().Where(f => f.Id == flightId).Select(f => f.AvailableSeats).SingleAsync();

    public Task<int> StatusOfAsync(int reservationId) =>
        Db.Reservations.AsNoTracking().Where(r => r.Id == reservationId).Select(r => r.ReservationStatusId).SingleAsync();

    public ValueTask DisposeAsync() => Db.DisposeAsync();

    private static int Next() => Interlocked.Increment(ref _sequence);

    private static MilesTransactionService MilesOf(AppDbContext db) => new(new MilesTransactionRepository(db), db);

    private static BookingService BookingsOf(AppDbContext db, TimeProvider clock) =>
        new(db, MilesOf(db), new FlightSeatInventory(db), new FareCatalog(db), clock);
}

/// <summary>Reloj que se puede adelantar, para no esperar a que salga un vuelo.</summary>
public sealed class AdjustableClock : TimeProvider
{
    private TimeSpan _offset;

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + _offset;

    public void Advance(TimeSpan time) => _offset += time;
}
