using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Dtos;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Seed;
using Tiquetes.Tests.Support;

namespace Tiquetes.Tests;

[Collection(MySqlCollection.Name)]
public sealed class BookingTests(MySqlFixture fixture) : IAsyncLifetime
{
    private readonly Scenario _scenario = new(fixture.ConnectionString);

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _scenario.DisposeAsync().AsTask();

    [Fact]
    public async Task Los_asientos_reservados_siguen_reservados_al_reiniciar()
    {
        var flight = await _scenario.AddFlightAsync(economy: 10);
        await _scenario.Bookings.BookAsync(Scenario.Request(await _scenario.AddClientAsync(), flight, passengers: 2));
        Assert.Equal(8, await _scenario.AvailableSeatsAsync(flight));

        await CatalogSeed.SeedAsync(_scenario.Db);

        Assert.Equal(8, await _scenario.AvailableSeatsAsync(flight));
    }

    [Fact]
    public async Task Cancelar_devuelve_solo_los_asientos_de_esa_reservacion()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(economy: 10);
        await _scenario.Bookings.BookAsync(Scenario.Request(client, flight, passengers: 3));
        var second = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight, passengers: 2));

        await _scenario.Bookings.CancelAsync(second.ReservationId, client);

        Assert.Equal(7, await _scenario.AvailableSeatsAsync(flight));
        Assert.Equal(ReservationStatusIds.Cancelled, await _scenario.StatusOfAsync(second.ReservationId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _scenario.Bookings.CancelAsync(second.ReservationId, client));
        Assert.Equal(7, await _scenario.AvailableSeatsAsync(flight));
    }

    [Fact]
    public async Task El_precio_sale_de_la_tarifa_publicada_para_la_clase()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(economy: 5, business: 5);

        var economy = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight, passengers: 2));
        var business = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight, cabin: Scenario.Business));

        Assert.Equal(360_000m, economy.Total);
        Assert.Equal(320_000m, business.Total);
    }

    [Fact]
    public async Task Sin_tarifa_publicada_no_se_vende()
    {
        var client = await _scenario.AddClientAsync();
        var route = await _scenario.Db.Routes.AsNoTracking().FirstAsync();
        route.Id = 0;
        route.OriginAirportId = 3;
        route.DestinationAirportId = 7;
        _scenario.Db.Routes.Add(route);
        await _scenario.Db.SaveChangesAsync();
        var flight = await _scenario.AddFlightAsync(routeId: route.Id);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.BookAsync(Scenario.Request(client, flight))
        );

        Assert.Contains("tarifa publicada", error.Message);
        Assert.Equal(10, await _scenario.AvailableSeatsAsync(flight));
    }

    [Fact]
    public async Task No_se_venden_mas_puestos_de_los_que_tiene_la_clase()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(economy: 10, business: 1);
        await _scenario.Bookings.BookAsync(Scenario.Request(client, flight, cabin: Scenario.Business));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.BookAsync(Scenario.Request(client, flight, cabin: Scenario.Business))
        );

        Assert.Contains("quedan 0", error.Message);
    }

    [Fact]
    public async Task Ocho_personas_a_la_vez_no_venden_dos_veces_el_ultimo_puesto()
    {
        var flight = await _scenario.AddFlightAsync(economy: 1);
        var requests = new List<BookingRequest>();
        for (var i = 0; i < 8; i++)
            requests.Add(Scenario.Request(await _scenario.AddClientAsync(), flight));
        var deadlocks = await _scenario.DeadlocksAsync();

        var results = await Task.WhenAll(requests
            .Select(r => (Request: r, Terminal: _scenario.BookingsFromAnotherTerminal()))
            .ToList()
            .Select(x => Task.Run(() => Attempt.RunAsync(() => x.Terminal.BookAsync(x.Request)))));

        Assert.Single(results, r => r is null);
        Assert.All(results.OfType<Exception>(), e => Assert.Contains("quedan 0", e.Message));
        Assert.Equal(0, await _scenario.AvailableSeatsAsync(flight));
        Assert.Equal(deadlocks, await _scenario.DeadlocksAsync()); // Esperaron su turno: nadie chocó ni reintentó.
    }

    [Theory]
    [InlineData(1, -1)] // Programado, pero salió hace una hora.
    [InlineData(6, 48)] // Cancelado.
    public async Task Un_vuelo_que_ya_salio_o_se_cancelo_no_se_reserva(int statusId, int departsInHours)
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync(statusId: statusId, departsIn: TimeSpan.FromHours(departsInHours));

        Assert.DoesNotContain(await _scenario.Bookings.GetBookableFlightsAsync(), f => f.Id == flight);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.BookAsync(Scenario.Request(client, flight))
        );
    }

    [Fact]
    public async Task El_mismo_documento_no_puede_ir_dos_veces_en_una_reservacion()
    {
        var flight = await _scenario.AddFlightAsync();
        var request = Scenario.Request(await _scenario.AddClientAsync(), flight) with
        {
            Passengers =
            [
                new BookingPassenger("Ana", "Prueba", "REPETIDO-1", Scenario.Economy),
                new BookingPassenger("Beto", "Prueba", "repetido-1", Scenario.Economy)
            ]
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => _scenario.Bookings.BookAsync(request));
    }

    [Fact]
    public async Task Quien_ya_viajo_se_reconoce_por_su_documento()
    {
        var client = await _scenario.AddClientAsync();
        var request = Scenario.Request(client, await _scenario.AddFlightAsync());
        await _scenario.Bookings.BookAsync(request);

        await _scenario.Bookings.BookAsync(request with { FlightId = await _scenario.AddFlightAsync() });

        var document = request.Passengers[0].DocumentNumber;
        Assert.Equal(1, await _scenario.Db.Persons.CountAsync(p => p.DocumentNumber == document));
    }

    [Fact]
    public async Task Nadie_cancela_la_reservacion_de_otro_ni_la_de_un_vuelo_que_ya_salio()
    {
        var client = await _scenario.AddClientAsync();
        var stranger = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync();
        var booked = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.CancelAsync(booked.ReservationId, stranger)
        );

        _scenario.Clock.Advance(TimeSpan.FromDays(6));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.CancelAsync(booked.ReservationId, client)
        );
        Assert.Equal(ReservationStatusIds.Pending, await _scenario.StatusOfAsync(booked.ReservationId));
    }

    [Fact]
    public async Task Solo_se_confirma_una_reservacion_pendiente()
    {
        var client = await _scenario.AddClientAsync();
        var flight = await _scenario.AddFlightAsync();
        var kept = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight));
        var cancelled = await _scenario.Bookings.BookAsync(Scenario.Request(client, flight));
        await _scenario.Bookings.CancelAsync(cancelled.ReservationId);

        await _scenario.Bookings.ConfirmAsync(kept.ReservationId);

        Assert.Equal(ReservationStatusIds.Confirmed, await _scenario.StatusOfAsync(kept.ReservationId));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.ConfirmAsync(cancelled.ReservationId)
        );
    }
}
