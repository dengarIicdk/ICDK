using System.Linq;
using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Server;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Карточка предмета не должна показывать «нет фото», если иконка есть в pak01_dir.vpk,
/// но её нет в готовом кэше: AssetVault копится годами и отстаёт от игры, а новые сеты
/// (Dark Carnival у Gyro/AM/Clinkz/Tinker/Windranger) и иконки личностей в него не попадали.
/// </summary>
public sealed class ItemIconOnDemandTests
{
    [Fact]
    public async Task An_item_missing_from_the_cache_is_taken_from_the_pak()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir))
        {
            return;
        }

        ImageStore.LoadIndex(install.BuildId ?? string.Empty);
        var catalog = EconCatalog.Load(install);
        var candidates = catalog.Items
            .Select(item => item.Image)
            .Where(image => !string.IsNullOrWhiteSpace(image))
            .Select(image => image!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(image => ImageStore.FindItem(image) is null)
            .Take(40)
            .ToList();

        // Турнирные билеты (econ/leagues/...) не имеют картинки в паке вообще — заглушка там
        // правильна. Берём тот, у которого иконка в паке есть, а в кэше нет.
        var missing = candidates.FirstOrDefault(image => VpkIconService.Get(image) is not null);
        if (missing is null)
        {
            return;
        }

        var (bytes, type) = await ImageProxy.GetAsync(missing, null, CancellationToken.None);

        Assert.NotEqual(ImageProxy.PlaceholderType, type);
        Assert.Equal("image/png", type);
        Assert.True(bytes.Length > 1000, $"{missing}: {bytes.Length} байт — похоже на заглушку");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
    }
}
