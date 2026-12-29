using Microsoft.EntityFrameworkCore;
using sistema_gestor_de_tiquetes_aereos.Src.Modules.DocumentTypes.Infrastructure.Entity;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Context;
using sistema_gestor_de_tiquetes_aereos.Src.Shared.Helpers;

namespace sistema_gestor_de_tiquetes_aereos.Src.Shared.Ui;

/// <summary>Pregunta el tipo de documento por su código (CC, PAS…) hasta que sea uno del catálogo.</summary>
public static class DocumentTypePrompt
{
    public static async Task<(int Id, string Code)> AskAsync(
        AppDbContext context,
        CancellationToken cancellationToken = default
    )
    {
        var types = await context.Set<DocumentTypeEntity>()
            .AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.Name, t.Code })
            .ToListAsync(cancellationToken);

        if (types.Count == 0)
            throw new InvalidOperationException("No hay tipos de documento (document_types).");

        SpectreUi.ShowTable(
            "Tipos de documento",
            ["Código", "Nombre"],
            types.Select(t => (IReadOnlyList<string>)[t.Code ?? "-", t.Name ?? "-"]).ToList()
        );

        return SpectreUi.RetryUntilValid(() =>
        {
            var answer = SpectreUi.PromptRequiredCancelable("Código (p.ej. CC/PAS)", "0/c/cancelar para salir");
            var match = types.FirstOrDefault(t => string.Equals(t.Code, answer, StringComparison.OrdinalIgnoreCase))
                ?? types.FirstOrDefault(t => string.Equals(t.Name, answer, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Código no reconocido. Usa uno de la tabla (por ejemplo CC o PAS).");
            return (match.Id, match.Code ?? "-");
        });
    }
}
