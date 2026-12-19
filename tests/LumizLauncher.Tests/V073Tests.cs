using System.Text.RegularExpressions;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.7.3 : le clignotement des menus déroulants persistait en réel sur
/// la v0.7.2 chez Liam (vidéo du 2026-12-19 17 h 34 : dropdown de
/// l'intervalle qui clignote, « Toutes les 15 minutes » en fantôme sous
/// le champ, traces pendant les transitions Général/Notifications).
/// La v0.7.2 avait rendu le popup opaque sans animation ni ombre et
/// supprimé le fondu sortant, sans effet réel. Correctif différent :
/// zéro animation de transition, popup non transparent, rendu logiciel
/// forcé, aucun effet d'ombre/halo, fonds opaques, texte de sélection
/// dessiné une seule fois. Tests structurels : seul le retest réel de
/// Liam sous Windows tranche.
/// </summary>
public class V073Tests
{
    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V073Tests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private static IEnumerable<string> AllUiSources() =>
        Directory.EnumerateFiles(SourceRoot(), "*.xaml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(SourceRoot(), "*.cs", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Aucune_animation_de_transition_nulle_part()
    {
        foreach (string path in AllUiSources())
        {
            string source = File.ReadAllText(path);
            Assert.DoesNotContain("DoubleAnimation", source);
            Assert.DoesNotContain("BeginAnimation", source);
            Assert.DoesNotContain("Storyboard", source);
            Assert.DoesNotContain("System.Windows.Media.Animation", source);
        }
    }

    [Fact]
    public void Navigation_et_parametres_remplacement_instantane_sans_transform()
    {
        string main = ReadSource("UI", "Views", "MainView.xaml.cs");
        Assert.Contains("ModuleContent.Content = newContent;", main);
        Assert.DoesNotContain("RenderTransform", main);
        Assert.DoesNotContain("Opacity = 0", main);

        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("SettingsContent.Content = newContent;", settings);
        Assert.DoesNotContain("RenderTransform", settings);
        Assert.DoesNotContain("Opacity = 0", settings);

        string settingsXaml = ReadSource("UI", "Settings", "SettingsView.xaml");
        Assert.DoesNotContain("RenderTransform", settingsXaml);
    }

    [Fact]
    public void Popup_combobox_non_transparent_fenetre_classique()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        int popup = theme.IndexOf("PART_Popup", StringComparison.Ordinal);
        Assert.True(popup >= 0);
        string block = theme[popup..theme.IndexOf("</Popup>", popup, StringComparison.Ordinal)];
        // Le cœur du correctif v0.7.3 : plus de fenêtre superposée.
        Assert.Contains("AllowsTransparency=\"False\"", block);
        Assert.DoesNotContain("AllowsTransparency=\"True\"", block);
        Assert.Contains("PopupAnimation=\"None\"", block);
        Assert.Contains("Background=\"{StaticResource LumizRaised}\"", block);
        Assert.DoesNotContain("Effect=", block);
        // Aucune marge transparente autour du popup.
        Assert.DoesNotContain("Margin=", block);
    }

    [Fact]
    public void Texte_de_selection_combobox_dessine_une_seule_fois()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        int combo = theme.IndexOf("LumizComboBoxStyle", StringComparison.Ordinal);
        string block = theme[combo..theme.IndexOf("CASES À COCHER", combo, StringComparison.Ordinal)];
        // Zone éditable masquée en Collapsed (pas Hidden, qui garde
        // l'espace et peut laisser un fantôme), présentateur nommé et
        // masqué en mode éditable : jamais deux textes superposés.
        Assert.Contains("x:Name=\"SelectionContent\"", block);
        Assert.Contains("Visibility=\"Collapsed\" Focusable=\"False\"", block);
        Assert.DoesNotContain("Visibility=\"Hidden\"", block);
        Assert.Contains(
            "<Setter TargetName=\"SelectionContent\" Property=\"Visibility\" Value=\"Collapsed\"/>",
            block);
    }

    [Fact]
    public void Aucun_effet_ombre_ou_halo_dans_les_templates_et_conteneurs()
    {
        foreach (string path in AllUiSources().Where(p => p.EndsWith(".xaml")))
        {
            string source = File.ReadAllText(path);
            Assert.DoesNotContain("DropShadowEffect", source);
            Assert.DoesNotContain("Effect=", source);
            Assert.DoesNotContain("LumizFocusGlow", source);
        }
    }

    [Fact]
    public void Coche_checkbox_en_visibilite_pas_en_opacite()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        int check = theme.IndexOf("LumizCheckBoxStyle", StringComparison.Ordinal);
        string block = theme[check..theme.IndexOf("BARRES DE PROGRESSION", check, StringComparison.Ordinal)];
        Assert.Contains("x:Name=\"Check\"", block);
        Assert.Contains("Visibility=\"Collapsed\"", block);
        Assert.Contains(
            "<Setter TargetName=\"Check\" Property=\"Visibility\" Value=\"Visible\"/>", block);
        Assert.DoesNotContain("Property=\"Opacity\"", block);
    }

    [Fact]
    public void Fonds_du_design_system_100_pour_cent_opaques()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        // Aucune couleur #AARRGGBB avec alpha != FF dans les pinceaux
        // de surface (barre supérieure, panneau flottant, accents doux).
        foreach (Match match in Regex.Matches(theme, "Color=\"#([0-9A-Fa-f]{8})\""))
        {
            string argb = match.Groups[1].Value;
            Assert.True(argb.StartsWith("FF", StringComparison.OrdinalIgnoreCase),
                $"Couleur semi-transparente restante : #{argb}");
        }
    }

    [Fact]
    public void Rendu_logiciel_force_au_demarrage()
    {
        string app = ReadSource("App.xaml.cs");
        Assert.Contains("RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;", app);
        int render = app.IndexOf("SoftwareOnly", StringComparison.Ordinal);
        int window = app.IndexOf("MainWindow = new MainWindow();", StringComparison.Ordinal);
        Assert.True(render >= 0 && render < window,
            "Le rendu logiciel doit être forcé avant la création de la fenêtre.");
    }

    [Fact]
    public void Fenetre_principale_sans_halo_transparent_en_arriere_plan()
    {
        string mainWindow = ReadSource("MainWindow.xaml");
        Assert.DoesNotContain("RadialGradientBrush", mainWindow);
        Assert.DoesNotContain("AllowsTransparency", mainWindow);
    }
}
