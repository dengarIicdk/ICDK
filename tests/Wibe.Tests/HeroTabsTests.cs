using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Core.Index;
using Wibe.Core.Mods;
using Wibe.Core.Sets;
using Wibe.Server;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Вкладки страницы героя строятся по каноническому слоту предмета, а не по названию папки
/// со скриншота. Это регрессия на «Голова показывает доспех»: ось вкладки и ось предмета
/// обязаны совпадать, и ни один предмет не может попасть в две вкладки.
/// </summary>
public sealed class HeroTabsTests
{
    private static ShelfItemDto Item(int id, string slot, string name = "item") =>
        new(id, name + " " + id, "rarity_rare", null, slot, null, null, null);

    [Fact]
    public void Tab_of_an_item_is_its_own_slot_not_the_shelf_name()
    {
        var set = new HeroSetDto(
            "npc_dota_hero_axe",
            "axe",
            "Axe",
            "models/heroes/axe/axe.vmdl_c",
            "models/items/axe/",
            Array.Empty<SetSlotDto>(),
            new List<ShelfDto>
            {
                // полка названа «Голова», но предмет — доспех
                new("slot:head", "Голова", "slot", new[] { Item(1, "armor"), Item(2, "head") }),
            },
            null);

        var tabs = HeroTabs.Build(set, null);

        var armor = Assert.Single(tabs, t => t.Id == "slot:armor");
        Assert.Equal("Доспех", armor.Title);
        Assert.Equal(new[] { 1 }, armor.Items.Select(i => i.Id));
        var head = Assert.Single(tabs, t => t.Id == "slot:head");
        Assert.Equal(new[] { 2 }, head.Items.Select(i => i.Id));
    }

    [Fact]
    public void Persona_suffixes_are_folded_into_the_base_slot()
    {
        var set = new HeroSetDto(
            "npc_dota_hero_pudge",
            "pudge",
            "Pudge",
            "models/heroes/pudge/pudge.vmdl_c",
            "models/items/pudge/",
            Array.Empty<SetSlotDto>(),
            new List<ShelfDto>
            {
                new("slot:head_persona_1", "Head persona 1", "slot", new[] { Item(10, "head_persona_1") }),
            },
            null);

        var tabs = HeroTabs.Build(set, null);

        var head = Assert.Single(tabs, t => t.Id == "slot:head");
        Assert.Equal(new[] { 10 }, head.Items.Select(i => i.Id));
    }

    [Fact]
    public void Ability_and_taunt_slots_get_their_own_tabs()
    {
        var set = new HeroSetDto(
            "npc_dota_hero_death_prophet",
            "death_prophet",
            "Death Prophet",
            "models/heroes/death_prophet/death_prophet.vmdl_c",
            "models/items/death_prophet/",
            Array.Empty<SetSlotDto>(),
            new List<ShelfDto>
            {
                new("slot:head", "Голова", "slot", new[]
                {
                    Item(20, "ability_ultimate"), Item(21, "ability1"), Item(22, "taunt"), Item(23, "head"),
                }),
            },
            null);

        var tabs = HeroTabs.Build(set, null);

        Assert.Equal(new[] { 20, 21 }, Assert.Single(tabs, t => t.Id == "slot:ability").Items.Select(i => i.Id).OrderBy(i => i));
        Assert.Equal(new[] { 22 }, Assert.Single(tabs, t => t.Id == "slot:taunt").Items.Select(i => i.Id));
        Assert.Equal(new[] { 23 }, Assert.Single(tabs, t => t.Id == "slot:head").Items.Select(i => i.Id));
    }

