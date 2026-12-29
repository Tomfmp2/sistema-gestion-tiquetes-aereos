using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.TicketStatuses.Domain;
using Tiquetes.Tests.Support;

namespace Tiquetes.Tests;

[Collection(MySqlCollection.Name)]
public sealed class SelfCheckinTests(MySqlFixture fixture) : IAsyncLifetime
{
    private const int CheckedBagId = 3; // Bodega estándar: hasta 23 kg.

    private static readonly Dictionary<int, IReadOnlyList<CheckedBag>> NoBags = [];

    private readonly Scenario _scenario = new(fixture.ConnectionString);

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _scenario.DisposeAsync().AsTask();

    [Fact]
    public async Task Asigna_un_asiento_de_la_clase_reservada_y_confirma()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(economy: 5, business: 2);
        var booked = await _scenario.Bookings.BookAsync(
            Scenario.Request(client, flight, passengers: 2, cabin: Scenario.Business)
        );

        await _scenario.Checkins.CheckInAsync(client, booked.ReservationId, NoBags);

        var passes = await PassesAsync(booked.ReservationId);
        Assert.Equal(2, passes.Select(p => p.FlightSeatId).Distinct().Count());
        Assert.All(passes, p => Assert.Equal(Scenario.Business, p.FlightSeat!.CabinTypeId));
        Assert.All(passes, p => Assert.True(p.FlightSeat!.IsOccupied));
        Assert.Equal(ReservationStatusIds.Confirmed, await _scenario.StatusOfAsync(booked.ReservationId));
        Assert.Equal(5, await _scenario.AvailableSeatsAsync(flight));
    }

    [Fact]
    public async Task Cancelar_despues_del_check_in_libera_el_asiento_para_otra_persona()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(economy: 1);
        var first = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight));
        await _scenario.Checkins.CheckInAsync(client, first.ReservationId, NoBags);

        await _scenario.Bookings.CancelAsync(first.ReservationId, client);

        Assert.Equal(1, await _scenario.AvailableSeatsAsync(flight));
        Assert.Equal(
            TicketStatusIds.Cancelled,
            await _scenario.Db.Tickets.AsNoTracking()
                .Where(t => t.ReservationPassenger!.ReservationFlight!.ReservationId == first.ReservationId)
                .Select(t => t.TicketStatusId)
                .SingleAsync()
        );

        var other = await _scenario.AddClientAsync();
        var second = await _scenario.Bookings.BookAsync(Scenario.Request(other, flight));
        await _scenario.Checkins.CheckInAsync(other, second.ReservationId, NoBags);
        Assert.Single(await PassesAsync(second.ReservationId));
    }

    [Fact]
    public async Task Guarda_el_equipaje_de_cada_pasajero_y_rechaza_el_exceso_de_peso()
    {
        var client = await _scenario.AddClientAsync();
        var booked = await _scenario.Bookings.BookAsync(Scenario.Request(client, await _scenario.AddFlightAsync(), passengers: 2));
        var passengers = await _scenario.Checkins.GetPendingPassengersAsync(client, booked.ReservationId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _scenario.Checkins.CheckInAsync(
            client,
            booked.ReservationId,
            new Dictionary<int, IReadOnlyList<CheckedBag>>
            {
                [passengers[1].ReservationPassengerId] = [new CheckedBag(CheckedBagId, 23.5m)]
            }
        ));
        Assert.Empty(await PassesAsync(booked.ReservationId)); // Falló el segundo pasajero: tampoco queda el primero.

        await _scenario.Checkins.CheckInAsync(
            client,
            booked.ReservationId,
            new Dictionary<int, IReadOnlyList<CheckedBag>>
            {
                [passengers[1].ReservationPassengerId] = [new CheckedBag(CheckedBagId, 23m), new CheckedBag(CheckedBagId, 10m)]
            }
        );
        var passes = await PassesAsync(booked.ReservationId);
        Assert.Equal([null, 33m], passes.Select(p => p.BaggageWeightKg));
    }

    [Fact]
    public async Task No_se_puede_despues_de_la_salida_ni_sobre_la_reservacion_de_otro()
    {
        var client = await _scenario.AddClientAsync();
        var booked = await _scenario.Bookings.BookAsync(Scenario.Request(client, await _scenario.AddFlightAsync()));

        var stranger = await _scenario.AddClientAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Checkins.CheckInAsync(stranger, booked.ReservationId, NoBags)
        );

        _scenario.Clock.Advance(TimeSpan.FromDays(6));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Checkins.CheckInAsync(client, booked.ReservationId, NoBags)
        );
        Assert.Empty(await PassesAsync(booked.ReservationId));
    }

    [Fact]
    public async Task Repetirlo_no_emite_otro_pase()
    {
        var client = await _scenario.AddClientAsync();
        var booked = await _scenario.Bookings.BookAsync(Scenario.Request(client, await _scenario.AddFlightAsync()));
        await _scenario.Checkins.CheckInAsync(client, booked.ReservationId, NoBags);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Checkins.CheckInAsync(client, booked.ReservationId, NoBags)
        );

        Assert.Single(await PassesAsync(booked.ReservationId));
        Assert.Equal(0, Assert.Single(await _scenario.Checkins.GetUpcomingAsync(client)).PendingPassengers);
    }

    private Task<List<sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Infrastructure.Entity.CheckinEntity>> PassesAsync(int reservationId) =>
        _scenario.Db.Checkins.AsNoTracking()
            .Include(c => c.FlightSeat)
            .Where(c => c.Ticket!.ReservationPassenger!.ReservationFlight!.ReservationId == reservationId)
            .OrderBy(c => c.Id)
            .ToListAsync();
}
