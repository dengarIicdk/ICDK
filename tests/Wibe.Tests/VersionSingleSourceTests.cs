using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Версия живёт только в Directory.Build.props. Раньше FileVersion/AssemblyVersion
/// были вписаны руками в Wibe.Server.csproj и отставали: exe собирался с чужим номером.
/// </summary>
public sealed class VersionSingleSourceTests
{
    private static string? FindProps()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "Directory.Build.props");
            if (File.Exists(file))
            {
                return file;
            }
        }

        return null;
    }

    [Fact]
    public void Assembly_version_matches_the_single_source_of_truth()
    {
        var props = FindProps();
        if (props is null)
        {
            return; // тест гоняется вне репозитория — сверять не с чем
        }

        var text = File.ReadAllText(props);
        var at = text.IndexOf("<Version>", StringComparison.Ordinal);
        Assert.True(at > 0, "в Directory.Build.props нет <Version>");
        var end = text.IndexOf("</Version>", at, StringComparison.Ordinal);
        var version = text[(at + "<Version>".Length)..end].Trim();

        var server = typeof(Wibe.Server.AppState).Assembly.GetName().Version;
        var core = typeof(Wibe.Core.Dota.DotaInstallation).Assembly.GetName().Version;

        Assert.NotNull(server);
        Assert.NotNull(core);
        Assert.Equal(version, server!.ToString(3));
        Assert.Equal(version, core!.ToString(3));
    }

    [Fact]
    public void Server_does_not_hardcode_its_own_version()
    {
        var props = FindProps();
        if (props is null)
        {
            return;
        }

        var csproj = Path.Combine(Path.GetDirectoryName(props)!, "src", "Wibe.Server", "Wibe.Server.csproj");
        if (!File.Exists(csproj))
        {
            return;
        }

        var text = File.ReadAllText(csproj);
        Assert.DoesNotContain("<FileVersion>", text);
        Assert.DoesNotContain("<AssemblyVersion>", text);
        Assert.DoesNotContain("<Version>", text);
    }
}
