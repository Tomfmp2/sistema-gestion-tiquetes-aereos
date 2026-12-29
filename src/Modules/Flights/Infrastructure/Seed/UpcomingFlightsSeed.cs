using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.CabinConfiguration.Infrastructure.Data;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Data;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightSeats.Infrastructure.Data;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.FlightStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Seed;

/// <summary>
/// Programa los vuelos de los próximos días a partir de los de catálogo, que tienen fecha fija y ya pasaron.
/// Sin esto, una instalación nueva no tendría nada que reservar.
/// </summary>
public static class UpcomingFlightsSeed
{
    private const int DaysAhead = 9;
    private const int DaysBetweenDepartures = 3;

    /// <summary>Número de vuelo y vuelo de catálogo del que toma ruta, avión y horario.</summary>
    private static readonly (string Number, int CatalogFlightId)[] Schedule =
    [
        ("AV101", 1),
        ("AV201", 2),
        ("LA301", 3),
        ("AA401", 4),
        ("IB501", 5),
        ("AV777", 6)
    ];

    public static async Task SeedAsync(AppDbContext context, DateTime utcNow)
    {
        var planned = Plan(utcNow);
        var codes = planned.Select(f => f.FlightCode).ToList();
        var taken = await context.Flights
            .Where(f => codes.Contains(f.FlightCode))
            .Select(f => f.FlightCode)
            .ToListAsync();

        var missing = planned.Where(f => !taken.Contains(f.FlightCode)).ToList();
        if (missing.Count == 0)
            return;

        await context.InTransactionAsync(async () =>
        {
            context.Flights.AddRange(missing);
            await context.SaveChangesAsync();

            foreach (var flight in missing)
            {
                context.FlightSeats.AddRange(
                    FlightSeatLayoutGenerator.BuildSeats(flight, CabinConfigurationDefaultData.CabinConfigurations)
                );
            }

            await context.SaveChangesAsync();
        });
    }

    private static List<FlightEntity> Plan(DateTime utcNow)
    {
        var today = DateOnly.FromDateTime(utcNow);
        var flights = new List<FlightEntity>();

        for (var offset = 1; offset <= DaysAhead; offset++)
        {
            var day = today.AddDays(offset);
            for (var i = 0; i < Schedule.Length; i++)
            {
                // Por número de día y no por «hoy»: arrancar cada día añade solo lo que falta al final.
                if ((day.DayNumber + i) % DaysBetweenDepartures != 0)
                    continue;

                var (number, catalogFlightId) = Schedule[i];
                flights.Add(Reschedule(number, FlightDefaultData.Flights.Single(f => f.Id == catalogFlightId), day, utcNow));
            }
        }

        return flights;
    }

    private static FlightEntity Reschedule(string number, FlightEntity template, DateOnly day, DateTime utcNow)
    {
        var departure = day.ToDateTime(TimeOnly.FromDateTime(template.DepartureDate));
        return new FlightEntity
        {
            // El código es único en la base y admite 10 caracteres: AV101-0105 sale el 5 de enero.
            FlightCode = $"{number}-{day:MMdd}",
            AirlineId = template.AirlineId,
            RouteId = template.RouteId,
            AircraftId = template.AircraftId,
            DepartureDate = departure,
            EstimatedArrivalDate = departure + (template.EstimatedArrivalDate - template.DepartureDate),
            TotalCapacity = template.TotalCapacity,
            AvailableSeats = template.TotalCapacity,
            FlightStatusId = FlightStatusIds.Scheduled,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }
}
