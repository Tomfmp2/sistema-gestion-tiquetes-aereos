namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.MilesTransactions.Domain;

/// <summary>Tramo de canje: cuántas millas cuesta y qué descuento da sobre el primer tiquete de la reservación.</summary>
public sealed class MilesDiscountTier
{
    public static readonly IReadOnlyList<MilesDiscountTier> All =
    [
        new(25_000m, 10m, "10% de descuento"),
        new(80_000m, 25m, "25% de descuento"),
        new(150_000m, 50m, "50% de descuento"),
        new(500_000m, 100m, "Vuelo GRATIS (100%)")
    ];

    public decimal Miles { get; }
    public decimal Percentage { get; }
    public string Label { get; }

    // Privado: un descuento solo puede salir de la lista, no de lo que mande una pantalla.
    private MilesDiscountTier(decimal miles, decimal percentage, string label)
    {
        Miles = miles;
        Percentage = percentage;
        Label = label;
    }

    public decimal DiscountOn(decimal price) => Math.Round(price * Percentage / 100m, 2);
}
