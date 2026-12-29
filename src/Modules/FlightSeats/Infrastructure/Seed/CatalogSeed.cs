using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Data;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Seed;

public static class CatalogSeed
{
    public static async Task SeedAsync(AppDbContext context)
    {
        var existingIds = await context.FlightSeats.AsNoTracking().Select(x => x.Id).ToListAsync();
        var idSet = existingIds.ToHashSet();

        foreach (var row in FlightSeatDefaultData.FlightSeats)
        {
            if (idSet.Contains(row.Id))
                continue;

            context.FlightSeats.Add(new FlightSeatEntity
            {
                Id = row.Id,
                FlightId = row.FlightId,
                SeatCode = row.SeatCode,
                CabinTypeId = row.CabinTypeId,
                LocationTypeId = row.LocationTypeId,
                IsOccupied = row.IsOccupied
            });
        }

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Pone en orden los vuelos por salir: crea los asientos de los que no tienen (así los dejaba la pantalla de
    /// vuelos) y recalcula los cupos, que antes no contaban las reservaciones sin check-in.
    /// </summary>
    public static async Task RepairUpcomingFlightsAsync(AppDbContext context, DateTime utcNow)
    {
        var inventory = new FlightSeatInventory(context);
        var withoutSeats = await context.Flights
            .Where(f => f.DepartureDate > utcNow && !context.FlightSeats.Any(s => s.FlightId == f.Id))
            .Where(f => context.CabinConfiguration.Any(c => c.AircraftId == f.AircraftId))
            .Select(f => f.Id)
            .ToListAsync();

        foreach (var flightId in withoutSeats)
            await inventory.CreateSeatsAsync(flightId);

        await inventory.RefreshUpcomingAsync(utcNow);
    }
}
