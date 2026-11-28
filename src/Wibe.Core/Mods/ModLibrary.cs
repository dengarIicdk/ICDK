using System.IO.Compression;
using Wibe.Core.Policy;
using Wibe.Core.Vpk;

namespace Wibe.Core.Mods;

/// <summary>Один пак в языковом контейнере: свой (примерочной) или принесённый мод.</summary>
public sealed record LibraryPak(
    int Slot,
    string FileName,
    long Size,
    PakState State,
    string Title,
    string? Source,
    bool IsSession);

/// <summary>Итог импорта: что взяли, что выбросили и почему.</summary>
public sealed record LibraryImport(
    bool Success,
    string Message,
    int? Slot = null,
    IReadOnlyList<string>? Kept = null,
    IReadOnlyList<string>? Dropped = null,
    IReadOnlyList<string>? Warnings = null);

/// <summary>
/// Библиотека модов языкового контейнера — то, чего ICDK не хватало от Dota 2 Mod Manager:
/// несколько независимых паков в свободных слотах, включение/выключение без удаления,
/// общий выключатель, импорт готового мода (.vpk / .zip / папка) с чисткой опасных путей.
///
/// Всё лежит в <c>game/dota_danish</c> (папка, которую монтирует движок при <c>-language danish</c>):
/// pak01 — Valve (не трогаем никогда), pak02 — собранный мод примерочной, pak03…pak99 — библиотека.
/// </summary>
public sealed class ModLibrary
{
    private const long MaxImportBytes = 900L * 1024 * 1024;
    private const long MaxZipEntryBytes = 512L * 1024 * 1024;
    private readonly ModJournal _journal;
    private readonly bool _persist;
    private readonly Func<bool> _isGameRunning;

    public ModLibrary(
        string containerFolder,
        ModJournal? journal = null,
        bool persistJournal = true,
        Func<bool>? isGameRunning = null)
    {
        Folder = containerFolder;
        _journal = journal ?? ModJournal.Load();
        _persist = persistJournal;
        _isGameRunning = isGameRunning ?? Dota.DotaInstallation.IsGameRunning;
    }

    public string Folder { get; }

    public bool MasterOff => File.Exists(Path.Combine(Folder, SlotPolicy.MasterMark));

    public static ModLibrary For(Dota.DotaInstallation install, ModJournal? journal = null) =>
        new(Path.Combine(install.GameDir, "dota_danish"), journal);

