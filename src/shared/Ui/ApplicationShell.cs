using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;

/// <summary>
/// Menú principal de la aplicación (español). Los módulos se resuelven con <see cref="ModuleUiFactory"/>.
/// </summary>
public static class ApplicationShell
{
    private static string NormalizeRoleKey(string input) =>
        string.Concat((input ?? string.Empty)
            .Trim()
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit));

    private static void RunAirportAdministrationMenu(AppDbContext context)
    {
        var exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader(
                "Administración aeroportuaria",
                "Gestión operativa del aeropuerto, ventas y atención al cliente"
            );

            var items = new List<(string Label, Action Action)>
            {
                // Administración del sistema
                ("Usuarios", () => ModuleUiFactory.CreateUserUi(context).RunAsync().GetAwaiter().GetResult()),

                // Catálogos y operación aeroportuaria
                ("Aerolíneas", () => ModuleUiFactory.CreateAirlineUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Aeropuertos", () => ModuleUiFactory.CreateAirportUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Aeropuerto ↔ Aerolínea", () => ModuleUiFactory.CreateAirportAirlineUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Rutas", () => ModuleUiFactory.CreateRouteUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Escalas de ruta", () => ModuleUiFactory.CreateRouteLayoverUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Temporadas", () => ModuleUiFactory.CreateSeasonUi(context).RunAsync().GetAwaiter().GetResult()),

                // Flota / cabina / asientos
                ("Fabricantes de avión", () => ModuleUiFactory.CreateAircraftManufacturerUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Modelos de avión", () => ModuleUiFactory.CreateAircraftModelUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Aviones", () => ModuleUiFactory.CreateAircraftUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tipos de cabina", () => ModuleUiFactory.CreateCabinTypeUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Configuración de cabina", () => ModuleUiFactory.CreateCabinConfigurationUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tipos de ubicación de asiento", () => ModuleUiFactory.CreateSeatLocationTypeUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Asientos por vuelo", () => ModuleUiFactory.CreateFlightSeatUi(context).RunAsync().GetAwaiter().GetResult()),

                // Vuelos / tripulación
                ("Vuelos", () => ModuleUiFactory.CreateFlightUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Estados de vuelo", () => ModuleUiFactory.CreateFlightStatusUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Roles de vuelo", () => ModuleUiFactory.CreateFlightRoleUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Asignaciones de tripulación", () => ModuleUiFactory.CreateFlightAssignmentUi(context).RunAsync().GetAwaiter().GetResult()),

                // Personal
                ("Personal", () => ModuleUiFactory.CreateStaffUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Cargos", () => ModuleUiFactory.CreateStaffPositionUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Estados de disponibilidad", () => ModuleUiFactory.CreateAvailabilityStatusUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Disponibilidad del personal", () => ModuleUiFactory.CreateStaffAvailabilityUi(context).RunAsync().GetAwaiter().GetResult()),

                // Equipaje
                ("Tipos de equipaje", () => ModuleUiFactory.CreateBaggageTypeUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Equipaje", () => ModuleUiFactory.CreateBaggageUi(context).RunAsync().GetAwaiter().GetResult()),

                // Venta / post-venta
                ("Tarifas", () => ModuleUiFactory.CreateFareUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Reservaciones (para clientes)", () => ModuleUiFactory.CreateAgentReservationsUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Pagos", () => ModuleUiFactory.CreatePaymentUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tickets", () => ModuleUiFactory.CreateTicketUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Check-ins", () => ModuleUiFactory.CreateCheckinUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Facturas", () => ModuleUiFactory.CreateInvoiceUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Programa de Fidelización (Millas)", () => ModuleUiFactory.CreateMilesAdministrationUi(context).RunAsync().GetAwaiter().GetResult()),

                ("Volver", () => exit = true),
            };

            MenuLogic.RunMenu(items);
        }
    }

    private static void RunOperationsMenu(AppDbContext context)
    {
        var exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader(
                "Operación aeroportuaria",
                "Gestión operativa de vuelos, control, recaudo y documentos"
            );

            var items = new List<(string Label, Action Action)>
            {
                ("Vuelos", () => ModuleUiFactory.CreateFlightUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tarifas", () => ModuleUiFactory.CreateFareUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Reservaciones (consulta/gestión)", () => ModuleUiFactory.CreateAgentReservationsUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Pagos", () => ModuleUiFactory.CreatePaymentUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tickets", () => ModuleUiFactory.CreateTicketUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Check-ins", () => ModuleUiFactory.CreateCheckinUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Facturas", () => ModuleUiFactory.CreateInvoiceUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Volver", () => exit = true),
            };

            MenuLogic.RunMenu(items);
        }
    }

    private static void RunAgentMenu(AppDbContext context)
    {
        var exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader("Atención al cliente", "Reservaciones, recaudo y documentos de viaje");

            var items = new List<(string Label, Action Action)>
            {
                ("Reservaciones (para clientes)", () => ModuleUiFactory.CreateAgentReservationsUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Pagos", () => ModuleUiFactory.CreatePaymentUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Tickets", () => ModuleUiFactory.CreateTicketUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Check-ins", () => ModuleUiFactory.CreateCheckinUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Facturas", () => ModuleUiFactory.CreateInvoiceUi(context).RunAsync().GetAwaiter().GetResult()),
                ("Volver", () => exit = true),
            };

            MenuLogic.RunMenu(items);
        }
    }

    public static async Task<AppExitReason?> RunAsync(
        AppDbContext context,
        AuthContext auth,
        CancellationToken cancellationToken = default
    )
    {
        var shouldLogout = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            SpectreUi.Clear();
            SpectreUi.ShowAppBanner();
            SpectreUi.MarkupLineOrPlain(
                $"[grey]Usuario:[/] [bold]{auth.Username}[/]  ·  [grey]Rol:[/] [bold]{auth.RoleName}[/]  [dim](soporte: user {auth.UserId} · sesión {auth.SessionId})[/]",
                $"Usuario: {auth.Username} · Rol: {auth.RoleName} (soporte: user {auth.UserId}, sesión {auth.SessionId})"
            );

            var items = new List<(string Label, Action Action)>();

            // - ROOT y administradores: todos los módulos disponibles en consola
            // - operaciones: vuelos, tarifas y ventas
            // - agente: ventas y atención a nombre de un cliente
            // - cliente: solo sus reservaciones y sus millas
            var isRoot = string.Equals(auth.Username, "ROOT", StringComparison.OrdinalIgnoreCase);
            var roleKey = NormalizeRoleKey(auth.RoleName);
            var isAdmin =
                auth.RoleId == 1
                || roleKey == "admin"
                || roleKey == "administrador"
                || roleKey == "administradora"
                || roleKey.Contains("administrador", StringComparison.Ordinal);
            var isOperations = roleKey == "operaciones" || roleKey.Contains("operaciones", StringComparison.Ordinal);

            if (isRoot || isAdmin)
            {
                items.Add(("Administración aeroportuaria", () => RunAirportAdministrationMenu(context)));
            }
            else if (isOperations)
            {
                items.Add(("Operación aeroportuaria", () => RunOperationsMenu(context)));
            }
            else if (roleKey == "agente")
            {
                items.Add(("Atención al cliente", () => RunAgentMenu(context)));
            }
            else if (auth.ClientId is { } clientId)
            {
                items.Add((
                    "Reservaciones",
                    () => ModuleUiFactory.CreateClientReservationsUi(context, clientId).RunAsync().GetAwaiter().GetResult()
                ));
                items.Add((
                    "Mis Millas (Fidelización)",
                    () => ModuleUiFactory.CreateClientMilesUi(context, clientId).RunAsync().GetAwaiter().GetResult()
                ));
            }
            else
            {
                SpectreUi.MarkupLineOrPlain(
                    "[yellow]Tu usuario no está asociado a un cliente. Contacta a la administración.[/]",
                    "Tu usuario no está asociado a un cliente. Contacta a la administración."
                );
            }

            items.Add((
                "Cerrar sesión",
                () =>
                {
                    LoginShell.LogoutAsync(context, auth).GetAwaiter().GetResult();
                    SpectreUi.MarkupLineOrPlain("[grey]Sesión cerrada.[/]", "Sesión cerrada.");
                    shouldLogout = true;
                }
            ));

            items.Add((
                "Salir",
                () =>
                {
                    SpectreUi.MarkupLineOrPlain("[grey]Hasta luego.[/]", "Hasta luego.");
                    Environment.Exit(0);
                }
            ));

            MenuLogic.RunMenu(
                items,
                "[bold]¿Qué deseas hacer?[/]\n[grey]Flechas arriba/abajo y Enter para confirmar. "
                    + "«Cerrar sesión» vuelve al login. «Salir» cierra el programa.[/]"
            );

            if (shouldLogout)
            {
                return AppExitReason.Logout;
            }
        }

        return null;
    }
}
