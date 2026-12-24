using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.Dialogs;

public enum AppDialogKind
{
    Information,
    Confirmation,
    Warning,
    Error
}

/// <summary>
/// Dialogues propres de l'app (v0.9.0) : remplacent TOUTES les
/// MessageBox Windows. Même identité bleu-noir, violet électrique
/// vers cyan, boutons plats très arrondis et animations que le reste
/// de l'interface (styles du thème réutilisés, rien de redessiné).
/// Seuls les sélecteurs de fichiers/dossiers restent natifs Windows.
///
/// Confirmation : le choix sûr (Non/Annuler) a le focus par défaut,
/// Échap annule toujours. Erreur/avertissement/information : un seul
/// bouton OK. Prompt : saisie texte validée (nom de jeu manuel).
/// </summary>
public static class AppDialog
{
    public static bool Confirm(
        Window? owner, string title, string message,
        string confirmLabel = "Oui", string cancelLabel = "Non",
        bool danger = false, bool defaultConfirm = false)
    {
        var window = Build(owner, title, message,
            danger ? AppDialogKind.Warning : AppDialogKind.Confirmation,
            out StackPanel buttons);
        bool result = false;

        var cancel = MakeButton(window, cancelLabel, primary: false,
            danger: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();

        var confirm = MakeButton(window, confirmLabel,
            primary: !danger, danger: danger);
        confirm.Click += (_, _) =>
        {
            result = true;
            window.DialogResult = true;
            window.Close();
        };

        // Choix sûr en dernier et focalisé, sauf demande explicite
        // contraire (ex. confirmation d'ajout de jeu, défaut Oui).
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        window.Loaded += (_, _) =>
            (defaultConfirm ? confirm : cancel).Focus();
        window.ShowDialog();
        return result;
    }

    public static void ShowInformation(Window? owner, string title, string message) =>
        ShowSingle(owner, title, message, AppDialogKind.Information);

    public static void ShowWarning(Window? owner, string title, string message) =>
        ShowSingle(owner, title, message, AppDialogKind.Warning);

    public static void ShowError(Window? owner, string title, string message) =>
        ShowSingle(owner, title, message, AppDialogKind.Error);

    private static void ShowSingle(
        Window? owner, string title, string message, AppDialogKind kind)
    {
        var window = Build(owner, title, message, kind, out StackPanel buttons);
        var ok = MakeButton(window, "OK", primary: true, danger: false);
        ok.IsDefault = true;
        ok.IsCancel = true;
        ok.Click += (_, _) => window.Close();
        buttons.Children.Add(ok);
        window.Loaded += (_, _) => ok.Focus();
        window.ShowDialog();
    }

    /// <summary>Saisie texte propre ; null si annulé ou vide.</summary>
    public static string? Prompt(
        Window? owner, string title, string message, string initialText,
        string confirmLabel = "Continuer")
    {
        var window = Build(owner, title, message,
            AppDialogKind.Confirmation, out StackPanel buttons,
            out StackPanel body);
        var box = new TextBox
        {
            Text = initialText,
            FontSize = 13,
            Margin = new Thickness(0, 14, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            Background = Resource<Brush>(window, "LumizInset"),
            Foreground = Resource<Brush>(window, "LumizText"),
            CaretBrush = Resource<Brush>(window, "LumizAccentAlt"),
            BorderBrush = Resource<Brush>(window, "LumizBorder"),
            BorderThickness = new Thickness(1)
        };
        body.Children.Add(box);

        string? result = null;
        var cancel = MakeButton(window, "Annuler", primary: false, danger: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();
        var confirm = MakeButton(window, confirmLabel, primary: true, danger: false);
        confirm.IsDefault = true;
        confirm.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(box.Text)) return;
            result = box.Text.Trim();
            window.DialogResult = true;
            window.Close();
        };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        window.Loaded += (_, _) =>
        {
            box.SelectAll();
            box.Focus();
        };
        window.ShowDialog();
        return result;
    }

    /// <summary>
    /// Choix dans une liste (v0.9.9, jaquette manuelle : jeu sans
    /// jaquette, puis source de l'image). Même fenêtre/thème/
    /// animation que les autres dialogues, liste défilante si
    /// longue, Échap/Annuler = aucun choix (null).
    /// </summary>
    public static int? Choose(
        Window? owner, string title, string message,
        IReadOnlyList<string> options)
    {
        if (options.Count == 0)
            return null;
        var window = Build(owner, title, message,
            AppDialogKind.Confirmation, out StackPanel buttons,
            out StackPanel body);
        int? result = null;
        var list = new StackPanel();
        for (int i = 0; i < options.Count; i++)
        {
            int index = i;
            var option = new Button
            {
                Content = options[i],
                Style = Resource<Style>(window, "LumizButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            };
            option.Click += (_, _) =>
            {
                result = index;
                window.DialogResult = true;
                window.Close();
            };
            list.Children.Add(option);
        }
        body.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 360,
            Margin = new Thickness(0, 14, 0, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        var cancel = MakeButton(window, "Annuler", primary: false, danger: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();
        buttons.Children.Add(cancel);
        window.Loaded += (_, _) => cancel.Focus();
        window.ShowDialog();
        return result;
    }

    private static Window Build(
        Window? owner, string title, string message, AppDialogKind kind,
        out StackPanel buttons) =>
        Build(owner, title, message, kind, out buttons, out _);

    private static Window Build(
        Window? owner, string title, string message, AppDialogKind kind,
        out StackPanel buttons, out StackPanel body)
    {
        var window = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner is null,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            Owner = owner,
            Background = Resource<Brush>(null, "LumizBackground"),
            Foreground = Resource<Brush>(null, "LumizText"),
            FontFamily = Resource<FontFamily>(null, "LumizFontFamily")
        };

        var root = new Border
        {
            Background = Resource<Brush>(window, "LumizCard"),
            BorderBrush = Resource<Brush>(window, "LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Margin = new Thickness(14),
            Padding = new Thickness(24),
            Effect = Resource<System.Windows.Media.Effects.Effect>(
                window, "LumizSoftShadow")
        };
        body = new StackPanel();

        // Eyebrow de saveur + pastille d'état colorée selon le type.
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(11),
            Background = Resource<Brush>(window, "LumizAccentGradient"),
            Child = new TextBlock
            {
                Text = kind switch
                {
                    AppDialogKind.Error => "!",
                    AppDialogKind.Warning => "!",
                    AppDialogKind.Confirmation => "?",
                    _ => "i"
                },
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = Resource<Brush>(window, "LumizOnAccent"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        var titles = new StackPanel { Margin = new Thickness(13, 0, 0, 0) };
        titles.Children.Add(new TextBlock
        {
            Text = AppIdentity.SignatureLine,
            Style = Resource<Style>(window, "LumizEyebrowStyle"),
            FontSize = 9
        });
        titles.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = Resource<Brush>(window, "LumizText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        header.Children.Add(titles);
        body.Children.Add(header);

        body.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 13,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Resource<Brush>(window, "LumizSecondaryText"),
            Margin = new Thickness(0, 16, 0, 0)
        });

        buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0)
        };
        body.Children.Add(buttons);
        root.Child = body;
        window.Content = root;

        // Entrée en fondu + léger glissement, comme les pages de
        // l'app (animations conservées, demande de Liam).
        root.Opacity = 0;
        var offset = new TranslateTransform(0, 10);
        root.RenderTransform = offset;
        window.Loaded += (_, _) =>
        {
            var duration = new Duration(TimeSpan.FromMilliseconds(190));
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            root.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
            offset.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, duration) { EasingFunction = easing });
        };
        return window;
    }

    private static Button MakeButton(
        Window window, string label, bool primary, bool danger)
    {
        string styleKey = danger
            ? "LumizDangerButtonStyle"
            : primary ? "LumizPrimaryButtonStyle" : "LumizGhostButtonStyle";
        return new Button
        {
            Content = label,
            Style = Resource<Style>(window, styleKey),
            MinWidth = 104,
            Margin = new Thickness(8, 0, 0, 0)
        };
    }

    private static T Resource<T>(FrameworkElement? scope, string key)
    {
        object? value = scope?.TryFindResource(key)
            ?? Application.Current?.TryFindResource(key);
        return value is T typed
            ? typed
            : throw new InvalidOperationException(
                $"Ressource de thème introuvable : {key}");
    }
}