    /// <summary>Список всех паков: свой мод примерочной и вся библиотека, включая выключенные.</summary>
    public IReadOnlyList<LibraryPak> List()
    {
        var result = new List<LibraryPak>();
        if (!Directory.Exists(Folder))
        {
            return result;
        }

        foreach (var path in Directory.EnumerateFiles(Folder, "pak*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (!name.Contains("_dir.vpk", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (SlotPolicy.NumberOf(name) is not { } slot)
            {
                continue;
            }

            long size = 0;
            try
            {
                size = new FileInfo(path).Length;
            }
            catch (IOException)
            {
                // файл занят — размер не критичен
            }

            var record = _journal.BySlot(slot);
            result.Add(new LibraryPak(
                slot,
                name,
                size,
                SlotPolicy.StateOf(name),
                record?.Title ?? $"пак {slot:00}",
                record?.SourcePath,
                slot == SlotPolicy.SessionSlot));
        }

        result.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return result;
    }

    public IReadOnlyList<int> UsedSlots() => List()
        .Where(p => !p.IsSession)
        .Select(p => p.Slot)
        .ToList();

    /// <summary>Общий выключатель: <c>.moff</c> у всех паков, кроме pak01 Valve.</summary>
    public bool SetMaster(bool enabled)
    {
        if (!Directory.Exists(Folder))
        {
            return false;
        }

        foreach (var pak in List())
        {
            if (pak.Slot == 1)
            {
                continue;
            }

            // сколько раз ни щёлкай общий выключатель, свой .off каждого пака сохраняется
            var flags = SlotPolicy.Parse(pak.FileName);
            Rename(pak, !flags.Off, masterOff: !enabled);
        }

        var mark = Path.Combine(Folder, SlotPolicy.MasterMark);
        try
        {
            if (enabled)
            {
                if (File.Exists(mark))
                {
                    File.Delete(mark);
                }
            }
            else
            {
                File.WriteAllText(mark, "моды выключены общим выключателем ICDK\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return true;
    }

    /// <summary>Включить/выключить один пак: переименование, файл остаётся на месте.</summary>
    public bool SetEnabled(int slot, bool enabled)
    {
        var pak = List().FirstOrDefault(p => p.Slot == slot);
        if (pak is null || pak.Slot is 1)
        {
            return false;
        }

        return Rename(pak, enabled, MasterOff);
    }

    private bool Rename(LibraryPak pak, bool enabled, bool masterOff)
    {
        var target = SlotPolicy.Rename(pak.Slot, enabled, masterOff);
        if (string.Equals(target, pak.FileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            File.Move(Path.Combine(Folder, pak.FileName), Path.Combine(Folder, target), overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Удалить пак со всеми состояниями и томами, из журнала тоже.</summary>
    public bool Remove(int slot)
    {
        if (slot is 1 or SlotPolicy.SessionSlot || !Directory.Exists(Folder))
        {
            return false;   // pak01 Valve и pak02 примерочной библиотека не удаляет
        }

        var removed = false;
        foreach (var path in Directory.EnumerateFiles(Folder, "pak*", SearchOption.TopDirectoryOnly))
        {
            if (SlotPolicy.NumberOf(Path.GetFileName(path)) == slot ||
                VolumeStem(path) == slot)
            {
                try
                {
                    File.Delete(path);
                    removed = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        if (_journal.RemoveBySlot(slot) && _persist)
        {
            _journal.Save();
        }

        return removed;
    }

    private static int? VolumeStem(string path)
    {
        var name = Path.GetFileName(path);
        // pak30_003.vpk — том пака 30
        var at = name.IndexOf('_', StringComparison.Ordinal);
        if (!name.StartsWith("pak", StringComparison.OrdinalIgnoreCase) || at < 0 ||
            !name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var digits = name[3..at];
        return int.TryParse(digits, out var slot) && !name[at..].StartsWith("_dir", StringComparison.OrdinalIgnoreCase)
            ? slot
            : null;
    }

    // --- импорт ---------------------------------------------------------------------------

    public LibraryImport Import(string path, string? title = null, bool priority = false, int? slot = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return new LibraryImport(false, "пустой путь");
            }

            Dictionary<string, byte[]> files;
            if (Directory.Exists(path))
            {
                files = ReadFolder(path);
            }
            else if (!File.Exists(path))
            {
                return new LibraryImport(false, $"нет файла: {path}");
            }
            else if (path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
            {
                var size = new FileInfo(path).Length;
                if (size > MaxImportBytes)
                {
                    return new LibraryImport(false, $"пак больше {MaxImportBytes / 1048576} МБ — не берём в память");
                }

                files = VpkReader.ReadMatching(path, _ => true);
                if (files.Count == 0)
                {
                    return new LibraryImport(false, "в файле нет VPK-оглавления (или пак битый)");
                }
            }
            else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                files = ReadZip(path, out var zipError);
                if (zipError is not null)
                {
                    return new LibraryImport(false, zipError);
                }
            }
            else
            {
                return new LibraryImport(false, "поддерживаются .vpk, .zip и папка с файлами");
            }

            var name = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(path.TrimEnd('/', '\\')) : title!;
            return ImportFiles(files, name, path, priority, slot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new LibraryImport(false, ex.Message);
        }
    }

    /// <summary>Записать уже разобранный набор файлов одним паком в свободный слот.</summary>
    public LibraryImport ImportFiles(
        IReadOnlyDictionary<string, byte[]> files,
        string title,
        string? source = null,
        bool priority = false,
        int? slot = null)
    {
        if (_isGameRunning())
        {
            return new LibraryImport(false, "Dota 2 запущена — закрой игру и повтори импорт");
        }

        var kept = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var dropped = new List<string>();
        var warnings = new List<string>();
        foreach (var (rawPath, data) in files)
        {
            var path = NormalizePath(rawPath);
            if (path.Length == 0 || data.Length == 0)
            {
                continue;
            }

            var verdict = SafetyPolicy.Evaluate(path);
            if (verdict == SafetyVerdict.Blocked)
            {
                dropped.Add(path);
                continue;
            }

            if (verdict == SafetyVerdict.Warn)
            {
                warnings.Add(path);
            }

            kept[path] = data;
        }

        if (kept.Count == 0)
        {
            return new LibraryImport(false, dropped.Count > 0
                ? $"нечего ставить: все {dropped.Count} путей запрещены (таблицы игры, gameinfo, scripts, bin)"
                : "нечего ставить: внутри нет файлов", null, Array.Empty<string>(), dropped, warnings);
        }

        Directory.CreateDirectory(Folder);
        var used = UsedSlots();
        int chosen;
        if (slot is { } wanted)
        {
            if (SlotPolicy.IsReserved(wanted))
            {
                return new LibraryImport(false, $"pak{wanted:00} зарезервирован ({Describe(wanted)})");
            }

            if (used.Contains(wanted))
            {
                return new LibraryImport(false, $"pak{wanted:00} уже занят");
            }

            chosen = wanted;
        }
        else
        {
            var free = SlotPolicy.NextFree(used, priority ? SlotZone.Priority : SlotZone.Normal);
            if (free is null)
            {
                return new LibraryImport(false, "нет свободных слотов pak03…pak99");
            }

            chosen = free.Value;
        }

        var destination = Path.Combine(Folder, SlotPolicy.PakName(chosen));
        var temp = destination + ".tmp";
        VpkWriter.Write(temp, kept);

        // старые тома этого слота больше не нужны: наш пак — один dir-файл
        foreach (var path in Directory.EnumerateFiles(Folder, $"pak{chosen:00}_*.vpk", SearchOption.TopDirectoryOnly))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        var masterOff = MasterOff;
        if (masterOff)
        {
            File.Move(temp, Path.Combine(Folder, SlotPolicy.Rename(chosen, true, true)), overwrite: true);
        }
        else
        {
            File.Move(temp, destination, overwrite: false);
        }

        _journal.Upsert(new InstalledMod
        {
            Id = $"library-{chosen:00}",
            Slot = chosen,
            Kind = "external.pak",
            Title = title,
            TargetPath = kept.Keys.First(),
            SourcePath = source ?? string.Empty,
            SourceCrc = 0,
            Size = new FileInfo(masterOff ? Path.Combine(Folder, SlotPolicy.Rename(chosen, true, true)) : destination).Length,
            VpkPath = destination,
            Files = kept.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
        });
        if (_persist)
        {
            _journal.Save();
        }

        var note = $"pak{chosen:00}: {kept.Count} файл(ов)";
        if (dropped.Count > 0)
        {
            note += $", выброшено {dropped.Count} (таблицы игры/опасные пути)";
        }

        return new LibraryImport(true, note, chosen, kept.Keys.ToList(), dropped, warnings);
    }

    private static string Describe(int slot) => slot switch
    {
        1 => "паки Valve",
        2 => "собранный мод примерочной",
        >= 64 and <= 67 => "резерв D2MM/Minify",
        _ => "служебный",
    };

    private static string NormalizePath(string path)
    {
        var clean = path.Replace('\\', '/').Trim();
        while (clean.StartsWith("./", StringComparison.Ordinal))
        {
            clean = clean[2..];
        }

        return clean.TrimStart('/');
    }

    private static Dictionary<string, byte[]> ReadFolder(string folder)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            var data = File.ReadAllBytes(path);
            total += data.Length;
            if (total > MaxImportBytes)
            {
                throw new InvalidDataException($"папка больше {MaxImportBytes / 1048576} МБ");
            }

            files[relative] = data;
        }

        return files;
    }

    private static Dictionary<string, byte[]> ReadZip(string path, out string? error)
    {
        error = null;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    continue;
                }

                var name = entry.FullName.Replace('\\', '/');
                var segments = name.Split('/');
                if (name.StartsWith('/') || name.Contains(':') || segments.Any(s => s == ".." || s == "."))
                {
                    error = $"zip пытается выйти за пределы папки: {entry.FullName}";
                    return files;
                }

                if (entry.Length > MaxZipEntryBytes)
                {
                    error = $"файл больше {MaxZipEntryBytes / 1048576} МБ: {entry.FullName}";
                    return files;
                }

                total += entry.Length;
                if (total > MaxImportBytes)
                {
                    error = $"архив больше {MaxImportBytes / 1048576} МБ";
                    return files;
                }

                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                files[name] = buffer.ToArray();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            error = "архив не читается: " + ex.Message;
        }

        return files;
    }
}
