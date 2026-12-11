#if WINDOWS_GUI
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Gui;

/// <summary>
/// Main native Windows Desktop & System Tray window with live 8-language switching.
/// </summary>
public sealed class MainForm : Form
{
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayMenuOpen;
    private readonly ToolStripMenuItem _trayMenuNew;
    private readonly ToolStripMenuItem _trayMenuRescan;
    private readonly ToolStripMenuItem _trayMenuExit;
    private readonly FileSystemWatcher _watcher;
    private readonly Panel _scrollHost;
    private readonly RoundedPanel _legendBar;
    private readonly Label _lblHeaderActive;
    private readonly Label _lblHeaderSub;
    private readonly Label _lblHeaderBadge;
    private readonly PillButton _btnNewProj;
    private readonly PillButton _btnScan;
    private readonly CheckBox _chkStartup;
    private readonly CheckBox _chkPopupApproval;
    private readonly PillButton _btnCleanTraps;
    private readonly PillButton _btnGuide;
    private readonly PillButton _btnAudit;
    private readonly ComboBox _cmbLang;

    private WorkspaceScanResult? _lastScan;
    private bool _allowRealExit;
    private bool _shownTrayHint;
    private bool _handlingApproval;
    private bool _suppressLangEvent;
    private System.Windows.Forms.Timer? _debounceTimer;
    private readonly System.Windows.Forms.Timer _approvalTimer;

