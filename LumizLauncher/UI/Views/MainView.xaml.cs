using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.ViewModels;
using LumizLauncher.Infrastructure.Windows;
using System.Diagnostics;
using System.Linq;
using System.Windows.Input;
using System.Collections.Generic;

namespace LumizLauncher.UI.Views;

public partial class MainView : UserControl
{
    private readonly ScaleTransform _panelScale = new(0.96, 0.96);

    private readonly TranslateTransform _navigationOffset = new();

private static readonly Duration NavigationDuration =
    new(TimeSpan.FromMilliseconds(180));

private void MainView_PreviewMouseDown(object sender, MouseButtonEventArgs e)
{
    if (e.OriginalSource is not DependencyObject source)
        return;

    DependencyObject? current = source;

    while (current != null)
    {
        if (current == GlobalSearchBox || current is System.Windows.Controls.Primitives.TextBoxBase
            || current is ComboBox || current is DataGrid)
            return;

        current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);
    }

    Keyboard.ClearFocus();
}

    private static readonly Duration PanelDuration =
        new(TimeSpan.FromMilliseconds(190));

    // Génération de navigation : seul le dernier clic applique sa
    // transition, les clics rapides ne s'empilent plus (v0.7.2).
    private int _navigationGeneration;

    // État extrait en ViewModels (v0.4.0) : notifications persistées et navigation.
    private readonly NotificationsViewModel _notificationsVm;
    private readonly NavigationViewModel _navigation = new();

    /// <summary>Exposé pour un futur binding XAML (propriétés lecture seule, OneWay).</summary>
    public NotificationsViewModel NotificationsViewModel => _notificationsVm;

    /// <summary>Exposé pour un futur binding XAML (propriétés lecture seule, OneWay).</summary>
    public NavigationViewModel NavigationViewModel => _navigation;

    private void RefreshDisplayName()
    {
        string displayName = DisplayNameService.Load(
            AppIdentity.DefaultDataDirectory);
        BrandLine1Text.Text = AppIdentity.IsPublicFlavor
            ? displayName.ToUpperInvariant()
            : AppIdentity.BrandLine1;
        BrandLine2Text.Text = AppIdentity.BrandLine2;
        SignatureText.Text = AppIdentity.IsPublicFlavor
            ? displayName.ToUpperInvariant()
            : AppIdentity.SignatureLine;
        CentreEyebrowText.Text = AppIdentity.EyebrowCentre;
        SearchPlaceholder.Text =
            DisplayNameService.SearchPlaceholderFor(displayName);
    }

    public MainView()
    {
        InitializeComponent();
        // Identité de saveur (v0.9.0) : marque, signature et
        // placeholder selon la saveur compilée et, en public, le nom
        // personnalisé. Liam : LUMIZ / LABORATOIRE / Laboratoire
        // Lumiz, placeholder historique, inchangés.
        RefreshDisplayName();
        // Nom changé par terminal app en tray : relu au réaffichage.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RefreshDisplayName();
        };
        AddHandler(UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(MainView_PreviewMouseWheel), handledEventsToo: true);
        ModuleContent.RenderTransform = _navigationOffset;

        ContextPanel.RenderTransformOrigin = new Point(1, 0);
        ContextPanel.RenderTransform = _panelScale;

        // Notifications : non lues persistées, bienvenue semée une
        // seule fois dans la base (v0.8.1). Plus de message de session
        // recréé quand la liste est vide : lu ou effacé, rien ne
        // revient au lancement suivant.
        // Une base illisible ne doit jamais empêcher l'app de démarrer.
        try
        {
            _notificationsVm = new NotificationsViewModel(LumizDatabase.Shared);
            _notificationsVm.LoadPersisted();
        }
        catch (Exception)
        {
            _notificationsVm = new NotificationsViewModel();
        }
        _notificationsVm.Changed += HandleNotificationsChanged;
        NotificationCenter.Published += HandleNotificationPublished;
        // Effacement depuis les Paramètres : vider aussi l'écran.
        NotificationCenter.HistoryCleared += HandleNotificationHistoryCleared;

        // Navigation : fabriques des modules, contenu opaque pour le ViewModel.
        _navigation.Register("gaming-hub",
            () => new LumizLauncher.Modules.GamingHub.Views.GamingHubView());
        _navigation.Register("project-manager",
            () => new LumizLauncher.Modules.ProjectManager.Views.ProjectManagerView());
        _navigation.Register("notes",
            () => new LumizLauncher.Modules.Notes.Views.NotesView());
        _navigation.Register("file-manager",
            () => new LumizLauncher.Modules.FileManager.Views.FileManagerView());
        _navigation.Register("network-monitor",
            () => new LumizLauncher.Modules.NetworkMonitor.Views.NetworkMonitorView());
        _navigation.Register("backup-manager",
            () => new LumizLauncher.Modules.BackupManager.Views.BackupManagerView());
        _navigation.Register("toolbox",
            () => new LumizLauncher.Modules.Toolbox.Views.ToolboxView());
        _navigation.Register("system-cleaner",
            () => new LumizLauncher.Modules.SystemCleaner.Views.SystemCleanerView());
        _navigation.Register("hardware-monitor",
            () => new LumizLauncher.Modules.HardwareMonitor.Views.HardwareMonitorView());
        _navigation.Register("settings",
            () => new LumizLauncher.UI.Settings.SettingsView());
        _navigation.NavigationRequested += (moduleId, content) =>
        {
            UpdateNavHighlight(moduleId);
            NavigateTo((UserControl)content);
        };

        ShowGamingHub();
        UpdateNotificationBadge();
    }


    /// <summary>
    /// Molette / pavé tactile : si le ScrollViewer le plus interne sous le
    /// curseur ne peut pas défiler dans le sens demandé (liste non
    /// défilable, champ texte, grille en butée…), on transmet le
    /// défilement au premier ScrollViewer parent qui le peut, au lieu de
    /// laisser l'événement mourir dans le contrôle interne.
    /// </summary>
    private void MainView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || e.OriginalSource is not DependencyObject source)
            return;

        var viewers = new List<ScrollViewer>();
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is ScrollViewer viewer)
                viewers.Add(viewer);
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        foreach (var viewer in viewers)
        {
            bool canScroll = e.Delta > 0
                ? viewer.VerticalOffset > 0
                : viewer.VerticalOffset < viewer.ScrollableHeight;
            if (!canScroll)
                continue;
            if (viewer == viewers[0])
                return; // le plus interne peut défiler : comportement normal
            double lines = Math.Max(1, Math.Abs(e.Delta) / 40.0);
            double offset = viewer.VerticalOffset - Math.Sign(e.Delta) * lines * 16;
            viewer.ScrollToVerticalOffset(Math.Clamp(offset, 0, viewer.ScrollableHeight));
            e.Handled = true;
            return;
        }
    }

    /// <summary>
    /// Surlignage violet de la navigation (v0.7.0) : suit le module
    /// actif au lieu de rester figé sur Gaming Hub, dont le style actif
    /// était codé en dur dans le XAML. Paramètres (hors barre latérale)
    /// n'allume aucun bouton.
    /// </summary>
    private void UpdateNavHighlight(string moduleId)
    {
        var buttons = new[]
        {
            NavGamingHub, NavProjectManager, NavNotes, NavFileManager,
            NavNetworkMonitor, NavBackupManager, NavToolbox,
            NavSystemCleaner, NavHardwareMonitor
        };
        foreach (var button in buttons)
        {
            bool active = string.Equals(
                button.Tag?.ToString(), moduleId, StringComparison.OrdinalIgnoreCase);
            button.Style = (Style)FindResource(
                active ? "SidebarButtonActive" : "SidebarButton");
        }
    }

    private void GamingHub_Click(object sender, RoutedEventArgs e)
    {
        ShowGamingHub();
        ClosePanel();
    }

    /// <summary>
    /// Transition de module sans traces (v0.7.2, même correctif que les
    /// Paramètres) : remplacement immédiat du contenu, seule la
    /// nouvelle page entre en fondu, horloges d'animation retirées à
    /// la fin. L'ancien enchaînement fondu sortant puis entrant
    /// laissait l'autre page en transparence et faisait clignoter les
    /// menus déroulants et cases à cocher sous le calque animé.
    /// </summary>
    private void NavigateTo(UserControl newContent)
    {
        int generation = ++_navigationGeneration;

        ModuleContent.BeginAnimation(UIElement.OpacityProperty, null);
        _navigationOffset.BeginAnimation(TranslateTransform.YProperty, null);

        ModuleContent.Content = newContent;
        ModuleContent.Opacity = 0;
        _navigationOffset.Y = 10;

        var fadeIn = new DoubleAnimation(0, 1, NavigationDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slideIn = new DoubleAnimation(10, 0, NavigationDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeIn.Completed += (_, _) =>
        {
            if (generation != _navigationGeneration) return;
            ModuleContent.BeginAnimation(UIElement.OpacityProperty, null);
            _navigationOffset.BeginAnimation(TranslateTransform.YProperty, null);
            ModuleContent.Opacity = 1;
            _navigationOffset.Y = 0;
        };

        ModuleContent.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        _navigationOffset.BeginAnimation(TranslateTransform.YProperty, slideIn);
    }

private void ShowGamingHub()
{
    _navigation.TryNavigate("gaming-hub");
}

    private void GlobalSearchBox_TextChanged(
        object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility =
            string.IsNullOrEmpty(GlobalSearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private Brush ThemeBrush(string key)
    {
        return (Brush)FindResource(key);
    }

    private TextBlock CreateText(
        string text,
        double size,
        Brush color,
        FontWeight weight)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = color,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap
        };
    }
private void UpdateNotificationBadge()
{
    if (_notificationsVm.HasUnread)
    {
        NotificationBadgeText.Text = _notificationsVm.BadgeText;
        NotificationBadge.Visibility = Visibility.Visible;
    }
    else
    {
        NotificationBadge.Visibility = Visibility.Collapsed;
    }
}

    private UIElement BuildNotificationsContent()
    {
        UpdateNotificationBadge();
        var container = new StackPanel();

        // En-tête de la section
        // En-tête de la section
var header = new Grid
{
    Margin = new Thickness(0, 0, 0, 17)
};

header.ColumnDefinitions.Add(
    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

header.ColumnDefinitions.Add(
    new ColumnDefinition { Width = GridLength.Auto });

header.ColumnDefinitions.Add(
    new ColumnDefinition { Width = GridLength.Auto });

var recentTitle = CreateText(
    "RÉCENTES",
    10,
    ThemeBrush("LumizSecondaryText"),
    FontWeights.Bold);

recentTitle.VerticalAlignment = VerticalAlignment.Center;

var counter = new Border
{
    Background = new SolidColorBrush(Color.FromRgb(30, 27, 56)),
    BorderBrush = new SolidColorBrush(Color.FromRgb(91, 75, 214)),
    BorderThickness = new Thickness(1),
    CornerRadius = new CornerRadius(7),
    Padding = new Thickness(9, 5, 9, 5),
    Child = CreateText(
     $"{_notificationsVm.UnreadCount} NON LUES",
        9,
        ThemeBrush("LumizAccentLight"),
        FontWeights.Bold)
};

var clearButton = new Button
{
    Content = "Tout effacer",
    Background = Brushes.Transparent,
    Foreground = ThemeBrush("LumizAccent"),
    BorderThickness = new Thickness(0),
    FontSize = 10,
    Cursor = System.Windows.Input.Cursors.Hand,
    Padding = new Thickness(8, 5, 8, 5),
    Margin = new Thickness(8, 0, 0, 0)
};

clearButton.Click += (_, _) =>
{
    _notificationsVm.Clear();
    ContextPanelContent.Content = BuildNotificationsContent();
};

Grid.SetColumn(recentTitle, 0);
Grid.SetColumn(counter, 1);
Grid.SetColumn(clearButton, 2);

header.Children.Add(recentTitle);
header.Children.Add(counter);
header.Children.Add(clearButton);

container.Children.Add(header);

if (_notificationsVm.Notifications.Count > 0)
{
    foreach (var notification in _notificationsVm.Notifications)
    {
        var notificationCard = new Border
        {
            Background = ThemeBrush("LumizCard"),
            BorderBrush = ThemeBrush("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var content = new StackPanel();

        content.Children.Add(CreateText(
            notification.Title,
            12,
            ThemeBrush("LumizText"),
            FontWeights.SemiBold));

        var message = CreateText(
            notification.Message,
            10,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Normal);

        message.Margin = new Thickness(0, 5, 0, 0);
        content.Children.Add(message);

        content.Children.Add(CreateText(
            notification.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            9,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Normal));

if (!notification.IsRead)
{
    var readButton = new Button
    {
        Content = "Marquer comme lu",
        Background = Brushes.Transparent,
        Foreground = ThemeBrush("LumizAccent"),
        BorderThickness = new Thickness(0),
        FontSize = 10,
        Cursor = System.Windows.Input.Cursors.Hand,
        HorizontalAlignment = HorizontalAlignment.Left,
        Padding = new Thickness(0, 7, 0, 0)
    };

    readButton.Click += (_, _) =>
    {
        _notificationsVm.MarkRead(notification);
        ContextPanelContent.Content = BuildNotificationsContent();
    };

    content.Children.Add(readButton);
}

        notificationCard.Child = content;
        container.Children.Add(notificationCard);
    }
}

        // Carte d'état vide
        if (_notificationsVm.Notifications.Count == 0)
{
        var emptyCard = new Border
        {
            Background = ThemeBrush("LumizCard"),
            BorderBrush = ThemeBrush("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(15),
            Margin = new Thickness(0, 0, 0, 16)
        };

        var emptyContent = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 13, 0, 13)
        };

        var icon = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(
                Color.FromRgb(30, 27, 56)),
            BorderBrush = new SolidColorBrush(
                Color.FromRgb(91, 75, 214)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "♧",
                FontSize = 25,
                Foreground = ThemeBrush("LumizAccent"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        emptyContent.Children.Add(icon);

        var emptyTitle = CreateText(
            "Tout est tranquille",
            14,
            ThemeBrush("LumizText"),
            FontWeights.SemiBold);

        emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        emptyTitle.Margin = new Thickness(0, 15, 0, 6);

        emptyContent.Children.Add(emptyTitle);

        var emptyDescription = CreateText(
            "Tu n'as aucune notification pour le moment.",
            11,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Normal);

        emptyDescription.TextAlignment = TextAlignment.Center;

        emptyContent.Children.Add(emptyDescription);

        emptyCard.Child = emptyContent;
        container.Children.Add(emptyCard);}

        // Pied de panneau
        var footer = CreateText(
            "Les notifications de tes modules apparaîtront ici.",
            10,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Normal);

        footer.TextAlignment = TextAlignment.Center;
        container.Children.Add(footer);

        return container;
    }

   private void OpenPanel(string title, string description)
{
    if (ContextPanel.Visibility == Visibility.Visible &&
        ContextPanelTitle.Text == title)
    {
        ClosePanel();
        return;
    }

    StopPanelAnimations();

        ContextPanelTitle.Text = title;

        if (title == "Notifications")
        {
            ContextPanelContent.Content = BuildNotificationsContent();
        }
        else
        {
            ContextPanelContent.Content = new TextBlock
            {
                Text = description,
                Foreground = ThemeBrush("LumizSecondaryText"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top
            };
        }

        ContextPanel.Visibility = Visibility.Visible;
        ContextPanel.Opacity = 0;

        _panelScale.ScaleX = 0.96;
        _panelScale.ScaleY = 0.96;

        var easing = new CubicEase
        {
            EasingMode = EasingMode.EaseOut
        };

        var fadeIn = new DoubleAnimation(0, 1, PanelDuration)
        {
            EasingFunction = easing
        };

        var scaleX = new DoubleAnimation(0.96, 1, PanelDuration)
        {
            EasingFunction = easing
        };

        var scaleY = new DoubleAnimation(0.96, 1, PanelDuration)
        {
            EasingFunction = easing
        };

        ContextPanel.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
    }

    private void StopPanelAnimations()
    {
        ContextPanel.BeginAnimation(UIElement.OpacityProperty, null);
        _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private void ClosePanel()
    {
        if (ContextPanel.Visibility != Visibility.Visible)
            return;

        StopPanelAnimations();

        ContextPanel.Opacity = 1;
        _panelScale.ScaleX = 1;
        _panelScale.ScaleY = 1;

        var easing = new CubicEase
        {
            EasingMode = EasingMode.EaseIn
        };

        var fadeOut = new DoubleAnimation(1, 0, PanelDuration)
        {
            EasingFunction = easing
        };

        fadeOut.Completed += (_, _) =>
        {
            ContextPanel.Visibility = Visibility.Collapsed;
            ContextPanel.Opacity = 1;
            _panelScale.ScaleX = 1;
            _panelScale.ScaleY = 1;
        };

        var scaleX = new DoubleAnimation(1, 0.96, PanelDuration)
        {
            EasingFunction = easing
        };

        var scaleY = new DoubleAnimation(1, 0.96, PanelDuration)
        {
            EasingFunction = easing
        };

        ContextPanel.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
    }

    private void ClosePanel_Click(object sender, RoutedEventArgs e)
    {
        ClosePanel();
    }

    private void Notifications_Click(object sender, RoutedEventArgs e)
{
    if (ContextPanel.Visibility == Visibility.Visible &&
        ContextPanelTitle.Text == "Notifications")
    {
        ClosePanel();
        return;
    }

    OpenPanel("Notifications", "");
}

    private void PCStatus_Click(object sender, RoutedEventArgs e)
{
    var pc = PCStatusService.GetSnapshot();
    var container = new StackPanel();

    void AddInfo(string title, string value)
    {
        var card = new Border
        {
            Background = ThemeBrush("LumizCard"),
            BorderBrush = ThemeBrush("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var content = new StackPanel();

        content.Children.Add(CreateText(
            title.ToUpper(),
            9,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Bold));

        var valueText = CreateText(
            value,
            13,
            ThemeBrush("LumizText"),
            FontWeights.SemiBold);

        valueText.Margin = new Thickness(0, 5, 0, 0);
        content.Children.Add(valueText);

        card.Child = content;
        container.Children.Add(card);
    }

    AddInfo("Processeur", pc.Processor);
    AddInfo("Carte graphique", pc.GraphicsCard);

    AddInfo(
        "Mémoire vive",
        $"{pc.UsedMemoryGb} Go utilisés / {pc.TotalMemoryGb} Go ({pc.MemoryUsagePercent} %)");

       AddInfo(
        "Stockage système",
        $"{pc.FreeStorageGb} Go libres / {pc.TotalStorageGb} Go");

    OpenPanel("État du PC", "");

ContextPanelContent.Content = new ScrollViewer
{
    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    Content = container,
    Style = (Style)FindResource("LumizScrollViewerStyle")
};
  }
   

private void QuickActions_Click(object sender, RoutedEventArgs e)
{
    var container = new StackPanel();

    var heading = CreateText(
        "RACCOURCIS SYSTÈME",
        10,
        ThemeBrush("LumizSecondaryText"),
        FontWeights.Bold);

    heading.Margin = new Thickness(2, 0, 0, 12);

    var grid = new Grid();

    grid.ColumnDefinitions.Add(
        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

    grid.ColumnDefinitions.Add(
        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

    for (int i = 0; i < 3; i++)
    {
        grid.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });
    }

    Border CreateTile(
        string icon,
        string title,
        string description,
        Action action)
    {
        var card = new Border
        {
            Background = ThemeBrush("LumizCard"),
            BorderBrush = ThemeBrush("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(10),
            Margin = new Thickness(4),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var content = new StackPanel();

        var iconBox = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(
                Color.FromRgb(35, 32, 64)),
            BorderBrush = ThemeBrush("LumizAccentDark"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = icon,
                FontSize = 16,
                Foreground = ThemeBrush("LumizAccent"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        content.Children.Add(iconBox);

        var titleText = CreateText(
            title,
            11,
            ThemeBrush("LumizText"),
            FontWeights.SemiBold);

        titleText.Margin = new Thickness(0, 9, 0, 3);
        content.Children.Add(titleText);

        content.Children.Add(CreateText(
            description,
            9,
            ThemeBrush("LumizSecondaryText"),
            FontWeights.Normal));

        card.Child = content;

        card.MouseEnter += (_, _) =>
        {
            card.Background = ThemeBrush("LumizHover");
            card.BorderBrush = ThemeBrush("LumizAccentDark");
        };

        card.MouseLeave += (_, _) =>
        {
            card.Background = ThemeBrush("LumizCard");
            card.BorderBrush = ThemeBrush("LumizBorder");
        };

        card.MouseLeftButtonUp += (_, _) => action();

        return card;
    }

    void AddTile(
        int column,
        int row,
        string icon,
        string title,
        string description,
        Action action)
    {
        var tile = CreateTile(icon, title, description, action);

        Grid.SetColumn(tile, column);
        Grid.SetRow(tile, row);

        grid.Children.Add(tile);
    }

    // Ligne 1
    AddTile(0, 0, "▥", "Gestionnaire des tâches",
        "Processus et performances",
        () => Process.Start(new ProcessStartInfo("taskmgr.exe")
        {
            UseShellExecute = true
        }));

    AddTile(1, 0, "⚙", "Paramètres",
        "Configuration Windows",
        () => Process.Start(new ProcessStartInfo("ms-settings:")
        {
            UseShellExecute = true
        }));

    // Ligne 2
    AddTile(0, 1, "▰", "Explorateur",
        "Tes fichiers et dossiers",
        () => Process.Start(new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = true
        }));

    AddTile(1, 1, "↓", "Téléchargements",
        "Accès à tes téléchargements",
        () => Process.Start(new ProcessStartInfo(
            "explorer.exe", "shell:Downloads")
        {
            UseShellExecute = true
        }));

    // Ligne 3
    AddTile(0, 2, "▣", "Affichage",
        "Résolution et écran",
        () => Process.Start(new ProcessStartInfo("ms-settings:display")
        {
            UseShellExecute = true
        }));

    AddTile(1, 2, "♫", "Audio",
        "Paramètres sonores",
        () => Process.Start(new ProcessStartInfo("ms-settings:sound")
        {
            UseShellExecute = true
        }));

var panelLayout = new Grid();

panelLayout.RowDefinitions.Add(
    new RowDefinition { Height = GridLength.Auto });

panelLayout.RowDefinitions.Add(
    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

Grid.SetRow(heading, 0);

panelLayout.Children.Add(heading);

var scrollViewer = new ScrollViewer
{
    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    Content = grid,
    Style = (Style)FindResource("LumizScrollViewerStyle")
};

Grid.SetRow(scrollViewer, 1);
container.Children.Remove(heading);
panelLayout.Children.Add(scrollViewer);

OpenPanel("Actions rapides", "");
ContextPanelContent.Content = panelLayout;
}

private UIElement BuildProfileContent()
{
    var container = new StackPanel();

    // IDENTITÉ DU STUDIO
    var identityCard = new Border
    {
        Background = ThemeBrush("LumizCard"),
        BorderBrush = ThemeBrush("LumizBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(15),
        Margin = new Thickness(0, 0, 0, 14)
    };

    var identity = new StackPanel();

    var logo = new Border
    {
        Width = 54,
        Height = 54,
        CornerRadius = new CornerRadius(16),
        Background = ThemeBrush("LumizSurface"),
        BorderBrush = ThemeBrush("LumizAccentDark"),
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock
        {
            Text = "L",
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("LumizAccent"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    identity.Children.Add(logo);

    var studioName = CreateText(
        AppIdentity.SignatureLine.ToUpperInvariant(),
        14,
        ThemeBrush("LumizText"),
        FontWeights.Bold);

    studioName.Margin = new Thickness(0, 12, 0, 4);
    identity.Children.Add(studioName);

    identity.Children.Add(CreateText(
        AppIdentity.IsPublicFlavor ? "Espace personnel" : "Studio de développement",
        11,
        ThemeBrush("LumizSecondaryText"),
        FontWeights.Normal));

    identityCard.Child = identity;
    container.Children.Add(identityCard);

    // INFORMATIONS APPLICATION
    var appCard = new Border
    {
        Background = ThemeBrush("LumizCard"),
        BorderBrush = ThemeBrush("LumizBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(15),
        Margin = new Thickness(0, 0, 0, 14)
    };

    var appInfo = new StackPanel();

    appInfo.Children.Add(CreateText(
        AppIdentity.DefaultDisplayName.ToUpperInvariant(),
        10,
        ThemeBrush("LumizAccent"),
        FontWeights.Bold));

    appInfo.Children.Add(CreateText(
        "Version de développement",
        12,
        ThemeBrush("LumizText"),
        FontWeights.SemiBold));

    appInfo.Children.Add(CreateText(
        AppIdentity.IsPublicFlavor
        ? "Votre espace de travail personnel."
        : "Votre espace de travail signé " + AppIdentity.PublisherName + ".",
        10,
        ThemeBrush("LumizSecondaryText"),
        FontWeights.Normal));

    appCard.Child = appInfo;
    container.Children.Add(appCard);

    // BOUTON PARAMÈTRES
    var settingsButton = new Button
    {
        Content = "⚙   Ouvrir les paramètres     ›",
        Style = (Style)FindResource("LumizButtonStyle"),
        HorizontalContentAlignment = HorizontalAlignment.Left,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Margin = new Thickness(0, 2, 0, 0)
    };


     settingsButton.Click += (_, _) =>
{
    ClosePanel();
    _navigation.TryNavigate("settings");
};

    container.Children.Add(settingsButton);

    return container;
}

private void Profile_Click(object sender, RoutedEventArgs e)
{
    OpenPanel("Profil", "");

    ContextPanelContent.Content = BuildProfileContent();
}
}
