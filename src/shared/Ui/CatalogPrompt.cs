using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;

public sealed record CatalogOption(int Id, string? Name);

/// <summary>Pide un Id mostrando primero las opciones: varios catálogos no tienen un menú donde consultarlas.</summary>
public static class CatalogPrompt
{
    public static async Task<int> AskIdAsync(string title, IQueryable<CatalogOption> options)
    {
        var available = (await options.ToListAsync()).OrderBy(o => o.Id).ToList();
        if (available.Count == 0)
            throw new InvalidOperationException($"{title}: no hay ninguna opción para elegir.");

        SpectreUi.ShowTable(
            title,
            ["Id", "Nombre"],
            available.Select(o => (IReadOnlyList<string>)[o.Id.ToString(), o.Name ?? "-"]).ToList()
        );

        return SpectreUi.RetryUntilValid(() =>
        {
            var id = SpectreUi.PromptIntRequiredCancelable("Id", "0/c/cancelar para salir", min: 1);
            return available.Any(o => o.Id == id)
                ? id
                : throw new InvalidOperationException("Usa un Id de la tabla.");
        });
    }
}
