namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightStatuses.Domain;

/// <summary>Ids fijos del catálogo <c>flight_statuses</c>.</summary>
public static class FlightStatusIds
{
    public const int Scheduled = 1;
    public const int Boarding = 2;
    public const int Landed = 4;
    public const int Delayed = 5;

    public static readonly int[] OpenForBooking = [Scheduled, Delayed];
    public static readonly int[] OpenForCheckin = [Scheduled, Boarding, Delayed];
}
