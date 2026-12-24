using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using InstallLauncher.Core;

namespace InstallLauncher;

/// <summary>
/// Interface de l'installateur classique (v0.9.4) : fond bleu-noir,
/// dégradé violet électrique vers cyan (identité visuelle de
/// l'application), destination au choix (défaut dossiers
/// utilisateur, aucun admin ; Program Files = tous les utilisateurs
/// avec confirmation administrateur avant tout téléchargement),
/// raccourci menu Démarrer toujours créé, Bureau en option,
/// progression réelle, annulation possible. L'utilisateur ne
/// télécharge que ce fichier ; le reste est automatique et vérifié.
/// </summary>
internal sealed class MainForm : Form
{
    private static readonly Color Background = Color.FromArgb(11, 16, 38);
    private static readonly Color Surface = Color.FromArgb(20, 27, 56);
    private static readonly Color TextMain = Color.FromArgb(238, 242, 255);
    private static readonly Color TextMuted = Color.FromArgb(160, 170, 205);
    private static readonly Color Violet = Color.FromArgb(124, 58, 237);
    private static readonly Color Cyan = Color.FromArgb(34, 211, 238);
    private static readonly Color ErrorColor = Color.FromArgb(248, 113, 113);

    private readonly string[] _args;
    private readonly TextBox _destinationBox = new();
    private readonly TextBox _manifestBox = new();
    private readonly CheckBox _desktopShortcut = new();
    private readonly CheckBox _startMenuShortcut = new();
    private readonly Label _scopeLabel = new();
    private readonly InstallerLaunchArguments _launchArguments;
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Button _installButton = new();
    private readonly Button _cancelButton = new();
    private readonly Button _launchButton = new();
    private readonly Button _browseButton = new();

    private CancellationTokenSource? _cancellation;
    private InstallResult? _result;
    private bool _installing;

    public MainForm(string[] args)
    {
        _args = args;
        _launchArguments = InstallerLaunchArguments.Parse(args);
        Text = "Install Launcher";
        ClientSize = new Size(560, 500);
        MinimumSize = new Size(560, 500);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Background;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10f);
        MaximizeBox = false;

        var header = new Panel { Dock = DockStyle.Top, Height = 92 };
        header.Paint += (_, e) =>
        {
            using var brush = new LinearGradientBrush(
                header.ClientRectangle, Violet, Cyan, LinearGradientMode.ForwardDiagonal);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
            using var titleFont = new Font("Segoe UI", 22f, FontStyle.Bold);
            using var subFont = new Font("Segoe UI", 10.5f);
            e.Graphics.DrawString("Install Launcher", titleFont, Brushes.White, 24, 16);
            e.Graphics.DrawString(
                "Installation en ligne, légère et vérifiée (SHA-256).",
                subFont, Brushes.White, 26, 56);
        };
        Controls.Add(header);

        int y = 112;
        Controls.Add(MakeLabel("Dossier d'installation", 24, y));
        y += 24;
        _destinationBox.Location = new Point(24, y);
        _destinationBox.Size = new Size(416, 30);
        StyleTextBox(_destinationBox);
        Controls.Add(_destinationBox);
        _browseButton.Text = "Parcourir…";
        _browseButton.Location = new Point(448, y);
        _browseButton.Size = new Size(88, 30);
        StyleButton(_browseButton, Surface);
        _browseButton.Click += OnBrowse;
        Controls.Add(_browseButton);
        y += 36;
        _scopeLabel.Location = new Point(24, y);
        _scopeLabel.Size = new Size(512, 30);
        _scopeLabel.ForeColor = TextMuted;
        Controls.Add(_scopeLabel);
        _destinationBox.TextChanged += (_, _) => UpdateScopeLabel();
        y += 34;

