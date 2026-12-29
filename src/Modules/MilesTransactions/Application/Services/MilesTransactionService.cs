using Microsoft.EntityFrameworkCore;
using System.Linq;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Application.DTOs;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain.Aggregate;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain.Enum;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain.Repositories;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Clients.Domain.ValueObjet;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Reservations.Domain.ValueObjet;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Application.Services;

public sealed class MilesTransactionService : IMilesTransactionService
{
    private readonly IMilesTransactionRepository _repository;
    private readonly AppDbContext _context;

    public MilesTransactionService(IMilesTransactionRepository repository, AppDbContext context)
    {
        _repository = repository;
        _context = context;
    }

    public async Task<bool> ClientExistsAsync(int clientId, CancellationToken cancellationToken = default)
    {
        return await _context.Clients.AnyAsync(c => c.Id == clientId, cancellationToken);
    }

    public async Task AccumulateMilesAsync(int clientId, int? reservationId, decimal milesAmount, CancellationToken cancellationToken = default)
    {
        var transaction = MilesTransaction.CreateAccumulation(
            ClientId.Create(clientId),
            reservationId is { } id ? ReservationId.Create(id) : null,
            milesAmount
        );

        await _repository.AddAsync(transaction, cancellationToken);
    }

    public Task RedeemMilesAsync(int clientId, int? reservationId, decimal milesAmount, CancellationToken cancellationToken = default) =>
        _context.InTransactionAsync(async () =>
        {
            // El saldo es la suma de los movimientos: sin bloquear al cliente, dos canjes a la vez
            // verían el mismo saldo y lo gastarían dos veces.
            _ = await _context.LockClientAsync(clientId, cancellationToken)
                ?? throw new InvalidOperationException("Ese cliente no existe.");

            var currentBalance = await GetClientBalanceAsync(clientId, cancellationToken);
            if (currentBalance < milesAmount)
            {
                throw new InvalidOperationException("Saldo de millas insuficiente para redimir.");
            }

            var transaction = MilesTransaction.CreateRedemption(
                ClientId.Create(clientId),
                reservationId is { } id ? ReservationId.Create(id) : null,
                milesAmount
            );

            await _repository.AddAsync(transaction, cancellationToken);
        }, cancellationToken);

