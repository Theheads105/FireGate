#if WINDOWS_GUI
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Gui;

/// <summary>
/// Main native Windows Desktop & System Tray window modeled on Roberto's crisp card-row UI.
/// </summary>
public sealed class MainForm : Form
{
    private readonly NotifyIcon _trayIcon;
    private readonly FileSystemWatcher _watcher;
    private readonly Panel _scrollHost;
    private readonly Label _lblHeaderActive;
    private readonly Label _lblHeaderSub;
    private readonly Label _lblHeaderBadge;
    private readonly CheckBox _chkStartup;
    private readonly CheckBox _chkPopupApproval;
    private readonly PillButton _btnCleanTraps;

    private WorkspaceScanResult? _lastScan;
    private bool _allowRealExit;
    private bool _shownTrayHint;
    private bool _handlingApproval;
    private System.Windows.Forms.Timer? _debounceTimer;
    private readonly System.Windows.Forms.Timer _approvalTimer;

    public MainForm(bool startMinimizedToTray = false)
    {
        Text = "FireGate™ — Gestore Progetti Firebase e Scudo Deploy";
        Icon = GraphicsHelpers.LoadEmbeddedAppIcon();
        Size = new Size(880, 650);
        MinimumSize = new Size(780, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiPalette.WindowBg;
        Font = new Font("Segoe UI", 9.5f);
        DoubleBuffered = true;

        // --- 1. TOP DARK NAVY BANNER ---
        var headerCard = new RoundedPanel
        {
            Location = new Point(18, 14),
            Size = new Size(828, 86),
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
            Text = "SCUDO FIREGATE: ATTIVO",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = UiPalette.CyanAccent,
            BackColor = Color.Transparent,
            Location = new Point(82, 15),
            AutoSize = true
        };

        _lblHeaderBadge = new Label
        {
            Text = " 0 PROTETTI ",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = UiPalette.OrangeBadge,
            Location = new Point(318, 19),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2)
        };

        _lblHeaderSub = new Label
        {
            Text = "Cassaforte Windows DPAPI  |  MCP & CLI attivi  |  Trascina il file .json sulla riga del progetto",
            Font = new Font("Segoe UI", 9f),
            ForeColor = Color.FromArgb(186, 198, 216),
            BackColor = Color.Transparent,
            Location = new Point(83, 48),
            Size = new Size(460, 22),
            AutoEllipsis = true
        };

        var btnNewProj = new PillButton
        {
            Text = "+ Nuovo Progetto",
            Size = new Size(142, 40),
            Location = new Point(526, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.GreenBtn,
            HoverColor = Color.FromArgb(21, 128, 61)
        };
        btnNewProj.Click += (_, _) => OpenNewProjectWizard();

        var btnScan = new PillButton
        {
            Text = "Scansiona Cartelle",
            Size = new Size(142, 40),
            Location = new Point(674, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.BlueBtn,
            HoverColor = Color.FromArgb(29, 78, 216)
        };
        btnScan.Click += (_, _) => ReloadProjects();

        headerCard.Controls.AddRange(new Control[] { picLogo, _lblHeaderActive, _lblHeaderBadge, _lblHeaderSub, btnNewProj, btnScan });

        // --- 2. LEGEND BAR ---
        var legendBar = new RoundedPanel
        {
            Location = new Point(18, 110),
            Size = new Size(828, 44),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            FillColor = Color.White,
            BorderColor = Color.FromArgb(226, 232, 240),
            CornerRadius = 9
        };

        var lblLegTitle = new Label
        {
            Text = "Legenda Righe:",
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = UiPalette.TextPrimary,
            BackColor = Color.White,
            Location = new Point(14, 12),
            AutoSize = true
        };

        var pillWhite = BuildLegendBadge("Bianco = Da associare (Manca JSON)", Color.White, UiPalette.CardWhiteBorder, UiPalette.TextPrimary, new Point(112, 9));
        var pillGreen = BuildLegendBadge("Verdino = Protetta con JSON (Sicura)", UiPalette.CardGreenBg, UiPalette.CardGreenBorder, UiPalette.CardGreenText, new Point(332, 9));
        var pillAmber = BuildLegendBadge("Arancio = Bloccata (_OLD)", UiPalette.CardAmberBg, UiPalette.CardAmberBorder, UiPalette.CardAmberText, new Point(564, 9));

        legendBar.Controls.AddRange(new Control[] { lblLegTitle, pillWhite, pillGreen, pillAmber });

        // --- 3. SCROLLABLE PROJECT ROWS HOST ---
        _scrollHost = new Panel
        {
            Location = new Point(18, 164),
            Size = new Size(828, 378),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AutoScroll = true,
            BackColor = UiPalette.WindowBg
        };
        _scrollHost.SizeChanged += (_, _) => LayoutRowCardsWidth();

        // --- 4. BOTTOM SETTINGS BAR ---
        var bottomBar = new RoundedPanel
        {
            Location = new Point(18, 552),
            Size = new Size(828, 48),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            FillColor = Color.White,
            BorderColor = Color.FromArgb(226, 232, 240),
            CornerRadius = 9
        };

        var reg = RegistryService.Load();
        _chkStartup = new CheckBox
        {
            Text = "Avvia con Windows (in Tray)",
            Font = new Font("Segoe UI Semibold", 9f),
            BackColor = Color.White,
            Location = new Point(16, 13),
            AutoSize = true,
            Checked = WindowsStartupHelper.IsStartupEnabled()
        };
        _chkStartup.CheckedChanged += (_, _) => WindowsStartupHelper.SetStartupEnabled(_chkStartup.Checked);

        _chkPopupApproval = new CheckBox
        {
            Text = "Chiedi conferma popup prima del deploy",
            Font = new Font("Segoe UI", 9f),
            BackColor = Color.White,
            Location = new Point(220, 13),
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
            Text = "Pulisci Trappole",
            Size = new Size(120, 32),
            Location = new Point(468, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = UiPalette.CardAmberBg,
            HoverColor = Color.FromArgb(254, 215, 170),
            ForeColor = UiPalette.CardAmberText,
            BorderStrokeColor = UiPalette.CardAmberBorder,
            Visible = false
        };
        _btnCleanTraps.Click += (_, _) => CleanOrphanTraps();

        var btnGuide = new PillButton
        {
            Text = "Guida JSON",
            Size = new Size(106, 32),
            Location = new Point(596, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = Color.FromArgb(241, 245, 249),
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        btnGuide.Click += (_, _) => InfoDialogs.ShowJsonGuideDialog(this);

        var btnAudit = new PillButton
        {
            Text = "Storico Deploy",
            Size = new Size(110, 32),
            Location = new Point(708, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FillColor = Color.FromArgb(241, 245, 249),
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        btnAudit.Click += (_, _) => InfoDialogs.ShowAuditDialog(this);

        bottomBar.Controls.AddRange(new Control[] { _chkStartup, _chkPopupApproval, _btnCleanTraps, btnGuide, btnAudit });

        Controls.AddRange(new Control[] { headerCard, legendBar, _scrollHost, bottomBar });

        // --- SYSTEM TRAY ---
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Apri FireGate", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add("+ Nuovo Progetto...", null, (_, _) => { RestoreFromTray(); OpenNewProjectWizard(); });
        trayMenu.Items.Add("Riscansiona Cartelle", null, (_, _) => ReloadProjects());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Esci definitivamente", null, (_, _) => { _allowRealExit = true; _trayIcon.Visible = false; Application.Exit(); });

        _trayIcon = new NotifyIcon
        {
            Icon = Icon,
            Text = "FireGate™ — Scudo Deploy Firebase",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        // --- LIVE FILE WATCHER (detects AI agent `fbm_init_project` in real time!) ---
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

        ReloadProjects();

        if (startMinimizedToTray)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Load += (_, _) => Hide();
        }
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
                _trayIcon.ShowBalloonTip(2500, "FireGate resta attivo in System Tray", "Doppio clic sull'icona per riaprire, oppure tasto destro -> Esci definitivamente.", ToolTipIcon.Info);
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
            {
                OpenProjectWizard(createdItem);
            }
        }
    }

    private void OpenProjectWizard(ScannedProjectItem item, string? droppedJsonPath = null)
    {
        using var wiz = new ProjectWizardDialog(item, droppedJsonPath);
        if (wiz.ShowDialog(this) == DialogResult.OK && wiz.Changed)
        {
            ReloadProjects();
        }
    }

    private void CleanOrphanTraps()
    {
        if (_lastScan is null || _lastScan.OrphanTraps.Count == 0) return;
        var list = string.Join("\n", _lastScan.OrphanTraps.Select(t => $"• {t.RawDirectory} -> {t.ProjectId}"));
        if (MessageBox.Show(this,
                $"Trovate associazioni orfane in firebase-tools (cartelle senza .firebaserc che rischiano deploy errati):\n\n{list}\n\nVuoi rimuoverle adesso?",
                "Pulizia Trappole Orfane",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes)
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
        _lblHeaderBadge.Text = $"  {protectedCount} / {totalCount} PROTETTI  ";
        _lblHeaderBadge.BackColor = protectedCount > 0 ? UiPalette.GreenBtn : UiPalette.OrangeBadge;

        _btnCleanTraps.Visible = _lastScan.OrphanTraps.Count > 0;
        if (_lastScan.OrphanTraps.Count > 0)
            _btnCleanTraps.Text = $"Trappole ({_lastScan.OrphanTraps.Count})";

        _scrollHost.SuspendLayout();
        _scrollHost.Controls.Clear();

        // Sort: Protected first, Pending/Unconfigured second, Quarantined last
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
        {
            c.Width = targetW;
        }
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
        var statusTag = isProtected ? "  • PROTETTO"
            : isQuarantined ? "  • BLOCCATO (ARCHIVIO)"
            : p?.Mode == "pending_json" ? "  • NUOVO (IN ATTESA DI JSON)"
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
            line2Text = $"Progetto Firebase: {r.SelectedProject}   |   Autorizzato: {humanPerms}";
        }
        else if (isQuarantined)
        {
            line2Text = $"Qualsiasi deploy da questa cartella è bloccato. ({p?.Notes})";
        }
        else
        {
            var projHint = !string.IsNullOrWhiteSpace(r.RcDefaultProject) ? $"Progetto rilevato: {r.RcDefaultProject}  —  " : "";
            line2Text = $"{projHint}Clicca su questa riga o trascina qui il file .json per proteggere il progetto";
        }

        var lblLine2 = new Label
        {
            Text = line2Text,
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = UiPalette.TextSecondary,
            BackColor = fill,
            Location = new Point(18, 37),
            Size = new Size(540, 20),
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
            Size = new Size(540, 18),
            AutoEllipsis = true,
            Cursor = Cursors.Hand
        };

        var actionBtn = new PillButton
        {
            Size = new Size(216, 36),
            Location = new Point(card.Width - 234, 25),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Text = isProtected ? "Protetta · JSON Attivo"
                : isQuarantined ? "Bloccata (Clicca per gestire)"
                : "Non configurata (Carica JSON)",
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

        // Drag & Drop .json directly onto the row!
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
            {
                OpenProjectWizard(item, files[0]);
            }
        };

        card.Controls.AddRange(new Control[] { lblName, lblLine2, lblDir, actionBtn });
        return card;
    }

    private static string DescribeHumanPermissions(List<string> targets)
    {
        if (targets.Contains("*")) return "Tutto (Sito, DB, Functions)";
        var parts = new List<string>();
        if (targets.Any(t => t.StartsWith("hosting"))) parts.Add("Sito Web");
        if (targets.Any(t => t.StartsWith("firestore") || t == "storage" || t == "database")) parts.Add("Regole DB");
        if (targets.Any(t => t.StartsWith("functions"))) parts.Add("Functions");
        return parts.Count > 0 ? string.Join(", ", parts) : string.Join(", ", targets);
    }

    private static Control BuildLegendBadge(string text, Color bg, Color border, Color fg, Point location)
    {
        var p = new RoundedPanel
        {
            Location = location,
            Size = new Size(text.Length * 6 + 22, 26),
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