        _desktopShortcut.Text = "Créer un raccourci sur le Bureau";
        _desktopShortcut.Checked = true;
        _desktopShortcut.Location = new Point(24, y);
        _desktopShortcut.AutoSize = true;
        _desktopShortcut.ForeColor = TextMain;
        Controls.Add(_desktopShortcut);
        y += 28;
        _startMenuShortcut.Text =
            "Raccourci dans le menu Démarrer (toujours créé)";
        _startMenuShortcut.Checked = true;
        _startMenuShortcut.Enabled = false;
        _startMenuShortcut.Location = new Point(24, y);
        _startMenuShortcut.AutoSize = true;
        _startMenuShortcut.ForeColor = TextMain;
        Controls.Add(_startMenuShortcut);
        y += 36;

        Controls.Add(MakeLabel("Source de téléchargement (manifeste HTTPS)", 24, y));
        y += 24;
        _manifestBox.Location = new Point(24, y);
        _manifestBox.Size = new Size(512, 30);
        StyleTextBox(_manifestBox);
        Controls.Add(_manifestBox);
        y += 44;

        _progress.Location = new Point(24, y);
        _progress.Size = new Size(512, 18);
        _progress.Minimum = 0;
        _progress.Maximum = 1000;
        _progress.Visible = false;
        Controls.Add(_progress);
        y += 26;

        _status.Location = new Point(24, y);
        _status.Size = new Size(512, 52);
        _status.ForeColor = TextMuted;
        _status.Text = "Prêt. L'application sera téléchargée puis vérifiée avant extraction.";
        Controls.Add(_status);
        y += 58;

        _installButton.Text = "Installer";
        _installButton.Location = new Point(24, y);
        _installButton.Size = new Size(160, 40);
        StyleButton(_installButton, Violet);
        _installButton.Click += OnInstall;
        Controls.Add(_installButton);

        _cancelButton.Text = "Annuler";
        _cancelButton.Location = new Point(196, y);
        _cancelButton.Size = new Size(120, 40);
        StyleButton(_cancelButton, Surface);
        _cancelButton.Enabled = false;
        _cancelButton.Click += (_, _) => _cancellation?.Cancel();
        Controls.Add(_cancelButton);

        _launchButton.Text = "Lancer Launcher";
        _launchButton.Location = new Point(376, y);
        _launchButton.Size = new Size(160, 40);
        StyleButton(_launchButton, Surface);
        _launchButton.Visible = false;
        _launchButton.Click += OnLaunch;
        Controls.Add(_launchButton);

