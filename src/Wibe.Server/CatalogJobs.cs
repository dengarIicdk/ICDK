using Wibe.Core.Catalog;
using Wibe.Core.Dota;
using Wibe.Core.Mods;

namespace Wibe.Server;

/// <summary>
/// Установка из каталога в фоне: страница показывает прогресс и не висит на скачивании.
/// Один каталог и одна установка за раз — как в Dota 2 Mod Manager.
/// </summary>
internal static class CatalogJobs
{
    private static readonly object Gate = new();
    private static readonly CatalogClient Client = new();
    private static bool _running;
    private static long _bytes;
    private static string? _message;
    private static string? _result;
    private static bool? _success;

    public static CatalogClient Catalog
    {
        get
        {
            lock (Gate)
            {
                return Client;
            }
        }
    }

    public static object Snapshot()
    {
        lock (Gate)
        {
            return new
            {
                running = _running,
                bytes = _bytes,
                message = _message,
                result = _result,
                success = _success,
            };
        }
    }

    public static (bool started, string message) Start(
        CatalogMod mod,
        CatalogSource source,
        DotaInstallation install,
        bool? priority,
        int? slot)
    {
        lock (Gate)
        {
            if (_running)
            {
                return (false, "установка уже идёт");
            }

            _running = true;
            _bytes = 0;
            _message = "качаю " + mod.Name;
            _result = null;
            _success = null;
        }

        var progress = new Progress<long>(bytes =>
        {
            lock (Gate)
            {
                _bytes = bytes;
            }
        });

        _ = Task.Run(async () =>
        {
            try
            {
                var library = ModLibrary.For(install);
                var report = await Client.InstallAsync(mod, source, library, priority, slot, progress)
                    .ConfigureAwait(false);
                lock (Gate)
                {
                    _success = report.Success;
                    _result = report.Message;
                    _message = report.Success ? "готово" : "не установилось";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or HttpRequestException or TaskCanceledException)
            {
                lock (Gate)
                {
                    _success = false;
                    _result = ex.Message;
                    _message = "ошибка";
                }
            }
            finally
            {
                lock (Gate)
                {
                    _running = false;
                }
            }
        });

        return (true, "установка началась");
    }
}
