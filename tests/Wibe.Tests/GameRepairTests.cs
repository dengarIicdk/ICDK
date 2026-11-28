using Wibe.Core.Mods;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Чистка game/dota от наших старых паков: именно обрубки вида pak01_dir_135.vpk
/// давали FATAL ERROR: Error reading from loaded packed store.
/// </summary>
public sealed class GameRepairTests
{
    [Theory]
    [InlineData("pak01_dir_135.vpk", true)]
    [InlineData("pak01_dir_000.vpk", true)]
    [InlineData("pak02_dir.vpk", true)]
    [InlineData("pak02_135.vpk", true)]
    [InlineData("pak06_dir.vpk", true)]
    [InlineData("pak01_dir.vpk", false)]
    [InlineData("pak01_000.vpk", false)]
    [InlineData("pak01_135.vpk", false)]
    [InlineData("pak01_6xx.vpk", false)]
    [InlineData("maps/dota.vpk", false)]
    public void Only_our_own_paks_count_as_junk(string name, bool junk) =>
        Assert.Equal(junk, GameRepair.IsJunk(name));

    [Fact]
    public void Clean_base_removes_stray_paks_and_keeps_valve_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "icdk_repair_" + Guid.NewGuid().ToString("N"));
        var baseDir = Path.Combine(root, "game", "dota");
        var langDir = Path.Combine(root, "game", "dota_danish");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(langDir);

        var main = Path.Combine(baseDir, "pak01_dir.vpk");
        File.WriteAllBytes(main, new byte[2_000_000]);
        foreach (var keep in new[] { "pak01_000.vpk", "pak01_135.vpk" })
        {
            File.WriteAllBytes(Path.Combine(baseDir, keep), new byte[16]);
        }

        foreach (var junk in new[] { "pak01_dir_135.vpk", "pak02_dir.vpk", "pak02_135.vpk" })
        {
            File.WriteAllBytes(Path.Combine(baseDir, junk), new byte[16]);
        }

        // в языковом контейнере — свои правила, GameRepair его не трогает
        File.WriteAllBytes(Path.Combine(langDir, "pak01_dir_135.vpk"), new byte[16]);

        var report = GameRepair.CleanBase(root);

        Assert.Equal(3, report.Removed.Count);
        Assert.False(File.Exists(Path.Combine(baseDir, "pak01_dir_135.vpk")));
        Assert.False(File.Exists(Path.Combine(baseDir, "pak02_dir.vpk")));
        Assert.True(File.Exists(main));
        Assert.True(File.Exists(Path.Combine(baseDir, "pak01_135.vpk")));
        Assert.True(File.Exists(Path.Combine(langDir, "pak01_dir_135.vpk")));
        Assert.Null(report.Warning);

        Directory.Delete(root, true);
    }

    [Fact]
    public void Fatal_store_is_read_from_the_tail_of_console_log()
    {
        var root = Path.Combine(Path.GetTempPath(), "icdk_repair_" + Guid.NewGuid().ToString("N"));
        var dotaDir = Path.Combine(root, "game", "dota");
        Directory.CreateDirectory(dotaDir);
        File.WriteAllText(Path.Combine(dotaDir, "console.log"),
            "ok" + Environment.NewLine +
            @"FATAL ERROR: Error reading from loaded packed store 'D:\SteamLibrary\dota 2 beta\game\dota\pak01_dir_135.vpk'" + Environment.NewLine +
            "more lines" + Environment.NewLine);

        var fatal = GameRepair.FatalStore(root);

        Assert.NotNull(fatal);
        Assert.Equal("pak01_dir_135.vpk", fatal.Value.Store);

        Directory.Delete(root, true);
    }

    [Fact]
    public void Missing_base_pak_reports_a_steam_validation_hint()
    {
        var root = Path.Combine(Path.GetTempPath(), "icdk_repair_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "game", "dota"));

        var report = GameRepair.CleanBase(root);

        Assert.False(report.Changed);
        Assert.NotNull(report.Warning);
        Assert.Contains("целостность", report.Warning);

        Directory.Delete(root, true);
    }
}
