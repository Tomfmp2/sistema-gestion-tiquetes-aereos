using Microsoft.EntityFrameworkCore;
using Spectre.Console;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Clients.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Persons.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.UI;

/// <summary>
/// UI para Agente: reserva, consulta y hace el check-in de cualquier cliente (por documento).
/// </summary>
public sealed class AgentReservationsConsoleUI : IModuleUI
{
    private readonly AppDbContext _ctx;
    private readonly BookingService _bookings;
    private readonly Func<int, ClientReservationsConsoleUI> _screenOf;

    /// <param name="screenOf">Pantalla de un cliente: el agente reserva y consulta con el mismo flujo que él.</param>
    public AgentReservationsConsoleUI(
        AppDbContext ctx,
        BookingService bookings,
        Func<int, ClientReservationsConsoleUI> screenOf
    )
    {
        _ctx = ctx;
        _bookings = bookings;
        _screenOf = screenOf;
    }

    public async Task RunAsync()
    {
        await ReleaseExpiredAsync();

        var exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader("Reservaciones (Agente)", "Reservar, confirmar y hacer check-in a nombre de un cliente");
            var items = new List<(string Label, Action Action)>
            {
                ("Crear reservación para cliente", () => CreateForClient().GetAwaiter().GetResult()),
                ("Listar reservaciones por cliente", () => SpectreUi.RunOptionAsync(ListByClient).GetAwaiter().GetResult()),
                ("Consultar reservación por ID", () => SpectreUi.RunOptionAsync(GetById).GetAwaiter().GetResult()),
                ("Confirmar reservación (por ID)", () => SpectreUi.RunOptionAsync(Confirm).GetAwaiter().GetResult()),
                ("Check-in de un cliente", () => SpectreUi.RunOptionAsync(CheckinForClient).GetAwaiter().GetResult()),
                ("Pases de abordar de un cliente", () => SpectreUi.RunOptionAsync(BoardingPassesOfClient).GetAwaiter().GetResult()),
                ("Cancelar reservación (por ID)", () => SpectreUi.RunOptionAsync(Cancel).GetAwaiter().GetResult()),
                ("Volver", () => exit = true),
            };

            MenuLogic.RunMenu(items);
        }
    }

    private async Task ReleaseExpiredAsync()
    {
        var released = await _bookings.ReleaseExpiredAsync();
        if (released.Count == 0)
            return;

        SpectreUi.MarkupLineOrPlain(
            $"[yellow]Se liberaron {released.Count} reservación(es) vencidas[/] y sus asientos.",
            $"Se liberaron {released.Count} reservación(es) vencidas y sus asientos."
        );
        SpectreUi.Pause();
    }

    private async Task CreateForClient()
    {
        int? clientId = null;
        try
        {
            SpectreUi.ModuleHeader("Crear reservación (Agente)", "Se crea a nombre del cliente indicado");
            clientId = await ResolveClientIdByDocumentAsync(createIfMissing: true);
        }
        catch (OperationCanceledException)
        {
            SpectreUi.MarkupLineOrPlain("[grey]Operación cancelada.[/]", "Operación cancelada.");
            SpectreUi.Pause();
        }

        if (clientId is not null)
            await _screenOf(clientId.Value).CreateAsync();
    }

    private async Task ListByClient()
    {
        SpectreUi.ModuleHeader("Reservaciones por cliente", null);
        var clientId = await ResolveClientIdByDocumentAsync(createIfMissing: false);
        await _screenOf(clientId).ListAsync($"Reservaciones del cliente {clientId}");
    }

    private async Task CheckinForClient()
    {
        SpectreUi.ModuleHeader("Check-in de un cliente", "Asigna los asientos y emite los pases de abordar");
        await _screenOf(await ResolveClientIdByDocumentAsync(createIfMissing: false)).CheckinAsync();
    }

    private async Task BoardingPassesOfClient()
    {
        SpectreUi.ModuleHeader("Pases de abordar de un cliente", null);
        await _screenOf(await ResolveClientIdByDocumentAsync(createIfMissing: false)).ViewBoardingPassesAsync();
    }

    private async Task GetById()
    {
        SpectreUi.ModuleHeader("Consultar reservación", null);
        var id = SpectreUi.PromptIntRequiredCancelable("ID reservación", "0/c/cancelar", min: 1);
        await ShowReservationAsync(id);
    }

    private async Task Confirm()
    {
        var id = SpectreUi.PromptIntRequiredCancelable("ID reservación", "0/c/cancelar", min: 1);
        await _bookings.ConfirmAsync(id);
        SpectreUi.MarkupLineOrPlain("[green]Reservación confirmada.[/]", "Reservación confirmada.");
    }

    private async Task Cancel()
    {
        var id = SpectreUi.PromptIntRequiredCancelable("ID reservación", "0/c/cancelar", min: 1);
        await ShowReservationAsync(id);
        if (!SpectreUi.PromptBool($"No se puede deshacer. ¿Cancelar la reservación {id}?", defaultValue: false))
            throw new OperationCanceledException();

        await _bookings.CancelAsync(id);
        SpectreUi.MarkupLineOrPlain(
            "[green]Reservación cancelada[/] (asientos liberados y millas ajustadas).",
            "Reservación cancelada (asientos liberados y millas ajustadas)."
        );
    }

    private async Task ShowReservationAsync(int id)
    {
        var reservation = await _ctx.Reservations
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new
            {
                r.ClientId,
                Client = r.Client!.Person!.FirstName + " " + r.Client.Person.LastName,
                Status = r.ReservationStatus!.Name,
                r.TotalValue,
                r.ReservationDate,
                r.ExpiresAt,
                Flights = r.ReservationFlights
                    .Select(rf => new { rf.Flight!.FlightCode, rf.Flight.DepartureDate, Passengers = rf.ReservationPassengers.Count })
                    .ToList()
            })
            .FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("No encontramos esa reservación.");

        SpectreUi.ShowTable(
            $"Reservación {id}",
            ["Campo", "Valor"],
            [
                ["Cliente", $"{reservation.Client} (ID {reservation.ClientId})"],
                ["Estado", reservation.Status ?? "-"],
                .. reservation.Flights.Select(f => (IReadOnlyList<string>)
                    ["Vuelo", $"{f.FlightCode}, sale {f.DepartureDate:yyyy-MM-dd HH:mm} UTC, {f.Passengers} pasajero(s)"]),
                ["Total", reservation.TotalValue.ToString("N2")],
                ["Fecha", reservation.ReservationDate.ToString("yyyy-MM-dd HH:mm")],
                ["Expira", reservation.ExpiresAt?.ToString("yyyy-MM-dd HH:mm") ?? "-"]
            ]
        );
    }

    private async Task<int> ResolveClientIdByDocumentAsync(bool createIfMissing)
    {
        SpectreUi.MarkupLineOrPlain(
            "[grey]Identificación del cliente[/] (por documento)",
            "Identificación del cliente (por documento)"
        );

        var (documentTypeId, documentTypeCode) = await DocumentTypePrompt.AskAsync(_ctx);
        var documentNumber = SpectreUi.PromptRequiredCancelable("Número de documento", "0/c/cancelar");
        var document = $"{documentTypeCode} {documentNumber}";

        _ctx.ChangeTracker.Clear();
        var person = await _ctx.Persons
            .Include(p => p.Client)
            .FirstOrDefaultAsync(p => p.DocumentTypeId == documentTypeId && p.DocumentNumber == documentNumber);
        if (person?.Client is { } existing)
        {
            SpectreUi.MarkupLineOrPlain(
                $"[grey]Cliente encontrado:[/] {Markup.Escape($"{person.FirstName} {person.LastName}")} (ID {existing.Id})",
                $"Cliente encontrado: {person.FirstName} {person.LastName} (ID {existing.Id})"
            );
            return existing.Id;
        }

        if (!createIfMissing)
            throw new InvalidOperationException($"No existe un cliente con documento {document}.");

        var now = DateTime.UtcNow;
        if (person is null)
        {
            SpectreUi.MarkupLineOrPlain(
                "[yellow]No existe una persona con ese documento.[/] Se creará el cliente.",
                "No existe una persona con ese documento. Se creará el cliente."
            );
            person = new PersonEntity
            {
                DocumentTypeId = documentTypeId,
                DocumentNumber = documentNumber,
                FirstName = SpectreUi.PromptRequiredCancelable("Nombre", "0/c/cancelar"),
                LastName = SpectreUi.PromptRequiredCancelable("Apellido", "0/c/cancelar"),
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        var client = new ClientEntity { Person = person, CreatedAt = now };
        _ctx.Clients.Add(client);
        await _ctx.SaveChangesAsync();

        SpectreUi.MarkupLineOrPlain(
            $"[green]Cliente creado[/] con ID {client.Id} ({Markup.Escape(document)}).",
            $"Cliente creado con ID {client.Id} ({document})."
        );
        return client.Id;
    }
}
