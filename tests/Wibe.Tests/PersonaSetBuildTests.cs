using Wibe.Core.Dota;
using Wibe.Core.Econ;
using Wibe.Core.Mods;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Сет, надетый вместе с личностью, обязан собраться целиком: личность занимает только свои
/// сабмодели, а вещи игрока ложатся на свои. Раньше сборщик выбрасывал все классические вещи
/// героя с личностью, и сет применялся частично — это выглядело как «надел, а ничего не изменилось».
/// </summary>
public sealed class PersonaSetBuildTests
{
    [Fact]
    public void Set_worn_together_with_a_persona_builds_completely()
    {
        var install = DotaInstallation.Detect(out _);
        if (install is null || !install.IsValid || !File.Exists(install.MainPakDir) || DotaInstallation.IsGameRunning())
        {
            return; // сборка требует установленной и закрытой игры
        }

        var catalog = EconCatalog.Load(install);
        // Lich Automaton Persona + сет Dead Winter (шея, руки, пояс, спина).
        var picks = new List<(string Slot, int ItemId)>
        {
            ("persona_selector", 36192),
            ("neck", 4851),
            ("arms", 4854),
            ("belt", 4895),
            ("back", 4852),
        };

        var output = Path.Combine(Path.GetTempPath(), "wibe-persona-set-" + Guid.NewGuid().ToString("n")[..8] + ".vpk");
        try
        {
            var result = RustCoreModBuilder.Build(
                install,
                catalog,
                new[] { new HeroPicks("lich", picks) },
                outputOverride: output);

            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(output));
            // Ни одна вещь сета не выпала: ядро отмечает каждую применённую пиком «pick …».
            Assert.Empty(result.Skipped ?? Array.Empty<string>());
        }
        finally
        {
            try
            {
                File.Delete(output);
            }
            catch (IOException)
            {
            }
        }
    }
}