    public MainForm(bool startMinimizedToTray = false)
    {
        I18n.ReloadFromRegistry();

        Text = I18n.T("app_title");
        Icon = GraphicsHelpers.LoadEmbeddedAppIcon();
        Size = new Size(900, 650);
        MinimumSize = new Size(800, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiPalette.WindowBg;
        Font = new Font("Segoe UI", 9.5f);
        DoubleBuffered = true;

        // --- 1. TOP DARK NAVY BANNER ---
        var headerCard = new RoundedPanel
        {
            Location = new Point(18, 14),
            Size = new Size(848, 86),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            FillColor = UiPalette.HeaderDark,
            BorderColor = Color.FromArgb(30, 41, 59),
            CornerRadius = 12
        };

        var picLogo = new PictureBox
        {
            Location = new Point(16, 15),
            Size = new Size(54, 54),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Image = GraphicsHelpers.LoadEmbeddedLogoPng()
        };

        _lblHeaderActive = new Label
        {
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = UiPalette.CyanAccent,
            BackColor = Color.Transparent,
            Location = new Point(82, 15),
            AutoSize = true
        };

        _lblHeaderBadge = new Label
        {
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = UiPalette.OrangeBadge,
            Location = new Point(328, 19),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2)
        };

        _lblHeaderSub = new Label
        {
            Font = new Font("Segoe UI", 9f),
            ForeColor = Color.FromArgb(186, 198, 216),
            BackColor = Color.Transparent,
            Location = new Point(83, 48),
            Size = new Size(455, 22),
            AutoEllipsis = true
        };

        _btnNewProj = new PillButton
        {
            Size = new Size(148, 40),
            Location = new Point(536, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.GreenBtn,
            HoverColor = Color.FromArgb(21, 128, 61)
        };
        _btnNewProj.Click += (_, _) => OpenNewProjectWizard();

        _btnScan = new PillButton
        {
            Size = new Size(146, 40),
            Location = new Point(690, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.BlueBtn,
            HoverColor = Color.FromArgb(29, 78, 216)
        };
        _btnScan.Click += (_, _) => ReloadProjects();

        headerCard.Controls.AddRange(new Control[] { picLogo, _lblHeaderActive, _lblHeaderBadge, _lblHeaderSub, _btnNewProj, _btnScan });

        // --- 2. LEGEND BAR + LIVE LANGUAGE SELECTOR ---
        _legendBar = new RoundedPanel
        {
            Location = new Point(18, 110),
            Size = new Size(848, 44),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            FillColor = Color.White,
            BorderColor = Color.FromArgb(226, 232, 240),
            CornerRadius = 9
        };

        _cmbLang = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = new Font("Segoe UI Semibold", 9f),
            Size = new Size(126, 26),
            Location = new Point(710, 9),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        PopulateLanguageCombo();
        _cmbLang.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressLangEvent) return;
            if (_cmbLang.SelectedItem is LangComboItem item)
            {
                I18n.SetLanguage(item.Option.Code, persist: true);
                ApplyLocalization();
                ReloadProjects();
            }
        };

        // --- 3. SCROLLABLE PROJECT ROWS HOST ---
        _scrollHost = new Panel
        {
            Location = new Point(18, 164),
            Size = new Size(848, 378),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AutoScroll = true,
            BackColor = UiPalette.WindowBg
        };
        _scrollHost.SizeChanged += (_, _) => LayoutRowCardsWidth();

        // --- 4. BOTTOM SETTINGS BAR ---
        var bottomBar = new RoundedPanel
        {
            Location = new Point(18, 552),
            Size = new Size(848, 48),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            FillColor = Color.White,
            BorderColor = Color.FromArgb(226, 232, 240),
            CornerRadius = 9
        };

        var reg = RegistryService.Load();
        _chkStartup = new CheckBox
        {
            Font = new Font("Segoe UI Semibold", 9f),
            BackColor = Color.White,
            Location = new Point(16, 13),
            AutoSize = true,
            Checked = WindowsStartupHelper.IsStartupEnabled()
        };
        _chkStartup.CheckedChanged += (_, _) => WindowsStartupHelper.SetStartupEnabled(_chkStartup.Checked);

        _chkPopupApproval = new CheckBox
        {
            Font = new Font("Segoe UI", 9f),
            BackColor = Color.White,
            Location = new Point(225, 13),
            AutoSize = true,
            Checked = reg.GlobalRequireApproval
        };
        _chkPopupApproval.CheckedChanged += (_, _) =>
        {
            var store = RegistryService.Load();
            store.GlobalRequireApproval = _chkPopupApproval.Checked;
            RegistryService.Save(store);
        };

        _btnCleanTraps = new PillButton
        {
            Size = new Size(116, 32),
            Location = new Point(496, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.CardAmberBg,
            HoverColor = Color.FromArgb(254, 215, 170),
            ForeColor = UiPalette.CardAmberText,
            BorderStrokeColor = UiPalette.CardAmberBorder,
            Visible = false
        };
        _btnCleanTraps.Click += (_, _) => CleanOrphanTraps();

        _btnGuide = new PillButton
        {
            Size = new Size(106, 32),
            Location = new Point(618, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = Color.FromArgb(241, 245, 249),
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        _btnGuide.Click += (_, _) => InfoDialogs.ShowJsonGuideDialog(this);

        _btnAudit = new PillButton
        {
            Size = new Size(108, 32),
            Location = new Point(730, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = Color.FromArgb(241, 245, 249),
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        _btnAudit.Click += (_, _) => InfoDialogs.ShowAuditDialog(this);

        bottomBar.Controls.AddRange(new Control[] { _chkStartup, _chkPopupApproval, _btnCleanTraps, _btnGuide, _btnAudit });

        Controls.AddRange(new Control[] { headerCard, _legendBar, _scrollHost, bottomBar });

        // --- SYSTEM TRAY ---
        var trayMenu = new ContextMenuStrip();
        _trayMenuOpen = new ToolStripMenuItem("", null, (_, _) => RestoreFromTray());
        _trayMenuNew = new ToolStripMenuItem("", null, (_, _) => { RestoreFromTray(); OpenNewProjectWizard(); });
        _trayMenuRescan = new ToolStripMenuItem("", null, (_, _) => ReloadProjects());
        _trayMenuExit = new ToolStripMenuItem("", null, (_, _) => { _allowRealExit = true; _trayIcon.Visible = false; Application.Exit(); });
        trayMenu.Items.AddRange(new ToolStripItem[] { _trayMenuOpen, _trayMenuNew, _trayMenuRescan, new ToolStripSeparator(), _trayMenuExit });

        _trayIcon = new NotifyIcon
        {
            Icon = Icon,
            Text = "FireGate™",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        // --- LIVE FILE WATCHER ---
        var dataDir = PathUtils.EnsureDataDir();
        _watcher = new FileSystemWatcher(dataDir, "*.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnExternalDataChanged;
        _watcher.Created += OnExternalDataChanged;

        // --- HEARTBEAT & IPC DEPLOY APPROVAL QUEUE ---
        WriteHeartbeat();
        _approvalTimer = new System.Windows.Forms.Timer { Interval = 350 };
        _approvalTimer.Tick += (_, _) => PollDeployApprovals();
        _approvalTimer.Start();

        ApplyLocalization();
        ReloadProjects();

        if (startMinimizedToTray)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Load += (_, _) => Hide();
        }
    }

    private sealed record LangComboItem(LanguageOption Option)
    {
        public override string ToString() => $"{Option.DisplayName} ({Option.Code.ToUpperInvariant()})";
    }

    private void PopulateLanguageCombo()
    {
        _suppressLangEvent = true;
        _cmbLang.Items.Clear();
        var langs = I18n.GetAvailableLanguages();
        var cur = I18n.CurrentLanguage;
        var selIdx = 0;
        for (var i = 0; i < langs.Count; i++)
        {
            _cmbLang.Items.Add(new LangComboItem(langs[i]));
            if (string.Equals(langs[i].Code, cur, StringComparison.OrdinalIgnoreCase))
                selIdx = i;
        }
        if (_cmbLang.Items.Count > 0) _cmbLang.SelectedIndex = selIdx;
        _suppressLangEvent = false;
    }

    private void ApplyLocalization()
    {
        Text = I18n.T("app_title");
        _lblHeaderActive.Text = I18n.T("shield_active");
        _lblHeaderBadge.Location = new Point(_lblHeaderActive.Right + 12, 19);
        _lblHeaderSub.Text = I18n.T("header_sub");
        _btnNewProj.Text = I18n.T("btn_new_project");
        _btnScan.Text = I18n.T("btn_scan");

        _chkStartup.Text = I18n.T("chk_startup");
        _chkPopupApproval.Location = new Point(_chkStartup.Right + 16, 13);
        _chkPopupApproval.Text = I18n.T("chk_popup");

        _btnGuide.Text = I18n.T("btn_guide");
        _btnAudit.Text = I18n.T("btn_audit");

        _trayMenuOpen.Text = I18n.T("tray_open");
        _trayMenuNew.Text = I18n.T("tray_new");
        _trayMenuRescan.Text = I18n.T("tray_rescan");
        _trayMenuExit.Text = I18n.T("tray_exit");

        // Rebuild Legend Pills + keep Language ComboBox on the right
        _legendBar.SuspendLayout();
        _legendBar.Controls.Clear();

        var lblLegTitle = new Label
        {
            Text = I18n.T("legend_title"),
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = UiPalette.TextPrimary,
            BackColor = Color.White,
            Location = new Point(14, 12),
            AutoSize = true
        };
        _legendBar.Controls.Add(lblLegTitle);

        var x = lblLegTitle.PreferredWidth + 24;
        var p1 = BuildLegendBadge(I18n.T("legend_white"), Color.White, UiPalette.CardWhiteBorder, UiPalette.TextPrimary, new Point(x, 9));
        x += p1.Width + 8;
        var p2 = BuildLegendBadge(I18n.T("legend_green"), UiPalette.CardGreenBg, UiPalette.CardGreenBorder, UiPalette.CardGreenText, new Point(x, 9));
        x += p2.Width + 8;
        var p3 = BuildLegendBadge(I18n.T("legend_amber"), UiPalette.CardAmberBg, UiPalette.CardAmberBorder, UiPalette.CardAmberText, new Point(x, 9));

        _cmbLang.Location = new Point(_legendBar.Width - _cmbLang.Width - 12, 9);
        _legendBar.Controls.AddRange(new Control[] { p1, p2, p3, _cmbLang });
        _legendBar.ResumeLayout(performLayout: true);
    }

    private void OnExternalDataChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() =>
        {
            _debounceTimer ??= new System.Windows.Forms.Timer { Interval = 350 };
            _debounceTimer.Stop();
            _debounceTimer.Tick -= DebounceTick;
            _debounceTimer.Tick += DebounceTick;
            _debounceTimer.Start();
        });
    }

    private void DebounceTick(object? sender, EventArgs e)
    {
        _debounceTimer?.Stop();
        I18n.ReloadFromRegistry();
        PopulateLanguageCombo();
        ApplyLocalization();
        ReloadProjects();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowRealExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            if (!_shownTrayHint)
            {
                _shownTrayHint = true;
                _trayIcon.ShowBalloonTip(2500, I18n.T("tray_balloon_title"), I18n.T("tray_balloon_body"), ToolTipIcon.Info);
            }
            return;
        }
        _approvalTimer.Stop();
        _approvalTimer.Dispose();
        try { File.Delete(NativeConfirmation.GetGuiHeartbeatPath()); } catch { }
        _watcher.Dispose();
        _trayIcon.Dispose();
        base.OnFormClosing(e);
    }

    private static void WriteHeartbeat()
    {
        try
        {
            var hb = NativeConfirmation.GetGuiHeartbeatPath();
            var dir = Path.GetDirectoryName(hb)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(hb, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(), Encoding.UTF8);
        }
        catch { }
    }

    private void PollDeployApprovals()
    {
        WriteHeartbeat();
        if (_handlingApproval) return;

        try
        {
            var dir = NativeConfirmation.GetApprovalsDir();
            var files = Directory.GetFiles(dir, "req-*.json");
            if (files.Length == 0) return;

            _handlingApproval = true;
            foreach (var reqFile in files.OrderBy(f => f))
            {
                try
                {
                    var raw = File.ReadAllText(reqFile, Encoding.UTF8);
                    var req = JsonSerializer.Deserialize<ApprovalIpcRequest>(raw, JsonDefaults.Options);
                    File.Delete(reqFile);
                    if (req is null) continue;

                    var approved = InfoDialogs.ShowDeployApprovalDialog(req);
                    var respTmp = Path.Combine(dir, $"resp-{req.Id}.tmp");
                    var respFile = Path.Combine(dir, $"resp-{req.Id}.json");
                    var respJson = JsonSerializer.Serialize(new ApprovalIpcResponse { Id = req.Id, Approved = approved }, JsonDefaults.Options);
                    File.WriteAllText(respTmp, respJson, Encoding.UTF8);
                    File.Move(respTmp, respFile, overwrite: true);
                }
                catch { }
            }
            ReloadProjects();
        }
        catch { }
        finally
        {
            _handlingApproval = false;
        }
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OpenNewProjectWizard()
    {
        using var dlg = new NewProjectDialog();
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.CreatedDirectory is not null)
        {
            ReloadProjects();
            var createdItem = _lastScan?.Projects.FirstOrDefault(p => PathUtils.NormalizeKey(p.Directory) == PathUtils.NormalizeKey(dlg.CreatedDirectory));
            if (createdItem is not null)
                OpenProjectWizard(createdItem);
        }
    }

    private void OpenProjectWizard(ScannedProjectItem item, string? droppedJsonPath = null)
    {
        using var wiz = new ProjectWizardDialog(item, droppedJsonPath);
        if (wiz.ShowDialog(this) == DialogResult.OK && wiz.Changed)
            ReloadProjects();
    }

    private void CleanOrphanTraps()
    {
        if (_lastScan is null || _lastScan.OrphanTraps.Count == 0) return;
        var list = string.Join("\n", _lastScan.OrphanTraps.Select(t => $"• {t.RawDirectory} -> {t.ProjectId}"));
        if (MessageBox.Show(this, list, "FireGate", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            foreach (var t in _lastScan.OrphanTraps)
                FirebaseInspector.RemoveOrphanActiveProject(t.RawDirectory);
            ReloadProjects();
        }
    }

    public void ReloadProjects()
    {
        _lastScan = ProjectScanner.Scan();

        var protectedCount = _lastScan.Projects.Count(p => p.Report.Passed);
        var totalCount = _lastScan.Projects.Count;
        _lblHeaderBadge.Text = I18n.Tf("badge_protected", protectedCount, totalCount);
        _lblHeaderBadge.BackColor = protectedCount > 0 ? UiPalette.GreenBtn : UiPalette.OrangeBadge;
        _lblHeaderBadge.Location = new Point(_lblHeaderActive.Right + 12, 19);

        _btnCleanTraps.Visible = _lastScan.OrphanTraps.Count > 0;
        if (_lastScan.OrphanTraps.Count > 0)
            _btnCleanTraps.Text = I18n.Tf("btn_traps", _lastScan.OrphanTraps.Count);

        _scrollHost.SuspendLayout();
        _scrollHost.Controls.Clear();

        var ordered = _lastScan.Projects
            .OrderBy(p => p.Report.Profile?.Mode == "quarantined" ? 2 : p.Report.Passed ? 0 : 1)
            .ThenBy(p => Path.GetFileName(p.Directory), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var y = 2;
        foreach (var item in ordered)
        {
            var card = BuildProjectRowCard(item);
            card.Location = new Point(0, y);
            card.Width = Math.Max(680, _scrollHost.ClientSize.Width - 6);
            _scrollHost.Controls.Add(card);
            y += card.Height + 10;
        }

        _scrollHost.ResumeLayout(performLayout: true);
    }

    private void LayoutRowCardsWidth()
    {
        var targetW = Math.Max(680, _scrollHost.ClientSize.Width - 6);
        foreach (Control c in _scrollHost.Controls)
            c.Width = targetW;
    }

    private RoundedPanel BuildProjectRowCard(ScannedProjectItem item)
    {
        var r = item.Report;
        var p = r.Profile;
        var isQuarantined = p?.Mode == "quarantined";
        var isProtected = r.Passed;

        var fill = isProtected ? UiPalette.CardGreenBg
            : isQuarantined ? UiPalette.CardAmberBg
            : UiPalette.CardWhiteBg;

        var border = isProtected ? UiPalette.CardGreenBorder
            : isQuarantined ? UiPalette.CardAmberBorder
            : UiPalette.CardWhiteBorder;

        var card = new RoundedPanel
        {
            Height = 86,
            FillColor = fill,
            BorderColor = border,
            BorderWidth = isProtected || isQuarantined ? 1.6f : 1.2f,
            CornerRadius = 10,
            Cursor = Cursors.Hand,
            AllowDrop = true
        };

        var displayTitle = !string.IsNullOrWhiteSpace(p?.ClientName) ? p!.ClientName : Path.GetFileName(item.Directory);
        var statusTag = isProtected ? I18n.T("tag_protected")
            : isQuarantined ? I18n.T("tag_quarantined")
            : p?.Mode == "pending_json" ? I18n.T("tag_pending")
            : "";

        var lblName = new Label
        {
            Text = displayTitle + statusTag,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = isProtected ? UiPalette.CardGreenText : isQuarantined ? UiPalette.CardAmberText : UiPalette.TextPrimary,
            BackColor = fill,
            Location = new Point(18, 12),
            AutoSize = true,
            Cursor = Cursors.Hand
        };

        string line2Text;
        if (isProtected)
        {
            var humanPerms = DescribeHumanPermissions(p!.AllowedTargets);
            line2Text = I18n.Tf("row_protected_line2", r.SelectedProject ?? "-", humanPerms);
        }
        else if (isQuarantined)
        {
            line2Text = I18n.Tf("row_quarantined_line2", p?.Notes ?? "");
        }
        else
        {
            var projHint = !string.IsNullOrWhiteSpace(r.RcDefaultProject) ? I18n.Tf("row_detected_prefix", r.RcDefaultProject) : "";
            line2Text = $"{projHint}{I18n.T("row_drop_hint")}";
        }

        var lblLine2 = new Label
        {
            Text = line2Text,
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = UiPalette.TextSecondary,
            BackColor = fill,
            Location = new Point(18, 37),
            Size = new Size(555, 20),
            AutoEllipsis = true,
            Cursor = Cursors.Hand
        };

        var lblDir = new Label
        {
            Text = item.Directory,
            Font = new Font("Consolas", 8.5f),
            ForeColor = UiPalette.TextMuted,
            BackColor = fill,
            Location = new Point(18, 59),
            Size = new Size(555, 18),
            AutoEllipsis = true,
            Cursor = Cursors.Hand
        };

        var actionBtn = new PillButton
        {
            Size = new Size(220, 36),
            Location = new Point(card.Width - 238, 25),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Text = isProtected ? I18n.T("row_btn_protected")
                : isQuarantined ? I18n.T("row_btn_quarantined")
                : I18n.T("row_btn_unlinked"),
            FillColor = isProtected ? UiPalette.GreenBtn
                : isQuarantined ? UiPalette.OrangeBadge
                : Color.White,
            HoverColor = isProtected ? Color.FromArgb(21, 128, 61)
                : isQuarantined ? Color.FromArgb(194, 65, 12)
                : Color.FromArgb(241, 245, 249),
            ForeColor = isProtected || isQuarantined ? Color.White : UiPalette.TextPrimary,
            BorderStrokeColor = isProtected || isQuarantined ? Color.Transparent : Color.FromArgb(148, 163, 184)
        };

        void OpenRow(object? s, EventArgs e) => OpenProjectWizard(item);
        card.Click += OpenRow;
        lblName.Click += OpenRow;
        lblLine2.Click += OpenRow;
        lblDir.Click += OpenRow;
        actionBtn.Click += OpenRow;

        card.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            {
                e.Effect = DragDropEffects.Copy;
                card.BorderColor = UiPalette.BlueBtn;
                card.BorderWidth = 2.2f;
                card.Invalidate();
            }
        };
        card.DragLeave += (_, _) =>
        {
            card.BorderColor = border;
            card.BorderWidth = isProtected || isQuarantined ? 1.6f : 1.2f;
            card.Invalidate();
        };
        card.DragDrop += (_, e) =>
        {
            card.BorderColor = border;
            card.Invalidate();
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                OpenProjectWizard(item, files[0]);
        };

        card.Controls.AddRange(new Control[] { lblName, lblLine2, lblDir, actionBtn });
        return card;
    }

    private static string DescribeHumanPermissions(List<string> targets)
    {
        if (targets.Contains("*")) return I18n.T("perm_all");
        var parts = new List<string>();
        if (targets.Any(t => t.StartsWith("hosting"))) parts.Add(I18n.T("perm_hosting"));
        if (targets.Any(t => t.StartsWith("firestore") || t == "storage" || t == "database")) parts.Add(I18n.T("perm_db"));
        if (targets.Any(t => t.StartsWith("functions"))) parts.Add(I18n.T("perm_fn"));
        return parts.Count > 0 ? string.Join(", ", parts) : string.Join(", ", targets);
    }

    private static Control BuildLegendBadge(string text, Color bg, Color border, Color fg, Point location)
    {
        var w = TextRenderer.MeasureText(text, new Font("Segoe UI Semibold", 8.3f)).Width + 18;
        var p = new RoundedPanel
        {
            Location = location,
            Size = new Size(w, 26),
            FillColor = bg,
            BorderColor = border,
            CornerRadius = 12
        };
        var l = new Label
        {
            Text = text,
            Font = new Font("Segoe UI Semibold", 8.3f),
            ForeColor = fg,
            BackColor = bg,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        p.Controls.Add(l);
        return p;
    }
}
#endif
