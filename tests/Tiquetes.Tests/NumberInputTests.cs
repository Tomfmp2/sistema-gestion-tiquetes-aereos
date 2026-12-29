using System.Globalization;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace Tiquetes.Tests;

public sealed class NumberInputTests
{
    [Theory]
    [InlineData("180000", "180000")]
    [InlineData("180.000", "180000")]
    [InlineData("180,000", "180000")]
    [InlineData("1.500.000", "1500000")]
    [InlineData("180000.50", "180000.50")]
    [InlineData("180.000,50", "180000.50")]
    [InlineData("180,000.50", "180000.50")]
    [InlineData("18.5", "18.5")]
    [InlineData("18,5", "18.5")]
    [InlineData("0.125", "0.125")]
    [InlineData("-2,75", "-2.75")]
    public void Lee_puntos_y_comas_como_se_escriben_aqui(string written, string expected)
    {
        Assert.True(NumberInput.TryParse(written, out var value));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("doce")]
    [InlineData("12 kg")]
    [InlineData(".")]
    public void Rechaza_lo_que_no_es_un_numero(string written)
    {
        Assert.False(NumberInput.TryParse(written, out _));
        Assert.Throws<InvalidOperationException>(() => NumberInput.Parse(written));
    }
}
