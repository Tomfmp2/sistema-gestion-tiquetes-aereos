using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Infrastructure.Seed;

/// <summary>
/// Las primeras versiones guardaban la contraseña tal cual. Al arrancar se reemplaza por su hash, de modo que
/// no quede ninguna legible en la base; cada persona sigue entrando con la suya.
/// </summary>
public static class LegacyPasswords
{
    public static async Task<int> HashPlainTextAsync(AppDbContext context, CancellationToken cancellationToken = default)
    {
        var stored = await context.Users
            .Where(u => u.PasswordHash != null)
            .Select(u => new { u.Id, Password = u.PasswordHash! })
            .ToListAsync(cancellationToken);
        var readable = stored.Where(u => PasswordHasher.IsPlainText(u.Password)).ToList();

        foreach (var user in readable)
        {
            var hash = PasswordHasher.Hash(user.Password);
            await context.Users
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash), cancellationToken);
        }

        return readable.Count;
    }
}