        LoadDefaults();
    }

    private Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = TextMuted,
    };

    private static void StyleTextBox(TextBox box)
    {
        box.BackColor = Surface;
        box.ForeColor = TextMain;
        box.BorderStyle = BorderStyle.FixedSingle;
    }

    private static void StyleButton(Button button, Color back)
    {
        button.BackColor = back;
        button.ForeColor = Color.White;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        button.Cursor = Cursors.Hand;
    }

    private static KnownFolders CurrentFolders() =>
        DestinationPolicy.CurrentFolders();

    /// <summary>
    /// Portée affichée en clair avant installation : compte courant
    /// sans admin, ou tous les utilisateurs avec confirmation
    /// administrateur demandée avant le téléchargement.
    /// </summary>
    private void UpdateScopeLabel()
    {
        // Jamais d'exception ici : ce libellé est recalculé à chaque
        // frappe et dès l'ouverture de la fenêtre.
        string destination;
        InstallScope scope;
        try
        {
            destination =
                DestinationPolicy.ResolveDestination(_destinationBox.Text);
            scope = DestinationPolicy.ClassifyScope(
                destination, CurrentFolders());
        }
        catch
        {
            _scopeLabel.Text = string.Empty;
            return;
        }
        _scopeLabel.Text = scope == InstallScope.Machine
            ? "Installation pour tous les utilisateurs : Windows " +
              "demandera une confirmation administrateur avant le " +
              "téléchargement. Entrée dans Paramètres → Applications."
            : "Installation pour ton compte uniquement, aucun droit " +
              "administrateur. Entrée dans Paramètres → Applications.";
    }

    /// <summary>
    /// Valeurs par défaut à l'ouverture : AUCUN réseau, aucun
    /// manifeste téléchargé ici — la fenêtre doit apparaître
    /// immédiatement au double-clic, même hors ligne ou si la
    /// release est absente. Le manifeste n'est lu qu'au clic
    /// « Installer ». Toute erreur de configuration locale est
    /// affichée dans le statut, jamais bloquante.
    /// </summary>
    private void LoadDefaults()
    {
        try
        {
            _destinationBox.Text = _launchArguments.Destination
                ?? DestinationPolicy.DefaultDestination(CurrentFolders());
            if (_launchArguments.CreateDesktopShortcut is { } desktop)
                _desktopShortcut.Checked = desktop;
            try
            {
                string exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty)
                    ?? string.Empty;
                InstallerConfig config = InstallerConfig.Load(_args, exeDir);
                _manifestBox.Text = config.ManifestUrl.ToString();
            }
            catch (Exception ex)
            {
                _manifestBox.Text = InstallerConfig.DefaultManifestUrl;
                SetStatus(ex.Message, error: true);
            }
            if (_launchArguments.ManifestUrl is { } manifestUrl)
                _manifestBox.Text = manifestUrl;
            UpdateScopeLabel();
            if (_launchArguments.ElevatedInstall)
            {
                // Relance élevée après UAC : on continue l'installation
                // demandée, sans refaire choisir l'utilisateur.
                Shown += (_, _) => OnInstall(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            // Dernier filet : la fenêtre s'ouvre quand même, avec
            // l'erreur en statut et des valeurs sûres par défaut.
            try
            {
                if (string.IsNullOrWhiteSpace(_destinationBox.Text))
                    _destinationBox.Text =
                        DestinationPolicy.DefaultDestination(CurrentFolders());
                if (string.IsNullOrWhiteSpace(_manifestBox.Text))
                    _manifestBox.Text = InstallerConfig.DefaultManifestUrl;
            }
            catch
            {
                // Même les défauts échouent : statut seul.
            }
            SetStatus(
                "Configuration par défaut illisible (" + ex.Message
                + "). Vérifie le dossier et la source, puis clique "
                + "sur Installer.",
                error: true);
        }
    }

    private void OnBrowse(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choisis le dossier parent d'installation",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _destinationBox.Text = DestinationPolicy.ResolveDestination(dialog.SelectedPath);
        }
    }

    private async void OnInstall(object? sender, EventArgs e)
    {
        if (_installing)
            return;

        string destination = DestinationPolicy.ResolveDestination(_destinationBox.Text);
        _destinationBox.Text = destination;
        string? error = DestinationPolicy.Validate(destination, CurrentFolders());
        if (error is not null)
        {
            SetStatus(error, error: true);
            return;
        }

        bool isAdministrator = AdminCheck.IsAdministrator();
        if (DestinationPolicy.RequiresElevation(
                destination, CurrentFolders(), isAdministrator))
        {
            if (_launchArguments.ElevatedInstall)
            {
                // Déjà relancé sans obtenir les droits : refus clair,
                // jamais de boucle d'élévation, rien téléchargé.
                SetStatus(
                    "Droits administrateur non obtenus : installation " +
                    "annulée, rien n'a été téléchargé ni installé. " +
                    "Choisis un dossier utilisateur ou relance en " +
                    "acceptant la confirmation Windows.",
                    error: true);
                return;
            }
            DialogResult answer = LauncherDialog.Confirm(
                this,
                "Install Launcher",
                "Ce dossier (Program Files) installe Launcher pour " +
                "tous les utilisateurs. Windows va demander une " +
                "confirmation administrateur, avant tout " +
                "téléchargement.\n\nContinuer ?",
                "Continuer",
                "Annuler");
            if (answer != DialogResult.Yes)
            {
                SetStatus(
                    "Installation annulée : rien n'a été téléchargé ni " +
                    "installé.",
                    error: true);
                return;
            }
            try
            {
                var elevated = new ProcessStartInfo
                {
                    FileName = Environment.ProcessPath!,
                    UseShellExecute = true,
                    Verb = "runas",
                };
                foreach (string argument in
                         InstallerLaunchArguments.BuildElevatedArguments(
                             destination,
                             _desktopShortcut.Checked,
                             _manifestBox.Text.Trim()))
                {
                    elevated.ArgumentList.Add(argument);
                }
                Process.Start(elevated);
                Close();
            }
            catch (Win32Exception)
            {
                // Confirmation administrateur refusée (UAC).
                SetStatus(
                    "Confirmation administrateur refusée : " +
                    "installation annulée, rien n'a été téléchargé ni " +
                    "installé.",
                    error: true);
            }
            return;
        }

        InstallerConfig config;
        try
        {
            string exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty)
                ?? string.Empty;
            InstallerConfig loaded = InstallerConfig.Load(_args, exeDir);
            if (!Uri.TryCreate(_manifestBox.Text.Trim(), UriKind.Absolute, out Uri? manifestUri))
                throw new InvalidDataException("URL du manifeste illisible.");
            ManifestParser.EnsureSecureUrl(manifestUri, "L'URL du manifeste");
            config = loaded with { ManifestUrl = manifestUri };
        }
        catch (InvalidDataException ex)
        {
            SetStatus(ex.Message, error: true);
            return;
        }

        _installing = true;
        _cancellation = new CancellationTokenSource();
        _installButton.Enabled = false;
        _browseButton.Enabled = false;
        _destinationBox.Enabled = false;
        _manifestBox.Enabled = false;
        _desktopShortcut.Enabled = false;
        _cancelButton.Enabled = true;
        _launchButton.Visible = false;
        _progress.Visible = true;
        _progress.Style = ProgressBarStyle.Marquee;

        var progress = new Progress<InstallProgress>(report =>
        {
            SetStatus(report.Step, error: false);
            if (report.Fraction is { } fraction)
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = (int)Math.Clamp(fraction * 1000, 0, 1000);
            }
            else
            {
                _progress.Style = ProgressBarStyle.Marquee;
            }
        });

        try
        {
            var engine = new InstallerEngine();
            _result = await engine.InstallAsync(
                config,
                new InstallOptions(
                    destination,
                    _desktopShortcut.Checked,
                    isAdministrator,
                    CurrentFolders()),
                progress,
                _cancellation.Token);
            string message =
                $"{_result.Manifest.AppName} {_result.Manifest.Version} installé dans " +
                $"{_result.DestinationDirectory}. " +
                "Retrouve-le dans le menu Démarrer et dans " +
                "Paramètres Windows → Applications installées " +
                $"({(_result.Scope == InstallScope.Machine ? "tous les utilisateurs" : "ton compte")}).";
            if (_result.Warnings.Count > 0)
                message += " " + string.Join(" ", _result.Warnings);
            SetStatus(message, error: false);
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Value = 1000;
            _launchButton.Visible = true;
            _installButton.Text = "Réinstaller / mettre à jour";
        }
        catch (OperationCanceledException)
        {
            SetStatus("Installation annulée. Rien n'a été laissé à moitié installé.", error: true);
            _progress.Visible = false;
        }
        catch (Exception ex)
        {
            SetStatus("Échec : " + ex.Message, error: true);
            _progress.Visible = false;
        }
        finally
        {
            _installing = false;
            _cancelButton.Enabled = false;
            _installButton.Enabled = true;
            _browseButton.Enabled = true;
            _destinationBox.Enabled = true;
            _manifestBox.Enabled = true;
            _desktopShortcut.Enabled = true;
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    private void OnLaunch(object? sender, EventArgs e)
    {
        if (_result is null)
            return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _result.ExecutablePath,
                WorkingDirectory = _result.DestinationDirectory,
                UseShellExecute = true,
            });
            Close();
        }
        catch (Exception ex)
        {
            SetStatus("Lancement impossible : " + ex.Message, error: true);
        }
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.ForeColor = error ? ErrorColor : TextMuted;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_installing)
        {
            DialogResult answer = LauncherDialog.Confirm(
                this,
                "Install Launcher",
                "Une installation est en cours. L'annuler et fermer ?",
                "Annuler et fermer",
                "Continuer l'installation");
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _cancellation?.Cancel();
        }
        base.OnFormClosing(e);
    }
}
