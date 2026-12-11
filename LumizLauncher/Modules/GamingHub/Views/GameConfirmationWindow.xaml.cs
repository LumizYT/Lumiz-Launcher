
using System.Windows;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Views;

public partial class GameConfirmationWindow : Window
{
    public GameUserDecision? UserDecision { get; private set; }

    public GameConfirmationWindow(
        GameEntry game,
        GameRecognitionResult recognition)
    {
        InitializeComponent();

        GameNameText.Text = game.Name;
        PlatformText.Text = game.Platform ?? "Plateforme inconnue";
        ReasonText.Text = recognition.Reason;

        AddButton.Click += (_, _) =>
        {
            UserDecision = GameUserDecision.Add;
            DialogResult = true;
        };

        IgnoreButton.Click += (_, _) =>
        {
            UserDecision = GameUserDecision.Ignore;
            DialogResult = false;
        };

        LaterButton.Click += (_, _) =>
        {
            UserDecision = GameUserDecision.Later;
            DialogResult = false;
        };
    }
}