    public async Task RevertMilesForReservationAsync(int reservationId, bool returnRedeemed, CancellationToken cancellationToken = default)
    {
        // Se anula el neto de cada tipo: repetir la operación no encuentra nada que devolver.
        var movements = await _context.MilesTransactions
            .AsNoTracking()
            .Where(t => t.ReservationId == reservationId)
            .GroupBy(t => new { t.ClientId, t.TransactionType })
            .Select(g => new { g.Key.ClientId, g.Key.TransactionType, Net = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);

        foreach (var movement in movements.Where(m => m.Net != 0m))
        {
            if (movement.TransactionType == TransactionType.Redemption && !returnRedeemed)
                continue;

            await _repository.AddAsync(
                MilesTransaction.CreateReversal(
                    ClientId.Create(movement.ClientId),
                    ReservationId.Create(reservationId),
                    movement.TransactionType,
                    movement.Net
                ),
                cancellationToken
            );
        }
    }

    public async Task<decimal> GetClientBalanceAsync(int clientId, CancellationToken cancellationToken = default)
    {
        // Calcular el saldo como la suma de todas las transacciones (acumulación +, redención -)
        return await _context.MilesTransactions
            .Where(t => t.ClientId == clientId)
            .SumAsync(t => t.Amount, cancellationToken);
    }

    // --- Reportes Analíticos con LINQ Nivel 4 ---

    public async Task<List<ClientMilesDTO>> GetTopAccumulatorsAsync(CancellationToken cancellationToken = default)
    {
        return await _context.MilesTransactions
            .AsNoTracking()
            .Where(t => t.TransactionType == TransactionType.Accumulation)
            .GroupBy(t => new { t.ClientId, FirstName = t.Client!.Person!.FirstName, LastName = t.Client.Person.LastName })
            .Select(g => new ClientMilesDTO
            {
                ClientId = g.Key.ClientId,
                ClientName = $"{g.Key.FirstName} {g.Key.LastName}",
                TotalAccumulated = g.Sum(t => t.Amount)
            })
            .Where(c => c.TotalAccumulated > 0)
            .OrderByDescending(c => c.TotalAccumulated)
            .Take(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ClientRedemptionDTO>> GetTopRedeemersAsync(CancellationToken cancellationToken = default)
    {
        return await _context.MilesTransactions
            .AsNoTracking()
            .Where(t => t.TransactionType == TransactionType.Redemption)
            .GroupBy(t => new { t.ClientId, FirstName = t.Client!.Person!.FirstName, LastName = t.Client.Person.LastName })
            .Select(g => new ClientRedemptionDTO
            {
                ClientId = g.Key.ClientId,
                ClientName = $"{g.Key.FirstName} {g.Key.LastName}",
                TotalRedeemed = -g.Sum(t => t.Amount)
            })
            .Where(c => c.TotalRedeemed > 0)
            .OrderByDescending(c => c.TotalRedeemed)
            .Take(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<AirlineLoyaltyDTO>> GetTopAirlinesByLoyaltyAsync(CancellationToken cancellationToken = default)
    {
        return await _context.MilesTransactions
            .AsNoTracking()
            .Where(t => t.TransactionType == TransactionType.Accumulation && t.ReservationId != null)
            .SelectMany(t => t.Reservation!.ReservationFlights, (t, rf) => new { t.Amount, rf.Flight!.AirlineId, rf.Flight.Airline!.Name })
            .GroupBy(x => new { x.AirlineId, x.Name })
            .Select(g => new AirlineLoyaltyDTO
            {
                AirlineId = g.Key.AirlineId,
                AirlineName = g.Key.Name ?? "(sin nombre)",
                TotalMilesGranted = g.Sum(x => x.Amount)
            })
            .Where(x => x.TotalMilesGranted > 0)
            .OrderByDescending(x => x.TotalMilesGranted)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<RouteMilesDTO>> GetTopRoutesByMilesAsync(CancellationToken cancellationToken = default)
    {
        return await _context.MilesTransactions
            .AsNoTracking()
            .Where(t => t.TransactionType == TransactionType.Accumulation && t.ReservationId != null)
            .SelectMany(t => t.Reservation!.ReservationFlights, (t, rf) => new {
                t.Amount,
                Origin      = rf.Flight!.Route!.OriginAirport!.Name,
                Destination = rf.Flight.Route.DestinationAirport!.Name
            })
            .GroupBy(x => new { x.Origin, x.Destination })
            .Select(g => new RouteMilesDTO
            {
                Origin = g.Key.Origin,
                Destination = g.Key.Destination,
                TotalMiles = g.Sum(x => x.Amount)
            })
            .Where(x => x.TotalMiles > 0)
            .OrderByDescending(x => x.TotalMiles)
            .Take(5)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<FrequentFlyerDTO>> GetFrequentFlyersRankingAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Clients
            .AsNoTracking()
            .Select(c => new FrequentFlyerDTO
            {
                ClientId = c.Id,
                ClientName = $"{c.Person!.FirstName} {c.Person.LastName}",
                // Contar reservaciones confirmadas (Status Id = 2) que asimilamos como viaje completado en este sistema
                CompletedFlights = c.Reservations.Count(r => r.ReservationStatusId == 2),
                CurrentBalance = c.MilesTransactions.Sum(t => t.Amount)
            })
            .Where(c => c.CompletedFlights > 0)
            .OrderByDescending(c => c.CompletedFlights)
            .ThenByDescending(c => c.CurrentBalance)
            .ToListAsync(cancellationToken);
    }
}
