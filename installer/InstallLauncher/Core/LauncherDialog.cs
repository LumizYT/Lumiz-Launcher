using System.Drawing.Drawing2D;

namespace InstallLauncher.Core;

/// <summary>
/// Dialogue propre bleu-noir violet-cyan de l'installateur et du
/// désinstallateur publics (v0.9.0) : aucune boîte de dialogue
/// système Windows. Choix sûr focalisé par défaut, Échap annule,
/// boutons plats très arrondis comme l'application.
/// </summary>
internal static class LauncherDialog
{
    internal static void Show(string title, string message, bool error = false)
        => Show(owner: null, title, message, error);

    internal static void Show(
        IWin32Window? owner, string title, string message, bool error = false)
    {
        using var form = new DialogForm(title, message, error, confirm: null);
        if (owner is null)
            form.ShowDialog();
        else
            form.ShowDialog(owner);
    }

    /// <summary>
    /// Information à fermeture automatique bornée (désinstallateur) :
    /// le processus ne reste jamais ouvert en arrière-plan en
    /// attendant un OK perdu derrière une autre fenêtre. Visible
    /// dans la barre des tâches et au premier plan.
    /// </summary>
    internal static void ShowAutoClose(
        string title, string message, bool error, int seconds)
    {
        using var form = new DialogForm(title, message, error, confirm: null);
        using var timer = new System.Windows.Forms.Timer
        {
            Interval = Math.Max(1, seconds) * 1000
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            form.DialogResult = DialogResult.OK;
            form.Close();
        };
        form.Shown += (_, _) =>
        {
            form.Activate();
            timer.Start();
        };
        form.ShowDialog();
    }

    /// <summary>
    /// Confirmation à deux choix. Le choix sûr (refus) est focalisé
    /// par défaut ; Échap ou fermeture vaut refus.
    /// </summary>
    internal static DialogResult Confirm(
        IWin32Window? owner,
        string title,
        string message,
        string confirmLabel,
        string cancelLabel)
    {
        using var form = new DialogForm(
            title, message, error: false, (confirmLabel, cancelLabel));
        return owner is null ? form.ShowDialog() : form.ShowDialog(owner);
    }

    private sealed class DialogForm : Form
    {
        private static readonly Color Background = Color.FromArgb(11, 16, 38);
        private static readonly Color Surface = Color.FromArgb(20, 27, 56);
        private static readonly Color TextMain = Color.FromArgb(238, 242, 255);
        private static readonly Color Violet = Color.FromArgb(124, 58, 237);
        private static readonly Color Cyan = Color.FromArgb(34, 211, 238);
        private static readonly Color ErrorColor = Color.FromArgb(248, 113, 113);

        internal DialogForm(
            string title,
            string message,
            bool error,
            (string Confirm, string Cancel)? confirm)
        {
            Text = title;
            ClientSize = new Size(480, 292);
            MinimumSize = new Size(480, 292);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Background;
            ForeColor = TextMain;
            Font = new Font("Segoe UI", 10.5f);
            MaximizeBox = false;
            MinimizeBox = false;
            // Visible dans la barre des tâches : un dialogue modal
            // invisible laissait des processus « zombies » à 0 %
            // (bug réel 2026-12-24, trois Uninstaller ouverts).
            ShowInTaskbar = true;
            TopMost = true;

            var header = new Panel { Dock = DockStyle.Top, Height = 64 };
            header.Paint += (_, e) =>
            {
                using var brush = new LinearGradientBrush(
                    header.ClientRectangle, Violet, Cyan,
                    LinearGradientMode.ForwardDiagonal);
                e.Graphics.FillRectangle(brush, header.ClientRectangle);
                using var titleFont = new Font("Segoe UI", 16f, FontStyle.Bold);
                e.Graphics.DrawString(title, titleFont, Brushes.White, 22, 16);
            };
            Controls.Add(header);

            var text = new Label
            {
                Location = new Point(24, 84),
                Size = new Size(432, 128),
                Text = message,
                ForeColor = error ? ErrorColor : TextMain,
            };
            Controls.Add(text);

            if (confirm is { } labels)
            {
                var confirmButton = MakeButton(labels.Confirm, Violet, 24);
                confirmButton.DialogResult = DialogResult.Yes;
                Controls.Add(confirmButton);

                var cancelButton = MakeButton(labels.Cancel, Surface, 248);
                cancelButton.DialogResult = DialogResult.No;
                Controls.Add(cancelButton);

                // Choix sûr par défaut : le refus.
                AcceptButton = cancelButton;
                CancelButton = cancelButton;
                Shown += (_, _) => cancelButton.Focus();
            }
            else
            {
                var okButton = MakeButton("OK", Violet, 312);
                okButton.DialogResult = DialogResult.OK;
                Controls.Add(okButton);
                AcceptButton = okButton;
                CancelButton = okButton;
                Shown += (_, _) => okButton.Focus();
            }
        }

        private static Button MakeButton(string label, Color back, int x)
        {
            var button = new Button
            {
                Text = label,
                Location = new Point(x, 228),
                Size = new Size(208, 42),
                BackColor = back,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }
    }
}
