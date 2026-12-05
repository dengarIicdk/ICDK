using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Core.Vpk;
namespace Wibe.Core.Mods;

/// <summary>
/// Мост к оригинальному Rust-ядру конструктора предметов (dota2-mod-manager, mm-core).
/// Ядро лежит внутри нашего exe как EmbeddedResource и распаковывается при первом запуске.
/// Наружу отдаёт ровно один pak06_dir.vpk в языковой папке; gameinfo.gi не трогается.
/// </summary>
public static class RustCoreModBuilder
{
    private const string ResourceName = "Wibe.RustBuilder.exe";
    private const string ExeName = "wibe-rust-builder.exe";
    private static readonly object Gate = new();

    public static string InstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WibeChanger", "rust-core");

    public static string InstalledExe => Path.Combine(InstallDirectory, ExeName);

    public static string BasesDirectory => Path.Combine(InstallDirectory, "bases");

    public static string LogPath => Path.Combine(InstallDirectory, "rust-core.log");

    public static string? LastError { get; private set; }

    /// <summary>Распаковывает ядро рядом с кэшем; повторно — только если байты ресурса изменились.</summary>
    public static string? Ensure()
    {
        lock (Gate)
        {
            try
            {
                var assembly = typeof(RustCoreModBuilder).Assembly;
                using var stream = assembly.GetManifestResourceStream(ResourceName);
                if (stream is null)
                {
                    LastError = "ресурс ядра не найден, есть: " +
                                string.Join(", ", assembly.GetManifestResourceNames().Where(n => n.Contains("Rust", StringComparison.OrdinalIgnoreCase)));
                    Log(LastError);
                    return null;
                }

                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                var stampPath = Path.Combine(InstallDirectory, "core.sha256");
                var stamp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
                if (File.Exists(InstalledExe) && File.Exists(stampPath) &&
                    string.Equals(File.ReadAllText(stampPath).Trim(), stamp, StringComparison.OrdinalIgnoreCase))
                {
                    return InstalledExe;
                }

                Directory.CreateDirectory(InstallDirectory);
                var tmp = InstalledExe + ".part";
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(InstalledExe))
                {
                    File.Delete(InstalledExe);
                }

                File.Move(tmp, InstalledExe);
                File.WriteAllText(stampPath, stamp);
                return InstalledExe;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                Log(LastError);
                return null;
            }
        }
    }

    public sealed record Result(
        bool Success,
        string Message,
        int Files,
        long VpkSize,
        string? PakName,
        IReadOnlyList<string> Left,
        IReadOnlyList<string>? Skipped = null);

    public sealed record PickRow(string Hero, string? Slot, string ItemId, string? Name, string? EffectId, int Style, bool RareTaunt = false);

    /// <summary>Мировая косметика: башни сторон и эмблема. null — как в игре.</summary>
    public sealed record WorldSelection(int? RadiantTower, int? DireTower, int? Emblem, int? RadiantCreep = null, int? DireCreep = null)
    {
        public bool IsEmpty => RadiantTower is null && DireTower is null && Emblem is null
                               && RadiantCreep is null && DireCreep is null;
    }

    /// <summary>
    /// Байты подписанных Valve файлов и отсутствие чужих pak64. Снимок берётся до запуска ядра и
    /// сверяется после: любое расхождение — откат (пак удаляется) и ошибка, а не тихая порча.
    /// </summary>
    internal static class ClientFiles
    {
        private const string GameInfo = "game/dota/gameinfo.gi";
        private const string BranchInfo = "game/dota/gameinfo_branchspecific.gi";
        private const string Signatures = "game/bin/win64/dota.signatures";
        private const string LanguageGameInfo = "game/dota_russian/gameinfo.gi";

        // dota.signatures меняется с каждым обновлением игры, поэтому его хеш не прибит: важно
        // лишь, что файл на месте и остаётся байт-в-байт тем же до и после сборки.
        //
        // gameinfo.gi и gameinfo_branchspecific.gi Valve тоже обновляет (build 27153990 сменил
        // gameinfo.gi), поэтому их байты не сверяются с хешем: проверяются инварианты — файл на
        // месте, не тронут за нашу сборку и не содержит чужих SearchPaths. Прибит только
        // gameinfo.gi языковой папки: его правят сторонние «мод-менеджеры», а мы обязаны не
        // править. Файла может не быть (другая языковая папка) — тогда проверка пропускается.
        private static readonly (string Rel, string Sha1)[] Pinned =
        {
            (LanguageGameInfo, "6aea2a4d460f5656d5d780e2ae6148c978c864b0"),
        };

        /// <summary>Значения SearchPaths стокового gameinfo.gi; всё остальное — вмешательство извне.</summary>
        private static readonly string[] ValveSearchPaths =
        {
            "dota", "core", "dota_lv", "dota_addons", "dota_core",
            "dota_*LANGUAGE*", "dota_*LANGUAGE*_addons",
        };

        public sealed record State(string GameInfo, string BranchInfo, string Signatures, string Language, string Pak64);

        public static string Sha1(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(stream)).ToLowerInvariant();
        }

        private static string HashOrMissing(string install, string rel)
        {
            var path = Path.Combine(install, rel.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? Sha1(path) : "";
        }

        private static string FirstPak64(string install)
        {
            var game = Path.Combine(install, "game");
            if (!Directory.Exists(game))
            {
                return "";
            }

            foreach (var dir in Directory.EnumerateDirectories(game))
            {
                var pak = Path.Combine(dir, "pak64_dir.vpk");
                if (File.Exists(pak))
                {
                    return pak;
                }
            }

            return "";
        }

        public static State Snapshot(string install) => new(
            HashOrMissing(install, GameInfo),
            HashOrMissing(install, BranchInfo),
            HashOrMissing(install, Signatures),
            HashOrMissing(install, LanguageGameInfo),
            FirstPak64(install));

        /// <summary>Возвращает null, если клиент чист, иначе — что именно изменилось.</summary>
        public static string? Diff(State before, State after)
        {
            var problems = new List<string>();
            if (before.GameInfo != after.GameInfo)
            {
                problems.Add("gameinfo.gi");
            }

            if (before.BranchInfo != after.BranchInfo)
            {
                problems.Add("gameinfo_branchspecific.gi");
            }

            if (before.Signatures != after.Signatures)
            {
                problems.Add("dota.signatures");
            }

            if (before.Language != after.Language)
            {
                problems.Add("языковой gameinfo.gi");
            }

            if (after.Pak64.Length > 0)
            {
                problems.Add("появился " + after.Pak64);
            }

            return problems.Count == 0 ? null : string.Join(", ", problems);
        }

        /// <summary>
        /// Возвращает null, если клиент чист. Хеши game/dota/gameinfo.gi больше не сверяются
        /// (Valve меняет их вместе с игрой): проверяется, что файлы на месте, языковой gameinfo.gi
        /// стоковый и в основном gameinfo.gi нет чужих SearchPaths. Обновление игры перестаёт
        /// блокировать сборку, вмешательство стороннего мод-менеджера — по-прежнему блокирует.
        /// </summary>
        public static string? PinnedMismatch(State state, string install)
        {
            var problems = new List<string>();
            if (state.GameInfo.Length == 0)
            {
                problems.Add(GameInfo);
            }

            if (state.BranchInfo.Length == 0)
            {
                problems.Add(BranchInfo);
            }

            if (state.Signatures.Length == 0)
            {
                problems.Add(Signatures);
            }

            if (state.Language.Length > 0)
            {
                foreach (var (rel, sha) in Pinned)
                {
                    if (!string.Equals(state.Language, sha, StringComparison.OrdinalIgnoreCase))
                    {
                        problems.Add(rel + " (патчен извне)");
                    }
                }
            }

            var foreign = ForeignSearchPath(install);
            if (foreign is not null)
            {
                problems.Add(foreign);
            }

            return problems.Count == 0 ? null : string.Join(", ", problems);
        }

        /// <summary>Чужая запись SearchPaths в любом из gameinfo.gi, или null.</summary>
        internal static string? ForeignSearchPath(string install)
        {
            foreach (var rel in new[] { GameInfo, BranchInfo })
            {
                var path = Path.Combine(install, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path))
                {
                    continue;
                }

                var problem = ForeignSearchPathIn(File.ReadAllText(path), rel);
                if (problem is not null)
                {
                    return problem;
                }
            }

            return null;
        }

        /// <summary>
        /// Разбирает KeyValues, а не строки: кавычки, комментарии и вложенность больше не влияют на
        /// вердикт. Смотрятся только пары ключ-значение внутри блока SearchPaths, остальное — не наше.
        /// </summary>
        private static string? ForeignSearchPathIn(string text, string rel)
        {
            var tokens = Tokens(text);
            var start = tokens.FindIndex(t => string.Equals(t, "SearchPaths", StringComparison.OrdinalIgnoreCase));
            if (start < 0 || start + 1 >= tokens.Count || tokens[start + 1] != "{")
            {
                return null;
            }

            var depth = 1;
            for (var i = start + 2; i + 1 < tokens.Count;)
            {
                var token = tokens[i];
                if (token == "{")
                {
                    depth++;
                    i++;
                    continue;
                }

                if (token == "}")
                {
                    depth--;
                    if (depth == 0)
                    {
                        break;
                    }

                    i++;
                    continue;
                }

                if (depth != 1)
                {
                    i++;
                    continue;
                }

                var value = tokens[i + 1];
                if (!IsSearchPathKey(token) || !ValveSearchPaths.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    return $"{rel} (чужая папка SearchPaths: {token} {value})";
                }

                i += 2;
            }

            return null;
        }

        private static bool IsSearchPathKey(string key) =>
            key.Equals("Game", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Game_AudioLanguage", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Game_LowViolence", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Mod", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Write", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("AddonRoot", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("AddonRoot_AudioLanguage", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("PublicContent", StringComparison.OrdinalIgnoreCase);

        /// <summary>Токены KeyValues: скобки, значения в кавычках и без, комментарии выброшены.</summary>
        private static List<string> Tokens(string text)
        {
            var tokens = new List<string>();
            for (var i = 0; i < text.Length;)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                }
                else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                }
                else if (c is '{' or '}')
                {
                    tokens.Add(c.ToString());
                    i++;
                }
                else if (c == '"')
                {
                    var value = new StringBuilder();
                    for (i++; i < text.Length && text[i] != '"'; i++)
                    {
                        value.Append(text[i]);
                    }

                    i++;
                    tokens.Add(value.ToString());
                }
                else
                {
                    var begin = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"'))
                    {
                        i++;
                    }

                    tokens.Add(text[begin..i]);
                }
            }

            return tokens;
        }
    }

    /// <summary>
    /// Базовые слоты, которые перекрывает личность героя: в каталоге они объявлены как
    /// <c>&lt;слот&gt;_persona_N</c>. Классические вещи остальных слотов с личностью совместимы.
    /// </summary>
    public static HashSet<string> PersonaParts(EconCatalog catalog, string heroFolder, int personaId = 0)
    {
        var hero = heroFolder.StartsWith("npc_dota_hero_", StringComparison.OrdinalIgnoreCase)
            ? heroFolder
            : "npc_dota_hero_" + heroFolder;
        var number = personaId > 0 ? catalog.ItemById(personaId)?.PersonaNumber ?? 0 : 0;
        var suffix = number > 0 ? "_persona_" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in catalog.ForHero(hero))
        {
            var slot = item.Slot ?? string.Empty;
            var at = slot.LastIndexOf("_persona_", StringComparison.OrdinalIgnoreCase);
            if (at <= 0)
            {
                continue;
            }

            // Номер известен — берём только слоты этой личности; иначе перестраховываемся
            // и считаем перекрытыми все персональные слоты героя.
            if (suffix.Length > 0 && !slot.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            parts.Add(slot[..at]);
        }

        return parts;
    }

    private sealed record EffectiveLoadout(List<(string Slot, int ItemId)> Picks, Dictionary<string, int> Styles);

    /// <summary>
    /// The picks the player made, completed the way the app's frontend does it: an arcana is
    /// worn as its whole bundle, and a persona as its own default items. The player's own pick
    /// in a slot always wins; this only fills the slots it left empty. No path is ever touched.
    /// </summary>
    private static EffectiveLoadout BuildEffectiveLoadout(EconCatalog catalog, HeroPicks hero)
    {
        var picks = hero.Picks.Where(p => p.ItemId != 0 && p.Slot.Length > 0).ToList();
        var styles = hero.Styles is null
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(hero.Styles, StringComparer.OrdinalIgnoreCase);
        // The UI shows a persona in the hero's body slot, but Rust only turns a persona on
        // when it sees the selector slot. Normalise the pick before matching anything.
        var selector = picks
            .Select(p => (Pick: p, Item: catalog.ItemById(p.ItemId)))
            .FirstOrDefault(x => string.Equals(x.Item?.Slot, "persona_selector", StringComparison.OrdinalIgnoreCase));
        if (selector.Item is not null && !selector.Pick.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase))
        {
            picks.RemoveAll(p => p.Slot == selector.Pick.Slot && p.ItemId == selector.Pick.ItemId);
            picks.RemoveAll(p => p.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase));
            picks.Add(("persona_selector", selector.Pick.ItemId));
        }

        var bySlot = picks.ToDictionary(p => p.Slot, p => p.ItemId, StringComparer.OrdinalIgnoreCase);

        // Личность занимает не всего героя, а часть слотов: например у моделей Dark Carnival
        // это шея/руки/оружие. Классическая вещь, выбранная в такой слот, — осознанный выбор
        // игрока: она заменяет деталь личности, а не выбрасывается молча (иначе сет,
        // надетый вместе с личностью, применялся частично и это выглядело как поломка).
        if (picks.Any(p => p.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase)))
        {
            var personaId = picks
                .Where(p => p.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.ItemId)
                .FirstOrDefault();
            var shadowed = PersonaParts(catalog, hero.Folder, personaId);
            var coveredByClassic = picks
                .Where(p => !p.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase)
                            && !p.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase)
                            && shadowed.Contains(p.Slot))
                .Select(p => p.Slot)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // every persona slot the player left empty wears the game's own default item;
            // слоты, которые игрок занял классикой, остаются за ним.
            foreach (var piece in PersonaDefaults(catalog, hero.Folder))
            {
                if (bySlot.ContainsKey(piece.Slot) || coveredByClassic.Contains(BaseSlot(piece.Slot)))
                {
                    continue;
                }

                bySlot[piece.Slot] = piece.Id;
                picks.Add((piece.Slot, piece.Id));
            }

            styles = styles
                .Where(s => bySlot.ContainsKey(s.Key))
                .ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
        }

        foreach (var (slot, itemId) in picks.ToList())
        {
            var item = catalog.ItemById(itemId);
            var bundle = ArcanaBundleFor(catalog, hero.Folder, itemId);
            var arcana = item?.Rarity.Contains("arcana", StringComparison.OrdinalIgnoreCase) == true
                         || bundle?.Rarity.Contains("arcana", StringComparison.OrdinalIgnoreCase) == true;
            if (!arcana || bundle is null)
            {
                continue;
            }

            // выбран сам набор без слота — вместо него в пак пойдут его части
            var children = bundle.Items.Where(c => c.Id != itemId).ToList();
            if (itemId == bundle.Id && children.Count > 0)
            {
                picks.RemoveAll(p => p.Slot == slot && p.ItemId == itemId);
                bySlot.Remove(slot);
                styles.Remove(slot);
            }

            var sourceStyle = styles.TryGetValue(slot, out var wanted) ? wanted : 0;
            foreach (var child in children)
            {
                var childSlot = ItemSlotOf(child);
                if (bySlot.ContainsKey(childSlot))
                {
                    continue;
                }

                bySlot[childSlot] = child.Id;
                picks.Add((childSlot, child.Id));
                if (sourceStyle > 0)
                {
                    // Every piece of the bundle follows the pick: one with its own looked
                    // takes the style it has, one with none wears the bundle's skin (the
                    // arcana's pauldrons carry the second material set on their model).
                    var childItem = catalog.ItemById(child.Id);
                    styles[childSlot] = childItem is null || childItem.Styles == 0
                        ? sourceStyle
                        : Math.Min(sourceStyle, childItem.Styles - 1);
                }
            }
        }

        return new EffectiveLoadout(picks, styles);
    }

    /// <summary>The hero's own persona defaults, e.g. the Kid's hair, cape and sleeves.</summary>
    private static IEnumerable<EconItem> PersonaDefaults(EconCatalog catalog, string hero) =>
        catalog.ForHero(NpcHero(hero)).Where(i => i.IsDefault
            && i.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase)
            && i.CompiledModel is not null);

    /// <summary>Базовый слот детали личности: neck_persona_1 → neck.</summary>
    private static string BaseSlot(string slot)
    {
        var at = slot.LastIndexOf("_persona_", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? slot[..at] : slot;
    }

    private static string NpcHero(string hero) =>
        hero.StartsWith("npc_dota_hero_", StringComparison.Ordinal) ? hero : "npc_dota_hero_" + hero;

    /// <summary>
    /// Some bundle pieces (a sword, a bow, a giant anchor) carry no item_slot in the table.
    /// The builder still needs the slot they dress, so give them the hero's weapon slot; it is
    /// the stock weapon the piece replaces, not a model path guessed by us.
    /// </summary>
    private static string ItemSlotOf(BundleItem item)
    {
        if (item.Slot.Length > 0)
        {
            return item.Slot;
        }

        var name = item.Name.ToLowerInvariant();
        if (name.Contains("offhand") || name.Contains("shield"))
        {
            return "offhand_weapon";
        }

        return "weapon";
    }

    private static BundleEntry? BundleFor(EconCatalog catalog, string hero, int itemId)
    {
        var names = new[] { hero, hero.StartsWith("npc_dota_hero_", StringComparison.Ordinal) ? hero : "npc_dota_hero_" + hero };
        foreach (var name in names)
        {
            var owning = catalog.BundleForItem(itemId, name);
            if (owning is not null)
            {
                return owning;
            }

            var direct = catalog.BundlesFor(name).FirstOrDefault(b => b.Id == itemId);
            if (direct is not null)
            {
                return direct;
            }
        }

        return null;
    }

    /// <summary>
    /// The arcana bundle a piece belongs to. An item can sit in two bundles (the WK crown is in
    /// The One True King and in King Kringle): the arcana's own bundle is the smaller one, while
    /// the larger one is a whole later set that merely reuses its pieces.
    /// </summary>
    private static BundleEntry? ArcanaBundleFor(EconCatalog catalog, string hero, int itemId)
    {
        var direct = catalog.BundlesFor(NpcHero(hero)).FirstOrDefault(b => b.Id == itemId);
        if (direct is not null)
        {
            return direct;
        }

        var owning = catalog.BundleForItem(itemId, NpcHero(hero));
        if (owning is null)
        {
            return null;
        }

        var all = catalog.BundlesFor(NpcHero(hero))
            .Where(b => b.Items.Any(i => i.Id == itemId))
            .ToList();
        if (all.Count > 1)
        {
            var arcanas = all.Where(b => b.Rarity.Contains("arcana", StringComparison.OrdinalIgnoreCase)).ToList();
            if (arcanas.Count > 0)
            {
                all = arcanas;
            }

            return all.OrderBy(b => b.Items.Count).First();
        }

        return owning;
    }

    /// <summary>Собирает pak06_dir.vpk из выбранных предметов; log получает строки ядра по мере сборки.</summary>
    public static Result Build(
        DotaInstallation install,
        EconCatalog catalog,
        IReadOnlyList<HeroPicks> loadout,
        Action<string>? log = null,
        WorldSelection? world = null,
        string? outputOverride = null)
    {
        var exe = Ensure();
        if (exe is null)
        {
            return new Result(false, "Rust-ядро не распаковалось: " + (LastError ?? "неизвестная причина"), 0, 0, null, Array.Empty<string>());
        }

        var configured = loadout.Where(h => h.Picks.Count > 0).ToList();
        var worldEmpty = world is null || world.IsEmpty;
        if (configured.Count == 0 && worldEmpty)
        {
            return new Result(false, "примерка пуста: сначала выбери скины героям или косметику мира", 0, 0, null, Array.Empty<string>());
        }

        if (DotaInstallation.IsGameRunning())
        {
            return new Result(false, "Dota 2 запущена: закрой игру и повтори", 0, 0, null, Array.Empty<string>());
        }

        var before = ClientFiles.Snapshot(install.GameDir);
        var pinned = ClientFiles.PinnedMismatch(before, install.GameDir);
        if (pinned is not null)
        {
            Log("GUARD: signed Valve files are not clean: " + pinned);
            return new Result(false, "клиент Dota 2 изменён извне (" + pinned + "). Восстанови файлы и повтори.", 0, 0, null, Array.Empty<string>());
        }

        if (before.Pak64.Length > 0)
        {
            Log("GUARD: another tool's pak64 is present: " + before.Pak64);
            return new Result(false, "в игре лежит чужой pak64 (" + before.Pak64 + "). Удали его и повтори.", 0, 0, null, Array.Empty<string>());
        }

        const string pakName = "pak06_dir.vpk";
        var outPath = outputOverride ?? Path.Combine(install.ModFolderPath, pakName);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        if (outputOverride is null)
        {
            Directory.CreateDirectory(install.ModFolderPath);
        }
        Directory.CreateDirectory(BasesDirectory);

        // the player's picks, completed exactly as the frontend completes them: an arcana is
        // sent as its whole bundle and a persona as its own default items. Rust still decides
        // every path, every stock model and every file in the pak.
        var rows = new List<PickRow>();
        var verified = new List<(string Hero, string Slot, int ItemId)>();
        var heroPedestals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hero in configured)
        {
            var effective = BuildEffectiveLoadout(catalog, hero);
            // проверяем только обычные вещи: у деталей личности в паке лежат стоковые пути,
            // а не путь модели предмета, и сверка по имени файла дала бы ложный «не применено».
            verified.AddRange(effective.Picks
                .Where(p => !p.Slot.Equals("persona_selector", StringComparison.OrdinalIgnoreCase)
                            && !p.Slot.Contains("_persona_", StringComparison.OrdinalIgnoreCase))
                .Select(p => (hero.Folder, p.Slot, p.ItemId)));
            foreach (var (slot, itemId) in effective.Picks)
            {
                if (itemId == 0 || slot.Length == 0)
                {
                    continue;
                }

                var item = catalog.ItemById(itemId);
                var style = effective.Styles.TryGetValue(slot, out var wanted) ? wanted : 0;
                if (Wibe.Core.World.PedestalCatalog.ThroneFor(hero.Folder, itemId) is { } throne)
                {
                    heroPedestals["skeleton_king"] = throne;
                }

                rows.Add(new PickRow(
                    hero.Folder,
                    slot,
                    itemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    item?.Name,
                    style > 0 ? "style-" + style.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
                    style,
                    hero.RareTaunt && string.Equals(slot, "taunt", StringComparison.OrdinalIgnoreCase)));
            }
        }

        var manifest = new JsonObject
        {
            ["game"] = install.GameDir,
            ["out"] = outPath,
            ["bases_dir"] = BasesDirectory,
            ["picks"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
            {
                ["hero"] = r.Hero,
                ["slot"] = r.Slot,
                ["item_id"] = r.ItemId,
                ["name"] = r.Name,
                ["effect_id"] = r.EffectId,
                ["style"] = r.Style,
                ["rare_taunt"] = r.RareTaunt,
            }).ToArray()),
        };

        if (heroPedestals.Count > 0)
        {
            var pedestals = new JsonObject();
            foreach (var (hero, model) in heroPedestals)
            {
                pedestals[hero] = model;
            }

            manifest["hero_pedestals"] = pedestals;
        }

        if (world is { IsEmpty: false })
        {
            manifest["world"] = new JsonObject
            {
                ["radiant_tower"] = world.RadiantTower?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["dire_tower"] = world.DireTower?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["emblem"] = world.Emblem?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["radiant_creep"] = world.RadiantCreep?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["dire_creep"] = world.DireCreep?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
        }

        var manifestPath = Path.Combine(InstallDirectory, "build_manifest.json");
        File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

        if (File.Exists(outPath))
        {
            try
            {
                File.Delete(outPath);
            }
            catch (IOException ex)
            {
                return new Result(false, "старый пак занят: " + ex.Message, 0, 0, pakName, Array.Empty<string>());
            }
        }

        var output = new List<string>();
        var coreLog = new List<string>();
        var error = new List<string>();
        var left = new List<string>();
        JsonObject? final = null;
        try
        {
            var info = new ProcessStartInfo(exe, "\"" + manifestPath + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = InstallDirectory,
            };
            using var process = new Process { StartInfo = info };
            process.OutputDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data))
                {
                    return;
                }

                lock (output)
                {
                    output.Add(e.Data);
                }

                try
                {
                    var node = JsonNode.Parse(e.Data) as JsonObject;
                    if (node is null)
                    {
                        log?.Invoke(e.Data);
                        return;
                    }

                    if (node["log"] is JsonNode line)
                    {
                        var text = line.GetValue<string>();
                        lock (coreLog)
                        {
                            coreLog.Add(text);
                        }

                        Log(text);
                        log?.Invoke(text);
                    }
                    else if (node["stage"] is JsonNode stage)
                    {
                        var done = node["done"]?.GetValue<int>() ?? 0;
                        var total = node["total"]?.GetValue<int>() ?? 0;
                        log?.Invoke($"{stage.GetValue<string>()}: {done}/{total}");
                    }
                    else if (node["ok"] is JsonNode ok)
                    {
                        final = node;
                        if (ok.GetValue<bool>())
                        {
                            if (node["left"] is JsonArray arr)
                            {
                                foreach (var item in arr)
                                {
                                    var source = item?["source"]?.GetValue<string>() ?? "?";
                                    var what = item?["what"] is JsonArray w
                                        ? string.Join(", ", w.Select(x => x?.GetValue<string>() ?? ""))
                                        : "";
                                    left.Add($"{source}: {what}");
                                    log?.Invoke($"без таблицы осталось: {source} — {what}");
                                }
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    Log(e.Data);
                    log?.Invoke(e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data))
                {
                    return;
                }

                lock (error)
                {
                    error.Add(e.Data);
                }

                Log(e.Data);
                log?.Invoke(e.Data);
            };

            if (!process.Start())
            {
                return new Result(false, "Rust-ядро не запустилось", 0, 0, pakName, Array.Empty<string>());
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();

            if (process.ExitCode != 0 || final?["ok"]?.GetValue<bool>() != true)
            {
                var detail = final?["error"]?.GetValue<string>()
                             ?? (error.Count > 0 ? error[^1] : "ядро завершилось с кодом " + process.ExitCode);
                Log("FAILED: " + detail);
                return new Result(false, "сборка Rust-ядром не удалась: " + detail, 0, 0, pakName, left);
            }

            if (!File.Exists(outPath))
            {
                return new Result(false, "Rust-ядро не создало " + outPath, 0, 0, pakName, left);
            }

            var skipped = SkippedPicks(catalog, verified, coreLog);
            var after = ClientFiles.Snapshot(install.GameDir);
            var changed = ClientFiles.Diff(before, after);
            if (changed is not null)
            {
                Log("GUARD: the client changed during the build: " + changed);
                try
                {
                    File.Delete(outPath);
                }
                catch (IOException)
                {
                }

                return new Result(false, "ядро тронуло файлы клиента (" + changed + "); пак удалён, игра не запускалась.", 0, 0, pakName, left);
            }

            var size = new FileInfo(outPath).Length;
            var files = final?["files"]?.GetValue<int>() ?? 0;
            var heroes = configured.Count;
            Log($"OK: {outPath}, {files} файлов, {size} байт, героев {heroes}");
            return new Result(
                true,
                $"готово: {heroes} гер., {files} файлов, {size / 1024 / 1024.0:0.0} МБ — Rust-ядро",
                files,
                size,
                pakName,
                left,
                skipped);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log("EXCEPTION: " + ex);
            return new Result(false, "Rust-ядро: " + ex.Message, 0, 0, pakName, left);
        }
    }

    /// <summary>
    /// Что из выбранного не попало в сборку. Ядро печатает строку «pick &lt;герой&gt; &lt;id&gt; -&gt; &lt;слот&gt;»
    /// на каждую применённую вещь, поэтому сверяемся с его журналом, а не с именами файлов:
    /// вещь ложится в пак под стоковым путём своей сабмодели, и по имени файла её не узнать.
    /// </summary>
    private static List<string> SkippedPicks(
        EconCatalog catalog,
        List<(string Hero, string Slot, int ItemId)> picks,
        IReadOnlyList<string> logLines)
    {
        var result = new List<string>();
        if (picks.Count == 0)
        {
            return result;
        }

        var applied = new HashSet<(string Hero, int ItemId)>();
        var pattern = new System.Text.RegularExpressions.Regex(
            @"^pick\s+(?<hero>\S+)\s+(?<item>\d+)\s+->",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        foreach (var line in logLines)
        {
            var match = pattern.Match(line.Trim());
            if (!match.Success)
            {
                continue;
            }

            if (int.TryParse(match.Groups["item"].Value, out var id))
            {
                applied.Add((match.Groups["hero"].Value, id));
            }
        }

        foreach (var (hero, slot, itemId) in picks)
        {
            var item = catalog.ItemById(itemId);
            if (item is null)
            {
                continue;
            }

            var hasModel = !string.IsNullOrWhiteSpace(item.CompiledModel) || !string.IsNullOrWhiteSpace(item.EntityModel);
            if (!hasModel)
            {
                result.Add($"«{item.Name}» ({slot}) — без модели, внешний вид не меняется");
                continue;
            }

            if (!applied.Contains((hero, itemId)) && !applied.Contains((item.Hero, itemId)))
            {
                result.Add($"«{item.Name}» ({slot}) — не попало в сборку");
            }
        }

        return result;
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(InstallDirectory);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:u} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }
}
