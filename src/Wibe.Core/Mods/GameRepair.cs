using System.Text.RegularExpressions;

namespace Wibe.Core.Mods;

/// <summary>
/// Чистка базовой папки игры <c>game/dota</c> от наших старых паков.
/// Старые сборки ICDK (до 1.4.2) клали мод в базовую папку, а движок Source 2
/// подхватывал обрубки вида <c>pak01_dir_135.vpk</c> и падал с
/// FATAL ERROR: Error reading from loaded packed store.
/// Здесь удаляется только то, чего у Valve не бывает: файлы с нашими именами
/// и «дир»-тома. Родные <c>pak01_dir.vpk</c> и <c>pak01_000.vpk…</c> не трогаются никогда.
/// </summary>
public static class GameRepair
{
    private static readonly Regex Junk = new(
        @"^pak0[1-9]_dir_\d+\.vpk$|^pak0[2-9](_dir)?(_\d+)?\.vpk$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FatalStorePattern = new(
        @"FATAL ERROR:[^
]*packed store '([^']+)'",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public sealed record Report(IReadOnlyList<string> Removed, IReadOnlyList<string> Failed, string? Warning)
    {
        public bool Changed => Removed.Count > 0;
    }

    /// <summary>Файл с таким именем в базовой папке игры — наш мусор, не Valve.</summary>
    public static bool IsJunk(string fileName) =>
        !string.Equals(fileName, "pak01_dir.vpk", StringComparison.OrdinalIgnoreCase) && Junk.IsMatch(fileName);

    /// <summary>
    /// Последняя строка console.log о падении на паке и путь того пака.
    /// Нужна, чтобы после чистки честно сказать: «файла больше нет» или «проверьте целостность».
    /// </summary>
    public static (string Path, string Store)? FatalStore(string gameRoot)
    {
        var log = Path.Combine(gameRoot, "game", "dota", "console.log");
        if (!File.Exists(log))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = stream.Length;
            const int tail = 512 * 1024;
            var start = Math.Max(0, length - tail);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            var matches = FatalStorePattern.Matches(text);
            if (matches.Count == 0)
            {
                return null;
            }

            var store = matches[^1].Groups[1].Value;
            return (store, Path.GetFileName(store));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static Report CleanBase(string gameRoot)
    {
        var baseDir = Path.Combine(gameRoot, "game", "dota");
        var removed = new List<string>();
        var failed = new List<string>();
        string? warning = null;

        if (!Directory.Exists(baseDir))
        {
            return new Report(removed, failed, "папка game/dota не найдена");
        }

        foreach (var file in Directory.EnumerateFiles(baseDir, "pak*.vpk"))
        {
            var name = Path.GetFileName(file);
            if (!IsJunk(name))
            {
                continue;
            }

            try
            {
                File.Delete(file);
                removed.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(name);
            }
        }

        var mainPak = Path.Combine(baseDir, "pak01_dir.vpk");
        if (!File.Exists(mainPak))
        {
            warning = "game/dota/pak01_dir.vpk отсутствует — в Steam: Свойства Dota 2 → Установленные файлы → Проверить целостность";
        }
        else if (new FileInfo(mainPak).Length < 1_000_000)
        {
            warning = "game/dota/pak01_dir.vpk выглядит обрезанным — проверьте целостность файлов в Steam";
        }
        else if (failed.Count > 0)
        {
            warning = "часть лишних паков занята (игра запущена?) — закройте Dota 2 и нажмите «Починить паки»";
        }

        return new Report(removed, failed, warning);
    }
}
