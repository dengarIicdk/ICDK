using Wibe.Core.Econ;
using Wibe.Core.Mods;
using Wibe.Core.Sets;

namespace Wibe.Server;

/// <summary>
/// Вкладки страницы героя. Единственная ось — канонический слот предмета из items_game.txt:
/// имена папок со скриншотов (hero_sections.json) здесь не участвуют, поэтому вкладка «Голова»
/// физически не может показать доспех. Каждый предмет попадает ровно в одну вкладку.
/// </summary>
public static class HeroTabs
{
    public sealed record Tab(string Id, string Title, string Kind, string Slot, IReadOnlyList<ShelfItemDto> Items);

    /// <summary>Порядок вкладок: сначала то, что меняет силуэт, потом мелочи и эффекты.</summary>
    private static readonly (string Slot, string Title, string Kind)[] Order =
    {
        ("weapon", "Оружие", "slot"),
        ("offhand_weapon", "Вторая рука", "slot"),
        ("head", "Голова", "slot"),
        ("armor", "Доспех", "slot"),
        ("shoulder", "Плечи", "slot"),
        ("arms", "Руки", "slot"),
        ("back", "Спина", "slot"),
        ("belt", "Пояс", "slot"),
        ("legs", "Ноги", "slot"),
        ("body", "Тело", "slot"),
        ("neck", "Шея", "slot"),
        ("tail", "Хвост", "slot"),
        ("misc", "Разное", "slot"),
        ("taunt", "Насмешки", "slot"),
        ("ability", "Эффекты", "effect"),
        ("summon", "Питомцы", "slot"),
    };

