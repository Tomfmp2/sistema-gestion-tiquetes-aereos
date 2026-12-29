using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Data;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Application.Services;

/// <param name="Available">Los que aún se pueden vender: ni bloqueados ni reservados.</param>
public sealed record CabinAvailability(int CabinTypeId, int Total, int Available);

/// <summary>
/// Asientos de un vuelo. Un asiento se asigna en el check-in, pero deja de estar disponible desde que se reserva:
/// por eso los cupos salen de restar las reservaciones activas, no de contar asientos ocupados.
/// </summary>
public sealed class FlightSeatInventory
{
    private readonly AppDbContext _context;

    public FlightSeatInventory(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<CabinAvailability>> GetAvailabilityAsync(
        int flightId,
        CancellationToken cancellationToken = default
    )
    {
        // Ocupado sin check-in es un asiento que alguien bloqueó a mano: tampoco se vende.
        var seats = await _context.FlightSeats.AsNoTracking()
            .Where(s => s.FlightId == flightId)
            .Select(s => new { s.CabinTypeId, Blocked = s.IsOccupied && s.Checkin == null })
            .GroupBy(s => s.CabinTypeId)
            .Select(g => new { CabinTypeId = g.Key, Total = g.Count(), Blocked = g.Count(s => s.Blocked) })
            .ToListAsync(cancellationToken);

        var booked = await _context.ReservationPassengers.AsNoTracking()
            .Where(p => p.ReservationFlight!.FlightId == flightId)
            .Where(p => ReservationStatusIds.HoldingSeats.Contains(p.ReservationFlight!.Reservation!.ReservationStatusId))
            .GroupBy(p => p.CabinTypeId)
            .Select(g => new { CabinTypeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CabinTypeId, x => x.Count, cancellationToken);

        return seats
            .OrderBy(s => s.CabinTypeId)
            .Select(s => new CabinAvailability(
                s.CabinTypeId,
                s.Total,
                Math.Max(0, s.Total - s.Blocked - booked.GetValueOrDefault(s.CabinTypeId))
            ))
            .ToList();
    }

    /// <summary>Pone la capacidad y los cupos del vuelo al día con sus asientos y sus reservaciones.</summary>
    public async Task RefreshAsync(int flightId, CancellationToken cancellationToken = default)
    {
        var cabins = await GetAvailabilityAsync(flightId, cancellationToken);
        var flight = await _context.Flights.FirstAsync(f => f.Id == flightId, cancellationToken);
        flight.TotalCapacity = cabins.Sum(c => c.Total);
        flight.AvailableSeats = cabins.Sum(c => c.Available);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task RefreshUpcomingAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var upcoming = await _context.Flights
            .Where(f => f.DepartureDate > utcNow)
            .Select(f => f.Id)
            .ToListAsync(cancellationToken);

        foreach (var flightId in upcoming)
            await RefreshAsync(flightId, cancellationToken);
    }

    /// <summary>Asientos que tendrá cualquier vuelo de ese avión, según sus cabinas.</summary>
    public async Task<int> GetAircraftCapacityAsync(int aircraftId, CancellationToken cancellationToken = default) =>
        (await LayOutAsync(new FlightEntity { AircraftId = aircraftId }, cancellationToken)).Count;

    /// <summary>Crea los asientos del vuelo según las cabinas de su avión.</summary>
    public async Task CreateSeatsAsync(int flightId, CancellationToken cancellationToken = default)
    {
        var flight = await _context.Flights.AsNoTracking().FirstAsync(f => f.Id == flightId, cancellationToken);
        _context.FlightSeats.AddRange(await LayOutAsync(flight, cancellationToken));
        await _context.SaveChangesAsync(cancellationToken);
        await RefreshAsync(flightId, cancellationToken);
    }

    /// <summary>Quita los asientos de un vuelo que todavía no se ha vendido.</summary>
    public async Task RemoveSeatsAsync(int flightId, CancellationToken cancellationToken = default)
    {
        if (await _context.ReservationFlights.AnyAsync(rf => rf.FlightId == flightId, cancellationToken))
        {
            throw new InvalidOperationException(
                "Ese vuelo ya tiene reservaciones: no se puede eliminar ni cambiar de avión."
            );
        }

        await _context.FlightSeats.Where(s => s.FlightId == flightId).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<FlightSeatEntity>> LayOutAsync(FlightEntity flight, CancellationToken cancellationToken)
    {
        var cabins = await _context.CabinConfiguration.AsNoTracking()
            .Where(c => c.AircraftId == flight.AircraftId)
            .ToListAsync(cancellationToken);

        var seats = FlightSeatLayoutGenerator.BuildSeats(flight, cabins);
        return seats.Count > 0
            ? seats
            : throw new InvalidOperationException(
                "Ese avión no tiene cabinas configuradas: agrégalas en «Configuración de cabina» antes de programar el vuelo."
            );
    }
}
