using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.ReservationStatuses.Domain;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;
using Tiquetes.Tests.Support;

namespace Tiquetes.Tests;

[Collection(MySqlCollection.Name)]
public sealed class ConsoleTests(MySqlFixture fixture)
{
    private const int AgentRoleId = 2;
    private const int ClientRoleId = 3;
    private const string UserPassword = "clave-de-prueba";

    [Fact]
    public async Task Un_cliente_canjea_millas_hace_check_in_y_cancela()
    {
        await using var db = fixture.CreateContext();
        var flight = await db.Flights.AsNoTracking().OrderBy(f => f.Id).FirstAsync(f => f.FlightCode!.StartsWith("AV777-"));
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);

        await program.SignInAsync("luisa.herrera", "12345");
        await program.ChooseAsync("Mis Millas");
        await program.ChooseAsync("Redimir mis millas");
        await program.ChooseAsync("10% de descuento");
        await program.AnswerAsync("ID vuelo a reservar", flight.Id.ToString());
        await program.AnswerAsync("Cantidad de pasajeros", "1");
        await program.AnswerAsync("Expira en", "");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "XX");
        await program.AnswerAsync("Código no reconocido", "");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "cc");
        await program.AnswerAsync("Id del tipo de pasajero", "");
        await program.AnswerAsync("Id de cabina del tiquete", "3");
        await program.AnswerAsync("Nombre", "Luisa");
        await program.AnswerAsync("Apellido", "Herrera");
        await program.AnswerAsync("número", "CC-CONSOLA-1");
        await program.ChooseAsync("Confirmar y guardar");
        await program.AnswerAsync("Ciudad (nombre o Id)", "bogota"); // Sin tilde ni mayúscula también es Bogotá.
        await program.AnswerAsync("Id del tipo de vía", "1");
        await program.AnswerAsync("Nombre de la vía", "10A");
        await program.AnswerAsync("Número", "20-30");
        await program.AnswerAsync("Complemento", "");
        await program.AnswerAsync("Código postal", "");

        var receipt = await program.ReadUntilAsync("ATENCIÓN");
        Assert.Contains("RESERVACIÓN CON DESCUENTO", receipt);
        Assert.Contains("288.000,00", receipt); // Ejecutiva Bogotá–Medellín, 320.000 menos el 10 %.
        await program.AnswerAsync("Pulse una tecla", "");
        await program.ReadUntilAsync("Saldo de millas actualizado: 19.650 millas");
        await program.AnswerAsync("Pulse una tecla", "");

        var reservation = await db.Reservations.AsNoTracking().OrderByDescending(r => r.Id).FirstAsync();
        await program.ChooseAsync("Volver");
        await program.ChooseAsync("Reservaciones");
        await program.ChooseAsync("Check-in");
        await program.AnswerAsync("ID reservación a hacer check-in", reservation.Id.ToString());
        await program.AnswerAsync("Piezas de equipaje de Luisa Herrera", "1");
        await program.AnswerAsync("Tipo equipaje", "3");
        await program.AnswerAsync("Peso en kg", "18.5");
        var pass = await program.ReadUntilAsync("Check-in realizado.");
        Assert.Contains("21A", pass); // Primera silla de ejecutiva en ese avión.
        Assert.Contains("Bodega estándar 18,5 kg", pass);
        await program.AnswerAsync("Pulse una tecla", "");

        await program.ChooseAsync("Cancelar (por ID)");
        await program.AnswerAsync("ID reservación", reservation.Id.ToString());
        await program.AnswerAsync("¿Cancelar la reservación", "s");
        await program.ReadUntilAsync($"Reservación {reservation.Id} cancelada.");
        await program.AnswerAsync("Pulse una tecla", "");
        await program.ChooseAsync("Volver");
        await program.ChooseAsync("Mis Millas");
        await program.ChooseAsync("Ver mi saldo");
        await program.ReadUntilAsync("Tu saldo actual es: 42.500 millas");
        await program.AnswerAsync("Pulse una tecla", "");
        await program.ChooseAsync("Volver");
        await program.ChooseAsync("Salir");

        Assert.Equal(0, await program.WaitForExitAsync());
        Assert.Equal(
            ReservationStatusIds.Cancelled,
            await db.Reservations.Where(r => r.Id == reservation.Id).Select(r => r.ReservationStatusId).SingleAsync()
        );
    }

    [Fact]
    public async Task Root_programa_un_vuelo_y_queda_a_la_venta()
    {
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);
        var departure = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd HH:mm");

        await program.SignInAsync("ROOT", ConsoleProgram.RootPassword);
        await program.ChooseAsync("Administración aeroportuaria");
        await program.ChooseAsync("Vuelos");
        await program.ChooseAsync("Crear vuelo");
        await program.AnswerAsync("Código de vuelo", "ROOT1");
        await program.AnswerAsync("AirlineId", "1");
        await program.AnswerAsync("RouteId", "1");
        await program.AnswerAsync("AircraftId", "7");
        await program.ReadUntilAsync("Capacidad según las cabinas del avión: 130 asientos.");
        await program.AnswerAsync("Salida (UTC)", departure);
        await program.AnswerAsync("Llegada estimada (UTC)", departure);
        await program.AnswerAsync("FlightStatusId", "1");
        await program.ReadUntilAsync("Vuelo creado");

        await using var scenario = new Scenario(fixture.ConnectionString);
        var flight = await scenario.Db.Flights.AsNoTracking().SingleAsync(f => f.FlightCode == "ROOT1");
        Assert.Equal(130, flight.AvailableSeats);
        var receipt = await scenario.Bookings.BookAsync(Scenario.Request(await scenario.AddClientAsync(), flight.Id));
        Assert.Equal(180_000m, receipt.Total);
    }

    [Fact]
    public async Task Un_agente_reserva_cobra_y_hace_el_check_in_de_un_cliente_nuevo()
    {
        await using var db = fixture.CreateContext();
        await AddUserAsync(db, "agente", AgentRoleId);
        var flight = await db.Flights.AsNoTracking().OrderBy(f => f.Id).FirstAsync(f => f.FlightCode!.StartsWith("AV101-"));
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);

        await program.SignInAsync("agente", UserPassword);
        await program.ChooseAsync("Atención al cliente");
        await program.ChooseAsync("Reservaciones (para clientes)");
        await program.ChooseAsync("Crear reservación para cliente");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "CC");
        await program.AnswerAsync("Número de documento", "CC-AGENTE-1");
        await program.AnswerAsync("Nombre", "Rosa");
        await program.AnswerAsync("Apellido", "Nueva");
        await program.AnswerAsync("ID vuelo a reservar", flight.Id.ToString());
        await program.AnswerAsync("Cantidad de pasajeros", "1");
        await program.AnswerAsync("Expira en", "60");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "CC");
        await program.AnswerAsync("Id del tipo de pasajero", "");
        await program.AnswerAsync("Nombre", "Rosa");
        await program.AnswerAsync("Apellido", "Nueva");
        await program.AnswerAsync("número", "CC-AGENTE-1");
        await program.ChooseAsync("Confirmar y guardar");
        await program.AnswerAsync("Ciudad (nombre o Id)", "1");
        await program.AnswerAsync("Id del tipo de vía", "1");
        await program.AnswerAsync("Nombre de la vía", "10A");
        await program.AnswerAsync("Número", "20-30");
        await program.AnswerAsync("Complemento", "");
        await program.AnswerAsync("Código postal", "");
        await program.ReadUntilAsync("RESERVACIÓN CREADA EXITOSAMENTE");

        var reservation = await db.Reservations.AsNoTracking()
            .SingleAsync(r => r.Client!.Person!.DocumentNumber == "CC-AGENTE-1");
        Assert.Equal(180_000m, reservation.TotalValue);
        await program.AnswerAsync("Pulse una tecla", "");
        await program.ChooseAsync("Confirmar reservación");
        await program.AnswerAsync("ID reservación", reservation.Id.ToString());
        await program.ReadUntilAsync("Reservación confirmada.");
        await program.AnswerAsync("Pulse una tecla", "");

        await program.ChooseAsync("Check-in de un cliente");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "CC");
        await program.AnswerAsync("Número de documento", "CC-AGENTE-1");
        await program.AnswerAsync("ID reservación a hacer check-in", reservation.Id.ToString());
        await program.AnswerAsync("Piezas de equipaje de Rosa Nueva", "");
        await program.ReadUntilAsync("Check-in realizado.");
        await program.AnswerAsync("Pulse una tecla", "");
        await program.ChooseAsync("Volver");

        await program.ChooseAsync("Pagos");
        await program.ChooseAsync("Registrar pago");
        await program.AnswerAsync("ReservationId", reservation.Id.ToString());
        await program.AnswerAsync("Monto", "180.000");
        await program.AnswerAsync("Fecha pago (UTC)", "2026-01-15 10:30");
        await program.ReadUntilAsync("Aprobado");
        await program.AnswerAsync("Id", "99"); // No está en la tabla: vuelve a preguntar.
        await program.AnswerAsync("Usa un Id de la tabla.", "2");
        await program.ReadUntilAsync("Medio de pago");
        await program.AnswerAsync("Id (0/c/cancelar", "1");
        await program.ReadUntilAsync("Pago creado");

        var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.ReservationId == reservation.Id);
        Assert.Equal(180_000m, payment.Amount);
        Assert.Equal(2, payment.PaymentStatusId);
    }

    [Fact]
    public async Task Quien_se_registra_puede_entrar_aunque_se_equivoque_al_escribir()
    {
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);

        await program.AnswerAsync("Elige una opción", "3");
        await program.AnswerAsync("Opción no válida", "2");
        await program.AnswerAsync("Username", "nuevo.cliente");
        await program.AnswerAsync("Contraseña (mínimo 8", "corta");
        await program.AnswerAsync("al menos 8 caracteres", "clave-segura");
        await program.AnswerAsync("Repite la contraseña", "clave-distinta");
        await program.AnswerAsync("no coinciden", "clave-segura");
        await program.AnswerAsync("Repite la contraseña", "clave-segura");
        await program.AnswerAsync("Nombre", "Nuevo");
        await program.AnswerAsync("Apellido", "Cliente");
        await program.AnswerAsync("Código (p.ej. CC/PAS)", "CC");
        await program.AnswerAsync("Número de documento", "CC-REGISTRO-1");
        await program.AnswerAsync("registrar email", "s");
        await program.AnswerAsync("Email principal", "sin-arroba");
        await program.AnswerAsync("Email principal", "nuevo@ejemplo.com");
        await program.AnswerAsync("otro email", "n");
        await program.AnswerAsync("registrar teléfono", "s");
        await program.AnswerAsync("Código país", "+57");
        await program.AnswerAsync("Teléfono principal", "3000000000");
        await program.AnswerAsync("otro teléfono", "n");
        await program.AnswerAsync("Registro completado", "");

        await program.SignInAsync("nuevo.cliente", "clave-segura");
        await program.ChooseAsync("Mis Millas");
        await program.ChooseAsync("Ver mi saldo");
        await program.ReadUntilAsync("Tu saldo actual es: 0 millas");
    }

    [Fact]
    public async Task Un_usuario_sin_ficha_de_cliente_no_llega_a_los_ajustes_de_millas()
    {
        await using var db = fixture.CreateContext();
        await AddUserAsync(db, "sin.ficha", ClientRoleId);
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);

        await program.SignInAsync("sin.ficha", UserPassword);

        var menu = await program.ReadUntilAsync("Elige una opción:");
        Assert.Contains("no está asociado a un cliente", menu);
        Assert.DoesNotContain("Millas", menu);
    }

    [Fact]
    public async Task Si_se_cierra_la_entrada_el_programa_termina()
    {
        await using var program = ConsoleProgram.Start(fixture.ConnectionString);

        await program.ReadUntilAsync("Elige una opción");
        program.CloseInput();

        await program.ReadUntilAsync("Se cerró la entrada.");
        Assert.Equal(0, await program.WaitForExitAsync());
    }

    private static async Task AddUserAsync(AppDbContext db, string username, int roleId)
    {
        db.Users.Add(new UserEntity
        {
            Username = username,
            PasswordHash = PasswordHasher.Hash(UserPassword),
            SystemRoleId = roleId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }
}
