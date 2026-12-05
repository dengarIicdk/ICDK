using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Core.Mods;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Регрессии на два бага после обновления Dota: ложный «клиент изменён извне» из-за устаревшего
/// хеша game/dota/gameinfo.gi и кэш items_game.txt, не привязанный к buildid игры.
/// </summary>
public sealed class SignedClientGuardTests
{
    [Fact]
    public void Fresh_dota_client_is_not_reported_as_modified()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid)
        {
            return; // игра не установлена — проверять нечего
        }

        var state = RustCoreModBuilder.ClientFiles.Snapshot(install.GameDir);
        Assert.Null(RustCoreModBuilder.ClientFiles.PinnedMismatch(state, install.GameDir));
    }

    [Fact]
    public void Foreign_search_path_in_gameinfo_is_reported()
    {
        var root = Directory.CreateTempSubdirectory("wibe-guard-").FullName;
        try
        {
            var dota = Path.Combine(root, "game", "dota");
            Directory.CreateDirectory(dota);
            File.WriteAllText(
                Path.Combine(dota, "gameinfo.gi"),
                "\"GameInfo\"\n{\n\tSearchPaths\n\t{\n\t\tGame\tdota\n\t\tGame\tdota_danish\n\t}\n}\n");

            var state = RustCoreModBuilder.ClientFiles.Snapshot(root);
            var problem = RustCoreModBuilder.ClientFiles.PinnedMismatch(state, root);
            Assert.NotNull(problem);
            Assert.Contains("SearchPaths", problem);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Stock_valve_search_paths_are_not_reported_as_foreign()
    {
        var root = Directory.CreateTempSubdirectory("wibe-guard-ok-").FullName;
        try
        {
            var dota = Path.Combine(root, "game", "dota");
            Directory.CreateDirectory(dota);
            File.WriteAllText(
                Path.Combine(dota, "gameinfo.gi"),
                "\"GameInfo\"\n{\n\tSearchPaths\n\t{\n\t\tGame_AudioLanguage\tdota_*LANGUAGE*\n\t\tGame_LowViolence\tdota_lv\n\t\tGame\tdota\n\t\tGame\tcore\n\t\tMod\tdota\n\t\tWrite\tdota\n\t\tAddonRoot\tdota_addons\n\t\tPublicContent\tdota_core\n\t}\n}\n");

            var state = RustCoreModBuilder.ClientFiles.Snapshot(root);
            // подписанных файлов в макете нет, поэтому проблемы будут — но не из-за SearchPaths
            var problem = RustCoreModBuilder.ClientFiles.PinnedMismatch(state, root);
            Assert.NotNull(problem);
            Assert.DoesNotContain("SearchPaths", problem);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Items_game_cache_is_keyed_by_build_id()
    {
        var a = EconCatalog.ItemsGameCachePath("27153990");
        var b = EconCatalog.ItemsGameCachePath("26825343");
        Assert.NotEqual(a, b);
        Assert.Contains("27153990", a);
    }
}
