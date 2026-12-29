using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Spectre.Console;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.BaggageTypes.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Checkins.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Cities.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Directions.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.PassengerTypes.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Dtos;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.Services;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Application.UseCases;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.StreetsTypes.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.UI;

/// <summary>
/// UI para rol Cliente (solo opera sobre su propio client_id). El agente usa el mismo flujo de creación
/// a nombre del cliente que atiende.
/// </summary>
public sealed class ClientReservationsConsoleUI : IModuleUI
{
    private readonly int? _clientId;
    private readonly AppDbContext _ctx;
    private readonly GetReservationsByClientIdUseCase _getByClient;
    private readonly BookingService _bookings;
    private readonly SelfCheckinService _checkins;

    public ClientReservationsConsoleUI(
        int? clientId,
        AppDbContext ctx,
        GetReservationsByClientIdUseCase getByClient,
        BookingService bookings,
        SelfCheckinService checkins
    )
    {
        _clientId = clientId;
        _ctx = ctx;
        _getByClient = getByClient;
        _bookings = bookings;
        _checkins = checkins;
    }

    private sealed class PaxDraft
    {
        public required string FirstName { get; set; }
        public required string LastName { get; set; }
        public required string DocumentNumber { get; set; }
        public required CabinOffer Cabin { get; set; }
        public decimal Price => Cabin.Price!.Value;
    }

    public async Task RunAsync()
    {
        var exit = false;
        while (!exit)
        {
            SpectreUi.ModuleHeader("Reservaciones", "Crear / ver / check-in / cancelar");

            if (_clientId is null)
            {
                SpectreUi.MarkupLineOrPlain(
                    "[yellow]Tu usuario no está asociado a un cliente.[/] [dim](no hay client_id; contacta administración.)[/]",
                    "Tu usuario no está asociado a un cliente (no hay client_id; contacta administración)."
                );
                SpectreUi.Pause();
                return;
            }

            // Validar automáticamente reservas expiradas al entrar al menú
            await ReleaseExpiredAsync();

            var items = new List<(string Label, Action Action)>
            {
                ("Crear reservación", () => CreateAsync().GetAwaiter().GetResult()),
                ("Listar mis reservaciones", () => SpectreUi.RunOptionAsync(() => ListAsync()).GetAwaiter().GetResult()),
                ("Check-in", () => SpectreUi.RunOptionAsync(Checkin).GetAwaiter().GetResult()),
                ("Ver ticket / pase de abordar", () => SpectreUi.RunOptionAsync(ViewTickets).GetAwaiter().GetResult()),
                ("Cancelar (por ID)", () => SpectreUi.RunOptionAsync(Cancel).GetAwaiter().GetResult()),
                ("Volver", () => exit = true),
            };

            MenuLogic.RunMenu(
                items,
                "[bold]¿Qué deseas hacer?[/]",
                "[grey]Crear, listar, check-in o cancelar. «Volver» al menú principal.[/]"
            );
        }
    }

    private async Task ReleaseExpiredAsync()
    {
        var mine = (await _bookings.ReleaseExpiredAsync()).Where(r => r.ClientId == _clientId).ToList();
        if (mine.Count == 0)
            return;

        foreach (var reservation in mine)
        {
            var reason = reservation.FlightDeparted
                ? "el vuelo salió sin que hicieras check-in: perdiste el tiquete y las millas que ganó"
                : "se venció su plazo: los asientos quedaron libres y se devolvieron las millas canjeadas";
            SpectreUi.MarkupLineOrPlain(
                $"[bold red]La reservación {reservation.ReservationId} expiró:[/] {reason}.",
                $"La reservación {reservation.ReservationId} expiró: {reason}."
            );
        }

        SpectreUi.Pause();
    }

