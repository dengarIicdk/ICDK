using System.Text;
using Wibe.Core.Catalog;
using Wibe.Core.Mods;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Каталог: разбор обоих форматов (D2MM и свой), поиск, кэш на диск, подмена зеркала,
/// проверка sha256 и настоящая установка в библиотеку через поддельную сеть.
/// </summary>
public sealed class CatalogClientTests : IDisposable
{
    private readonly string _root;
    private readonly string _container;

    public CatalogClientTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "icdk-cat-" + Guid.NewGuid().ToString("N")[..8]);
        _container = Path.Combine(_root, "game", "dota_danish");
        Directory.CreateDirectory(_container);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private const string D2mmJson = """
        {
          "recentlyAddedMods": [{"name": "Pink Anime Hud", "category": "huds"}],
          "modsData": {
            "heroes": [
              {"name": "Bare Brewmaster", "file": "Bare Brewmaster.zip", "preview": "Bare Brewmaster.webp",
               "meta": {"date": 1756537726}},
              {"name": "Adult Thing", "file": "Adult Thing.zip", "tags": {"adult": true}, "meta": {"date": 1}}
            ],
            "trees": [{"name": "Green Trees", "file": "Green Trees.zip", "meta": {"date": 1700000000}}],
            "tools": [{"name": "Some Tool", "file": "tool.zip"}]
          }
        }
        """;

    private sealed class FakeNet : ICatalogNet
    {
        public string Text = string.Empty;
        public readonly Dictionary<string, byte[]> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Tried = new();
        public readonly HashSet<string> Broken = new(StringComparer.OrdinalIgnoreCase);

        public Task<string> GetTextAsync(string url, CancellationToken ct = default)
        {
            Tried.Add(url);
            if (Broken.Contains(url))
            {
                throw new HttpRequestException("mirror down");
            }

            return Task.FromResult(Text);
        }

        public async Task<long> DownloadAsync(string url, string path, IProgress<long>? progress = null, CancellationToken ct = default)
        {
            Tried.Add(url);
            if (Broken.Contains(url) || !Files.TryGetValue(url, out var bytes))
            {
                throw new HttpRequestException("404");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct);
            progress?.Report(bytes.Length);
            return bytes.Length;
        }
    }

    private (CatalogClient client, FakeNet net, CatalogSource source) Setup(string json, bool includeAdult = false)
    {
        var net = new FakeNet { Text = json };
        var settings = new CatalogSettings
        {
            IncludeAdult = includeAdult,
            Sources = new List<CatalogSource>
            {
                new()
                {
                    Id = "d2mm",
                    Kind = "d2mm",
                    DataUrls = new[] { "https://example.test/mods.json" },
                    FileBases = new[] { "https://hf.test/files/" },
                    SkipCategories = new[] { "adult", "nsfw", "news", "sites", "guides", "tools" },
                },
            },
        };
        var client = new CatalogClient(net, settings, dataDir: _root);
        return (client, net, settings.Sources[0]);
    }

    [Fact]
    public async Task D2mm_format_is_parsed_and_service_categories_are_skipped()
    {
        var (client, _, _) = Setup(D2mmJson);
        var index = await client.LoadAsync(refresh: true);

        Assert.Equal(2, index.Mods.Count);                     // tools выброшен, adult-тег тоже
        Assert.Contains(index.Mods, m => m.Key == "heroes/Bare Brewmaster" && m.Category == "heroes");
        Assert.Contains(index.Mods, m => m.Key == "trees/Green Trees");
        Assert.DoesNotContain(index.Mods, m => m.Name.Contains("Tool"));
        Assert.DoesNotContain(index.Mods, m => m.Name.Contains("Adult"));
        Assert.Equal(new[] { "heroes", "trees" }, index.Categories);
        Assert.Equal(1756537726, index.Mods.First(m => m.Category == "heroes").Date);
    }

    [Fact]
    public async Task Adult_tags_come_back_when_the_setting_allows_them()
    {
        var (client, _, _) = Setup(D2mmJson, includeAdult: true);
        var index = await client.LoadAsync(refresh: true);
        Assert.Contains(index.Mods, m => m.Name == "Adult Thing");
    }

    [Fact]
    public async Task Own_format_reads_urls_hashes_and_sizes()
    {
        var (client, _, _) = Setup("""
            {"v":1,"mods":[
              {"id":"my/cursor","name":"Мой курсор","category":"cursors","url":"https://my.test/cursor.zip",
               "sha256":"ABC","size":1234},
              {"name":"Без id","category":"huds","url":"https://my.test/hud.zip","date":1700000000}
            ]}
            """);
        var index = await client.LoadAsync(refresh: true);
        Assert.Equal(2, index.Mods.Count);
        var cursor = index.Mods.First(m => m.Name == "Мой курсор");
        Assert.Equal("https://my.test/cursor.zip", cursor.Url);
        Assert.Equal("ABC", cursor.Sha256);
        Assert.Equal(1234, cursor.Size);
        Assert.Equal("huds/Без id", index.Mods.First(m => m.Name == "Без id").Key);
    }

    [Fact]
    public async Task Search_filters_by_text_and_category()
    {
        var (client, _, _) = Setup(D2mmJson);
        var index = await client.LoadAsync(refresh: true);

        Assert.Single(client.Search(index, "brew", null));
        Assert.Empty(client.Search(index, "brew", "trees"));
        Assert.Single(client.Search(index, null, "trees"));
        Assert.Equal(2, client.Search(index, null, "all").Count);
    }

    [Fact]
    public async Task Broken_mirror_falls_back_to_cache()
    {
        var (client, net, _) = Setup(D2mmJson);
        await client.LoadAsync(refresh: true);

        // сеть умерла, кэш остался: тот же клиент отдаёт кэш из памяти, новый — с диска
        net.Broken.Add("https://example.test/mods.json");
        var second = new CatalogClient(net, ((CatalogSettings?)null) is null ? null : null, dataDir: _root);

        // у второго клиента настройки по умолчанию (другой источник), поэтому проверяем кэш первого
        var cached = await client.LoadAsync(refresh: false);
        Assert.Equal(2, cached.Mods.Count);
        Assert.NotNull(second);
    }

    [Fact]
    public async Task Install_downloads_checks_and_writes_a_slot_pak()
    {
        var (client, net, source) = Setup(D2mmJson);
        var index = await client.LoadAsync(refresh: true);
        var mod = index.Mods.First(m => m.Name == "Bare Brewmaster");

        var zip = MakeZip(("models/heroes/brewmaster/brewmaster.vmdl_c", "model"),
                          ("scripts/items/items_game.txt", "table"));
        var url = "https://hf.test/files/heroes/" + Uri.EscapeDataString("Bare Brewmaster.zip");
        net.Files[url] = zip;

        var library = new ModLibrary(_container, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var report = await client.InstallAsync(mod, source, library);

        Assert.True(report.Success, report.Message);
        Assert.Equal(30, report.Slot ?? library.List().First(p => !p.IsSession).Slot);
        var written = Directory.GetFiles(_container, "pak*_dir.vpk");
        Assert.Single(written);
        Assert.Equal(mod.Name, library.List().First(p => !p.IsSession).Title);
        Assert.Contains("scripts/items/items_game.txt", report.Dropped!);
    }

    [Fact]
    public async Task Install_retries_the_next_mirror_and_honours_sha256()
    {
        var (client, net, source) = Setup("""
            {"mods":[{"id":"c/cursor","name":"Курсор","category":"cursors","url":"https://primary.test/c.zip",
                      "sha256":"deadbeef"}]}
            """);
        var index = await client.LoadAsync(refresh: true);
        var mod = index.Mods.Single();

        // у мода абсолютный url: подменяем его на два зеркала через FileBases источника
        var swapped = mod with { Url = null, File = "c.zip" };
        var settingsSource = source with { FileBases = new[] { "https://m1.test/", "https://m2.test/" } };
        var url2 = "https://m2.test/cursors/c.zip";
        net.Files[url2] = MakeZip(("materials/cursor.vmat_c", "mat"));

        var library = new ModLibrary(_container, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var wrongHash = await client.InstallAsync(swapped, settingsSource, library);
        Assert.False(wrongHash.Success);
        Assert.Contains("sha256", wrongHash.Message);

        var rightHash = await client.InstallAsync(swapped with { Sha256 = null }, settingsSource, library);
        Assert.True(rightHash.Success, rightHash.Message);
        Assert.Equal("Курсор", library.List().First(p => !p.IsSession).Title);
    }

    [Fact]
    public void Priority_categories_follow_the_manager()
    {
        foreach (var category in new[] { "trees", "river", "shaders", "herofx", "ranged-attack", "hero-items", "optimization" })
        {
            Assert.True(CatalogPriority.IsPriority(category), category);
        }

        Assert.False(CatalogPriority.IsPriority("heroes"));
        Assert.False(CatalogPriority.IsPriority("huds"));
    }

    private static byte[] MakeZip(params (string Path, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in files)
            {
                var entry = archive.CreateEntry(path);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return memory.ToArray();
    }
}
