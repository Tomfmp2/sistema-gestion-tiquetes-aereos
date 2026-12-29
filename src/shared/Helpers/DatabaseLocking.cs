using System.Data;
using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Clients.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Flights.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

/// <summary>
/// Transacciones y bloqueos de fila para lo que no admite dos personas a la vez: cupos y millas.
/// Los bloqueos se piden siempre en el mismo orden (reservación, vuelo, cliente) para que dos operaciones
/// no se queden esperándose una a la otra.
/// </summary>
public static class DatabaseLocking
{
    /// <summary>Ejecuta <paramref name="work"/> completo o nada. Si ya hay una transacción abierta, se suma a ella.</summary>
    public static async Task<T> InTransactionAsync<T>(
        this AppDbContext context,
        Func<Task<T>> work,
        CancellationToken cancellationToken = default
    )
    {
        if (context.Database.CurrentTransaction is not null)
            return await work();

        return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // El contexto dura lo mismo que el programa: sin limpiarlo se decidiría con datos leídos hace rato,
            // y un reintento arrastraría los cambios del intento anterior.
            context.ChangeTracker.Clear();

            // READ COMMITTED: tras esperar un bloqueo se lee lo último confirmado, no una foto de antes de esperar.
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken
            );
            var result = await work();
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    public static Task InTransactionAsync(
        this AppDbContext context,
        Func<Task> work,
        CancellationToken cancellationToken = default
    ) =>
        context.InTransactionAsync(
            async () =>
            {
                await work();
                return true;
            },
            cancellationToken
        );

    // ToList antes de elegir la fila: si EF compone sobre la consulta, el FOR UPDATE queda dentro de una subconsulta.

    public static async Task<ReservationEntity?> LockReservationAsync(
        this AppDbContext context,
        int id,
        CancellationToken cancellationToken = default
    ) =>
        (await context.Reservations
            .FromSql($"SELECT * FROM bookings WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public static async Task<FlightEntity?> LockFlightAsync(
        this AppDbContext context,
        int id,
        CancellationToken cancellationToken = default
    ) =>
        (await context.Flights
            .FromSql($"SELECT * FROM flights WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public static async Task<ClientEntity?> LockClientAsync(
        this AppDbContext context,
        int id,
        CancellationToken cancellationToken = default
    ) =>
        (await context.Clients
            .FromSql($"SELECT * FROM clients WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();
}
