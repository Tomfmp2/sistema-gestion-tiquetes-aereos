using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Fares.Application.Services;

/// <summary>Precio publicado de un tiquete. Nunca lo escribe quien reserva.</summary>
public sealed class FareCatalog
{
    private const int EconomyCabinId = 1;
    private const int AdultPassengerTypeId = 3;

    private readonly AppDbContext _context;

    public FareCatalog(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Busca la tarifa vigente de esa ruta y clase; si solo está publicada la económica, la ajusta a la clase.
    /// Un tipo de pasajero sin tarifa propia paga la de adulto. Devuelve <c>null</c> si no hay ninguna.
    /// </summary>
    public async Task<decimal?> FindPriceAsync(
        int routeId,
        int passengerTypeId,
        int cabinTypeId,
        DateTime departure,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var passengerType in new[] { passengerTypeId, AdultPassengerTypeId }.Distinct())
        {
            if (await LowestAsync(routeId, passengerType, cabinTypeId, departure, cancellationToken) is { } exact)
                return exact;

            if (await LowestAsync(routeId, passengerType, EconomyCabinId, departure, cancellationToken) is { } economy)
                return decimal.Round(economy * CabinMultiplier(cabinTypeId), 0, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private Task<decimal?> LowestAsync(
        int routeId,
        int passengerTypeId,
        int cabinTypeId,
        DateTime departure,
        CancellationToken cancellationToken
    )
    {
        // Las vigencias son fechas sin hora: la tarifa cubre todo su último día.
        var day = departure.Date;
        return _context.Fares.AsNoTracking()
            .Where(f => f.RouteId == routeId && f.PassengerTypeId == passengerTypeId && f.CabinTypeId == cabinTypeId)
            .Where(f => f.BasePrice > 0m)
            .Where(f => f.ValidFrom == null || f.ValidFrom <= day)
            .Where(f => f.ValidTo == null || f.ValidTo >= day)
            .MinAsync(f => (decimal?)f.BasePrice, cancellationToken);
    }

    private static decimal CabinMultiplier(int cabinTypeId) =>
        cabinTypeId switch
        {
            2 => 1.15m,
            3 => 1.6m,
            4 => 2.2m,
            _ => 1.0m
        };
}
