
using System.Windows;
using LumizLauncher.Core.Services;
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
        // Identité de saveur (v0.9.0) : Liam inchangé, public neutre.
        Title = AppIdentity.IntelligenceName;
        EyebrowText.Text = AppIdentity.SignatureLine;
        IntelligenceTitleText.Text = AppIdentity.IntelligenceName;
#if PUBLIC_LAUNCHER
        WhyText.Text = "Pourquoi ce doute ?";
#else
        WhyText.Text = "Pourquoi Lumiz hésite ?";
#endif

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
