using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Fares.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Passengers.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Persons.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationFlights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationPassengers.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Dtos;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.TicketStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Services;

/// <summary>
/// Reglas de una reservación. Cupos, precio y millas cambian juntos en una sola transacción,
/// y las pantallas del cliente y del agente pasan las dos por aquí.
/// </summary>
public sealed class BookingService
{
    private const int MaxFlightsListed = 30;

    private readonly AppDbContext _context;
    private readonly IMilesTransactionService _miles;
    private readonly FlightSeatInventory _inventory;
    private readonly FareCatalog _fares;
    private readonly TimeProvider _clock;

    public BookingService(
        AppDbContext context,
        IMilesTransactionService miles,
        FlightSeatInventory inventory,
        FareCatalog fares,
        TimeProvider clock
    )
    {
        _context = context;
        _miles = miles;
        _inventory = inventory;
        _fares = fares;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<BookableFlight>> GetBookableFlightsAsync(CancellationToken cancellationToken = default)
    {
        var now = UtcNow;
        return await _context.Flights.AsNoTracking()
            .Where(f => f.AvailableSeats > 0 && f.DepartureDate > now)
            .Where(f => FlightStatusIds.OpenForBooking.Contains(f.FlightStatusId))
            .OrderBy(f => f.DepartureDate)
            .Take(MaxFlightsListed)
            .Select(f => new BookableFlight(
                f.Id,
                f.FlightCode ?? "-",
                f.Route!.OriginAirport!.City!.Name + " (" + f.Route.OriginAirport.IataCode + ")",
                f.Route.DestinationAirport!.City!.Name + " (" + f.Route.DestinationAirport.IataCode + ")",
                f.DepartureDate,
                f.AvailableSeats,
                f.Airline!.Name ?? "-",
                f.Route.Miles
            ))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Clases del vuelo con lo que queda libre y lo que cuesta cada una.</summary>
    public async Task<IReadOnlyList<CabinOffer>> GetCabinOffersAsync(
        int flightId,
        int passengerTypeId,
        CancellationToken cancellationToken = default
    )
    {
        var flight = await _context.Flights.AsNoTracking().FirstAsync(f => f.Id == flightId, cancellationToken);
        var names = await _context.CabinTypes.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var offers = new List<CabinOffer>();
        foreach (var cabin in await _inventory.GetAvailabilityAsync(flightId, cancellationToken))
        {
            offers.Add(new CabinOffer(
                cabin.CabinTypeId,
                names.GetValueOrDefault(cabin.CabinTypeId) ?? $"Clase {cabin.CabinTypeId}",
                cabin.Total,
                cabin.Available,
                await _fares.FindPriceAsync(
                    flight.RouteId,
                    passengerTypeId,
                    cabin.CabinTypeId,
                    flight.DepartureDate,
                    cancellationToken
                )
            ));
        }

        return offers;
    }

    public Task<BookingReceipt> BookAsync(BookingRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Passengers.Count == 0)
            throw new InvalidOperationException("La reservación necesita al menos un pasajero.");

        var repeated = request.Passengers
            .GroupBy(p => p.DocumentNumber.Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
            throw new InvalidOperationException($"El documento {repeated.Key} está repetido en esta reservación.");

        return _context.InTransactionAsync(async () =>
        {
            var now = UtcNow;
            var flight = await _context.LockFlightAsync(request.FlightId, cancellationToken);
            if (flight is null || !FlightStatusIds.OpenForBooking.Contains(flight.FlightStatusId))
                throw new InvalidOperationException("Ese vuelo no está disponible.");
            if (flight.DepartureDate <= now)
                throw new InvalidOperationException("Ese vuelo ya salió.");

            // Antes de insertar: la llave foránea ya toma un bloqueo compartido sobre el cliente, y dos canjes
            // suyos a la vez no podrían pasar después al exclusivo.
            if (request.Discount is not null)
                await _context.LockClientAsync(request.ClientId, cancellationToken);

            await EnsureSeatsAsync(request, cancellationToken);
            var tickets = await PriceTicketsAsync(request, flight, cancellationToken);

            var booking = new ReservationFlightEntity { FlightId = flight.Id, PartialValue = tickets.Sum(t => t.Price) };
            foreach (var passenger in request.Passengers)
            {
                booking.ReservationPassengers.Add(new ReservationPassengerEntity
                {
                    Passenger = await FindOrCreatePassengerAsync(request, passenger, now, cancellationToken),
                    CabinTypeId = passenger.CabinTypeId
                });
            }

            var reservation = new ReservationEntity
            {
                ClientId = request.ClientId,
                ReservationDate = now,
                ReservationStatusId = ReservationStatusIds.Pending,
                OriginalTotalValue = tickets.Sum(t => t.Price),
                TotalValue = tickets.Sum(t => t.Price - t.Discount),
                DiscountPercentage = request.Discount?.Percentage ?? 0m,
                ExpiresAt = request.ExpiresAt,
                CreatedAt = now,
                UpdatedAt = now
            };
            reservation.ReservationFlights.Add(booking);
            _context.Reservations.Add(reservation);
            await _context.SaveChangesAsync(cancellationToken);

            if (request.Discount is { } discount)
                await _miles.RedeemMilesAsync(request.ClientId, reservation.Id, discount.Miles, cancellationToken);

            var milesPerPassenger = await _context.Routes
                .Where(r => r.Id == flight.RouteId)
                .Select(r => r.Miles)
                .FirstAsync(cancellationToken);
            var milesEarned = milesPerPassenger * request.Passengers.Count;
            if (milesEarned > 0m)
                await _miles.AccumulateMilesAsync(request.ClientId, reservation.Id, milesEarned, cancellationToken);

            await _inventory.RefreshAsync(flight.Id, cancellationToken);

            return new BookingReceipt(reservation.Id, flight.FlightCode ?? "-", tickets, request.Discount, milesEarned);
        }, cancellationToken);
    }

    /// <param name="ownerClientId">Si viene, solo se puede cancelar una reservación de ese cliente.</param>
    public Task CancelAsync(int reservationId, int? ownerClientId = null, CancellationToken cancellationToken = default) =>
        _context.InTransactionAsync(async () =>
        {
            var reservation = await _context.LockReservationAsync(reservationId, cancellationToken);
            if (reservation is null || (ownerClientId is not null && reservation.ClientId != ownerClientId))
                throw new InvalidOperationException("No encontramos esa reservación. Revisa el ID en el listado.");
            if (!ReservationStatusIds.HoldingSeats.Contains(reservation.ReservationStatusId))
                throw new InvalidOperationException("Esa reservación ya no está activa.");

            var flights = await LockFlightsOfAsync(reservationId, cancellationToken);
            if (flights.Any(f => f.DepartureDate <= UtcNow))
                throw new InvalidOperationException("El vuelo ya salió: la reservación no se puede cancelar.");

            await UndoCheckinsAsync(reservationId, cancellationToken);
            await CloseAsync(reservation, flights, ReservationStatusIds.Cancelled, returnRedeemed: true, cancellationToken);
        }, cancellationToken);

    public Task ConfirmAsync(int reservationId, CancellationToken cancellationToken = default) =>
        _context.InTransactionAsync(async () =>
        {
            var reservation = await _context.LockReservationAsync(reservationId, cancellationToken)
                ?? throw new InvalidOperationException("No encontramos esa reservación.");
            if (reservation.ReservationStatusId != ReservationStatusIds.Pending)
                throw new InvalidOperationException("Solo se confirma una reservación pendiente.");
            if (reservation.ExpiresAt <= UtcNow)
                throw new InvalidOperationException("El plazo para confirmar esa reservación ya venció.");

            reservation.ReservationStatusId = ReservationStatusIds.Confirmed;
            reservation.UpdatedAt = UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

    /// <summary>
    /// Suelta los asientos de las reservaciones pendientes que vencieron: pasó su plazo o el vuelo salió sin check-in.
    /// </summary>
    public async Task<IReadOnlyList<ReleasedReservation>> ReleaseExpiredAsync(CancellationToken cancellationToken = default)
    {
        var now = UtcNow;
        var candidates = await _context.Reservations.AsNoTracking()
            .Where(r => r.ReservationStatusId == ReservationStatusIds.Pending)
            .Where(r => r.ExpiresAt <= now || r.ReservationFlights.Any(rf => rf.Flight!.DepartureDate <= now))
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        var released = new List<ReleasedReservation>();
        foreach (var id in candidates)
        {
            var result = await _context.InTransactionAsync(async () =>
            {
                var reservation = await _context.LockReservationAsync(id, cancellationToken);
                // Mientras se esperaba el bloqueo pudo confirmarse o cancelarse.
                if (reservation?.ReservationStatusId != ReservationStatusIds.Pending)
                    return null;

                var flights = await LockFlightsOfAsync(id, cancellationToken);
                var departed = flights.Any(f => f.DepartureDate <= now);
                await CloseAsync(reservation, flights, ReservationStatusIds.Expired, returnRedeemed: !departed, cancellationToken);
                return new ReleasedReservation(id, reservation.ClientId, departed);
            }, cancellationToken);

            if (result is not null)
                released.Add(result);
        }

        return released;
    }

    private async Task CloseAsync(
        ReservationEntity reservation,
        IReadOnlyList<FlightEntity> flights,
        int statusId,
        bool returnRedeemed,
        CancellationToken cancellationToken
    )
    {
        reservation.ReservationStatusId = statusId;
        reservation.UpdatedAt = UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        await _miles.RevertMilesForReservationAsync(reservation.Id, returnRedeemed, cancellationToken);
        foreach (var flight in flights)
            await _inventory.RefreshAsync(flight.Id, cancellationToken);
    }

    private async Task<IReadOnlyList<FlightEntity>> LockFlightsOfAsync(int reservationId, CancellationToken cancellationToken)
    {
        var ids = await _context.ReservationFlights
            .Where(rf => rf.ReservationId == reservationId)
            .Select(rf => rf.FlightId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);

        var flights = new List<FlightEntity>();
        foreach (var id in ids)
            flights.Add((await _context.LockFlightAsync(id, cancellationToken))!);
        return flights;
    }

    /// <summary>
    /// Libera los asientos ya asignados. El check-in se borra porque la base admite uno por asiento;
    /// el tiquete queda como cancelado, que es el rastro que importa.
    /// </summary>
    private async Task UndoCheckinsAsync(int reservationId, CancellationToken cancellationToken)
    {
        var tickets = await _context.Tickets
            .Where(t => t.ReservationPassenger!.ReservationFlight!.ReservationId == reservationId)
            .Include(t => t.Checkin!.FlightSeat)
            .Include(t => t.Checkin!.Baggages)
            .ToListAsync(cancellationToken);

        foreach (var ticket in tickets)
        {
            ticket.TicketStatusId = TicketStatusIds.Cancelled;
            ticket.UpdatedAt = UtcNow;
            if (ticket.Checkin is not { } checkin)
                continue;

            checkin.FlightSeat!.IsOccupied = false;
            _context.Baggages.RemoveRange(checkin.Baggages);
            _context.Checkins.Remove(checkin);
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureSeatsAsync(BookingRequest request, CancellationToken cancellationToken)
    {
        var cabins = (await _inventory.GetAvailabilityAsync(request.FlightId, cancellationToken))
            .ToDictionary(c => c.CabinTypeId, c => c.Available);

        foreach (var cabin in request.Passengers.GroupBy(p => p.CabinTypeId))
        {
            var available = cabins.GetValueOrDefault(cabin.Key);
            if (available < cabin.Count())
            {
                throw new InvalidOperationException(
                    $"No hay cupo suficiente en esa clase: quedan {available} y la reservación pide {cabin.Count()}."
                );
            }
        }
    }

    private async Task<IReadOnlyList<BookedTicket>> PriceTicketsAsync(
        BookingRequest request,
        FlightEntity flight,
        CancellationToken cancellationToken
    )
    {
        var tickets = new List<BookedTicket>();
        foreach (var passenger in request.Passengers)
        {
            var price = await _fares.FindPriceAsync(
                flight.RouteId,
                request.PassengerTypeId,
                passenger.CabinTypeId,
                flight.DepartureDate,
                cancellationToken
            ) ?? throw new InvalidOperationException("Este vuelo no tiene una tarifa publicada para esa clase.");

            // El canje cubre un solo tiquete, el primero; los demás pagan completo.
            var discount = tickets.Count == 0 ? request.Discount?.DiscountOn(price) ?? 0m : 0m;
            tickets.Add(new BookedTicket($"{passenger.FirstName} {passenger.LastName}", price, discount));
        }

        return tickets;
    }

    private async Task<PassengerEntity> FindOrCreatePassengerAsync(
        BookingRequest request,
        BookingPassenger passenger,
        DateTime now,
        CancellationToken cancellationToken
    )
    {
        // Una persona es única por tipo y número de documento: si ya viajó o ya es cliente, se reutiliza.
        var document = passenger.DocumentNumber.Trim();
        var person = await _context.Persons
            .Include(p => p.Passenger)
            .FirstOrDefaultAsync(
                p => p.DocumentTypeId == request.DocumentTypeId && p.DocumentNumber == document,
                cancellationToken
            );
        person ??= new PersonEntity
        {
            DocumentTypeId = request.DocumentTypeId,
            DocumentNumber = document,
            FirstName = passenger.FirstName.Trim(),
            LastName = passenger.LastName.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        return person.Passenger ?? new PassengerEntity { Person = person, PassengerTypeId = request.PassengerTypeId };
    }
}
