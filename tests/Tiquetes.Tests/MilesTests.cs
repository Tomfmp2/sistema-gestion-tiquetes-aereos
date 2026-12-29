using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using Tiquetes.Tests.Support;

namespace Tiquetes.Tests;

[Collection(MySqlCollection.Name)]
public sealed class MilesTests(MySqlFixture fixture) : IAsyncLifetime
{
    private const decimal MilesPerTicket = 2_150m; // Bogotá–Medellín: 215 km por 10.
    private static readonly MilesDiscountTier TenPercent = MilesDiscountTier.All[0];

    private readonly Scenario _scenario = new(fixture.ConnectionString);

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _scenario.DisposeAsync().AsTask();

    [Fact]
    public async Task El_descuento_cubre_un_solo_tiquete_y_cuesta_sus_millas()
    {
        var client = await _scenario.AddClientAsync(miles: 30_000m);
        var flight = await _scenario.AddFlightAsync();

        var receipt = await _scenario.Bookings.BookAsync(
            Scenario.Request(client, flight, passengers: 2, discount: TenPercent)
        );

        Assert.Equal(360_000m, receipt.OriginalTotal);
        Assert.Equal(342_000m, receipt.Total);
        Assert.Equal(2 * MilesPerTicket, receipt.MilesEarned);
        Assert.Equal(30_000m - 25_000m + 2 * MilesPerTicket, await _scenario.Miles.GetClientBalanceAsync(client));
    }

    [Fact]
    public async Task Cancelar_deja_las_millas_como_estaban()
    {
        var client = await _scenario.AddClientAsync(miles: 42_500m);
        var receipt = await _scenario.Bookings.BookAsync(
            Scenario.Request(client, await _scenario.AddFlightAsync(), discount: TenPercent)
        );

        await _scenario.Bookings.CancelAsync(receipt.ReservationId, client);

        Assert.Equal(42_500m, await _scenario.Miles.GetClientBalanceAsync(client));
        Assert.DoesNotContain(await _scenario.Miles.GetTopRedeemersAsync(), r => r.ClientId == client);
    }

    [Fact]
    public async Task Sin_saldo_no_queda_ni_la_reservacion_ni_el_asiento()
    {
        var client = await _scenario.AddClientAsync(miles: 24_999m);
        var flight = await _scenario.AddFlightAsync(economy: 3);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scenario.Bookings.BookAsync(Scenario.Request(client, flight, discount: TenPercent))
        );

        Assert.Equal(24_999m, await _scenario.Miles.GetClientBalanceAsync(client));
        Assert.Equal(3, await _scenario.AvailableSeatsAsync(flight));
        Assert.DoesNotContain(_scenario.Db.Reservations, r => r.ClientId == client);
    }

    [Fact]
    public async Task Las_mismas_millas_no_se_gastan_dos_veces_a_la_vez()
    {
        var client = await _scenario.AddClientAsync(miles: 25_000m);
        var first = Scenario.Request(client, await _scenario.AddFlightAsync(), discount: TenPercent);
        var second = Scenario.Request(client, await _scenario.AddFlightAsync(), discount: TenPercent);

        var results = await Task.WhenAll(
            Attempt.RunAsync(() => _scenario.BookingsFromAnotherTerminal().BookAsync(first)),
            Attempt.RunAsync(() => _scenario.BookingsFromAnotherTerminal().BookAsync(second))
        );

        Assert.Single(results, r => r is null);
        Assert.Contains("insuficiente", Assert.Single(results, r => r is not null)!.Message);
        Assert.Equal(MilesPerTicket, await _scenario.Miles.GetClientBalanceAsync(client));
    }

    [Fact]
    public async Task Si_vence_el_plazo_se_libera_el_asiento_y_vuelven_las_millas_canjeadas()
    {
        var client = await _scenario.AddClientAsync(miles: 25_000m);
        var flight = await _scenario.AddFlightAsync(economy: 4);
        var held = await _scenario.Bookings.BookAsync(Scenario.Request(
            client,
            flight,
            expiresAt: _scenario.Clock.GetUtcNow().UtcDateTime.AddMinutes(30),
            discount: TenPercent
        ));

        _scenario.Clock.Advance(TimeSpan.FromMinutes(31));
        var released = Assert.Single(await _scenario.Bookings.ReleaseExpiredAsync(), r => r.ReservationId == held.ReservationId);

        Assert.False(released.FlightDeparted);
        Assert.Equal(ReservationStatusIds.Expired, await _scenario.StatusOfAsync(held.ReservationId));
        Assert.Equal(4, await _scenario.AvailableSeatsAsync(flight));
        Assert.Equal(25_000m, await _scenario.Miles.GetClientBalanceAsync(client));
    }

    [Fact]
    public async Task Quien_no_se_presenta_pierde_las_millas_ganadas_y_las_canjeadas()
    {
        var client = await _scenario.AddClientAsync(miles: 25_000m);
        var missed = await _scenario.Bookings.BookAsync(
            Scenario.Request(client, await _scenario.AddFlightAsync(), discount: TenPercent)
        );

        _scenario.Clock.Advance(TimeSpan.FromDays(6));
        var released = Assert.Single(await _scenario.Bookings.ReleaseExpiredAsync(), r => r.ReservationId == missed.ReservationId);

        Assert.True(released.FlightDeparted);
        Assert.Equal(0m, await _scenario.Miles.GetClientBalanceAsync(client));
    }

    [Fact]
    public async Task Un_ajuste_manual_no_queda_atado_a_ninguna_reservacion()
    {
        var client = await _scenario.AddClientAsync(miles: 1_000m);

        await _scenario.Miles.RedeemMilesAsync(client, null, 400m);

        Assert.Equal(600m, await _scenario.Miles.GetClientBalanceAsync(client));
        Assert.All(_scenario.Db.MilesTransactions.Where(t => t.ClientId == client), t => Assert.Null(t.ReservationId));
    }
}
