using System.Globalization;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

/// <summary>
/// Lee los números como la gente los escribe: 180000, 180.000, 18,5 o 18.5. <c>decimal.Parse</c> ignora los puntos
/// en español, así que un peso de 18.5 se guardaba como 185 y una tarifa de 180000.50 como 18 millones.
/// </summary>
public static class NumberInput
{
    private const int ThousandsGroup = 3;

    public static decimal Parse(string raw) =>
        TryParse(raw, out var value)
            ? value
            : throw new InvalidOperationException($"«{raw}» no es un número válido.");

    public static bool TryParse(string? raw, out decimal value)
    {
        var text = (raw ?? string.Empty).Trim();
        var decimalAt = DecimalSeparatorIndex(text);
        var digits = string.Concat(text.Select((c, i) => c is '.' or ',' ? (i == decimalAt ? "." : "") : c.ToString()));

        return decimal.TryParse(
            digits,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value
        );
    }

    /// <summary>Posición del separador decimal, o -1 si los puntos y comas que hay son de miles.</summary>
    private static int DecimalSeparatorIndex(string text)
    {
        var last = text.LastIndexOfAny(['.', ',']);
        if (last < 0)
            return -1;

        var first = text.IndexOfAny(['.', ',']);
        if (first != last)
            return text[first] == text[last] ? -1 : last; // 1.500.000 son miles; en 1.500,50 manda el último.

        var startsWithZero = text[..last].TrimStart('-') is "0" or "";
        var looksLikeThousands = text.Length - last - 1 == ThousandsGroup && !startsWithZero;
        return looksLikeThousands ? -1 : last;
    }
}
