namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;

/// <summary>Ids fijos del catálogo <c>booking_statuses</c>.</summary>
public static class ReservationStatusIds
{
    public const int Pending = 1;
    public const int Confirmed = 2;
    public const int Cancelled = 3;
    public const int Expired = 4;

    /// <summary>Estados en los que la reservación conserva sus asientos.</summary>
    public static readonly int[] HoldingSeats = [Pending, Confirmed];
}
