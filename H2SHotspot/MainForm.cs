using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace H2SHotspot
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Green = Theme.Green;
        private static readonly Color Gray = Theme.Muted;
        private static readonly Color Orange = Theme.Orange;
        private static readonly Color Red = Theme.Red;
        private static readonly Color Accent = Theme.Accent;
        private static readonly Color StopColor = Theme.Stop;

        private readonly EventWaitHandle showEvent;
        private RegisteredWaitHandle showWait;
        private AppSettings settings;

        private GroupBox grpData;
        private GroupBox grpStatus;
        private TextBox txtSsid, txtPassword, txtLockPath;
        private Button btnShowPassword, btnBrowse, btnToggle, btnScan, btnUnlock, btnSave, btnCancelEdit;
        private Label lblSsidCaption, lblLockPathCaption, lblHotspot, lblClients, lblBand, lblNeighborhood, lblSharedCaption, lblShared, lblMessage;
        private FlowLayoutPanel editButtons;
        private readonly ToolTip toolTip = new ToolTip { AutoPopDelay = 20000 };

        private NotifyIcon tray;
        private ToolStripMenuItem miToggle;
        private IntPtr trayIconHandle = IntPtr.Zero;
        private Color? trayColor;
        private bool trayHintShown;

        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 5000 };
        private int tickCount;

        private HotspotStatus status;
        private string lastProblem;
        private bool unlocked, passwordVisible, busy, refreshing, holdsLock, exitConfirmed, lastSettledOn;
        private int failedAttempts;

        public MainForm(EventWaitHandle showEvent)
        {
            this.showEvent = showEvent;
            settings = AppSettings.Load(out string loadWarning);
            BuildUi();
            BuildTray();
            LoadFields();
            SetUnlocked(false);
            UpdateSharedVisibility();
            if (loadWarning != null)
                SetMessage(loadWarning, Orange);
            else
                SetMessage("Zisťujem stav hotspotu…", Gray);
            timer.Tick += async (s, e) => await OnTimerAsync();
        }

        #region UI construction

        private void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Hotspot switch";
            Font = new Font("Segoe UI", 9F);
            BackColor = Theme.Background;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var root = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14, 10, 14, 12)
            };

            var header = new Label
            {
                Text = "Hotspot switch",
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI Semibold", 12F),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };
            root.Controls.Add(header);

            // Hotspot credentials
            grpData = NewGroup("Údaje hotspotu");
            var data = NewGrid(3);
            txtSsid = NewTextBox(true);
            txtPassword = NewTextBox(true);
            txtPassword.UseSystemPasswordChar = true;
            btnShowPassword = NewButton("Zobraziť", OnShowPasswordClick);
            txtLockPath = NewTextBox(false);
            btnBrowse = NewButton("…", OnBrowseClick);
            lblLockPathCaption = Caption("Zdieľaný súbor:");
            toolTip.SetToolTip(txtLockPath, "Voliteľné. Napr. \\\\server\\zdielane\\H2S-hotspot.lock alebo len priečinok.\nPrázdne pole = funkcia vypnutá.");
            lblSsidCaption = Caption("SSID:");
            AddRow(data, lblSsidCaption, txtSsid, null);
            AddRow(data, Caption("Heslo:"), txtPassword, btnShowPassword);
            AddRow(data, lblLockPathCaption, txtLockPath, btnBrowse);

            editButtons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            btnCancelEdit = NewButton("Zrušiť", OnCancelEditClick);
            btnSave = NewButton("Uložiť a zamknúť", OnSaveClick);
            btnSave.Font = new Font(Font, FontStyle.Bold);
            editButtons.Controls.Add(btnCancelEdit);
            editButtons.Controls.Add(btnSave);
            int editRow = data.RowCount++;
            data.Controls.Add(editButtons, 0, editRow);
            data.SetColumnSpan(editButtons, 3);
            grpData.Controls.Add(data);
            root.Controls.Add(grpData);

            // Status
            grpStatus = NewGroup("Stav");
            var st = NewGrid(2);
            lblHotspot = Value();
            lblHotspot.Font = new Font(Font, FontStyle.Bold);
            lblClients = Value();
            lblBand = Value();
            lblNeighborhood = Value();
            SetValue(lblNeighborhood, "Nekontrolované", Gray);
            lblSharedCaption = Caption("Zdieľaný stav:");
            lblShared = Value();
            AddRow(st, Caption("Hotspot:"), lblHotspot, null);
            AddRow(st, Caption("Zariadenia:"), lblClients, null);
            AddRow(st, Caption("Pásmo:"), lblBand, null);
            AddRow(st, Caption("Okolie:"), lblNeighborhood, null);
            AddRow(st, lblSharedCaption, lblShared, null);
            grpStatus.Controls.Add(st);
            root.Controls.Add(grpStatus);

            // Actions
            btnToggle = new Button
            {
                Text = "Zapnúť hotspot",
                Dock = DockStyle.Fill,
                Height = 40,
                Font = new Font("Segoe UI Semibold", 10.5F),
                BackColor = Accent,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 10, 0, 6),
                Cursor = Cursors.Hand
            };
            btnToggle.FlatAppearance.BorderSize = 0;
            btnToggle.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Accent, 0.15f);
            btnToggle.Click += async (s, e) => await ToggleAsync();
            root.Controls.Add(btnToggle);

            var secondary = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0) };
            secondary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            secondary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            btnScan = new Button { Text = "Skontrolovať okolie", Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 0, 3, 0) };
            Theme.StyleButton(btnScan);
            btnScan.Click += async (s, e) => await ScanAsync();
            btnUnlock = new Button { Text = "Odomknúť úpravu údajov", Dock = DockStyle.Fill, Height = 32, Margin = new Padding(3, 0, 0, 0) };
            Theme.StyleButton(btnUnlock);
            btnUnlock.Click += async (s, e) => await UnlockAsync();
            secondary.Controls.Add(btnScan, 0, 0);
            secondary.Controls.Add(btnUnlock, 1, 0);
            root.Controls.Add(secondary);

            // Fixed-width, manually sized label: an auto-sized label would widen the window for long messages.
            lblMessage = new Label { AutoSize = false, Dock = DockStyle.Fill, Height = 20, ForeColor = Gray, Margin = new Padding(0, 10, 0, 0) };
            lblMessage.SizeChanged += (s, e) => FitMessageHeight();
            root.Controls.Add(lblMessage);

            Controls.Add(root);
            Theme.Apply(this);
            ResumeLayout(true);
        }

        private static GroupBox NewGroup(string text) => new GroupBox
        {
            Text = text,
            ForeColor = Theme.Muted,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 6),
            Margin = new Padding(0, 0, 0, 6)
        };

        // TableLayoutPanel sizes auto-sized TextBoxes by their text, so a long value would widen the window; pin the width.
        private static TextBox NewTextBox(bool readOnly)
        {
            var box = new TextBox { ReadOnly = readOnly, Margin = new Padding(3, 4, 3, 4) };
            Theme.StyleTextBox(box);
            int height = box.PreferredHeight;
            box.AutoSize = false;
            box.Size = new Size(220, height);
            return box;
        }

        private static TableLayoutPanel NewGrid(int columns)
        {
            var grid = new TableLayoutPanel { ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            for (int i = 0; i < columns; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return grid;
        }

        private static void AddRow(TableLayoutPanel grid, Control caption, Control value, Control extra)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(caption, 0, row);
            grid.Controls.Add(value, 1, row);
            if (extra != null)
                grid.Controls.Add(extra, 2, row);
        }

        private static Label Caption(string text) => new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Gray,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 5, 8, 5)
        };

        private static Label Value() => new Label
        {
            Text = "–",
            ForeColor = Theme.Text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            MaximumSize = new Size(240, 0),
            Margin = new Padding(3, 5, 3, 5)
        };

        private static Button NewButton(string text, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, 27), Margin = new Padding(3, 3, 0, 3), Padding = new Padding(6, 0, 6, 0) };
            Theme.StyleButton(b);
            b.Click += onClick;
            return b;
        }

        private void BuildTray()
        {
            var menu = new ContextMenuStrip { Renderer = new Theme.DarkMenuRenderer(), ForeColor = Theme.Text };
            menu.Items.Add("Otvoriť", null, (s, e) => RestoreFromTray());
            miToggle = new ToolStripMenuItem("Zapnúť hotspot", null, async (s, e) => { RestoreFromTray(); await ToggleAsync(); });
            menu.Items.Add(miToggle);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Ukončiť", null, (s, e) => { RestoreFromTray(); Close(); });

            tray = new NotifyIcon { ContextMenuStrip = menu, Text = "Hotspot switch", Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
            UpdateTrayIcon(Gray);
        }

        #endregion

        #region Form lifecycle

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Theme.ApplyDarkTitleBar(this);
            // TableLayoutPanel reserves width for the hidden "Zdieľaný súbor" caption anyway; reserve it explicitly
            // so the column layout is identical in locked and unlocked mode.
            lblSsidCaption.MinimumSize = new Size(lblLockPathCaption.PreferredWidth, 0);
            ActiveControl = btnToggle;
            FitMessageHeight();
            showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (state, timedOut) =>
            {
                try { BeginInvoke((Action)RestoreFromTray); } catch (Exception) { }
            }, null, Timeout.Infinite, false);

            await RefreshStatusAsync();
            if (lblMessage.Text == "Zisťujem stav hotspotu…")
                SetMessage(status?.Available == true ? "Pripravené." : status?.Problem ?? "", status?.Available == true ? Gray : Red);
            await RefreshSharedAsync(initial: true);
            timer.Start();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
                if (!trayHintShown)
                {
                    trayHintShown = true;
                    tray.ShowBalloonTip(3000, "Hotspot switch", "Aplikácia beží ďalej v systémovej lište (vedľa hodín).", ToolTipIcon.Info);
                }
            }
        }

        private void RestoreFromTray()
        {
            if (IsDisposed)
                return;
            Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exitConfirmed && (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.None))
            {
                if (busy)
                {
                    e.Cancel = true;
                    return;
                }
                if (status != null && status.IsOn)
                {
                    string text = "Hotspot je stále zapnutý.\n\nAk ho ponecháte zapnutý, tlačiareň zostane pripojená aj po zatvorení aplikácie.";
                    if (settings.HasSharedLock && holdsLock)
                        text += " Záznam v zdieľanom stave zostane na vaše meno.";
                    int choice = ChoiceDialog.Show(this, "Ukončiť aplikáciu", text, MessageBoxIcon.Question, 0, 2,
                        "Vypnúť a ukončiť", "Ponechať zapnutý", "Zrušiť");
                    if (choice == 2 || choice < 0)
                    {
                        e.Cancel = true;
                        return;
                    }
                    if (choice == 0)
                    {
                        e.Cancel = true;
                        _ = StopAndExitAsync();
                        return;
                    }
                }
            }
            base.OnFormClosing(e);
        }

        private async Task StopAndExitAsync()
        {
            bool ok = await TurnOffAsync();
            if (!ok)
            {
                int choice = ChoiceDialog.Show(this, "Ukončiť aplikáciu", "Hotspot sa nepodarilo vypnúť. Chcete aplikáciu aj tak ukončiť?",
                    MessageBoxIcon.Warning, 1, 1, "Ukončiť", "Zostať");
                if (choice != 0)
                    return;
            }
            exitConfirmed = true;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            showWait?.Unregister(null);
            tray.Visible = false;
            tray.Dispose();
            if (trayIconHandle != IntPtr.Zero)
                IconFactory.DestroyIcon(trayIconHandle);
            base.OnFormClosed(e);
        }

        #endregion

        #region Hotspot actions

        private async Task ToggleAsync()
        {
            if (busy || unlocked)
                return;
            if (status != null && status.IsOn)
                await TurnOffAsync();
            else
                await TurnOnAsync();
        }

        private async Task TurnOnAsync()
        {
            string invalid = AppSettings.ValidateSsid(settings.Ssid) ?? AppSettings.ValidatePassword(settings.Password);
            if (invalid != null)
            {
                ShowError("Uložené údaje hotspotu sú neplatné: " + invalid + " Opravte ich cez „Odomknúť úpravu údajov“.");
                return;
            }

            SetBusy(true, "Kontrolujem Wi-Fi siete v okolí…");
            try
            {
                var scan = await WifiScanner.ScanAsync(settings.Ssid);
                ShowScan(scan, false);
                if (scan.State == NeighborhoodState.Conflict)
                {
                    int choice = ChoiceDialog.Show(this, "Rovnaký hotspot v okolí",
                        "Hotspot s týmto SSID je už aktívny v okolí – tlačiareň môže používať niekto iný.\n\n" + scan.Message +
                        "\n\nAk ho zapnete aj vy, tlačiareň sa môže pripojiť k inému počítaču alebo stratiť spojenie.",
                        MessageBoxIcon.Warning, 0, 0, "Zrušiť", "Napriek tomu zapnúť");
                    if (choice != 1)
                    {
                        SetMessage("Zapnutie hotspotu bolo zrušené – v okolí vysiela rovnaké SSID.", Orange);
                        return;
                    }
                }
                else if (scan.State == NeighborhoodState.Error)
                {
                    int choice = ChoiceDialog.Show(this, "Kontrola okolia zlyhala",
                        "Okolie sa nepodarilo skontrolovať:\n\n" + scan.Message +
                        "\n\nNie je možné overiť, či rovnaký hotspot už nevysiela niekto iný.",
                        MessageBoxIcon.Warning, 0, 0, "Zrušiť", "Napriek tomu zapnúť");
                    if (choice != 1)
                    {
                        SetMessage("Zapnutie hotspotu bolo zrušené.", Gray);
                        return;
                    }
                }

                if (settings.HasSharedLock)
                {
                    SetMessage("Kontrolujem zdieľaný stav…", Gray);
                    var info = await SharedLock.ReadAsync(settings.SharedLockPath);
                    ShowShared(info);
                    if (info.Error == null && info.Exists && !info.IsMine)
                    {
                        int choice = ChoiceDialog.Show(this, "Tlačiareň je obsadená",
                            "Podľa zdieľaného stavu hotspot pre tlačiareň práve používa:\n\n" + info.Content,
                            MessageBoxIcon.Warning, 0, 0, "Zrušiť", "Napriek tomu zapnúť");
                        if (choice != 1)
                        {
                            SetMessage("Zapnutie hotspotu bolo zrušené – tlačiareň používa niekto iný.", Orange);
                            return;
                        }
                    }
                }

                SetMessage("Zapínam hotspot…", Gray);
                var result = await HotspotService.StartAsync(settings.Ssid, settings.Password);
                if (!result.Success)
                {
                    ShowError(result.Message);
                    return;
                }

                string message = result.Message;
                if (settings.HasSharedLock)
                {
                    var info = await SharedLock.AcquireAsync(settings.SharedLockPath);
                    ShowShared(info);
                    if (info.Error != null)
                        result.Notes.Add("Zdieľaný stav sa nepodarilo zapísať: " + info.Error);
                    else
                        holdsLock = true;
                }
                if (result.Notes.Count > 0)
                    SetMessage(message + Environment.NewLine + string.Join(Environment.NewLine, result.Notes), Orange);
                else
                    SetMessage(message + " Tlačiareň sa môže pripojiť k sieti „" + settings.Ssid + "“.", Green);
            }
            finally
            {
                await RefreshStatusAsync();
                SetBusy(false);
            }
        }

        private async Task<bool> TurnOffAsync()
        {
            SetBusy(true, "Vypínam hotspot…");
            try
            {
                var result = await HotspotService.StopAsync();
                if (!result.Success)
                {
                    ShowError(result.Message);
                    return false;
                }
                string message = result.Message;
                if (settings.HasSharedLock)
                {
                    var info = await SharedLock.ReleaseAsync(settings.SharedLockPath);
                    ShowShared(info);
                    if (info.Error != null)
                        message += " Zdieľaný stav sa nepodarilo aktualizovať: " + info.Error;
                }
                holdsLock = false;
                SetMessage(message, Gray);
                return true;
            }
            finally
            {
                await RefreshStatusAsync();
                SetBusy(false);
            }
        }

        private async Task ScanAsync()
        {
            if (busy)
                return;
            SetBusy(true, "Skenujem Wi-Fi siete v okolí…");
            try
            {
                var scan = await WifiScanner.ScanAsync(settings.Ssid);
                ShowScan(scan, true);
            }
            finally
            {
                SetBusy(false);
            }
        }

        #endregion

        #region Unlock / edit

        private async Task UnlockAsync()
        {
            if (busy || unlocked)
                return;
            string code;
            using (var dlg = new UnlockDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;
                code = dlg.Code;
            }

            SetBusy(true, "Overujem kód…");
            bool ok;
            try
            {
                string hash = settings.UnlockCodeHash;
                ok = await Task.Run(() => CodeProtector.Verify(code, hash));
                if (!ok)
                {
                    failedAttempts++;
                    // Growing delay slows down guessing.
                    await Task.Delay(Math.Min(failedAttempts, 5) * 1000);
                }
            }
            finally
            {
                SetBusy(false);
            }

            if (!ok)
            {
                SetMessage("Nesprávny kód – údaje zostávajú zamknuté.", Red);
                MessageBox.Show(this, "Zadaný kód nie je správny. Údaje hotspotu zostávajú zamknuté.", "Nesprávny kód",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            failedAttempts = 0;
            SetUnlocked(true);
            SetMessage("Úprava je odomknutá. Po zmene údajov kliknite na „Uložiť a zamknúť“.", Theme.Text);
        }

        private async void OnSaveClick(object sender, EventArgs e)
        {
            string ssid = txtSsid.Text;
            string password = txtPassword.Text;
            string lockPath = txtLockPath.Text.Trim();

            string invalid = AppSettings.ValidateSsid(ssid) ?? AppSettings.ValidatePassword(password) ?? AppSettings.ValidateLockPath(lockPath);
            if (invalid != null)
            {
                MessageBox.Show(this, invalid, "Neplatné údaje", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool credentialsChanged = ssid != settings.Ssid || password != settings.Password;
            string oldLockPath = settings.SharedLockPath ?? "";
            bool lockPathChanged = !string.Equals(lockPath, oldLockPath, StringComparison.OrdinalIgnoreCase);
            string oldSsid = settings.Ssid, oldPassword = settings.Password;

            settings.Ssid = ssid;
            settings.Password = password;
            settings.SharedLockPath = lockPath;
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                settings.Ssid = oldSsid;
                settings.Password = oldPassword;
                settings.SharedLockPath = oldLockPath;
                ShowError("Nastavenia sa nepodarilo uložiť: " + ex.Message);
                return;
            }

            SetUnlocked(false);
            LoadFields();
            UpdateSharedVisibility();
            SetMessage("Údaje boli uložené a opäť uzamknuté.", Green);

            if (lockPathChanged)
            {
                if (settings.HasSharedLock)
                    SetValue(lblShared, "Zisťujem…", Gray);
                if (holdsLock && oldLockPath.Length > 0)
                    await SharedLock.ReleaseAsync(oldLockPath);
                holdsLock = false;
                if (settings.HasSharedLock && status != null && status.IsOn)
                {
                    var info = await SharedLock.AcquireAsync(settings.SharedLockPath);
                    holdsLock = info.Error == null;
                    ShowShared(info);
                }
                else
                {
                    await RefreshSharedAsync(false);
                }
            }

            if (credentialsChanged && status != null && status.IsOn)
            {
                int choice = ChoiceDialog.Show(this, "Reštartovať hotspot?",
                    "Hotspot je zapnutý so starými údajmi. Nové SSID a heslo sa použijú až po reštarte hotspotu " +
                    "(tlačiareň sa na chvíľu odpojí a musí mať nastavené nové údaje).",
                    MessageBoxIcon.Question, 0, 1, "Reštartovať teraz", "Neskôr");
                if (choice == 0)
                    await TurnOnAsync();
            }
        }

        private void OnCancelEditClick(object sender, EventArgs e)
        {
            LoadFields();
            SetUnlocked(false);
            SetMessage("Úpravy boli zrušené, údaje sú opäť zamknuté.", Gray);
        }

        private void OnShowPasswordClick(object sender, EventArgs e)
        {
            passwordVisible = !passwordVisible;
            txtPassword.UseSystemPasswordChar = !passwordVisible;
            btnShowPassword.Text = passwordVisible ? "Skryť" : "Zobraziť";
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog
            {
                Title = "Zdieľaný stavový súbor",
                FileName = SharedLock.DefaultFileName,
                Filter = "Stavový súbor (*.lock)|*.lock|Všetky súbory (*.*)|*.*",
                OverwritePrompt = false,
                CheckPathExists = true
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    txtLockPath.Text = dlg.FileName;
            }
        }

        private void LoadFields()
        {
            txtSsid.Text = settings.Ssid;
            txtPassword.Text = settings.Password;
            txtLockPath.Text = settings.SharedLockPath ?? "";
        }

        private void SetUnlocked(bool value)
        {
            unlocked = value;
            txtSsid.ReadOnly = !value;
            txtPassword.ReadOnly = !value;
            txtSsid.BackColor = value ? Theme.Selection : Theme.InputBack;
            txtPassword.BackColor = value ? Theme.Selection : Theme.InputBack;
            lblLockPathCaption.Visible = value;
            txtLockPath.Visible = value;
            btnBrowse.Visible = value;
            editButtons.Visible = value;
            grpData.Text = value ? "Údaje hotspotu – úprava odomknutá" : "Údaje hotspotu (zamknuté)";
            btnUnlock.Text = value ? "Úprava odomknutá" : "Odomknúť úpravu údajov";
            if (value)
            {
                AcceptButton = btnSave;
                txtSsid.Focus();
            }
            else
            {
                AcceptButton = null;
            }
            UpdateButtons();
        }

        #endregion

        #region Status refresh and display

        private async Task OnTimerAsync()
        {
            if (busy)
                return;
            tickCount++;
            await RefreshStatusAsync();
            if (tickCount % 6 == 0)
                await RefreshSharedAsync(false);
        }

        private async Task RefreshStatusAsync()
        {
            if (refreshing)
                return;
            refreshing = true;
            try
            {
                status = await HotspotService.GetStatusAsync();
                ApplyStatus();

                // Compare against the last settled state: Windows reports InTransition between On and Off.
                bool wasOn = lastSettledOn;
                if (!status.InTransition)
                    lastSettledOn = status.IsOn;

                if (wasOn && !status.IsOn && !status.InTransition && !busy)
                {
                    if (holdsLock && settings.HasSharedLock)
                        ShowShared(await SharedLock.ReleaseAsync(settings.SharedLockPath));
                    holdsLock = false;
                    if (status.Available)
                    {
                        SetMessage("Hotspot bol vypnutý mimo aplikácie (v Nastaveniach alebo automaticky, keď nebolo pripojené žiadne zariadenie).", Orange);
                        if (!Visible)
                            tray.ShowBalloonTip(5000, "Hotspot switch", "Hotspot bol vypnutý.", ToolTipIcon.Warning);
                    }
                }

                if (!status.Available && status.Problem != lastProblem && !busy)
                    SetMessage(status.Problem, Red);
                lastProblem = status.Available ? null : status.Problem;
            }
            finally
            {
                refreshing = false;
            }
        }

        private async Task RefreshSharedAsync(bool initial)
        {
            if (!settings.HasSharedLock)
            {
                holdsLock = false;
                return;
            }
            var info = await SharedLock.ReadAsync(settings.SharedLockPath);
            if (initial && info.Error == null && info.Exists && info.IsMine)
            {
                if (status != null && status.IsOn)
                    holdsLock = true;
                else
                    info = await SharedLock.ReleaseAsync(settings.SharedLockPath); // stale record from a previous session
            }
            ShowShared(info);
        }

        private void ApplyStatus()
        {
            if (status == null)
                return;

            Color trayState;
            if (!status.Available)
            {
                SetValue(lblHotspot, "● Nedostupný", Red);
                trayState = Red;
            }
            else if (status.InTransition)
            {
                SetValue(lblHotspot, "● Prepína sa…", Orange);
                trayState = Orange;
            }
            else if (status.IsOn)
            {
                bool otherSsid = !string.Equals(status.CurrentSsid, settings.Ssid, StringComparison.Ordinal);
                SetValue(lblHotspot, otherSsid ? $"● Zapnutý (iné SSID: {status.CurrentSsid})" : "● Zapnutý", otherSsid ? Orange : Green);
                trayState = Green;
            }
            else
            {
                SetValue(lblHotspot, "● Vypnutý", Gray);
                trayState = Gray;
            }
            toolTip.SetToolTip(lblHotspot, status.Available ? null : status.Problem);

            SetValue(lblClients, status.IsOn ? $"{status.ClientCount} z {status.MaxClientCount} pripojených" : "–", Theme.Text);
            if (status.Available)
                SetValue(lblBand, status.BandText, status.BandIs24 || status.BandText == "nedá sa zistiť" ? Theme.Text : Orange);
            else
                SetValue(lblBand, "–", Theme.Text);
            toolTip.SetToolTip(lblBand, status.BandIs24 ? null : "Tlačiareň H2S podporuje iba 2,4 GHz. Pri zapnutí sa aplikácia pokúsi pásmo nastaviť.");

            btnToggle.Text = status.IsOn ? "Vypnúť hotspot" : "Zapnúť hotspot";
            miToggle.Text = btnToggle.Text;

            UpdateTrayIcon(trayState);
            string trayText = "Hotspot switch: " + (status.IsOn ? $"zapnutý ({status.ClientCount} zar.)" : status.Available ? "vypnutý" : "nedostupný");
            tray.Text = trayText.Length > 63 ? trayText.Substring(0, 63) : trayText;
            UpdateButtons();
        }

        private void ShowScan(ScanResult scan, bool reportInMessage)
        {
            switch (scan.State)
            {
                case NeighborhoodState.Free:
                    SetValue(lblNeighborhood, $"Voľné ({scan.Time:HH:mm})", Green);
                    toolTip.SetToolTip(lblNeighborhood, scan.Message);
                    if (reportInMessage)
                        SetMessage(scan.Message, Green);
                    break;
                case NeighborhoodState.Conflict:
                    SetValue(lblNeighborhood, $"Zistený rovnaký SSID v okolí ({scan.Time:HH:mm})", Red);
                    toolTip.SetToolTip(lblNeighborhood, scan.Message);
                    if (reportInMessage)
                        SetMessage(scan.Message + " Tlačiareň môže používať niekto iný.", Red);
                    break;
                default:
                    SetValue(lblNeighborhood, $"Chyba ({scan.Time:HH:mm})", Red);
                    toolTip.SetToolTip(lblNeighborhood, scan.Message);
                    if (reportInMessage)
                        SetMessage(scan.Message, Red);
                    break;
            }
        }

        private void ShowShared(SharedLockInfo info)
        {
            if (!settings.HasSharedLock)
                return;
            if (info.Error != null)
            {
                SetValue(lblShared, "Nedostupný – " + info.Error, Red);
            }
            else if (!info.Exists)
            {
                SetValue(lblShared, "Voľné", Green);
            }
            else if (info.IsMine)
            {
                int bar = info.Content.IndexOf('|');
                SetValue(lblShared, "Používate vy" + (bar >= 0 ? " (od " + info.Content.Substring(bar + 1).Trim() + ")" : ""), Green);
            }
            else
            {
                SetValue(lblShared, "Obsadené: " + info.Content, Orange);
            }
        }

        private void UpdateSharedVisibility()
        {
            bool visible = settings.HasSharedLock;
            lblSharedCaption.Visible = visible;
            lblShared.Visible = visible;
            if (visible && lblShared.Text == "–")
                SetValue(lblShared, "Zisťujem…", Gray);
        }

        private void UpdateButtons()
        {
            if (btnToggle == null)
                return;
            btnToggle.Enabled = !busy && !unlocked && (status == null || status.Available || status.IsOn);
            btnToggle.BackColor = !btnToggle.Enabled ? Theme.ButtonBack : status != null && status.IsOn ? StopColor : Accent;
            btnToggle.ForeColor = !btnToggle.Enabled ? Theme.Muted : Color.White;
            btnScan.Enabled = !busy;
            btnUnlock.Enabled = !busy && !unlocked;
            btnSave.Enabled = !busy;
            btnCancelEdit.Enabled = !busy;
            if (miToggle != null)
                miToggle.Enabled = btnToggle.Enabled;
            toolTip.SetToolTip(btnToggle, unlocked ? "Najprv uložte alebo zrušte úpravu údajov." : null);
        }

        private void SetBusy(bool value, string message = null)
        {
            busy = value;
            UseWaitCursor = value;
            if (message != null)
                SetMessage(message, Gray);
            UpdateButtons();
        }

        private void SetMessage(string text, Color color)
        {
            lblMessage.Text = text;
            lblMessage.ForeColor = color;
            FitMessageHeight();
        }

        private void FitMessageHeight()
        {
            if (lblMessage.Width < 50)
                return;
            var size = TextRenderer.MeasureText(lblMessage.Text.Length > 0 ? lblMessage.Text : " ", lblMessage.Font,
                new Size(lblMessage.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int height = size.Height + 2;
            if (lblMessage.Height != height)
                lblMessage.Height = height;
        }

        private void ShowError(string text)
        {
            SetMessage(text, Red);
            MessageBox.Show(this, text, "Hotspot switch", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static void SetValue(Label label, string text, Color color)
        {
            label.Text = text;
            label.ForeColor = color;
        }

        private void UpdateTrayIcon(Color color)
        {
            if (trayColor == color)
                return;
            trayColor = color;
            IntPtr old = trayIconHandle;
            tray.Icon = IconFactory.CreateIcon(SystemInformation.SmallIconSize.Width, color, out trayIconHandle);
            if (old != IntPtr.Zero)
                IconFactory.DestroyIcon(old);
        }

        #endregion
    }
}
