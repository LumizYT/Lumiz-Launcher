using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.Notes.Services;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.Notes.Views;

public partial class NotesView : UserControl
{
    private readonly NoteStore _store = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private NoteEntry? _selected;
    private bool _loading;

    public NotesView()
    {
        InitializeComponent();
        _store.Load();
        NotesList.ItemsSource = _store.Notes;
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveCurrent();
        };

        if (_store.Notes.Count > 0)
            NotesList.SelectedIndex = 0;
    }

    private void AddNote_Click(object sender, RoutedEventArgs e)
    {
        var note = new NoteEntry { Title = "Nouvelle note" };
        _store.Notes.Insert(0, note);
        _store.Save();
        NotesList.SelectedItem = note;
        NoteTitleBox.Focus();
        NoteTitleBox.SelectAll();
    }

    private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_saveTimer.IsEnabled)
        {
            _saveTimer.Stop();
            SaveCurrent();
        }

        _selected = NotesList.SelectedItem as NoteEntry;
        _loading = true;
        Editor.Visibility = _selected is null ? Visibility.Collapsed : Visibility.Visible;
        if (_selected is not null)
        {
            NoteTitleBox.Text = _selected.Title;
            NoteContentBox.Text = _selected.Content;
            SaveStatusText.Text = $"Modifiée le {_selected.ModifiedAt:dd/MM/yyyy à HH:mm}";
        }
        _loading = false;
    }

    private void NoteTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected is null) return;
        _selected.Title = string.IsNullOrWhiteSpace(NoteTitleBox.Text)
            ? "Sans titre" : NoteTitleBox.Text;
        ScheduleSave();
    }

    private void NoteContentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected is null) return;
        _selected.Content = NoteContentBox.Text;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _selected!.ModifiedAt = DateTime.Now;
        SaveStatusText.Text = "Modifications en attente…";
        _saveTimer.Stop();
        _saveTimer.Start();
        NotesList.Items.Refresh();
    }

    private void SaveCurrent()
    {
        if (_selected is null) return;
        _selected.ModifiedAt = DateTime.Now;
        _store.Save();
        SaveStatusText.Text = $"Enregistrée · {_selected.ModifiedAt:HH:mm:ss}";
        NotesList.Items.Refresh();
    }

    private void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        if (!AppDialog.Confirm(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Notes"),
                $"Supprimer la note « {_selected.Title} » ?",
                confirmLabel: "Supprimer", cancelLabel: "Annuler",
                danger: true)) return;

        _saveTimer.Stop();
        _store.Notes.Remove(_selected);
        _selected = null;
        _store.Save();
        NotesList.SelectedIndex = _store.Notes.Count > 0 ? 0 : -1;
        Editor.Visibility = Visibility.Collapsed;
    }
}
