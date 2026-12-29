using System.Security.Cryptography;
using System.Text;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.Users.Domain.ValueObjet;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Security;

namespace Tiquetes.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void Dos_personas_con_la_misma_clave_no_guardan_lo_mismo()
    {
        var first = PasswordHasher.Hash("avion-2027");
        var second = PasswordHasher.Hash("avion-2027");

        Assert.NotEqual(first, second);
        Assert.Equal(PasswordCheck.Correct, PasswordHasher.Check("avion-2027", first));
        Assert.Equal(PasswordCheck.Correct, PasswordHasher.Check("avion-2027", second));
        Assert.Equal(PasswordCheck.Wrong, PasswordHasher.Check("Avion-2027", first));
    }

    [Fact]
    public void Un_sha256_sin_sal_todavia_entra_pero_se_marca_para_reemplazarlo()
    {
        var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("avion-2027")));

        Assert.Equal(PasswordCheck.CorrectButOutdated, PasswordHasher.Check("avion-2027", legacy));
        Assert.Equal(PasswordCheck.Wrong, PasswordHasher.Check("otra", legacy));
        Assert.False(PasswordHasher.IsPlainText(legacy));
    }

    [Fact]
    public void Con_menos_iteraciones_tambien_se_marca_para_reemplazarlo()
    {
        var salt = new byte[16];
        var key = Rfc2898DeriveBytes.Pbkdf2("avion-2027", salt, 1_000, HashAlgorithmName.SHA256, 32);
        var weak = $"pbkdf2-sha256$1000${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";

        Assert.Equal(PasswordCheck.CorrectButOutdated, PasswordHasher.Check("avion-2027", weak));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("")]
    [InlineData("pbkdf2-sha256$x$y$z")]
    public void Un_valor_que_no_es_un_hash_nunca_abre_la_cuenta(string stored)
    {
        Assert.Equal(PasswordCheck.Wrong, PasswordHasher.Check(stored, stored));
    }

    [Fact]
    public void Una_clave_nueva_necesita_ocho_caracteres()
    {
        Assert.Throws<ArgumentException>(() => UserPasswordHash.FromPassword("1234567"));
        Assert.True(PasswordHasher.Check("12345678", UserPasswordHash.FromPassword("12345678").Value) == PasswordCheck.Correct);
    }
}
