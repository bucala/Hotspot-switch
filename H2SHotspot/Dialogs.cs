using System;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace H2SHotspot
{
    /// <summary>Message box with custom button captions (e.g. "Zrušiť" / "Napriek tomu zapnúť").</summary>
    internal sealed class ChoiceDialog : Form
    {
        private int choice = -1;

        private ChoiceDialog(string title, string message, MessageBoxIcon icon, int defaultIndex, int cancelIndex, string[] buttons)
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = title;
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Background;

            var root = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16, 16, 16, 8) };
            var picture = new PictureBox { Image = IconFor(icon).ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, 12, 0) };
            var label = new Label { Text = message, ForeColor = Theme.Text, AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 4, 0, 12) };
            root.Controls.Add(picture, 0, 0);
            root.Controls.Add(label, 1, 0);

            var buttonPanel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                WrapContents = false,
                Margin = new Padding(0)
            };
            var created = new Button[buttons.Length];
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                int index = i;
                var b = new Button { Text = buttons[i], AutoSize = true, MinimumSize = new Size(96, 30), Padding = new Padding(8, 0, 8, 0), Margin = new Padding(6, 0, 0, 0) };
                Theme.StyleButton(b);
                b.Click += (s, e) => { choice = index; DialogResult = DialogResult.OK; };
                buttonPanel.Controls.Add(b);
                created[i] = b;
            }
            root.Controls.Add(buttonPanel, 0, 1);
            root.SetColumnSpan(buttonPanel, 2);
            Controls.Add(root);

            if (defaultIndex >= 0 && defaultIndex < created.Length)
            {
                AcceptButton = created[defaultIndex];
                ActiveControl = created[defaultIndex];
            }
            if (cancelIndex >= 0 && cancelIndex < created.Length)
                CancelButton = created[cancelIndex];

            Shown += (s, e) => { Theme.ApplyDarkTitleBar(this); SoundFor(icon)?.Play(); };
        }

        /// <summary>Returns the index of the clicked button, or -1 when the dialog was closed.</summary>
        public static int Show(IWin32Window owner, string title, string message, MessageBoxIcon icon, int defaultIndex, int cancelIndex, params string[] buttons)
        {
            using (var dlg = new ChoiceDialog(title, message, icon, defaultIndex, cancelIndex, buttons))
            {
                dlg.ShowDialog(owner);
                if (dlg.choice < 0 && cancelIndex >= 0)
                    return cancelIndex;
                return dlg.choice;
            }
        }

        private static Icon IconFor(MessageBoxIcon icon)
        {
            switch (icon)
            {
                case MessageBoxIcon.Warning: return SystemIcons.Warning;
                case MessageBoxIcon.Error: return SystemIcons.Error;
                case MessageBoxIcon.Question: return SystemIcons.Question;
                default: return SystemIcons.Information;
            }
        }

        private static SystemSound SoundFor(MessageBoxIcon icon)
        {
            switch (icon)
            {
                case MessageBoxIcon.Warning: return SystemSounds.Exclamation;
                case MessageBoxIcon.Error: return SystemSounds.Hand;
                case MessageBoxIcon.Question: return SystemSounds.Question;
                default: return SystemSounds.Asterisk;
            }
        }
    }

    internal sealed class UnlockDialog : Form
    {
        private readonly TextBox txtCode;

        public string Code => txtCode.Text;

        public UnlockDialog()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Odomknúť úpravu údajov";
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Background;

            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16, 14, 16, 10) };
            root.Controls.Add(new Label { Text = "Zadajte bezpečnostný kód správcu:", ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
            txtCode = new TextBox { Width = 260, UseSystemPasswordChar = true, Margin = new Padding(0, 0, 0, 12) };
            Theme.StyleTextBox(txtCode);
            root.Controls.Add(txtCode);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            var cancel = new Button { Text = "Zrušiť", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 30), Margin = new Padding(6, 0, 0, 0) };
            var ok = new Button { Text = "Odomknúť", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 30), Margin = new Padding(6, 0, 0, 0) };
            Theme.StyleButton(cancel);
            Theme.StyleButton(ok);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            root.Controls.Add(buttons);
            Controls.Add(root);

            AcceptButton = ok;
            CancelButton = cancel;
            ActiveControl = txtCode;
            Shown += (s, e) => Theme.ApplyDarkTitleBar(this);
        }
    }
}
