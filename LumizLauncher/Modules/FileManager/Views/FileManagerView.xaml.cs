using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace LumizLauncher.Modules.FileManager.Views;

public partial class FileManagerView : UserControl
{
    private sealed class FolderShortcut
    {
        public string Name { get; init; } = string.Empty;
        public string Icon { get; init; } = "▰";
        public string Path { get; init; } = string.Empty;
        public bool Exists => Directory.Exists(Path);
        public string Status => Exists ? "Disponible" : "Dossier introuvable";
    }

    private readonly ObservableCollection<FolderShortcut> _folders = new();

    public FileManagerView()
    {
        InitializeComponent();
        BuildFolderList();
        FoldersList.ItemsSource = _folders;
        FolderCountText.Text = $"{_folders.Count(folder => folder.Exists)} emplacements disponibles";
    }

    private void BuildFolderList()
    {
        Add("Bureau", "▣", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("Documents", "▤", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add("Téléchargements", "↓", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        Add("Images", "▧", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add("Musique", "♫", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add("Vidéos", "▶", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Add("Profil utilisateur", "⌂", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add("Données locales", "⚙", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Add("Programmes", "▦", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
    }

    private void Add(string name, string icon, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _folders.Add(new FolderShortcut { Name = name, Icon = icon, Path = path });
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path } || !Directory.Exists(path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lumiz File Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path } || !Directory.Exists(path))
            return;

        try
        {
            Clipboard.SetText(path);
            MessageBox.Show("Chemin copié dans le presse-papiers.",
                "Lumiz File Manager", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lumiz File Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