    /// <summary>
    /// Вещь, которую полка со скриншотов числила в «Теле», собирается в свой настоящий слот:
    /// иначе выбор игрока уходил в чужой ключ и мод не подменял модель.
    /// </summary>
    [Fact]
    public void Item_mis_slotted_by_screenshots_still_builds_in_its_real_slot()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir))
        {
            return;
        }

        var index = PakIndex.Load(install);
        var catalog = EconCatalog.Load(install);
        var sets = new HeroSetService(install, index, catalog);
        var set = sets.Get("alchemist");
        if (set is null)
        {
            return;
        }

        const int headId = 18373;
        var tabs = HeroTabs.Build(set, catalog);
        var head = tabs.FirstOrDefault(t => t.Id == "slot:head");
        Assert.NotNull(head);
        Assert.Contains(head.Items, i => i.Id == headId);
        Assert.DoesNotContain(tabs.Where(t => t.Id != "slot:head"), t => t.Items.Any(i => i.Id == headId));

        var picks = new List<HeroPicks>
        {
            new("alchemist", new List<(string Slot, int ItemId)> { ("head", headId) }),
        };
        var outPath = Path.Combine(Path.GetTempPath(), "wibe-mis-slotted.vpk");
        var result = RustCoreModBuilder.Build(install, catalog, picks, outputOverride: outPath);
        Assert.True(result.Success, "сборка вещи из чужой папки не прошла: " + result.Message);
        var made = PakBodyIntegrityTests.ReadSizes(outPath);
        Assert.True(made.Count > 0, "пак пустой");
    }

    [Fact]
    public void Live_hero_tabs_keep_every_item_in_its_own_slot()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir))
        {
            return;
        }

        var install2 = install;
        var index = PakIndex.Load(install2);
        var catalog = EconCatalog.Load(install2);
        var sets = new HeroSetService(install2, index, catalog);
        var problems = new List<string>();

        foreach (var folder in new[] { "death_prophet", "pudge", "broodmother", "invoker", "axe", "sven" })
        {
            var set = sets.Get(folder);
            if (set is null)
            {
                problems.Add(folder + ": нет сета");
                continue;
            }

            var tabs = HeroTabs.Build(set, catalog);
            var seen = new HashSet<int>();
            foreach (var tab in tabs)
            {
                if (tab.Id is "sets" or "arcana")
                {
                    continue;
                }

                foreach (var item in tab.Items)
                {
                    if (!seen.Add(item.Id))
                    {
                        problems.Add($"{folder}: предмет {item.Id} в двух вкладках");
                    }

                    var known = catalog.ItemById(item.Id);
                    if (known is not null && HeroTabs.CanonicalSlot(known.Slot) != tab.Slot)
                    {
                        problems.Add($"{folder}: «{tab.Title}» содержит {item.Id} из слота {known.Slot}");
                    }
                }
            }

            if (tabs.Count(t => t.Items.Count > 0) == 0)
            {
                problems.Add(folder + ": нет ни одной вкладки с предметами");
            }
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems.Take(10)));
    }

    // Личность занимает только часть слотов: свои вещи в них разрешены, классические — нет.
    [Fact]
    public void Bundle_with_a_classic_item_on_a_persona_slot_is_blocked()
    {
        var shadowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "head", "weapon" };

        // набор из головы и пояса: голова перекрыта личностью
        var clash = HeroTabs.BundleConflict(
            new[] { new BundlePickDto("head", 1, "Hat"), new BundlePickDto("belt", 2, "Belt") },
            shadowed);
        Assert.Equal("head", clash);

        // тот же слот, но это собственная вещь личности — не конфликт
        var own = HeroTabs.BundleConflict(
            new[] { new BundlePickDto("head_persona_1", 3, "Persona Head") },
            shadowed);
        Assert.Equal(string.Empty, own);

        // свободный слот личности не мешает
        var free = HeroTabs.BundleConflict(
            new[] { new BundlePickDto("belt", 2, "Belt") },
            shadowed);
        Assert.Equal(string.Empty, free);
    }

    // Перекрытые слоты считаются по номеру выбранной личности, а не по всем сразу.
    [Fact]
    public void Persona_parts_come_from_the_selected_persona_only()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir))
        {
            return; // без установленной Dota проверить нечего
        }

        var catalog = EconCatalog.Load(install);
        var pudge = RustCoreModBuilder.PersonaParts(catalog, "pudge", 13786);
        Assert.Contains("head", pudge);
        Assert.Contains("weapon", pudge);
        Assert.DoesNotContain("belt", pudge);

        // без указания личности — только перестраховка, а не пустой набор
        Assert.NotEmpty(RustCoreModBuilder.PersonaParts(catalog, "pudge"));
    }
}
