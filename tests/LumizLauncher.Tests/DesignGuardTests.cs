using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Garde-fous design v0.6.0 : l'ancienne identité jaune/dorée/champagne
/// ne doit réapparaître dans aucun XAML ni code-behind, et les bindings
/// en lecture seule restent OneWay (garde-fou crash au démarrage).
/// </summary>
public class DesignGuardTests
{
    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(DesignGuardTests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static IEnumerable<string> UiFiles() =>
        Directory.EnumerateFiles(SourceRoot(), "*.xaml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(SourceRoot(), "*.xaml.cs", SearchOption.AllDirectories));

    [Fact]
    public void Aucune_ancienne_couleur_jaune_doree()
    {
        string[] interdits = ["FFC857", "D9B978", "F6DEAC", "FFE0A1", "E3A93E",
                              "F2D9A0", "B08D57", "9A7B4F", "EDE3CE", "2A2417"];
        foreach (var file in UiFiles())
        {
            var text = File.ReadAllText(file);
            foreach (var code in interdits)
                Assert.DoesNotContain(code, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Aucun_vocabulaire_ancienne_identite()
    {
        string[] interdits = ["champagne", "doré", "graphite"];
        foreach (var file in UiFiles())
        {
            var text = File.ReadAllText(file);
            foreach (var mot in interdits)
                Assert.DoesNotContain(mot, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Nouvelle_palette_presente()
    {
        var theme = File.ReadAllText(Path.Combine(SourceRoot(), "UI", "Themes", "LumizTheme.xaml"));
        Assert.Contains("#7C6CFF", theme); // violet électrique
        Assert.Contains("#22D3EE", theme); // cyan
        Assert.Contains("#0A0C14", theme); // fond bleu-noir froid
    }

    [Fact]
    public void Bindings_lecture_seule_en_OneWay()
    {
        // Propriétés calculées sans setter : un binding TwoWay crashe au démarrage.
        foreach (var file in Directory.EnumerateFiles(SourceRoot(), "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("ProgressBarValue, Mode=TwoWay", text);
        }
    }
}
