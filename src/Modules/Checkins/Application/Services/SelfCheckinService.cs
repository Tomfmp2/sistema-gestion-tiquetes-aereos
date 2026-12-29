using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Baggage.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationFlights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Tickets.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.TicketStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Application.Services;

public sealed record CheckinReservation(
    int Id,
    string Status,
    string FlightCode,
    DateTime Departure,
    decimal Total,
    int PendingPassengers,
    int TotalPassengers
);

public sealed record PendingPassenger(int ReservationPassengerId, string Name, string Cabin);

public sealed record CheckedBag(int BaggageTypeId, decimal WeightKg);

/// <summary>Check-in que hace el propio cliente: emite los tiquetes, asigna asiento y confirma la reservación.</summary>
public sealed class SelfCheckinService
{
    private const int CompletedCheckinStatusId = 2;

    private readonly AppDbContext _context;
    private readonly TimeProvider _clock;

    public SelfCheckinService(AppDbContext context, TimeProvider clock)
    {
        _context = context;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    /// <summary>Reservaciones activas del cliente en vuelos que aún no salen, con cuántos pasajeros faltan por registrar.</summary>
    public async Task<IReadOnlyList<CheckinReservation>> GetUpcomingAsync(
        int clientId,
        CancellationToken cancellationToken = default
    )
    {
        var now = UtcNow;
        return await Describe(
                _context.ReservationFlights
                    .Where(rf => rf.Reservation!.ClientId == clientId && rf.Flight!.DepartureDate > now)
                    .Where(rf => ReservationStatusIds.HoldingSeats.Contains(rf.Reservation!.ReservationStatusId))
            )
            .ToListAsync(cancellationToken);
    }

    /// <summary>Reservaciones del cliente en las que al menos un pasajero ya tiene pase de abordar.</summary>
    public async Task<IReadOnlyList<CheckinReservation>> GetWithBoardingPassAsync(
        int clientId,
        CancellationToken cancellationToken = default
    ) =>
        await Describe(
                _context.ReservationFlights
                    .Where(rf => rf.Reservation!.ClientId == clientId)
                    .Where(rf => rf.ReservationPassengers.Any(p => p.Tickets.Any(t => t.Checkin != null)))
            )
            .ToListAsync(cancellationToken);

    private static IQueryable<CheckinReservation> Describe(IQueryable<ReservationFlightEntity> bookings) =>
        bookings
            .OrderBy(rf => rf.Flight!.DepartureDate)
            .Select(rf => new CheckinReservation(
                rf.ReservationId,
                rf.Reservation!.ReservationStatus!.Name ?? "-",
                rf.Flight!.FlightCode ?? "-",
                rf.Flight.DepartureDate,
                rf.Reservation.TotalValue,
                rf.ReservationPassengers.Count(p => !p.Tickets.Any(t => t.Checkin != null)),
                rf.ReservationPassengers.Count
            ));

    public async Task<IReadOnlyList<PendingPassenger>> GetPendingPassengersAsync(
        int clientId,
        int reservationId,
        CancellationToken cancellationToken = default
    ) =>
        await _context.ReservationPassengers.AsNoTracking()
            .Where(p => p.ReservationFlight!.ReservationId == reservationId)
            .Where(p => p.ReservationFlight!.Reservation!.ClientId == clientId)
            .Where(p => !p.Tickets.Any(t => t.Checkin != null))
            .OrderBy(p => p.Id)
            .Select(p => new PendingPassenger(
                p.Id,
                p.Passenger!.Person!.FirstName + " " + p.Passenger.Person.LastName,
                p.CabinType!.Name ?? "-"
            ))
            .ToListAsync(cancellationToken);

    /// <param name="bags">Equipaje por pasajero (<see cref="PendingPassenger.ReservationPassengerId"/>).</param>
    public Task CheckInAsync(
        int clientId,
        int reservationId,
        IReadOnlyDictionary<int, IReadOnlyList<CheckedBag>> bags,
        CancellationToken cancellationToken = default
    ) =>
        _context.InTransactionAsync(async () =>
        {
            var now = UtcNow;
            var reservation = await _context.LockReservationAsync(reservationId, cancellationToken);
            if (reservation is null || reservation.ClientId != clientId)
                throw new InvalidOperationException("No encontramos esa reservación. Revisa el ID en el listado.");
            if (!ReservationStatusIds.HoldingSeats.Contains(reservation.ReservationStatusId))
                throw new InvalidOperationException("Esa reservación ya no está activa.");
            if (reservation.ReservationStatusId == ReservationStatusIds.Pending && reservation.ExpiresAt <= now)
                throw new InvalidOperationException("El plazo para confirmar esa reservación ya venció.");

            var staffId = await _context.Staff.OrderBy(s => s.Id).Select(s => s.Id).FirstOrDefaultAsync(cancellationToken);
            if (staffId < 1)
                throw new InvalidOperationException("No hay personal (staff) para registrar el check-in.");

            var baggageTypes = await _context.BaggageTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
            var pending = await _context.ReservationPassengers
                .Where(p => p.ReservationFlight!.ReservationId == reservationId)
                .Where(p => !p.Tickets.Any(t => t.Checkin != null))
                .Include(p => p.Tickets)
                .Include(p => p.ReservationFlight)
                .OrderBy(p => p.ReservationFlight!.FlightId).ThenBy(p => p.Id)
                .ToListAsync(cancellationToken);
            if (pending.Count == 0)
                throw new InvalidOperationException("Todos los pasajeros de esa reservación ya hicieron check-in.");

            foreach (var passengers in pending.GroupBy(p => p.ReservationFlight!.FlightId))
            {
                // Con el vuelo bloqueado nadie más puede tomar el asiento que se va a asignar.
                var flight = (await _context.LockFlightAsync(passengers.Key, cancellationToken))!;
                if (flight.DepartureDate <= now || !FlightStatusIds.OpenForCheckin.Contains(flight.FlightStatusId))
                    throw new InvalidOperationException("El check-in de ese vuelo ya cerró.");

                foreach (var passenger in passengers)
                {
                    var seat = await _context.FlightSeats
                        .Where(s => s.FlightId == flight.Id && s.CabinTypeId == passenger.CabinTypeId && !s.IsOccupied)
                        .OrderBy(s => s.Id)
                        .FirstOrDefaultAsync(cancellationToken)
                        ?? throw new InvalidOperationException("No queda un asiento libre en la clase reservada.");
                    seat.IsOccupied = true;

                    var ticket = passenger.Tickets.FirstOrDefault();
                    if (ticket is null)
                    {
                        ticket = new TicketEntity
                        {
                            ReservationPassengerId = passenger.Id,
                            Code = $"TKT-{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
                            IssueDate = now,
                            TicketStatusId = TicketStatusIds.Issued,
                            CreatedAt = now,
                            UpdatedAt = now
                        };
                        _context.Tickets.Add(ticket);
                        await _context.SaveChangesAsync(cancellationToken); // El pase lleva el id del tiquete.
                    }

                    var items = bags.GetValueOrDefault(passenger.Id) ?? [];
                    _context.Checkins.Add(new CheckinEntity
                    {
                        TicketId = ticket.Id,
                        StaffId = staffId,
                        FlightSeatId = seat.Id,
                        CheckinDate = now,
                        CheckinStatusId = CompletedCheckinStatusId,
                        BoardingPassNumber = $"BP-{ticket.Id}-{seat.SeatCode}",
                        HasCheckedBaggage = items.Count > 0,
                        BaggageWeightKg = items.Count > 0 ? items.Sum(b => b.WeightKg) : null,
                        Baggages = items.Select(b => ToEntity(b, baggageTypes)).ToList()
                    });
                    await _context.SaveChangesAsync(cancellationToken);
                }
            }

            reservation.ReservationStatusId = ReservationStatusIds.Confirmed;
            reservation.UpdatedAt = now;
            await _context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

    private static BaggageEntity ToEntity(
        CheckedBag bag,
        IReadOnlyDictionary<int, BaggageTypes.Infrastructure.Entity.BaggageTypeEntity> types
    )
    {
        if (!types.TryGetValue(bag.BaggageTypeId, out var type))
            throw new InvalidOperationException("Ese tipo de equipaje no existe.");
        if (bag.WeightKg <= 0 || bag.WeightKg > type.MaxWeightKg)
            throw new InvalidOperationException($"El peso debe estar entre 0 y {type.MaxWeightKg:0.##} kg.");

        return new BaggageEntity { BaggageTypeId = type.Id, WeightKg = bag.WeightKg, ChargedPrice = type.BasePrice };
    }
}