    public async Task ListAsync(string title = "Mis reservaciones")
    {
        var list = await _getByClient.ExecuteAsync(_clientId!.Value);
        if (!list.Any())
        {
            SpectreUi.MarkupLineOrPlain("[grey]No hay reservaciones.[/]", "No hay reservaciones.");
            return;
        }

        var statusById = await _ctx
            .Set<ReservationStatusEntity>()
            .AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name);
        var flightByReservation = (await _ctx.ReservationFlights
                .AsNoTracking()
                .Where(rf => rf.Reservation!.ClientId == _clientId)
                .Select(rf => new { rf.ReservationId, rf.Flight!.FlightCode })
                .ToListAsync())
            .ToLookup(x => x.ReservationId, x => x.FlightCode);

        SpectreUi.ShowTable(
            title,
            ["ID", "Vuelo", "Estado", "Total", "Fecha", "Expira"],
            list.OrderByDescending(x => x.ReservationDate.Value)
                .Select(r => (IReadOnlyList<string>)
                [
                    r.Id.Value.ToString(),
                    string.Join(", ", flightByReservation[r.Id.Value]),
                    statusById.GetValueOrDefault(r.ReservationStatusId.Value) ?? $"#{r.ReservationStatusId.Value}",
                    r.TotalValue.Value.ToString("N2"),
                    r.ReservationDate.Value.ToString("yyyy-MM-dd HH:mm"),
                    r.ExpiresAt.Value?.ToString("yyyy-MM-dd HH:mm") ?? "-"
                ])
                .ToList()
        );
    }

    /// <summary>Crea una reservación; con <paramref name="discount"/>, canjeando millas en el primer tiquete.</summary>
    public Task CreateAsync(MilesDiscountTier? discount = null) => SpectreUi.RunOptionAsync(async () =>
    {
        if (discount is not null)
        {
            SpectreUi.MarkupLineOrPlain(
                $"[bold green]Descuento por millas activo: {discount.Percentage}%[/]",
                $"Descuento por millas activo: {discount.Percentage}%"
            );
        }

        SpectreUi.MarkupLineOrPlain(
            "[grey]Reserva de vuelo (sin ticket): el boarding pass se genera en Check-in.[/]",
            "Reserva de vuelo (sin ticket): el boarding pass se genera en Check-in."
        );

        var flight = await PromptFlightAsync();
        var paxCount = PromptPassengerCount(flight);
        var expiresAt = PromptExpiration();
        var (docTypeId, docTypeLabel) = await DocumentTypePrompt.AskAsync(_ctx);
        var passengerTypeId = await PromptPassengerTypeAsync();

        var cabins = (await _bookings.GetCabinOffersAsync(flight.Id, passengerTypeId))
            .Where(c => c.Price is not null && c.Available > 0)
            .ToList();
        if (cabins.Sum(c => c.Available) < paxCount)
            throw new InvalidOperationException("Ese vuelo no tiene clases con tarifa publicada y cupo para todos los pasajeros.");

        var drafts = new List<PaxDraft>(paxCount);
        for (var i = 1; i <= paxCount; i++)
        {
            SpectreUi.MarkupLineOrPlain($"[grey]Pasajero {i}/{paxCount}[/]", $"Pasajero {i}/{paxCount}");
            var cabin = PromptCabin(cabins, drafts);
            var (firstName, lastName, document) = PromptPassengerData(docTypeLabel);
            drafts.Add(new PaxDraft
            {
                FirstName = firstName,
                LastName = lastName,
                DocumentNumber = document,
                Cabin = cabin
            });
        }

        if (!RunPassengerReviewLoop(drafts, cabins, docTypeLabel))
            throw new OperationCanceledException();

        await EnsureBillingAddressAsync();

        var receipt = await _bookings.BookAsync(new BookingRequest(
            ClientId: _clientId!.Value,
            FlightId: flight.Id,
            DocumentTypeId: docTypeId,
            PassengerTypeId: passengerTypeId,
            Passengers: drafts
                .Select(d => new BookingPassenger(d.FirstName, d.LastName, d.DocumentNumber, d.Cabin.CabinTypeId))
                .ToList(),
            ExpiresAt: expiresAt,
            Discount: discount
        ));

        ShowReceipt(receipt);
    });

    private async Task<BookableFlight> PromptFlightAsync()
    {
        var flights = await _bookings.GetBookableFlightsAsync();
        if (flights.Count == 0)
            throw new InvalidOperationException("No hay vuelos disponibles con cupos.");

        SpectreUi.ShowTable(
            "Vuelos disponibles (máx 30)",
            ["ID", "Vuelo", "Origen", "Destino", "Salida (UTC)", "Cupos", "Aerolínea"],
            flights.Select(f => (IReadOnlyList<string>)
            [
                f.Id.ToString(),
                f.Code,
                f.Origin,
                f.Destination,
                f.Departure.ToString("yyyy-MM-dd HH:mm"),
                f.AvailableSeats.ToString(),
                f.Airline
            ]).ToList()
        );

        return SpectreUi.RetryUntilValid(() =>
        {
            var flightId = SpectreUi.PromptIntRequiredCancelable("ID vuelo a reservar", "0/c/cancelar para salir");
            return flights.FirstOrDefault(f => f.Id == flightId)
                ?? throw new InvalidOperationException(
                    "Ese ID no está en la lista de vuelos. Revisa la tabla e intenta de nuevo."
                );
        });
    }

    private static int PromptPassengerCount(BookableFlight flight) => SpectreUi.RetryUntilValid(() =>
    {
        var count = SpectreUi.PromptIntRequiredCancelable(
            "Cantidad de pasajeros",
            $"mín. 1, máx. {flight.AvailableSeats} · 0/c/cancelar para salir",
            min: 1
        );
        return count <= flight.AvailableSeats
            ? count
            : throw new InvalidOperationException(
                $"En este vuelo solo puedes reservar hasta {flight.AvailableSeats} pasajero(s)."
            );
    });

    private static DateTime? PromptExpiration() => SpectreUi.RetryUntilValid<DateTime?>(() =>
    {
        var raw = SpectreUi.PromptOptionalCancelable(
            "Expira en (minutos)",
            "Enter = sin expiración · 0/c/cancelar para salir"
        );
        if (raw is null)
            return null;

        return int.TryParse(raw, out var minutes) && minutes >= 1
            ? DateTime.UtcNow.AddMinutes(minutes)
            : throw new InvalidOperationException(
                "Minutos inválidos. Usa un entero ≥ 1, o Enter para reservar sin fecha de expiración."
            );
    });

    /// <summary>Clase del tiquete. Descuenta los asientos que ya tomaron los demás pasajeros de esta misma reservación.</summary>
    private static CabinOffer PromptCabin(IReadOnlyList<CabinOffer> cabins, IReadOnlyCollection<PaxDraft> others)
    {
        int Available(CabinOffer cabin) => cabin.Available - others.Count(d => d.Cabin == cabin);

        if (cabins.Count == 1)
        {
            var only = cabins[0];
            SpectreUi.MarkupLineOrPlain(
                $"[grey]Tipo de tiquete:[/] [bold]{only.Name}[/] — {only.Price:N2}, quedan [bold]{Available(only)}[/] de {only.Total}.",
                $"Tipo de tiquete: {only.Name} — {only.Price:N2}, quedan {Available(only)} de {only.Total}."
            );
            return only;
        }

        SpectreUi.ShowTable(
            "Elegir tipo de tiquete (clase de cabina) para este pasajero",
            ["Id cabina", "Clase", "Tarifa", "Disponibles", "Total en el vuelo"],
            cabins.Select(c => (IReadOnlyList<string>)
            [
                c.CabinTypeId.ToString(),
                c.Name,
                c.Price!.Value.ToString("N2"),
                Available(c).ToString(),
                c.Total.ToString()
            ]).ToList()
        );

        return SpectreUi.RetryUntilValid(() =>
        {
            var id = SpectreUi.PromptIntRequiredCancelable("Id de cabina del tiquete", "0/c/cancelar para salir");
            var cabin = cabins.FirstOrDefault(c => c.CabinTypeId == id)
                ?? throw new InvalidOperationException("Esa cabina no está en la tabla.");
            return Available(cabin) > 0
                ? cabin
                : throw new InvalidOperationException("No quedan asientos libres en esa clase. Elige otra.");
        });
    }

    private static (string FirstName, string LastName, string Document) PromptPassengerData(string docTypeLabel) =>
        (
            SpectreUi.PromptRequiredCancelable("Nombre", "0/c/cancelar para salir"),
            SpectreUi.PromptRequiredCancelable("Apellido", "0/c/cancelar para salir"),
            SpectreUi.PromptRequiredCancelable($"Documento ({docTypeLabel}) número", "0/c/cancelar para salir")
        );

    /// <summary>Revisión: muestra subtotal por cabina, permite corregir datos antes de guardar.</summary>
    private static bool RunPassengerReviewLoop(
        List<PaxDraft> drafts,
        IReadOnlyList<CabinOffer> cabins,
        string docTypeLabel
    )
    {
        bool? confirmed = null;
        while (confirmed is null)
        {
            SpectreUi.ModuleHeader("Revisar reservación", "Clase, tarifa y subtotal (documento: " + docTypeLabel + ")");
            SpectreUi.ShowTable(
                "Pasajeros y tarifas",
                ["#", "Nombre", "Apellido", "Clase", "Nº documento", "Tarifa"],
                drafts.Select((d, i) => (IReadOnlyList<string>)
                [
                    (i + 1).ToString(),
                    d.FirstName,
                    d.LastName,
                    d.Cabin.Name,
                    d.DocumentNumber,
                    d.Price.ToString("N2")
                ]).ToList()
            );
            var subtotal = drafts.Sum(d => d.Price);
            SpectreUi.MarkupLineOrPlain($"[bold]Subtotal:[/] {subtotal:N2}", $"Subtotal: {subtotal:N2}");

            MenuLogic.RunMenu(
                [
                    ("Confirmar y guardar reservación", () => confirmed = true),
                    ("Editar un pasajero (datos, clase, documento)", () => EditOnePassengerDraft(drafts, cabins, docTypeLabel)),
                    ("Cancelar sin guardar", () => confirmed = false)
                ],
                title: "[bold]¿Confirmas la reservación?[/]",
                subtitle: "[grey]El check-in posterior confirmará la reserva y asignará asiento en la cabina elegida.[/]"
            );
        }

        return confirmed.Value;
    }

    private static void EditOnePassengerDraft(
        IReadOnlyList<PaxDraft> drafts,
        IReadOnlyList<CabinOffer> cabins,
        string docTypeLabel
    )
    {
        try
        {
            var draft = SpectreUi.RetryUntilValid(() =>
            {
                var number = SpectreUi.PromptIntRequiredCancelable(
                    "Número de pasajero a editar",
                    $"1 a {drafts.Count} · 0/c/cancelar para salir"
                );
                return number >= 1 && number <= drafts.Count
                    ? drafts[number - 1]
                    : throw new InvalidOperationException($"Indica un número entre 1 y {drafts.Count}.");
            });

            var cabin = PromptCabin(cabins, drafts.Where(d => d != draft).ToList());
            var (firstName, lastName, document) = PromptPassengerData(docTypeLabel);
            draft.Cabin = cabin;
            draft.FirstName = firstName;
            draft.LastName = lastName;
            draft.DocumentNumber = document;
        }
        catch (OperationCanceledException)
        {
            // Salir de la edición vuelve a la revisión con el pasajero como estaba.
        }
    }

    private static void ShowReceipt(BookingReceipt receipt)
    {
        const int width = 50;
        var bar = new string('═', width);

        void Rule(char left, char right) => SpectreUi.MarkupLineOrPlain($"[green]{left}{bar}{right}[/]", bar);

        void Line(string text, string style = "default")
        {
            var fitted = text.Length > width - 2 ? text[..(width - 3)] + "…" : text.PadRight(width - 2);
            SpectreUi.MarkupLineOrPlain($"[green]║[/] [{style}]{Markup.Escape(fitted)}[/] [green]║[/]", "  " + text);
        }

        void Amount(string label, string value, string style = "default") => Line($"{label,-24}{value,22}", style);

        SpectreUi.ModuleHeader("Confirmación de Reserva");
        Rule('╔', '╗');
        Line(receipt.Discount is null ? "RESERVACIÓN CREADA EXITOSAMENTE" : "RESERVACIÓN CON DESCUENTO", "bold");
        Rule('╠', '╣');
        Line($"ID Reserva : {receipt.ReservationId}");
        Line($"Vuelo      : {receipt.FlightCode}");
        Line($"Pasajeros  : {receipt.Tickets.Count}");
        Rule('╠', '╣');
        foreach (var (ticket, number) in receipt.Tickets.Select((t, i) => (t, i + 1)))
        {
            Line($"Tiquete #{number}: {ticket.PassengerName}", "bold");
            Amount("  Precio", $"{ticket.Price:N2}", "dim");
            if (ticket.Discount > 0m)
                Amount($"  Descuento {receipt.Discount!.Percentage}%", $"-{ticket.Discount:N2}", "yellow");
        }

        Rule('╠', '╣');
        if (receipt.Discount is not null)
        {
            Amount("Total sin descuento", $"{receipt.OriginalTotal:N2}", "dim");
            Amount("Millas utilizadas", $"-{receipt.Discount.Miles:N0}", "red");
        }

        Amount("TOTAL A PAGAR", $"{receipt.Total:N2}", "bold green");
        if (receipt.MilesEarned > 0m)
            Amount("Millas ganadas", $"+{receipt.MilesEarned:N0}", "blue");
        Rule('╚', '╝');

        if (receipt.Discount is not null && receipt.Tickets.Count > 1)
        {
            SpectreUi.MarkupLineOrPlain(
                "[yellow]El descuento se aplicó solo al tiquete #1; los demás pagan precio normal.[/]",
                "El descuento se aplicó solo al tiquete #1; los demás pagan precio normal."
            );
        }

        SpectreUi.MarkupLineOrPlain(
            "[bold red]ATENCIÓN:[/] si el check-in no se completa antes de que salga el vuelo, se pierde la reservación y las millas que ganó.",
            "ATENCIÓN: si el check-in no se completa antes de que salga el vuelo, se pierde la reservación y las millas que ganó."
        );
    }

    private async Task Cancel()
    {
        await ListAsync();
        var id = SpectreUi.PromptIntRequiredCancelable("ID reservación", "0/c/cancelar para salir", min: 1);
        if (!SpectreUi.PromptBool($"No se puede deshacer. ¿Cancelar la reservación {id}?", defaultValue: false))
            throw new OperationCanceledException();

        await _bookings.CancelAsync(id, _clientId);
        SpectreUi.MarkupLineOrPlain(
            $"[green]Reservación {id} cancelada.[/] Asientos liberados y millas ajustadas.",
            $"Reservación {id} cancelada. Asientos liberados y millas ajustadas."
        );
    }

    private async Task<int> PromptPassengerTypeAsync()
    {
        var types = await _ctx.Set<PassengerTypeEntity>()
            .AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.Name })
            .ToListAsync();

        if (types.Count == 0)
            throw new InvalidOperationException("No hay tipos de pasajero (passenger_types).");

        SpectreUi.ShowTable(
            "Tipos de pasajero",
            ["Id", "Nombre"],
            types.Select(t => (IReadOnlyList<string>)[t.Id.ToString(), t.Name ?? "-"]).ToList()
        );

        return SpectreUi.RetryUntilValid(() =>
        {
            var raw = SpectreUi.PromptOptionalCancelable("Id del tipo de pasajero", "Enter = Adulto · 0/c/cancelar para salir");
            if (raw is null)
            {
                return types.FirstOrDefault(t => string.Equals(t.Name, "Adulto", StringComparison.OrdinalIgnoreCase))?.Id
                    ?? types[0].Id;
            }

            return int.TryParse(raw, out var id) && types.Any(t => t.Id == id)
                ? id
                : throw new InvalidOperationException("Usa un Id de la tabla, o Enter para Adulto.");
        });
    }

    private static void ShowCheckinReservations(string title, IEnumerable<CheckinReservation> reservations) =>
        SpectreUi.ShowTable(
            title,
            ["ID", "Estado", "Vuelo", "Salida (UTC)", "Total", "Sin check-in", "Pasajeros"],
            reservations.Select(r => (IReadOnlyList<string>)
            [
                r.Id.ToString(),
                r.Status,
                r.FlightCode,
                r.Departure.ToString("yyyy-MM-dd HH:mm"),
                r.Total.ToString("N2"),
                r.PendingPassengers.ToString(),
                r.TotalPassengers.ToString()
            ]).ToList()
        );

    private static int PromptListedReservation(string label, IReadOnlyList<CheckinReservation> listed) =>
        SpectreUi.RetryUntilValid(() =>
        {
            var id = SpectreUi.PromptIntRequiredCancelable(label, "0/c/cancelar para salir", min: 1);
            return listed.Any(r => r.Id == id)
                ? id
                : throw new InvalidOperationException("Ese ID no está en la tabla.");
        });

    private async Task Checkin()
    {
        var pending = (await _checkins.GetUpcomingAsync(_clientId!.Value)).Where(r => r.PendingPassengers > 0).ToList();
        if (pending.Count == 0)
        {
            SpectreUi.MarkupLineOrPlain(
                "[grey]No hay reservas con pasajeros pendientes de abordar.[/]",
                "No hay reservas con pasajeros pendientes de abordar."
            );
            return;
        }

        ShowCheckinReservations("Check-in: confirma la reservación y asigna asiento en la cabina reservada", pending);
        var reservationId = PromptListedReservation("ID reservación a hacer check-in", pending);

        var baggageTypes = await _ctx.BaggageTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        var bags = new Dictionary<int, IReadOnlyList<CheckedBag>>();
        foreach (var passenger in await _checkins.GetPendingPassengersAsync(_clientId!.Value, reservationId))
            bags[passenger.ReservationPassengerId] = PromptBaggage(passenger, baggageTypes);

        await _checkins.CheckInAsync(_clientId!.Value, reservationId, bags);
        await ShowBoardingPassesAsync(reservationId);
        SpectreUi.MarkupLineOrPlain("[green]Check-in realizado.[/]", "Check-in realizado.");
    }

    private static IReadOnlyList<CheckedBag> PromptBaggage(
        PendingPassenger passenger,
        IReadOnlyList<BaggageTypeEntity> types
    )
    {
        var pieces = SpectreUi.RetryUntilValid(() =>
        {
            var raw = SpectreUi.PromptOptionalCancelable(
                $"Piezas de equipaje de {Markup.Escape(passenger.Name)}, {passenger.Cabin}",
                "Enter = ninguna"
            );
            if (raw is null)
                return 0;
            return int.TryParse(raw, out var count) && count >= 0
                ? count
                : throw new InvalidOperationException("Escribe cuántas piezas son, o Enter si no lleva.");
        });
        if (pieces == 0)
            return [];

        SpectreUi.ShowTable(
            "Tipos de equipaje",
            ["Id", "Nombre", "Max kg", "Precio base"],
            types.Select(t => (IReadOnlyList<string>)
            [
                t.Id.ToString(),
                t.Name ?? "-",
                t.MaxWeightKg.ToString("0.##"),
                t.BasePrice.ToString("N2")
            ]).ToList()
        );

        var bags = new List<CheckedBag>(pieces);
        for (var i = 1; i <= pieces; i++)
        {
            var type = SpectreUi.RetryUntilValid(() =>
            {
                var id = SpectreUi.PromptIntRequiredCancelable($"Tipo equipaje (pieza {i}/{pieces})", "0/c/cancelar para salir");
                return types.FirstOrDefault(t => t.Id == id)
                    ?? throw new InvalidOperationException("Tipo de equipaje inválido: usa un Id de la tabla.");
            });
            var weight = SpectreUi.RetryUntilValid(() =>
            {
                var raw = SpectreUi.PromptRequiredCancelable($"Peso en kg (máx {type.MaxWeightKg:0.##})", "0/c/cancelar para salir");
                return NumberInput.TryParse(raw, out var kg) && kg > 0 && kg <= type.MaxWeightKg
                    ? kg
                    : throw new InvalidOperationException($"El peso debe ser un número mayor que 0 y hasta {type.MaxWeightKg:0.##} kg.");
            });
            bags.Add(new CheckedBag(type.Id, weight));
        }

        return bags;
    }

    private async Task ViewTickets()
    {
        var withPass = await _checkins.GetWithBoardingPassAsync(_clientId!.Value);
        if (withPass.Count == 0)
        {
            SpectreUi.MarkupLineOrPlain(
                "[grey]Todavía no tienes pases de abordar: se emiten al hacer check-in.[/]",
                "Todavía no tienes pases de abordar: se emiten al hacer check-in."
            );
            return;
        }

        ShowCheckinReservations("Reservaciones con pase de abordar", withPass);
        await ShowBoardingPassesAsync(PromptListedReservation("ID reservación", withPass));
    }

    private async Task ShowBoardingPassesAsync(int reservationId)
    {
        var rows = await _ctx.Tickets
            .AsNoTracking()
            .Where(t => t.ReservationPassenger!.ReservationFlight!.ReservationId == reservationId && t.Checkin != null)
            .OrderBy(t => t.Id)
            .Select(t => new
            {
                t.Code,
                Passenger = t.ReservationPassenger!.Passenger!.Person!.FirstName
                    + " " + t.ReservationPassenger.Passenger.Person.LastName,
                t.ReservationPassenger.ReservationFlight!.Flight!.FlightCode,
                Origin = t.ReservationPassenger.ReservationFlight.Flight.Route!.OriginAirport!.IataCode,
                Destination = t.ReservationPassenger.ReservationFlight.Flight.Route.DestinationAirport!.IataCode,
                t.ReservationPassenger.ReservationFlight.Flight.DepartureDate,
                t.Checkin!.FlightSeat!.SeatCode,
                t.Checkin.BoardingPassNumber,
                Bags = t.Checkin.Baggages.Select(b => new { b.BaggageType!.Name, b.WeightKg }).ToList()
            })
            .ToListAsync();

        SpectreUi.ModuleHeader("Ticket / Pase de abordar", "Resumen del check-in");
        SpectreUi.ShowTable(
            "Ticket / Boarding pass",
            ["Pasajero", "Ticket", "Vuelo", "Ruta", "Salida (UTC)", "Asiento", "Pase", "Equipaje"],
            rows.Select(t => (IReadOnlyList<string>)
            [
                t.Passenger,
                t.Code ?? "-",
                t.FlightCode ?? "-",
                $"{t.Origin}-{t.Destination}",
                t.DepartureDate.ToString("yyyy-MM-dd HH:mm"),
                t.SeatCode,
                t.BoardingPassNumber ?? "-",
                t.Bags.Count == 0 ? "-" : string.Join(", ", t.Bags.Select(b => $"{b.Name} {b.WeightKg:0.##} kg"))
            ]).ToList()
        );

        var reservation = await _ctx.Reservations.AsNoTracking().FirstAsync(r => r.Id == reservationId);
        if (reservation.DiscountPercentage > 0m)
        {
            SpectreUi.ShowTable(
                "Descuento por fidelización aplicado",
                ["Concepto", "Valor"],
                [
                    ["Precio original", reservation.OriginalTotalValue.ToString("N2")],
                    ["Descuento aplicado", $"-{reservation.OriginalTotalValue - reservation.TotalValue:N2} ({reservation.DiscountPercentage:0}% del primer tiquete)"],
                    ["PRECIO FINAL", reservation.TotalValue.ToString("N2")]
                ]
            );
        }
    }

    private async Task EnsureBillingAddressAsync()
    {
        // La dirección de facturación se guarda en la persona del cliente.
        var person = await _ctx.Clients
            .AsNoTracking()
            .Where(c => c.Id == _clientId)
            .Select(c => new { c.PersonId, c.Person!.AddressId })
            .FirstAsync();
        if (person.AddressId is not null
            && SpectreUi.PromptBool("¿Usar la dirección de facturación guardada?", defaultValue: true))
            return;

        SpectreUi.MarkupLineOrPlain(
            "[grey]Dirección de facturación[/] (0/c/cancelar para salir)",
            "Dirección de facturación (0/c/cancelar para salir)"
        );

        var cities = await _ctx.Set<CityEntity>()
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Name })
            .Take(50)
            .ToListAsync();
        if (cities.Count == 0)
            throw new InvalidOperationException("No hay ciudades (cities) registradas.");

        SpectreUi.ShowTable(
            "Ciudades (top 50)",
            ["Id", "Nombre"],
            cities.Select(c => (IReadOnlyList<string>)[c.Id.ToString(), c.Name ?? "-"]).ToList()
        );
        var cityId = SpectreUi.RetryUntilValid(() =>
        {
            var answer = SpectreUi.PromptRequiredCancelable("Ciudad (nombre o Id)", "0/c/cancelar para salir");
            return cities.FirstOrDefault(c => c.Id.ToString() == answer || SameName(c.Name, answer))?.Id
                ?? throw new InvalidOperationException("Ciudad no reconocida. Usa un nombre o un Id de la tabla.");
        });

        var streetTypes = await _ctx.Set<StreetTypeEntity>()
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.Name })
            .ToListAsync();
        if (streetTypes.Count == 0)
            throw new InvalidOperationException("No hay tipos de vía (street_types).");

        SpectreUi.ShowTable(
            "Tipos de vía",
            ["Id", "Nombre"],
            streetTypes.Select(s => (IReadOnlyList<string>)[s.Id.ToString(), s.Name ?? "-"]).ToList()
        );
        var streetTypeId = SpectreUi.RetryUntilValid(() =>
        {
            var id = SpectreUi.PromptIntRequiredCancelable("Id del tipo de vía", "0/c/cancelar para salir");
            return streetTypes.Any(s => s.Id == id)
                ? id
                : throw new InvalidOperationException("Id de tipo de vía inválido. Usa un Id de la tabla.");
        });

        var address = new AddressEntity
        {
            CityId = cityId,
            StreetTypeId = streetTypeId,
            StreetName = SpectreUi.PromptRequiredCancelable("Nombre de la vía", "Ej: 10A"),
            StreetNumber = SpectreUi.PromptRequiredCancelable("Número", "Ej: 20-30"),
            Complement = SpectreUi.PromptOptionalCancelable("Complemento", "Apto/torre/bloque (opcional)"),
            PostalCode = SpectreUi.PromptOptionalCancelable("Código postal", "opcional")
        };

        _ctx.ChangeTracker.Clear();
        _ctx.Set<AddressEntity>().Add(address);
        await _ctx.SaveChangesAsync();
        await _ctx.Persons
            .Where(p => p.Id == person.PersonId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AddressId, address.Id));
    }

    /// <summary>Compara sin mayúsculas ni tildes: «bogota» es Bogotá.</summary>
    private static bool SameName(string? a, string b) =>
        CultureInfo.InvariantCulture.CompareInfo.Compare(
            a?.Trim(),
            b.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace
        ) == 0;
}
