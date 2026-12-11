using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LumizLauncher.Modules.GameTracker.Models;
using LumizLauncher.Modules.GameTracker.Services;

namespace LumizLauncher.Modules.GameTracker.Views;

public partial class GameTrackerView : UserControl
{
    private readonly GameTrackerStore _store = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private TrackedGame? _selected;
    private bool _loading;

    public GameTrackerView()
    {
        InitializeComponent();
        _store.Load();
        GamesList.ItemsSource = _store.Games;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveCurrent(); };
        if (_store.Games.Count > 0) GamesList.SelectedIndex = 0;
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var title = NewGameBox.Text.Trim();
        if (title.Length == 0) return;
        var game = new TrackedGame { Title = title };
        _store.Games.Insert(0, game);
        _store.Save();
        NewGameBox.Clear();
        GamesList.SelectedItem = game;
        GameTitleBox.Focus();
        GameTitleBox.SelectAll();
    }

    private void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_saveTimer.IsEnabled) { _saveTimer.Stop(); SaveCurrent(); }
        _selected = GamesList.SelectedItem as TrackedGame;
        _loading = true;
        Editor.Visibility = _selected is null ? Visibility.Collapsed : Visibility.Visible;
        if (_selected is not null)
        {
            GameTitleBox.Text = _selected.Title;
            GameNotesBox.Text = _selected.Notes;
            StatusBox.SelectedIndex = _selected.Status switch
            {
                GameProgressStatus.InProgress => 1,
                GameProgressStatus.Completed => 2,
                _ => 0
            };
            SaveStatusText.Text = $"Ajouté le {_selected.AddedAt:dd/MM/yyyy}";
        }
        _loading = false;
    }

    private void GameTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected is null) return;
        _selected.Title = string.IsNullOrWhiteSpace(GameTitleBox.Text) ? "Sans titre" : GameTitleBox.Text;
        ScheduleSave();
    }

    private void GameNotesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected is null) return;
        _selected.Notes = GameNotesBox.Text;
        ScheduleSave();
    }

    private void StatusBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected is null || StatusBox.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<GameProgressStatus>(item.Tag?.ToString(), out var status)) return;
        _selected.Status = status;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _selected!.UpdatedAt = DateTime.Now;
        SaveStatusText.Text = "Modifications en attente…";
        _saveTimer.Stop();
        _saveTimer.Start();
        GamesList.Items.Refresh();
    }

    private void SaveCurrent()
    {
        if (_selected is null) return;
        _selected.UpdatedAt = DateTime.Now;
        _store.Save();
        SaveStatusText.Text = $"Enregistré · {_selected.UpdatedAt:HH:mm:ss}";
        GamesList.Items.Refresh();
    }

    private void DeleteGame_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        if (MessageBox.Show($"Retirer « {_selected.Title} » du suivi ?",
            "Lumiz Game Tracker", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _saveTimer.Stop();
        _store.Games.Remove(_selected);
        _selected = null;
        _store.Save();
        GamesList.SelectedIndex = _store.Games.Count > 0 ? 0 : -1;
        Editor.Visibility = Visibility.Collapsed;
    }
}
