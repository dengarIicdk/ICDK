using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Core.Mods;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Личности, которые появились в паке игры с build 27153990: ядро должно собрать пак, где тело
/// героя заменено моделью Личности. Проверяем по размеру стокового файла тела — он обязан отличаться.
/// </summary>
public sealed class NewPersonaBuildTests
{
    [Theory]
    [InlineData("sven", 36258, "models/heroes/sven/sven.vmdl_c")]
    [InlineData("lich", 36192, "models/heroes/lich/lich.vmdl_c")]
    public void New_persona_replaces_the_hero_body_in_the_pak(string hero, int personaId, string body)
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir))
        {
            return;
        }

        var catalog = EconCatalog.Load(install);
        var picks = new List<HeroPicks>
        {
            new(hero, new List<(string Slot, int ItemId)> { ("persona_selector", personaId) }),
        };

        var outPath = Path.Combine(Path.GetTempPath(), "wibe-persona-" + hero + ".vpk");
        var result = RustCoreModBuilder.Build(install, catalog, picks, outputOverride: outPath);
        Assert.True(result.Success, "сборка Личности не прошла: " + result.Message);

        var made = PakBodyIntegrityTests.ReadSizes(outPath);
        var stock = PakBodyIntegrityTests.ReadSizes(install.MainPakDir);
        Assert.True(made.TryGetValue(body, out var madeSize), "в паке нет тела героя " + body);
        Assert.True(stock.TryGetValue(body, out var stockSize), "в игре нет стокового тела " + body);
        Assert.NotEqual(stockSize, madeSize);
        Assert.True(madeSize > 100_000, $"тело Личности подозрительно мало: {madeSize} байт");
    }
}
