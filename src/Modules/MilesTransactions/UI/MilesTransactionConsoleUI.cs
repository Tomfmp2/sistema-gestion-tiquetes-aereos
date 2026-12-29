using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Routes.Domain.ValueObject;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.UI;

public sealed class MilesTransactionConsoleUI : IModuleUI
{
    private readonly IMilesTransactionService _service;
    private readonly (int Id, Func<MilesDiscountTier, Task> ReserveWithDiscount)? _client;

    /// <summary>Para administración: el saldo de cualquier cliente, ajustes y reportes.</summary>
    public MilesTransactionConsoleUI(IMilesTransactionService service)
    {
        _service = service;
    }

    /// <summary>Para un cliente: su saldo y sus canjes.</summary>
    public MilesTransactionConsoleUI(
        IMilesTransactionService service,
        int clientId,
        Func<MilesDiscountTier, Task> reserveWithDiscount
    )
        : this(service)
    {
        _client = (clientId, reserveWithDiscount);
    }

    public async Task RunAsync()
    {
        bool exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader("Programa de Fidelización (Millas)", "Gestión y analítica del programa de millas");

            var items = new List<(string Label, Action Action)>();

            if (_client is not null)
            {
                items.Add(("Ver mi saldo de millas", () => GetMyBalance()));
                items.Add(("Redimir mis millas (descuento en vuelo)", () => SpectreUi.RunOptionAsync(RedeemMyMiles).GetAwaiter().GetResult()));
            }
            else
            {
                items.Add(("Consultar saldo de cliente", GetBalance));
                items.Add(("Ajuste manual: sumar millas por distancia", () => SpectreUi.RunOptionAsync(AddMiles).GetAwaiter().GetResult()));
                items.Add(("Ajuste manual: descontar millas", () => SpectreUi.RunOptionAsync(DeductMiles).GetAwaiter().GetResult()));
                items.Add(("[blue]Reporte: Clientes con más millas acumuladas[/]", () => GetTopAccumulators().Wait()));
                items.Add(("[blue]Reporte: Clientes que más redimen[/]", () => GetTopRedeemers().Wait()));
                items.Add(("[blue]Reporte: Aerolíneas con mayor volumen de fidelización[/]", () => GetTopAirlines().Wait()));
                items.Add(("[blue]Reporte: Rutas con mayor acumulación de millas[/]", () => GetTopRoutes().Wait()));
                items.Add(("[blue]Reporte: Ranking de viajeros frecuentes[/]", () => GetFrequentFlyers().Wait()));
            }

            items.Add(("Volver", () => exit = true));

            MenuLogic.RunMenu(items.ToArray());
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  FLUJO PRINCIPAL: REDENCIÓN DE MILLAS (CLIENTE)
    // ═══════════════════════════════════════════════════════════

    private async Task RedeemMyMiles()
    {
        SpectreUi.ModuleHeader("Redimir Millas", "Canjea tus millas por descuentos en vuelos");

        var (clientId, reserveWithDiscount) = _client!.Value;
        var balance = await _service.GetClientBalanceAsync(clientId);

        // ── 1. Mostrar saldo actual ──────────────────────────
        SpectreUi.MarkupLineOrPlain(
            $"\n[bold]Tu saldo actual:[/] [green bold]{balance:N0} millas[/]\n",
            $"\nTu saldo actual: {balance:N0} millas\n"
        );

        // ── 2. Mostrar tabla de descuentos ───────────────────
        SpectreUi.ShowTable(
            "Tabla de Descuentos por Millas",
            ["Millas requeridas", "Descuento", "Estado"],
            MilesDiscountTier.All.Select(t => (IReadOnlyList<string>)
            [
                $"{t.Miles:N0}",
                t.Label,
                balance >= t.Miles ? "Disponible" : "Insuficiente"
            ]).ToList()
        );

        var availableTiers = MilesDiscountTier.All.Where(t => balance >= t.Miles).ToList();
        if (availableTiers.Count == 0)
        {
            var needed = MilesDiscountTier.All[0].Miles;
            SpectreUi.MarkupLineOrPlain(
                $"[yellow]No tienes suficientes millas para ningún descuento. Necesitas al menos {needed:N0} millas.[/]",
                $"No tienes suficientes millas para ningún descuento. Necesitas al menos {needed:N0} millas."
            );
            return;
        }

        SpectreUi.MarkupLineOrPlain(
            $"[bold green]→ Tu descuento máximo disponible: {availableTiers[^1].Percentage}%[/]\n",
            $"→ Tu descuento máximo disponible: {availableTiers[^1].Percentage}%\n"
        );

        // ── 3. Seleccionar descuento ─────────────────────────
        MilesDiscountTier? selected = null;
        var menuItems = availableTiers
            .Select(tier => ($"{tier.Label} ({tier.Miles:N0} millas)", (Action)(() => selected = tier)))
            .Append(("Cancelar (volver sin redimir)", () => { }))
            .ToList();
        MenuLogic.RunMenu(menuItems, "[bold]¿Qué descuento deseas aplicar?[/]");

        if (selected is null)
        {
            SpectreUi.MarkupLineOrPlain(
                "[grey]Redención cancelada.[/]",
                "Redención cancelada."
            );
            return;
        }

        // ── 4. Confirmar la redención ────────────────────────
        SpectreUi.MarkupLineOrPlain(
            $"\n[bold]Has seleccionado:[/] [green]{selected.Percentage}% de descuento[/] por [yellow]{selected.Miles:N0} millas[/].",
            $"\nHas seleccionado: {selected.Percentage}% de descuento por {selected.Miles:N0} millas."
        );
        SpectreUi.MarkupLineOrPlain(
            "[grey]Las millas se descuentan al confirmar la reservación que sigue.[/]\n",
            "Las millas se descuentan al confirmar la reservación que sigue.\n"
        );

        // ── 5. Iniciar flujo de reserva con descuento ────────
        await reserveWithDiscount(selected);

        // Mostrar saldo actualizado
        var newBalance = await _service.GetClientBalanceAsync(clientId);
        SpectreUi.MarkupLineOrPlain(
            $"\n[bold]Saldo de millas actualizado:[/] [green]{newBalance:N0} millas[/]",
            $"\nSaldo de millas actualizado: {newBalance:N0} millas"
        );
    }

    // ═══════════════════════════════════════════════════════════
    //  ACCIONES DE SALDO (CLIENTE)
    // ═══════════════════════════════════════════════════════════

    private void GetMyBalance()
    {
        try
        {
            SpectreUi.ModuleHeader("Mi Saldo de Millas", null);
            var balance = _service.GetClientBalanceAsync(_client!.Value.Id).Result;
            
            SpectreUi.MarkupLineOrPlain($"[green]Tu saldo actual es: {balance:N0} millas[/]", $"Tu saldo actual es: {balance:N0} millas");

            // Mostrar a qué descuento aplica
            var maxTier = MilesDiscountTier.All.LastOrDefault(t => balance >= t.Miles);
            if (maxTier is not null)
            {
                SpectreUi.MarkupLineOrPlain(
                    $"[bold yellow]→ Puedes aplicar hasta {maxTier.Label}[/]",
                    $"→ Puedes aplicar hasta {maxTier.Label}"
                );
            }
            else
            {
                var nextTier = MilesDiscountTier.All[0];
                var remaining = nextTier.Miles - balance;
                SpectreUi.MarkupLineOrPlain(
                    $"[dim]Te faltan {remaining:N0} millas para tu primer descuento ({nextTier.Label}).[/]",
                    $"Te faltan {remaining:N0} millas para tu primer descuento ({nextTier.Label})."
                );
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Console.WriteLine($"Error: {ex.Message}"); }
        SpectreUi.Pause();
    }

    // ═══════════════════════════════════════════════════════════
    //  ACCIONES ADMIN / ROOT
    // ═══════════════════════════════════════════════════════════

    private void GetBalance()
    {
        try
        {
            SpectreUi.ModuleHeader("Consultar Saldo", null);
            var clientId = GetValidClientId();
            var balance = _service.GetClientBalanceAsync(clientId).Result;
            
            SpectreUi.MarkupLineOrPlain($"[green]Saldo actual del cliente {clientId}: {balance} millas[/]", $"Saldo actual del cliente {clientId}: {balance} millas");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Console.WriteLine($"Error: {ex.Message}"); }
        SpectreUi.Pause();
    }

    private async Task AddMiles()
    {
        SpectreUi.ModuleHeader("Sumar millas", "Ajuste manual, sin reservación asociada");
        var clientId = GetValidClientId();
        var distance = PromptPositiveNumber("Distancia del vuelo (Km)");
        var miles = distance * RouteMiles.PerKilometer;

        await _service.AccumulateMilesAsync(clientId, null, miles);
        SpectreUi.MarkupLineOrPlain($"[green]Se sumaron {miles:N0} millas.[/]", $"Se sumaron {miles:N0} millas.");
    }

    private async Task DeductMiles()
    {
        SpectreUi.ModuleHeader("Descontar millas", "Ajuste manual, sin reservación asociada");
        var clientId = GetValidClientId();
        var miles = PromptPositiveNumber("Millas a descontar");

        await _service.RedeemMilesAsync(clientId, null, miles);
        SpectreUi.MarkupLineOrPlain($"[green]Se descontaron {miles:N0} millas.[/]", $"Se descontaron {miles:N0} millas.");
    }

    private static decimal PromptPositiveNumber(string label) => SpectreUi.RetryUntilValid(() =>
        NumberInput.TryParse(SpectreUi.PromptRequiredCancelable(label, "0/c/cancelar para salir"), out var value) && value > 0
            ? value
            : throw new InvalidOperationException("Escribe un número mayor que 0."));

    // ═══════════════════════════════════════════════════════════
    //  REPORTES ANALÍTICOS (ADMIN)
    // ═══════════════════════════════════════════════════════════

    private async Task GetTopAccumulators()
    {
        var data = await _service.GetTopAccumulatorsAsync();
        SpectreUi.ModuleHeader("Reporte", "Top 10: Clientes con más millas acumuladas");
        if (data.Any())
        {
        SpectreUi.ShowTable("Top Acumuladores",
            ["ID Cliente", "Cliente", "Total Acumulado"],
            data.Select(d => (IReadOnlyList<string>)new[]
            {
                d.ClientId.ToString(),
                d.ClientName,
                d.TotalAccumulated.ToString("N0")
            }).ToList());
        }
        else Console.WriteLine("Sin datos.");
        SpectreUi.Pause();
    }

    private async Task GetTopRedeemers()
    {
        var data = await _service.GetTopRedeemersAsync();
        SpectreUi.ModuleHeader("Reporte", "Top 10: Clientes que más redimen");
        if (data.Any())
        {
        SpectreUi.ShowTable("Top Redentores",
            ["ID Cliente", "Cliente", "Total Redimido"],
            data.Select(d => (IReadOnlyList<string>)new[]
            {
                d.ClientId.ToString(),
                d.ClientName,
                d.TotalRedeemed.ToString("N0")
            }).ToList());
        }
        else Console.WriteLine("Sin datos.");
        SpectreUi.Pause();
    }

    private async Task GetTopAirlines()
    {
        var data = await _service.GetTopAirlinesByLoyaltyAsync();
        SpectreUi.ModuleHeader("Reporte", "Aerolíneas con mayor volumen de fidelización");
        if (data.Any())
        {
        SpectreUi.ShowTable("Aerolíneas",
            ["ID Aerolínea", "Aerolínea", "Millas Otorgadas"],
            data.Select(d => (IReadOnlyList<string>)new[]
            {
                d.AirlineId.ToString(),
                d.AirlineName,
                d.TotalMilesGranted.ToString("N0")
            }).ToList());
        }
        else Console.WriteLine("Sin datos.");
        SpectreUi.Pause();
    }

    private async Task GetTopRoutes()
    {
        var data = await _service.GetTopRoutesByMilesAsync();
        SpectreUi.ModuleHeader("Reporte", "Top 5: Rutas con mayor acumulación");
        if (data.Any())
        {
        SpectreUi.ShowTable("Rutas",
            ["Origen", "Destino", "Millas"],
            data.Select(d => (IReadOnlyList<string>)new[]
            {
                d.Origin,
                d.Destination,
                d.TotalMiles.ToString("N0")
            }).ToList());
        }
        else Console.WriteLine("Sin datos.");
        SpectreUi.Pause();
    }

    private async Task GetFrequentFlyers()
    {
        var data = await _service.GetFrequentFlyersRankingAsync();
        SpectreUi.ModuleHeader("Reporte", "Ranking de Viajeros Frecuentes");
        if (data.Any())
        {
        SpectreUi.ShowTable("Viajeros Frecuentes",
            ["ID Cliente", "Cliente", "Vuelos Completados", "Saldo de Millas"],
            data.Select(d => (IReadOnlyList<string>)new[]
            {
                d.ClientId.ToString(),
                d.ClientName,
                d.CompletedFlights.ToString(),
                d.CurrentBalance.ToString("N0")
            }).ToList());
        }
        else Console.WriteLine("Sin datos.");
        SpectreUi.Pause();
    }

    // ═══════════════════════════════════════════════════════════
    //  HELPERS
    // ═══════════════════════════════════════════════════════════

    private int GetValidClientId()
    {
        while (true)
        {
            var clientId = SpectreUi.PromptIntRequiredCancelable("ID del Cliente", min: 1);
            if (_service.ClientExistsAsync(clientId).Result)
            {
                return clientId;
            }
            SpectreUi.MarkupLineOrPlain(
                "[red]El cliente no existe. Por favor ingrese un ID de cliente existente.[/]", 
                "El cliente no existe. Por favor ingrese un ID de cliente existente."
            );
        }
    }
}
