namespace Wibe.Core.Mods;

/// <summary>Часть загрузки пака: как в D2MM — раньше грузится меньшее число.</summary>
public enum SlotZone
{
    /// <summary>pak03…pak29 — для того, что должно перекрыть обычные моды.</summary>
    Priority,

    /// <summary>pak30…pak99 — обычные моды.</summary>
    Normal,
}

/// <summary>Состояние пака на диске.</summary>
public enum PakState
{
    Enabled,
    /// <summary>Выключен точечно (<c>.off</c>): файл остался, движок его не монтирует.</summary>
    Off,
    /// <summary>Выключен общим выключателем (<c>.moff</c>).</summary>
    MasterOff,
}

/// <summary>
/// Раскладка слотов языкового контейнера: pak01 — Valve, pak02 — мод примерочной,
/// дальше свободные pak03…pak99. Правило взято из Dota 2 Mod Manager (slot_zones.rs),
/// но с поправкой на ICDK: собственный пак примерочной занимает 02 и не отдаётся.
/// </summary>
public static class SlotPolicy
{
    public const int FirstPriority = 3;
    public const int LastPriority = 29;
    public const int FirstNormal = 30;
    public const int LastNormal = 99;

    /// <summary>Слот собранного мода примерочной (LanguageMount.ModPakPath).</summary>
    public const int SessionSlot = 2;

    /// <summary>
    /// Что не отдаём никогда: pak01 — Valve (хардлинк с родным именем), pak02 — примерочная,
    /// 64/65–67 — пак уведомления D2MM и паки Minify, чтобы две программы не дрались.
    /// </summary>
    public static readonly IReadOnlySet<int> Reserved = new HashSet<int> { 1, 2, 64, 65, 66, 67 };

    public static readonly string MasterMark = "icdk.moff";

    public static bool IsReserved(int slot) =>
        slot < FirstPriority || slot > LastNormal || Reserved.Contains(slot);

    public static SlotZone? ZoneOf(int slot)
    {
        if (IsReserved(slot))
        {
            return null;
        }

        return slot <= LastPriority ? SlotZone.Priority : SlotZone.Normal;
    }

    public static string PakName(int slot) => $"pak{slot:00}_dir.vpk";

    /// <summary>Свободный слот нужной зоны, иначе свободный в другой зоне.</summary>
    public static int? NextFree(IEnumerable<int> used, SlotZone zone)
    {
        var taken = used.ToHashSet();
        var range = zone == SlotZone.Priority
            ? Enumerable.Range(FirstPriority, LastPriority - FirstPriority + 1)
            : Enumerable.Range(FirstNormal, LastNormal - FirstNormal + 1);
        foreach (var slot in range)
        {
            if (!IsReserved(slot) && !taken.Contains(slot))
            {
                return slot;
            }
        }

        foreach (var slot in Enumerable.Range(FirstPriority, LastNormal - FirstPriority + 1))
        {
            if (!IsReserved(slot) && !taken.Contains(slot))
            {
                return slot;
            }
        }

        return null;
    }

    /// <summary>Номер слота из имени файла любого состояния: pak30_dir.vpk[.off][.moff].</summary>
    public static int? NumberOf(string fileName)
    {
        var name = fileName;
        if (name.EndsWith(".vpk.off.moff", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".vpk.moff", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".vpk.off", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..name.IndexOf(".vpk", StringComparison.OrdinalIgnoreCase)] + ".vpk";
        }

        if (!name.StartsWith("pak", StringComparison.OrdinalIgnoreCase) ||
            !name.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var digits = name[3..^"_dir.vpk".Length];
        return int.TryParse(digits, out var slot) && slot is >= 1 and <= 999 ? slot : null;
    }

    /// <summary>Два независимых признака имени: точечный .off и общий .moff.</summary>
    public readonly record struct PakFlags(bool Off, bool MasterOff);

    public static PakFlags Parse(string fileName)
    {
        var master = fileName.EndsWith(".moff", StringComparison.OrdinalIgnoreCase);
        var bare = master ? fileName[..^".moff".Length] : fileName;
        var off = bare.EndsWith(".off", StringComparison.OrdinalIgnoreCase);
        return new PakFlags(off, master);
    }

    public static PakState StateOf(string fileName)
    {
        var flags = Parse(fileName);
        if (flags.MasterOff)
        {
            return PakState.MasterOff;
        }

        return flags.Off ? PakState.Off : PakState.Enabled;
    }

    /// <summary>Имя того же пака в нужном состоянии (сохраняет точечный .off при общем выключателе).</summary>
    public static string Rename(int slot, bool enabled, bool masterOff)
    {
        var name = PakName(slot);
        if (!enabled)
        {
            name += ".off";
        }

        if (masterOff)
        {
            name += ".moff";
        }

        return name;
    }
}
