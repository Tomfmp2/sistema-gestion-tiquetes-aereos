using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Permissions.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.RolePermissions.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.SystemRoles.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Domain.ValueObjet;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Seed;

/// <summary>Cuenta de administración inicial.</summary>
public static class RootUserSeed
{
    public const string Username = "ROOT";

    // Sin 0/O ni 1/l/I: la contraseña se copia a mano desde la terminal.
    private const string ReadableCharacters = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int GeneratedPasswordLength = 14;

    private static readonly (string Name, string Description)[] BasePermissions =
    [
        ("reservations.manage", "Gestionar reservas"),
        ("flights.manage", "Gestionar vuelos"),
        ("catalogs.manage", "Gestionar catálogos del sistema"),
        ("fares.manage", "Gestionar tarifas"),
        ("payments.manage", "Gestionar pagos"),
        ("tickets.manage", "Gestionar tickets"),
        ("checkins.manage", "Gestionar check-ins"),
        ("invoices.manage", "Gestionar facturas"),
        ("security.manage", "Gestionar roles/permisos"),
        ("airport.agent", "Operación aeroportuaria (agente)"),
        ("reports.view", "Consultar reportes")
    ];

    /// <summary>
    /// Crea ROOT solo si no existe: una vez creado, su contraseña la decide quien lo usa.
    /// Devuelve la contraseña inicial, o <c>null</c> si la cuenta ya estaba.
    /// </summary>
    public static async Task<string?> EnsureAsync(
        AppDbContext context,
        string? configuredPassword,
        CancellationToken cancellationToken = default
    )
    {
        var role = await EnsureAdministratorRoleAsync(context, cancellationToken);
        if (await FindAsync(context, cancellationToken) is not null)
            return null;

        var password = PasswordOrGenerated(configuredPassword);
        var now = DateTime.UtcNow;
        context.Users.Add(new UserEntity
        {
            Username = Username,
            PasswordHash = UserPasswordHash.FromPassword(password).Value,
            SystemRoleId = role.Id,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        await context.SaveChangesAsync(cancellationToken);
        return password;
    }

    /// <summary>Para quien perdió el acceso: nueva contraseña y cuenta activa otra vez.</summary>
    public static async Task<string> ResetPasswordAsync(
        AppDbContext context,
        string? configuredPassword,
        CancellationToken cancellationToken = default
    )
    {
        var root = await FindAsync(context, cancellationToken)
            ?? throw new InvalidOperationException("La cuenta ROOT no existe.");

        var password = PasswordOrGenerated(configuredPassword);
        root.PasswordHash = UserPasswordHash.FromPassword(password).Value;
        root.IsActive = true;
        root.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);
        return password;
    }

    private static string PasswordOrGenerated(string? configured) =>
        string.IsNullOrWhiteSpace(configured)
            ? RandomNumberGenerator.GetString(ReadableCharacters, GeneratedPasswordLength)
            : configured;

    private static Task<UserEntity?> FindAsync(AppDbContext context, CancellationToken cancellationToken) =>
        context.Users.FirstOrDefaultAsync(u => u.Username != null && u.Username.ToUpper() == Username, cancellationToken);

    private static async Task<SystemRoleEntity> EnsureAdministratorRoleAsync(
        AppDbContext context,
        CancellationToken cancellationToken
    )
    {
        // Preferimos el rol «canónico» del catálogo (Id=1), pero hay bases que aún lo llaman "admin" o "root".
        string[] knownNames = ["administrador", "admin", "root"];
        var role = await context.SystemRoles.FirstOrDefaultAsync(r => r.Id == 1, cancellationToken)
            ?? await context.SystemRoles.OrderBy(r => r.Id)
                .FirstOrDefaultAsync(r => r.Name != null && knownNames.Contains(r.Name.ToLower()), cancellationToken);

        if (role is null)
        {
            role = new SystemRoleEntity { Name = "Administrador", Description = "Acceso completo al sistema" };
            context.SystemRoles.Add(role);
            await context.SaveChangesAsync(cancellationToken);
        }

        foreach (var (name, description) in BasePermissions)
        {
            var permission = await context.Set<PermissionEntity>()
                .FirstOrDefaultAsync(p => p.Name == name, cancellationToken);
            if (permission is null)
            {
                permission = new PermissionEntity { Name = name, Description = description };
                context.Set<PermissionEntity>().Add(permission);
                await context.SaveChangesAsync(cancellationToken);
            }

            var linked = await context.Set<RolePermissionEntity>()
                .AnyAsync(rp => rp.RoleId == role.Id && rp.PermissionId == permission.Id, cancellationToken);
            if (!linked)
                context.Set<RolePermissionEntity>().Add(new RolePermissionEntity { RoleId = role.Id, PermissionId = permission.Id });
        }

        await context.SaveChangesAsync(cancellationToken);
        return role;
    }
}
