using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Dtos;

/// <param name="MilesPerPassenger">Millas que gana cada tiquete en esa ruta.</param>
public sealed record BookableFlight(
    int Id,
    string Code,
    string Origin,
    string Destination,
    DateTime Departure,
    int AvailableSeats,
    string Airline,
    decimal MilesPerPassenger
);

/// <param name="Price"><c>null</c> si no hay una tarifa publicada: esa clase no se puede vender.</param>
public sealed record CabinOffer(int CabinTypeId, string Name, int Total, int Available, decimal? Price);

public sealed record BookingPassenger(string FirstName, string LastName, string DocumentNumber, int CabinTypeId);

public sealed record BookingRequest(
    int ClientId,
    int FlightId,
    int DocumentTypeId,
    int PassengerTypeId,
    IReadOnlyList<BookingPassenger> Passengers,
    DateTime? ExpiresAt = null,
    MilesDiscountTier? Discount = null
);

public sealed record BookedTicket(string PassengerName, decimal Price, decimal Discount);

public sealed record BookingReceipt(
    int ReservationId,
    string FlightCode,
    IReadOnlyList<BookedTicket> Tickets,
    MilesDiscountTier? Discount,
    decimal MilesEarned
)
{
    public decimal OriginalTotal => Tickets.Sum(t => t.Price);
    public decimal Total => Tickets.Sum(t => t.Price - t.Discount);
}

/// <param name="FlightDeparted">El vuelo salió sin que hicieran check-in; si no, se venció el plazo para confirmar.</param>
public sealed record ReleasedReservation(int ReservationId, int ClientId, bool FlightDeparted);
