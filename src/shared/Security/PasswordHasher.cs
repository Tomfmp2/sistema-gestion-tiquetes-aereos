using System.Security.Cryptography;
using System.Text;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;

public enum PasswordCheck
{
    Wrong,
    Correct,

    /// <summary>Correcta, pero guardada con un formato anterior: conviene volver a guardarla.</summary>
    CorrectButOutdated
}

/// <summary>
/// Contraseñas con PBKDF2 y una sal distinta por usuario. Se guardan como
/// <c>pbkdf2-sha256$iteraciones$sal$clave</c>, así se pueden subir las iteraciones sin invalidar las anteriores.
/// </summary>
public static class PasswordHasher
{
    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 600_000; // Mínimo que recomienda OWASP para PBKDF2 con SHA-256.
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const int Sha256HexLength = 64;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var key = Derive(password, salt, Iterations);
        return string.Join('$', Scheme, Iterations, Convert.ToBase64String(salt), Convert.ToBase64String(key));
    }

    public static PasswordCheck Check(string password, string stored)
    {
        if (IsLegacySha256(stored))
        {
            var legacy = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            return CryptographicOperations.FixedTimeEquals(legacy, Convert.FromHexString(stored))
                ? PasswordCheck.CorrectButOutdated
                : PasswordCheck.Wrong;
        }

        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out var iterations))
            return PasswordCheck.Wrong;

        var key = Derive(password, Convert.FromBase64String(parts[2]), iterations);
        if (!CryptographicOperations.FixedTimeEquals(key, Convert.FromBase64String(parts[3])))
            return PasswordCheck.Wrong;

        return iterations < Iterations ? PasswordCheck.CorrectButOutdated : PasswordCheck.Correct;
    }

    /// <summary>
    /// Versiones anteriores guardaban la contraseña tal cual. Esas se pueden convertir sin esperar a que la persona entre.
    /// </summary>
    public static bool IsPlainText(string stored) =>
        !stored.StartsWith(Scheme + "$", StringComparison.Ordinal) && !IsLegacySha256(stored);

    private static bool IsLegacySha256(string stored) =>
        stored.Length == Sha256HexLength && stored.All(char.IsAsciiHexDigit);

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
}
