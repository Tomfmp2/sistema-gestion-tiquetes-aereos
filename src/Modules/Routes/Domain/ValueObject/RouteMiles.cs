using System;

namespace sistema_gestor_de_tiquetes_aereos.Src.Modules.Routes.Domain.ValueObject;

public sealed class RouteMiles
{
    /// <summary>Millas que se sugieren por kilómetro: una escala que permite llegar a los descuentos con pocos vuelos.</summary>
    public const decimal PerKilometer = 10m;

    public decimal Value { get; }

    private RouteMiles(decimal value)
    {
        Value = value;
    }

    public static RouteMiles Create(decimal value)
    {
        if (value < 0)
            throw new ArgumentException("Miles cannot be negative", nameof(value));
        return new RouteMiles(value);
    }

    public static RouteMiles Reconstitute(decimal value)
    {
        return new RouteMiles(value);
    }
}
