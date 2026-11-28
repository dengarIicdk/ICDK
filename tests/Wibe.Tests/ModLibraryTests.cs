using System.IO.Compression;
using System.Text;
using Wibe.Core.Mods;
using Wibe.Core.Vpk;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Библиотека модов в языковом контейнере: слоты как в Dota 2 Mod Manager (03–29 ранние,
/// 30–99 обычные, 01/02/64…67 не отдаются), вкл/выкл без удаления, общий выключатель,
/// импорт .vpk/.zip/папки с выбросом путей, которые задевают античит.
/// </summary>
public sealed class SlotPolicyTests
{
    [Fact]
    public void Zones_and_reserved_slots_follow_the_manager_rules()
    {
        Assert.Equal(SlotZone.Priority, SlotPolicy.ZoneOf(3));
        Assert.Equal(SlotZone.Priority, SlotPolicy.ZoneOf(29));
        Assert.Equal(SlotZone.Normal, SlotPolicy.ZoneOf(30));
        Assert.Equal(SlotZone.Normal, SlotPolicy.ZoneOf(99));

        foreach (var reserved in new[] { 1, 2, 64, 65, 66, 67, 0, 100 })
        {
            Assert.True(SlotPolicy.IsReserved(reserved), $"pak{reserved} должен быть зарезервирован");
            Assert.Null(SlotPolicy.ZoneOf(reserved));
        }
    }

    [Fact]
    public void Next_free_skips_taken_and_reserved()
    {
        var used = new[] { 3, 4, 30, 64, 65 };
        Assert.Equal(5, SlotPolicy.NextFree(used, SlotZone.Priority));
        Assert.Equal(31, SlotPolicy.NextFree(used, SlotZone.Normal));
        Assert.Null(SlotPolicy.NextFree(Enumerable.Range(3, 97), SlotZone.Normal));
    }

    [Fact]
    public void Names_round_trip_through_all_states()
    {
        Assert.Equal(30, SlotPolicy.NumberOf("pak30_dir.vpk"));
        Assert.Equal(30, SlotPolicy.NumberOf("pak30_dir.vpk.off"));
        Assert.Equal(30, SlotPolicy.NumberOf("pak30_dir.vpk.moff"));
        Assert.Null(SlotPolicy.NumberOf("pak30_003.vpk"));
        Assert.Null(SlotPolicy.NumberOf("shaders_pc_dir.vpk"));

        Assert.Equal(PakState.Enabled, SlotPolicy.StateOf("pak30_dir.vpk"));
        Assert.Equal(PakState.Off, SlotPolicy.StateOf("pak30_dir.vpk.off"));
        Assert.Equal(PakState.MasterOff, SlotPolicy.StateOf("pak30_dir.vpk.off.moff"));
        Assert.Equal(PakState.MasterOff, SlotPolicy.StateOf("pak30_dir.vpk.moff"));

        Assert.Equal("pak30_dir.vpk", SlotPolicy.Rename(30, true, false));
        Assert.Equal("pak30_dir.vpk.off", SlotPolicy.Rename(30, false, false));
        Assert.Equal("pak30_dir.vpk.moff", SlotPolicy.Rename(30, true, true));
        Assert.Equal("pak30_dir.vpk.off.moff", SlotPolicy.Rename(30, false, true));
    }
}

public sealed class ModLibraryTests : IDisposable
{
    private readonly string _folder;

    public ModLibraryTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "icdk-lib-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // тестовый мусор не критичен
        }
    }

    private static Dictionary<string, byte[]> Model(string name = "models/heroes/axe/axe.vmdl_c") =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [name] = Encoding.UTF8.GetBytes("model-bytes"),
            ["materials/axe.vmat_c"] = Encoding.UTF8.GetBytes("mat-bytes"),
        };

    [Fact]
    public void Import_folder_writes_a_slot_pak_and_drops_scripts()
    {
        var source = Path.Combine(_folder, "src");
        Directory.CreateDirectory(Path.Combine(source, "models", "heroes", "axe"));
        Directory.CreateDirectory(Path.Combine(source, "scripts", "items"));
        File.WriteAllText(Path.Combine(source, "models", "heroes", "axe", "axe.vmdl_c"), "model");
        File.WriteAllText(Path.Combine(source, "scripts", "items", "items_game.txt"), "\"items_game\"{}");

        var journal = new ModJournal();
        var library = new ModLibrary(_folder, journal, persistJournal: false, isGameRunning: () => false);

        var report = library.Import(source, "Тестовый сет");

        Assert.True(report.Success, report.Message);
        Assert.Equal(30, report.Slot);          // без приоритета — обычная зона 30…99
        var written = Path.Combine(_folder, "pak30_dir.vpk");
        Assert.True(File.Exists(written));
        var inside = VpkReader.ReadAll(written);
        Assert.Contains("models/heroes/axe/axe.vmdl_c", inside.Keys);
        Assert.DoesNotContain(inside.Keys, k => k.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(report.Dropped!, d => d == "scripts/items/items_game.txt");

        var mod = Assert.Single(library.List());
        Assert.Equal(30, mod.Slot);
        Assert.Equal("Тестовый сет", mod.Title);
        Assert.Equal(PakState.Enabled, mod.State);
        Assert.False(mod.IsSession);
        Assert.Equal("Тестовый сет", journal.BySlot(30)!.Title);
    }

    [Fact]
    public void Import_vpk_strips_the_item_table_and_keeps_the_cosmetics()
    {
        var files = Model();
        files["scripts/items/items_game.txt"] = Encoding.UTF8.GetBytes("table");
        files["gameinfo.gi"] = Encoding.UTF8.GetBytes("gi");
        var source = Path.Combine(_folder, "skin.vpk");
        VpkWriter.Write(source, files);

        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var report = library.Import(source, priority: true);

        Assert.True(report.Success, report.Message);
        Assert.Equal(3, report.Slot);            // ранняя зона начинается с 03
        var inside = VpkReader.ReadAll(Path.Combine(_folder, "pak03_dir.vpk"));
        Assert.Equal(2, inside.Count);
        Assert.DoesNotContain("scripts/items/items_game.txt", inside.Keys);
        Assert.DoesNotContain("gameinfo.gi", inside.Keys);
    }

    [Fact]
    public void Zip_that_climbs_out_of_the_folder_is_refused()
    {
        var zip = Path.Combine(_folder, "evil.zip");
        using (var stream = File.Create(zip))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../escaped.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("escaped");
        }

        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var report = library.Import(zip, "evil");

        Assert.False(report.Success);
        Assert.Contains("за пределы", report.Message);
        Assert.Empty(Directory.GetFiles(_folder, "pak*_dir.vpk*"));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_folder)!, "escaped.txt")));
    }

    [Fact]
    public void Import_with_only_forbidden_paths_reports_instead_of_writing_a_pak()
    {
        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["scripts/items/items_game.txt"] = Encoding.UTF8.GetBytes("table"),
            ["bin/win64/dota2.exe"] = Encoding.UTF8.GetBytes("exe"),
        };

        var report = library.ImportFiles(files, "таблица");

        Assert.False(report.Success);
        Assert.Contains("запрещены", report.Message);
        Assert.Empty(Directory.GetFiles(_folder, "pak*_dir.vpk*"));
    }

    [Fact]
    public void Toggle_renames_without_deleting_and_survives_master_switch()
    {
        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var imported = library.ImportFiles(Model(), "мод");
        Assert.True(imported.Success, imported.Message);
        var slot = imported.Slot!.Value;
        var pakName = SlotPolicy.PakName(slot);

        File.WriteAllText(Path.Combine(_folder, "pak02_dir.vpk"), "session-mod");

        Assert.True(library.SetEnabled(slot, false));
        Assert.True(File.Exists(Path.Combine(_folder, pakName + ".off")));
        Assert.False(File.Exists(Path.Combine(_folder, pakName)));

        Assert.True(library.SetMaster(false));
        Assert.True(File.Exists(Path.Combine(_folder, "icdk.moff")));
        Assert.True(File.Exists(Path.Combine(_folder, pakName + ".off.moff")), "точечный .off должен сохраниться");
        Assert.True(File.Exists(Path.Combine(_folder, "pak02_dir.vpk.moff")), "мод примерочной тоже выключается");
        Assert.True(library.MasterOff);

        Assert.True(library.SetMaster(true));
        Assert.False(File.Exists(Path.Combine(_folder, "icdk.moff")));
        Assert.True(File.Exists(Path.Combine(_folder, pakName + ".off")));
        Assert.True(File.Exists(Path.Combine(_folder, "pak02_dir.vpk")));

        Assert.True(library.SetEnabled(slot, true));
        Assert.True(File.Exists(Path.Combine(_folder, pakName)));
    }

    [Fact]
    public void Remove_deletes_the_pak_but_never_the_valve_or_session_slot()
    {
        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var imported = library.ImportFiles(Model(), "мод");
        Assert.True(imported.Success, imported.Message);
        var slot = imported.Slot!.Value;
        File.WriteAllText(Path.Combine(_folder, "pak01_dir.vpk"), "valve");
        File.WriteAllText(Path.Combine(_folder, "pak02_dir.vpk"), "session");

        Assert.False(library.Remove(1));
        Assert.False(library.Remove(2));
        Assert.True(File.Exists(Path.Combine(_folder, "pak01_dir.vpk")));
        Assert.True(File.Exists(Path.Combine(_folder, "pak02_dir.vpk")));

        Assert.True(library.Remove(slot));
        Assert.False(File.Exists(Path.Combine(_folder, SlotPolicy.PakName(slot))));
        Assert.Empty(library.List().Where(p => !p.IsSession && p.Slot != 1));
    }

    [Fact]
    public void Two_mods_get_different_slots_and_the_second_can_ask_for_its_own()
    {
        var library = new ModLibrary(_folder, new ModJournal(), persistJournal: false, isGameRunning: () => false);
        var first = library.ImportFiles(Model(), "первый");
        var second = library.ImportFiles(Model("models/heroes/lina/lina.vmdl_c"), "второй", priority: true);
        var explicitSlot = library.ImportFiles(Model("models/heroes/sven/sven.vmdl_c"), "третий", slot: 42);

        Assert.Equal(30, first.Slot);
        Assert.Equal(3, second.Slot);
        Assert.Equal(42, explicitSlot.Slot);
        Assert.Equal(3, library.List().Count(p => !p.IsSession && p.Slot != 1));

        var clash = library.ImportFiles(Model(), "конфликт", slot: 42);
        Assert.False(clash.Success);
        Assert.Contains("занят", clash.Message);

        var reserved = library.ImportFiles(Model(), "нельзя", slot: 64);
        Assert.False(reserved.Success);
        Assert.Contains("зарезервирован", reserved.Message);
    }
}