    /// <summary>Слоты, которые не показываем отдельной вкладкой: это не выбор игрока.</summary>
    private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "persona_selector", "hero_base", "persona", "default_item", "courier", "ward", "hud", "terrain",
    };

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["off_hand"] = "offhand_weapon",
        ["offhand"] = "offhand_weapon",
        ["shield"] = "offhand_weapon",
        ["quiver"] = "offhand_weapon",
        ["lantern"] = "offhand_weapon",
        ["barrel"] = "offhand_weapon",
        ["flask"] = "offhand_weapon",
        ["wings"] = "back",
        ["gloves"] = "arms",
        ["fist"] = "arms",
        ["heads"] = "head",
        ["hair"] = "head",
        ["beard"] = "head",
        ["antennae"] = "head",
        ["body_head"] = "head",
        ["gunt"] = "weapon",
        ["claws"] = "weapon",
        ["totem"] = "weapon",
        ["bazooka"] = "weapon",
        ["weapon2"] = "weapon",
        ["offhand_weapon2"] = "offhand_weapon",
        ["tail"] = "legs",
        ["mount"] = "legs",
        ["pet"] = "summon",
        ["shapeshift"] = "misc",
        ["costume"] = "misc",
        ["voice"] = "misc",
        ["music"] = "misc",
        ["ability1"] = "ability",
        ["ability2"] = "ability",
        ["ability3"] = "ability",
        ["ability4"] = "ability",
        ["ability_ultimate"] = "ability",
        ["ambient_effects"] = "ability",
        ["prismatic_gem"] = "misc",
    };

    /// <summary>Слот предмета без суффикса личности и с приведением синонимов к одному имени.</summary>
    public static string CanonicalSlot(string? slot)
    {
        var plain = (slot ?? string.Empty).Trim().ToLowerInvariant();
        var at = plain.IndexOf("_persona_", StringComparison.Ordinal);
        if (at > 0)
        {
            plain = plain[..at];
        }

        return Aliases.TryGetValue(plain, out var mapped) ? mapped : plain;
    }

    /// <summary>
    /// Вкладки героя: наборы и арканы из готовых полок, всё остальное — по каноническому слоту.
    /// Второй аргумент — слоты героя из сервиса сетов: оттуда берутся предметы, которые не попали
    /// ни в наборы, ни в арканы (например эффекты способностей и насмешки).
    /// </summary>
    public static List<Tab> Build(
        HeroSetDto set,
        EconCatalog? catalog,
        IEnumerable<HeroFolderCatalog.Section>? rescue = null,
        int personaId = 0)
    {
        var tabs = new List<Tab>();

        // 1. Готовые наборы и арканы — как их собрал HeroSetService.
        foreach (var shelf in set.Shelves)
        {
            if (!string.Equals(shelf.Id, "sets", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(shelf.Id, "arcana", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (shelf.Items.Count == 0)
            {
                continue;
            }

            var title = string.Equals(shelf.Id, "sets", StringComparison.OrdinalIgnoreCase) ? "Сеты" : "Арканы и личности";
            tabs.Add(new Tab(shelf.Id, title, "sets", "set", shelf.Items));
        }

        var used = new HashSet<int>(tabs.SelectMany(t => t.Items).Select(i => i.Id));

        // Слот берём из items_game по id: полки и слоты сета иногда кладут вещь не в свой слот
        // (эффект способности уезжал в «Тело»), а каталог знает его точно.
        var catalogSlot = new Dictionary<int, string>();
        if (catalog is not null)
        {
            foreach (var item in catalog.Items)
            {
                if (item.Id > 0)
                {
                    catalogSlot[item.Id] = CanonicalSlot(item.Slot);
                }
            }
        }

        string SlotOf(ShelfItemDto item, string fallback) =>
            catalogSlot.TryGetValue(item.Id, out var known) && known.Length > 0 ? known : fallback;

        // 2. Всё остальное — по слоту самого предмета, без доверия к названию полки.
        var pool = new List<(ShelfItemDto Item, string Slot, bool PersonaPart)>();
        foreach (var shelf in set.Shelves)
        {
            if (string.Equals(shelf.Id, "sets", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(shelf.Id, "arcana", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var item in shelf.Items)
            {
                var part = item.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase);
                pool.Add((item, SlotOf(item, CanonicalSlot(item.Slot)), part));
            }
        }

        foreach (var slot in set.Slots)
        {
            foreach (var item in slot.Items)
            {
                var card = ToShelfItem(item, slot.Slot);
                var part = item.NativeSlot.Contains("_persona_", StringComparison.OrdinalIgnoreCase)
                           || slot.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase);
                pool.Add((card, SlotOf(card, CanonicalSlot(item.NativeSlot.Length > 0 ? item.NativeSlot : slot.Slot)), part));
            }
        }

        // 3. Чего нет ни в наборах, ни в слотах сета: эффекты способностей, насмешки, питомцы
        // и прочие вещи героя из items_game. Это и есть содержимое вкладок «Эффекты»/«Насмешки».
        if (catalog is not null)
        {
            foreach (var item in catalog.ForHero(set.HeroKey))
            {
                if (item.IsDefault || item.Id <= 0)
                {
                    continue;
                }

                var slot = CanonicalSlot(item.Slot);
                if (Hidden.Contains(slot) || slot.Length == 0)
                {
                    continue;
                }

                var effectLike = slot is "ability" or "taunt" or "summon";
                if (!effectLike && item.CompiledModel is null)
                {
                    continue;
                }

                pool.Add((new ShelfItemDto(
                    item.Id,
                    item.Name,
                    item.Rarity,
                    item.Image,
                    slot,
                    item.CompiledModel,
                    item.StyleName.Length > 0 ? item.StyleName : null,
                    null,
                    item.Styles,
                    item.Persona,
                    0,
                    null), slot, item.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase)));
            }
        }

        // 4. Спасение сирот: вещи со скриншотов, которых нет в items_game (насмешки и часть
        // эффектов). Слот берём у самой карточки, а не у названия папки — папка врёт.
        if (rescue is not null)
        {
            foreach (var section in rescue)
            {
                var fallback = SectionSlot(section.Name);
                foreach (var card in section.Cards)
                {
                    // Спасение только для того, чего нет в items_game: остальное уже пришло
                    // из каталога с точным слотом.
                    if (card.Id <= 0 || catalogSlot.ContainsKey(card.Id) || used.Contains(card.Id))
                    {
                        continue;
                    }

                    var slot = CanonicalSlot(card.Slot.Length > 0 ? card.Slot : fallback);
                    if (slot.Length == 0 || Hidden.Contains(slot))
                    {
                        continue;
                    }

                    pool.Add((new ShelfItemDto(
                        card.Id,
                        card.Name,
                        card.Rarity,
                        null,
                        slot,
                        null,
                        null,
                        null,
                        Math.Max(1, card.Styles),
                        string.Equals(slot, "persona_selector", StringComparison.OrdinalIgnoreCase),
                        0,
                        null), slot, card.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase)));
                }
            }
        }

        var bySlot = new Dictionary<string, List<ShelfItemDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, slot, personaPart) in pool)
        {
            if (item.Id <= 0 || Hidden.Contains(slot) || slot.Length == 0 || !used.Add(item.Id))
            {
                continue;
            }

            if (!bySlot.TryGetValue(slot, out var list))
            {
                list = new List<ShelfItemDto>();
                bySlot[slot] = list;
            }

            // Слот карточки обязан совпадать с вкладкой: по нему клиент пишет выбор,
            // и именно он попадает в сборку пака. Флаг «часть личности» сохраняем отдельно:
            // по нему отличается своя вещь личности от классической в том же слоте.
            list.Add(item with
            {
                Slot = string.Equals(item.Slot, slot, StringComparison.OrdinalIgnoreCase) ? item.Slot : slot,
                PersonaPart = personaPart || item.PersonaIndex > 0,
            });
        }

        foreach (var (slot, title, kind) in Order)
        {
            if (bySlot.Remove(slot, out var items) && items.Count > 0)
            {
                tabs.Add(new Tab("slot:" + slot, title, kind, slot, OrderItems(items)));
            }
        }

        // Слоты, которых нет в фиксированном порядке: показываем как «Разное», чтобы ничего не терялось.
        foreach (var (slot, items) in bySlot.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (items.Count == 0)
            {
                continue;
            }

            var title = char.ToUpperInvariant(slot[0]) + slot[1..];
            tabs.Add(new Tab("slot:" + slot, title, "slot", slot, OrderItems(items)));
        }

        return personaId <= 0 ? tabs : MarkCompatibility(tabs, set, catalog, personaId);
    }

    /// <summary>
    /// Помечает карточки, которые нельзя надеть вместе с выбранной личностью: она занимает
    /// перекрытые слоты, а аркана заменяет тело героя. Клик по таким блокируется, причина
    /// показывается игроку — вместо молчаливого выкидывания при сборке.
    /// </summary>
    /// <summary>
    /// Слот набора, который перекрывает личность (пустая строка — набор совместим).
    /// Части самой личности внутри набора конфликтом не считаются.
    /// </summary>
    public static string BundleConflict(IReadOnlyList<BundlePickDto> parts, HashSet<string> shadowed)
    {
        foreach (var part in parts)
        {
            if (part.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var slot = CanonicalSlot(part.Slot);
            if (shadowed.Contains(slot))
            {
                return slot;
            }
        }

        return string.Empty;
    }

    private static string TitleOf(string slot) =>
        Order.FirstOrDefault(o => o.Slot == slot).Title ?? slot;

    private static List<Tab> MarkCompatibility(List<Tab> tabs, HeroSetDto set, EconCatalog? catalog, int personaId)
    {
        if (catalog is null)
        {
            return tabs;
        }

        var shadowed = RustCoreModBuilder.PersonaParts(catalog, set.Folder, personaId);
        var result = new List<Tab>(tabs.Count);
        foreach (var tab in tabs)
        {
            var items = tab.Items.Select(item =>
            {
                if (string.Equals(tab.Id, "arcana", StringComparison.OrdinalIgnoreCase))
                {
                    return item with
                    {
                        Compatible = false,
                        IncompatibilityReason = "Аркана заменяет тело героя — вместе с личностью не собирается",
                    };
                }

                // Предметы самой личности (слоты вида head_persona_1) всегда совместимы:
                // именно ими игрок и кастомизирует выбранную личность.
                // Набор целиком: если внутри есть классическая вещь на перекрытом слоте,
                // надевать его вместе с личностью нельзя — предупреждаем до сборки пака.
                if (item.Bundle is { Count: > 0 } bundle)
                {
                    var free = bundle
                        .Where(p => !p.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase))
                        .Where(p => !shadowed.Contains(CanonicalSlot(p.Slot)))
                        .ToList();
                    if (free.Count == 0)
                    {
                        return item with
                        {
                            Compatible = false,
                            IncompatibilityReason = "Весь набор занимает слоты личности — надеть его нельзя",
                        };
                    }
                }

                var ownPart = item.PersonaPart || item.PersonaIndex > 0;
                var slot = CanonicalSlot(item.Slot);
                if (!ownPart && tab.Id.StartsWith("slot:", StringComparison.Ordinal) && shadowed.Contains(slot))
                {
                    // Личность занимает только свою сабмодель того же слота: обычная вещь
                    // надевается вместо неё, поэтому это подсказка, а не запрет.
                    return item with
                    {
                        IncompatibilityReason = $"Заменит деталь личности: {TitleOf(slot)}",
                    };
                }

                return item;
            }).ToList();

            result.Add(tab with { Items = items });
        }

        return result;
    }

    /// <summary>Слот по названию раздела скриншотов — только как запасной вариант для спасения сирот.</summary>
    private static string SectionSlot(string name) => name.Trim().ToLowerInvariant() switch
    {
        "ability effects" => "ability",
        "taunt" or "taunts" => "taunt",
        "boar" or "hawk" or "wolves" or "spirit bear" or "spiderling" or "eidolons" or "familiars" => "summon",
        "misc" => "misc",
        "shortstop" or "fullsets" or "fullset" or "hero base" or "costume" => string.Empty,
        _ => string.Empty,
    };

    private static ShelfItemDto ToShelfItem(SetItemDto item, string slot) =>
        new(item.Id, item.Name, item.Rarity, item.Image, slot, item.Model, item.Style, null, item.Styles, item.Persona, 0, null);

    private static List<ShelfItemDto> OrderItems(List<ShelfItemDto> items) =>
        items
            .OrderByDescending(i => Rank(i.Rarity))
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static int Rank(string rarity) => rarity.ToLowerInvariant() switch
    {
        "rarity_immortal" => 7,
        "rarity_arcana" => 6,
        "rarity_legendary" => 5,
        "rarity_mythical" => 4,
        "rarity_rare" => 3,
        "rarity_uncommon" => 2,
        "rarity_common" => 1,
        _ => 0,
    };
}
