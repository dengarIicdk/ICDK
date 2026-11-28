using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wibe.Core.Mods;

namespace Wibe.Core.Catalog;

/// <summary>Сеть каталога за интерфейсом: в тестах подменяется без сокетов.</summary>
public interface ICatalogNet
{
    Task<string> GetTextAsync(string url, CancellationToken ct = default);

    /// <summary>Скачать файл, вернуть его размер. Байты идут потоком, не в память целиком.</summary>
    Task<long> DownloadAsync(string url, string path, IProgress<long>? progress = null, CancellationToken ct = default);
}

/// <summary>Обычный HTTP: таймауты, потолок размера, честный User-Agent.</summary>
public sealed class HttpCatalogNet : ICatalogNet
{
    private const long MaxDownloadBytes = 900L * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromMinutes(5),
    };

    public HttpCatalogNet()
    {
        if (!Client.DefaultRequestHeaders.Contains("User-Agent"))
        {
            Client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent", "ICDK/1.4 (+https://github.com/dengarIicdk/ICDK)");
        }
    }

    public async Task<string> GetTextAsync(string url, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
    }

    public async Task<long> DownloadAsync(string url, string path, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var declared = response.Content.Headers.ContentLength;
        if (declared is > MaxDownloadBytes)
        {
            throw new InvalidDataException($"файл больше {MaxDownloadBytes / 1048576} МБ");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        long total = 0;
        await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
        await using (var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        {
            var buffer = new byte[1 << 16];
            int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxDownloadBytes)
                {
                    throw new InvalidDataException($"файл больше {MaxDownloadBytes / 1048576} МБ");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                progress?.Report(total);
            }
        }

        return total;
    }
}

/// <summary>
/// Настройки каталога: <c>%LOCALAPPDATA%\ICDK\Catalog\sources.json</c>. Создаётся с одним источником
/// в формате Dota 2 Mod Manager; свой список (вид <c>own</c>) добавляется рядом, ничего не пересобирая.
/// </summary>
public sealed class CatalogSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public bool IncludeAdult { get; set; }

    public List<CatalogSource> Sources { get; set; } = new();

    public static string DirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICDK", "Catalog");

    public static string FilePath => Path.Combine(DirectoryPath, "sources.json");

    public static string DefaultDataDir => DirectoryPath;

    public static CatalogSettings Defaults() => new()
    {
        IncludeAdult = false,
        Sources = new List<CatalogSource>
        {
            new()
            {
                Id = "d2mm",
                Kind = "d2mm",
                // адреса проверены живым запросом: оба отдают один и тот же опубликованный JSON
                DataUrls = new[]
                {
                    "https://raw.githubusercontent.com/h6rd/Dota2PornFxWeb/main/assets/data/mods.json",
                    "https://cdn.jsdelivr.net/gh/h6rd/Dota2PornFxWeb@main/assets/data/mods.json",
                    "https://huggingface.co/datasets/hrdq/Dota2PornFx/resolve/main/assets/data/mods.json",
                },
                FileBases = new[]
                {
                    "https://huggingface.co/datasets/hrdq/Dota2PornFx/resolve/main/assets/files/",
                    "https://raw.githubusercontent.com/h6rd/Dota2PornFxWeb/main/assets/files/",
                },
                SkipCategories = new[] { "adult", "nsfw", "news", "sites", "guides", "tools" },
            },
        },
    };

    public static CatalogSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var parsed = JsonSerializer.Deserialize<CatalogSettings>(File.ReadAllText(FilePath), Json);
                if (parsed is { Sources.Count: > 0 })
                {
                    return parsed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // битый конфиг не должен ломать страницу: берём умолчания
        }

        var defaults = Defaults();
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(defaults, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return defaults;
    }

    public void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

/// <summary>
/// Клиент каталога: загрузка JSON через зеркала, кэш на диск, поиск и установка мода в библиотеку.
/// Форматы — <c>d2mm</c> (как в Dota 2 Mod Manager) и <c>own</c> (свой список с прямыми ссылками).
/// </summary>
public sealed class CatalogClient
{
    private const long MaxArchiveBytes = 900L * 1024 * 1024;
    private readonly ICatalogNet _net;
    private readonly string _dataDir;
    private CatalogIndex? _index;

    /// <param name="dataDir">
    /// Где кэш и временные загрузки. По умолчанию <c>%LOCALAPPDATA%\ICDK\Catalog</c>;
    /// в тестах — временная папка, чтобы не трогать кэш настоящей установки.
    /// </param>
    public CatalogClient(ICatalogNet? net = null, CatalogSettings? settings = null, string? dataDir = null)
    {
        _net = net ?? new HttpCatalogNet();
        Settings = settings ?? CatalogSettings.Load();
        _dataDir = string.IsNullOrWhiteSpace(dataDir) ? CatalogSettings.DefaultDataDir : dataDir!;
    }

    public CatalogSettings Settings { get; }

    public string DataDirectory => _dataDir;

    private string CachePath => Path.Combine(_dataDir, "catalog-cache.json");

    public CatalogIndex? Current => _index;

    /// <summary>Каталог: свежий из сети, иначе кэш. Сеть упала — отдаём кэш с пометкой.</summary>
    public async Task<CatalogIndex> LoadAsync(bool refresh = false, CancellationToken ct = default)
    {
        if (_index is not null && !refresh)
        {
            return _index;
        }

        if (!refresh && await TryCacheAsync(ct).ConfigureAwait(false) is { } cached)
        {
            _index = cached;
            return cached;
        }

        var errors = new List<string>();
        foreach (var source in Settings.Sources.Where(s => s.Enabled))
        {
            foreach (var url in source.DataUrls)
            {
                try
                {
                    var text = await _net.GetTextAsync(url, ct).ConfigureAwait(false);
                    var index = Parse(text, source, DateTimeOffset.UtcNow);
                    if (index.Mods.Count == 0)
                    {
                        errors.Add($"{source.Id}: пустой каталог {url}");
                        continue;
                    }

                    SaveCache(text, index);
                    _index = index;
                    return index;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidDataException
                                               or TaskCanceledException or UriFormatException or NotSupportedException)
                {
                    errors.Add($"{source.Id}: {ex.Message}");
                }
            }
        }

        if (await TryCacheAsync(ct).ConfigureAwait(false) is { } fallback)
        {
            _index = fallback;
            return fallback;
        }

        throw new InvalidOperationException(errors.Count > 0
            ? "каталог недоступен: " + string.Join("; ", errors.Take(3))
            : "нет включённых источников каталога");
    }

    /// <summary>Поиск по имени и категории; пустой запрос — свежие сверху.</summary>
    public IReadOnlyList<CatalogMod> Search(CatalogIndex index, string? query, string? category, int limit = 300)
    {
        IEnumerable<CatalogMod> rows = index.Mods;
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
        {
            rows = rows.Where(m => string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase));
        }

        var text = query?.Trim();
        if (!string.IsNullOrWhiteSpace(text))
        {
            rows = rows.Where(m =>
                m.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                m.Category.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            rows = rows.OrderByDescending(m => m.Date);
        }

        return rows.Take(limit).ToList();
    }

    public CatalogSource? SourceOf(string id) =>
        Settings.Sources.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Все адреса архива: сначала зеркала источника, абсолютный url — сам по себе.</summary>
    public IReadOnlyList<string> UrlsOf(CatalogMod mod, CatalogSource source)
    {
        if (!string.IsNullOrWhiteSpace(mod.Url) &&
            (mod.Url!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             mod.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
        {
            return new[] { mod.Url! };
        }

        var file = string.IsNullOrWhiteSpace(mod.File) ? mod.Name + ".zip" : mod.File;
        return source.FileBases
            .SelectMany(baseUrl => new[]
            {
                string.Format("{0}{1}/{2}", baseUrl, Uri.EscapeDataString(mod.Category), Uri.EscapeDataString(file)),
                // часть зеркал кладёт архивы плоско, без папки категории
                string.Format("{0}{1}", baseUrl, Uri.EscapeDataString(file)),
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Скачать и поставить мод в библиотеку; байты проверяются по sha256, если он известен.</summary>
    public async Task<CatalogInstallResult> InstallAsync(
        CatalogMod mod,
        CatalogSource source,
        ModLibrary library,
        bool? priority = null,
        int? slot = null,
        IProgress<long>? progress = null,
        CancellationToken ct = default)
    {
        var tempDir = Path.Combine(_dataDir, "tmp");
        Directory.CreateDirectory(tempDir);
        var temp = Path.Combine(tempDir, Guid.NewGuid().ToString("n") + ".zip");
        var errors = new List<string>();
        try
        {
            foreach (var url in UrlsOf(mod, source))
            {
                try
                {
                    var size = await _net.DownloadAsync(url, temp, progress, ct).ConfigureAwait(false);
                    if (size == 0)
                    {
                        errors.Add($"{url}: пустой ответ");
                        continue;
                    }

                    if (size > MaxArchiveBytes)
                    {
                        return new CatalogInstallResult(false, $"архив больше {MaxArchiveBytes / 1048576} МБ");
                    }

                    if (!string.IsNullOrWhiteSpace(mod.Sha256))
                    {
                        var actual = await Sha256Async(temp, ct).ConfigureAwait(false);
                        if (!string.Equals(actual, mod.Sha256!.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            errors.Add($"{url}: sha256 не совпал");
                            continue;
                        }
                    }

                    var report = library.Import(
                        temp,
                        mod.Name,
                        priority ?? CatalogPriority.IsPriority(mod.Category),
                        slot);

                    if (report.Success)
                    {
                        return new CatalogInstallResult(true, report.Message, report.Slot, report.Dropped);
                    }

                    // содержимое отвергнуто правилами — другое зеркало даст те же байты
                    return new CatalogInstallResult(false, report.Message, null, report.Dropped);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                               or TaskCanceledException or UnauthorizedAccessException)
                {
                    errors.Add($"{url}: {ex.Message}");
                }
                finally
                {
                    TryDelete(temp);
                }
            }

            return new CatalogInstallResult(false, "архив не скачался: " + string.Join("; ", errors.Take(3)));
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // --- разбор и кэш --------------------------------------------------------------------

    public CatalogIndex Parse(string json, CatalogSource source, DateTimeOffset fetchedAt)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var mods = new List<CatalogMod>();
        var skip = source.SkipCategories.Select(c => c.Trim().ToLowerInvariant()).ToHashSet();

        if (root.TryGetProperty("modsData", out var modsData) && modsData.ValueKind == JsonValueKind.Object)
        {
            foreach (var category in modsData.EnumerateObject())
            {
                var id = category.Name.Trim();
                if (skip.Contains(id.ToLowerInvariant()) || (!Settings.IncludeAdult && IsAdultCategory(id)))
                {
                    continue;
                }

                if (category.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var row in category.Value.EnumerateArray())
                {
                    var name = Str(row, "name");
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var file = Str(row, "file");
                    var tagsAdult = row.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object &&
                                    (Bool(tags, "adult") || Bool(tags, "nsfw"));
                    if (tagsAdult && !Settings.IncludeAdult)
                    {
                        continue;
                    }

                    mods.Add(new CatalogMod(
                        Key: id + "/" + name,
                        Name: name!,
                        Category: id,
                        File: string.IsNullOrWhiteSpace(file) ? name + ".zip" : file!,
                        Preview: Str(row, "preview"),
                        Date: row.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object
                            ? Num(meta, "date")
                            : 0,
                        Url: null,
                        Sha256: null,
                        Size: 0));
                }
            }
        }

        if (root.TryGetProperty("mods", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in list.EnumerateArray())
            {
                var name = Str(row, "name") ?? Str(row, "title");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var category = Str(row, "category") ?? Str(row, "cat") ?? "other";
                if (skip.Contains(category.ToLowerInvariant()))
                {
                    continue;
                }

                mods.Add(new CatalogMod(
                    Key: Str(row, "id") ?? Str(row, "key") ?? category + "/" + name,
                    Name: name!,
                    Category: category,
                    File: Str(row, "file") ?? name + ".zip",
                    Preview: Str(row, "preview") ?? Str(row, "img"),
                    Date: Num(row, "date"),
                    Url: Str(row, "url"),
                    Sha256: Str(row, "sha256") ?? Str(row, "sha"),
                    Size: Num(row, "size")));
            }
        }

        var unique = mods
            .GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        return new CatalogIndex(
            unique,
            unique.Select(m => m.Category).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.Ordinal).ToList(),
            fetchedAt,
            FromCache: false,
            SourceId: source.Id);
    }

    private static bool IsAdultCategory(string category) =>
        category.Contains("adult", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("nsfw", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("18", StringComparison.Ordinal);

    private static string? Str(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long Num(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : 0;

    private static bool Bool(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean();

    private async Task<CatalogIndex?> TryCacheAsync(CancellationToken ct)
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return null;
            }

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(CachePath, ct).ConfigureAwait(false));
            var sourceId = document.RootElement.TryGetProperty("sourceId", out var sid) ? sid.GetString() : null;
            var raw = document.RootElement.TryGetProperty("json", out var j) ? j.GetString() : null;
            var fetched = document.RootElement.TryGetProperty("fetchedAt", out var f) ? f.GetInt64() : 0;
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            var source = SourceOf(sourceId ?? string.Empty) ?? Settings.Sources.FirstOrDefault();
            if (source is null)
            {
                return null;
            }

            var index = Parse(raw, source, DateTimeOffset.FromUnixTimeSeconds(fetched));
            return index with { FromCache = true };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveCache(string json, CatalogIndex index)
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            var payload = JsonSerializer.Serialize(new
            {
                fetchedAt = index.FetchedAt.ToUnixTimeSeconds(),
                sourceId = index.SourceId,
                json,
            });
            var temp = CachePath + ".tmp";
            File.WriteAllText(temp, payload);
            File.Move(temp, CachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
