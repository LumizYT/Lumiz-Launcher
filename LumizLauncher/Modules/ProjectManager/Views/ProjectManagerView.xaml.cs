using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.ProjectManager.Models;
using LumizLauncher.Modules.ProjectManager.Services;
using System.ComponentModel;
using System.Windows.Threading;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.ProjectManager.Views;

public partial class ProjectManagerView : UserControl
{
    private readonly ProjectStore _store = new();
    private ProjectEntry? _selectedProject;
    private bool _loading;
    private readonly DispatcherTimer _saveTimer;

    public ProjectManagerView()
    {
        InitializeComponent();
        _store.Load();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveCurrent();
        };
        ProjectsList.ItemsSource = _store.Projects;
        if (_store.Projects.Count > 0)
            ProjectsList.SelectedIndex = 0;
    }

    private void AddProject_Click(object sender, RoutedEventArgs e)
    {
        var name = NewProjectNameBox.Text.Trim();
        if (name.Length == 0)
        {
            NewProjectNameBox.Focus();
            return;
        }

        var project = new ProjectEntry { Name = name };
        _store.Projects.Insert(0, project);
        _store.Save();
        NewProjectNameBox.Clear();
        ProjectsList.SelectedItem = project;
        ProjectTitleBox.Focus();
        ProjectTitleBox.SelectAll();
    }

    private void ProjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_saveTimer.IsEnabled)
        {
            _saveTimer.Stop();
            SaveCurrent();
        }

        if (_selectedProject is not null)
            _selectedProject.PropertyChanged -= SelectedProject_PropertyChanged;
        _selectedProject = ProjectsList.SelectedItem as ProjectEntry;
        if (_selectedProject is not null)
            _selectedProject.PropertyChanged += SelectedProject_PropertyChanged;
        ShowProject();
    }

    /// <summary>
    /// Étape cochée/décochée, pause, état automatique : le modèle
    /// signale, l'écran suit immédiatement et la sauvegarde est
    /// programmée (v0.7.0, le pourcentage ne bougeait pas).
    /// </summary>
    private void SelectedProject_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading) return;
        if (e.PropertyName is nameof(ProjectEntry.Progress)
            or nameof(ProjectEntry.Status)
            or nameof(ProjectEntry.StatusLabel))
        {
            RefreshProgress();
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    private void PauseProject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        _selectedProject.TogglePause();
        RefreshProgress();
        SaveCurrent();
    }

    private void ShowProject()
    {
        _loading = true;
        var hasProject = _selectedProject is not null;
        EmptyState.Visibility = hasProject ? Visibility.Collapsed : Visibility.Visible;
        Editor.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;

        if (_selectedProject is not { } project)
        {
            _loading = false;
            return;
        }

        ProjectTitleBox.Text = project.Name;
        ProjectNotesBox.Text = project.Notes;
        StepsGrid.ItemsSource = project.Steps;
        ProjectMetaText.Text = $"Créé le {project.CreatedAt:dd/MM/yyyy} · Modifié le {project.UpdatedAt:dd/MM/yyyy}";
        RefreshProgress();
        _loading = false;
    }

    private void RefreshProgress()
    {
        if (_selectedProject is not { } project) return;
        ProjectProgressBar.Value = project.Progress;
        ProgressText.Text = $"{project.Progress}%";
        ProjectStatusText.Text = project.StatusLabel;
        PauseProjectButton.Content = project.PauseButtonLabel;
        PauseProjectButton.ToolTip = project.IsPaused
            ? "Reprendre le projet"
            : "Mettre le projet en pause";
        ProjectsList.Items.Refresh();
        ProjectMetaText.Text = $"Créé le {project.CreatedAt:dd/MM/yyyy} · Modifié le {project.UpdatedAt:dd/MM/yyyy}";
    }

    private void SaveCurrent()
    {
        if (_loading || _selectedProject is null) return;
        _saveTimer.Stop();
        _selectedProject.UpdatedAt = DateTime.Now;
        _store.Save();
        ProjectsList.Items.Refresh();
    }

    private void ProjectTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selectedProject is null) return;
        _selectedProject.Name = ProjectTitleBox.Text;
        _saveTimer.Stop();
        _saveTimer.Start();
        ProjectsList.Items.Refresh();
    }

    private void ProjectNotesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selectedProject is null) return;
        _selectedProject.Notes = ProjectNotesBox.Text;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void AddStep_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var title = NewStepBox.Text.Trim();
        if (title.Length == 0) return;

        _selectedProject.Steps.Add(new ProjectStep { Title = title });
        NewStepBox.Clear();
        RefreshProgress();
        SaveCurrent();
    }

    private void DeleteStep_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || StepsGrid.SelectedItem is not ProjectStep step) return;
        _selectedProject.Steps.Remove(step);
        RefreshProgress();
        SaveCurrent();
    }

    private void MoveStepUp_Click(object sender, RoutedEventArgs e) => MoveSelectedStep(-1);
    private void MoveStepDown_Click(object sender, RoutedEventArgs e) => MoveSelectedStep(1);

    private void MoveSelectedStep(int offset)
    {
        if (_selectedProject is null || StepsGrid.SelectedItem is not ProjectStep step) return;
        var index = _selectedProject.Steps.IndexOf(step);
        var target = index + offset;
        if (target < 0 || target >= _selectedProject.Steps.Count) return;
        _selectedProject.Steps.Move(index, target);
        StepsGrid.SelectedItem = step;
        SaveCurrent();
    }

    private void StepsGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_selectedProject is null) return;
            RefreshProgress();
            SaveCurrent();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void DeleteProject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        if (!AppDialog.Confirm(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Project Manager"),
                $"Supprimer le projet « {_selectedProject.Name} » et toutes ses étapes ?",
                confirmLabel: "Supprimer", cancelLabel: "Annuler",
                danger: true)) return;

        var index = ProjectsList.SelectedIndex;
        _selectedProject.PropertyChanged -= SelectedProject_PropertyChanged;
        _store.Projects.Remove(_selectedProject);
        _selectedProject = null;
        _store.Save();
        ProjectsList.SelectedIndex = Math.Min(index, _store.Projects.Count - 1);
        ShowProject();
    }
}
