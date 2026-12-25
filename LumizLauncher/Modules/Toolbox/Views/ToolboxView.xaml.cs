using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.Toolbox.Models;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.Toolbox.Views;

public partial class ToolboxView : UserControl
{
    public ToolboxView()
    {
        InitializeComponent();
        ToolsList.ItemsSource = new[]
        {
            new ToolShortcut { Name = "Gestionnaire des tâches", Description = "Processus, performances et applications.", Icon = "▥", Command = "taskmgr.exe" },
            new ToolShortcut { Name = "Gestionnaire de périphériques", Description = "Matériel et pilotes installés.", Icon = "▦", Command = "devmgmt.msc" },
            new ToolShortcut { Name = "Services Windows", Description = "Consulter les services du système.", Icon = "⚙", Command = "services.msc" },
            new ToolShortcut { Name = "Observateur d'événements", Description = "Journaux et diagnostics Windows.", Icon = "▤", Command = "eventvwr.msc" },
            new ToolShortcut { Name = "Gestion des disques", Description = "Volumes et partitions.", Icon = "▰", Command = "diskmgmt.msc" },
            new ToolShortcut { Name = "Informations système", Description = "Résumé matériel et logiciel.", Icon = "ⓘ", Command = "msinfo32.exe" },
            new ToolShortcut { Name = "Diagnostic DirectX", Description = "Informations graphiques et audio.", Icon = "◈", Command = "dxdiag.exe" },
            new ToolShortcut { Name = "Moniteur de ressources", Description = "Activité CPU, mémoire, disque et réseau.", Icon = "⌁", Command = "resmon.exe" },
            new ToolShortcut { Name = "Panneau de configuration", Description = "Paramètres classiques de Windows.", Icon = "▧", Command = "control.exe" },
            new ToolShortcut { Name = "Paramètres Windows", Description = "Configuration moderne du système.", Icon = "⚙", Command = "ms-settings:" },
            new ToolShortcut { Name = "Invite de commandes", Description = "Ouvrir un terminal Windows.", Icon = ">_", Command = "cmd.exe" },
            new ToolShortcut { Name = "PowerShell", Description = "Ouvrir Windows PowerShell.", Icon = "PS", Command = "powershell.exe" }
        };
    }

    private void LaunchTool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ToolShortcut tool }) return;

        try
        {
            Process.Start(new ProcessStartInfo(tool.Command, tool.Arguments ?? string.Empty)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                $"{AppIdentity.ModuleTitle("Toolbox")} · {tool.Name}",
                ex.Message);
        }
    }
}
