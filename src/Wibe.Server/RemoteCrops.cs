using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Wibe.Server;

/// <summary>
/// Арт героев и предметов, которого нет рядом с приложением, берётся из отдельного
/// репозитория картинок (ICDK-Assets) и ложится в локальный кэш. Первый показ кадра
/// идёт в сеть, все следующие — с диска и без ожидания.
/// </summary>
internal static class RemoteCrops
{
    /// <summary>Откуда берутся картинки: GitHub Pages, затем сырой репозиторий.</summary>
    private static readonly string[] DefaultBases =
    {
        "https://dengariicdk.github.io/ICDK-Assets",
        "https://raw.githubusercontent.com/dengarIicdk/ICDK-Assets/main",
    };

    private static readonly HttpClient Http = CreateClient();

    private static readonly string CacheRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICDK", "RemoteCrops");

    private static readonly SemaphoreSlim Gate = new(6, 6);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ICDK", "1.0"));
        return client;
    }

    public static IReadOnlyList<string> Bases =>
        Environment.GetEnvironmentVariable("ICDK_IMAGES_BASE") is { Length: > 0 } custom
            ? new[] { custom.TrimEnd('/') }
            : DefaultBases;

    /// <summary>Картинка из кэша, иначе из сети. null — если её нет и в репозитории.</summary>
    public static async Task<byte[]?> TryGetAsync(string relative, CancellationToken ct = default)
    {
        var slash = relative.Replace('\\', '/').TrimStart('/');
        if (slash.Length == 0 || slash.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var cached = CachePath(slash);
        if (cached is not null && File.Exists(cached))
        {
            try
            {
                return await File.ReadAllBytesAsync(cached, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // кэш занят другим потоком — просто идём в сеть
            }
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (cached is not null && File.Exists(cached))
            {
                return await File.ReadAllBytesAsync(cached, ct).ConfigureAwait(false);
            }

            byte[]? bytes = null;
            foreach (var root in Bases)
            {
                using var response = await Http.GetAsync(
                    root + "/crops/" + Encode(slash), HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    continue;
                }

                bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length > 0)
                {
                    break;
                }
            }

            if (bytes is null)
            {
                return null;
            }

            if (cached is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
                    await File.WriteAllBytesAsync(cached, bytes, ct).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // кэш не обязателен: отдать картинку важнее
                }
            }

            return bytes;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Сколько картинок уже лежит в кэше (для диагностики).</summary>
    public static int CachedCount()
    {
        try
        {
            return Directory.Exists(CacheRoot) ? Directory.GetFiles(CacheRoot, "*", SearchOption.AllDirectories).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static string? CachePath(string relative)
    {
        try
        {
            var path = Path.GetFullPath(Path.Combine(CacheRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            return path.StartsWith(Path.GetFullPath(CacheRoot), StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Пробелы и кириллица в именах папок кодируются по сегментам пути.</summary>
    private static string Encode(string relative) =>
        string.Join('/', relative.Split('/').Select(Uri.EscapeDataString));
}
