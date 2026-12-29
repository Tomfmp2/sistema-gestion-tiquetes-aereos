using sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Domain.ValueObjet;

public sealed class UserPasswordHash
{
    public const int MinimumPasswordLength = 8;

    public string Value { get; }

    public UserPasswordHash(string value) => Value = value;

    /// <summary>A partir de la contraseña que escribió la persona: exige un largo mínimo y conserva solo el hash.</summary>
    public static UserPasswordHash FromPassword(string password)
    {
        if (password.Trim().Length < MinimumPasswordLength)
        {
            throw new ArgumentException($"La contraseña debe tener al menos {MinimumPasswordLength} caracteres.");
        }

        return new UserPasswordHash(PasswordHasher.Hash(password));
    }

    /// <summary>A partir de lo que ya está guardado en la base.</summary>
    public static UserPasswordHash Create(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("El hash de contraseña no puede estar vacío.");
        }

        var t = value.Trim();
        if (t.Length > 255)
        {
            throw new ArgumentException("Máximo 255 caracteres.");
        }

        return new UserPasswordHash(t);
    }
}
