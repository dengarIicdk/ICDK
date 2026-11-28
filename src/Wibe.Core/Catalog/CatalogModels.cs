namespace Wibe.Core.Catalog;

/// <summary>
/// Источник каталога. <c>Kind</c> задаёт разбор ответа:
/// <list type="bullet">
/// <item><c>d2mm</c> — формат Dota 2 Mod Manager: <c>{"modsData":{"&lt;категория&gt;":[{"name","file","preview",…}]}}</c></item>
/// <item><c>own</c> — свой простой список: <c>{"mods":[{"id","name","category","url","sha256","size"}]}</c></item>
/// </list>
/// Список адресов данных и зеркал файлов настраивается в settings.json — чужой каталог не прибит гвоздями.
/// </summary>
public sealed record CatalogSource
{
    public required string Id { get; init; }

    public required string Kind { get; init; }

    /// <summary>Где лежит JSON каталога: первый ответивший выигрывает.</summary>
    public required IReadOnlyList<string> DataUrls { get; init; }

    /// <summary>
    /// Базы для архивов: <c>база + категория + "/" + имя файла</c>. Первая, отдавшая верные байты, выигрывает.
    /// Используется видом <c>d2mm</c>; вид <c>own</c> берёт абсолютный <c>url</c> из строки каталога.
    /// </summary>
    public IReadOnlyList<string> FileBases { get; init; } = Array.Empty<string>();

    /// <summary>Категории, которые не показываем и не ставим (18+ и служебные).</summary>
    public IReadOnlyList<string> SkipCategories { get; init; } = Array.Empty<string>();

    public bool Enabled { get; init; } = true;
}

/// <summary>Один мод каталога. <c>Key</c> = категория/имя, как в D2MM.</summary>
public sealed record CatalogMod(
    string Key,
    string Name,
    string Category,
    string File,
    string? Preview,
    long Date,
    string? Url,
    string? Sha256,
    long Size)
{
    public DateTimeOffset? Added => Date > 0 ? DateTimeOffset.FromUnixTimeSeconds(Date) : null;
}

/// <summary>Разобранный каталог: что показывать в интерфейсе.</summary>
public sealed record CatalogIndex(
    IReadOnlyList<CatalogMod> Mods,
    IReadOnlyList<string> Categories,
    DateTimeOffset FetchedAt,
    bool FromCache,
    string SourceId);

public sealed record CatalogInstallResult(bool Success, string Message, int? Slot = null, IReadOnlyList<string>? Dropped = null);

/// <summary>
/// Категории, которые в D2MM грузятся раньше обычных модов (slot_zones.rs: PRIORITY_CATEGORIES).
/// </summary>
public static class CatalogPriority
{
    private static readonly string[] Priority =
    {
        "trees", "river", "shaders", "herofx", "ranged-attack", "hero-items", "optimization",
    };

    public static bool IsPriority(string category) =>
        Priority.Contains(category.Trim().ToLowerInvariant(), StringComparer.Ordinal);
}
