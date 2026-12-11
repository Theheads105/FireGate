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
/// Clean, fully localized Wizard opened when clicking a project row (or dropping a .json file onto it).
/// </summary>
internal sealed class ProjectWizardDialog : Form
{
    private readonly ScannedProjectItem _item;
    private readonly TextBox _txtName;
    private readonly Label _lblJsonStatus;
    private readonly CheckBox _chkHosting;
    private readonly CheckBox _chkDatabase;
    private readonly CheckBox _chkFunctions;

    private string? _pendingRawJson;
    private string? _detectedJsonProject;

    public bool Changed { get; private set; }

    public ProjectWizardDialog(ScannedProjectItem item, string? droppedJsonFilePath = null)
    {
        _item = item;
        var p = item.Report.Profile;
        var local = FirebaseInspector.InspectDirectory(item.Directory);

        Text = I18n.Tf("wiz_win_title", Path.GetFileName(item.Directory));
        Icon = GraphicsHelpers.LoadEmbeddedAppIcon();
        Size = new Size(560, 490);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiPalette.WindowBg;
        Font = new Font("Segoe UI", 9.5f);
        AllowDrop = true;

        var lblTitle = new Label
        {
            Text = p?.Mode == "authorized" ? I18n.T("wiz_head_edit") : I18n.T("wiz_head_link"),
            Font = new Font("Segoe UI Semibold", 13f),
            ForeColor = UiPalette.TextPrimary,
            Location = new Point(22, 18),
            AutoSize = true
        };

        var lblPath = new Label
        {
            Text = item.Directory,
            Font = new Font("Consolas", 9f),
            ForeColor = UiPalette.TextSecondary,
            Location = new Point(24, 46),
            Size = new Size(500, 20),
            AutoEllipsis = true
        };

        var lblNameCap = new Label
        {
            Text = I18n.T("wiz_lbl_name"),
            Font = new Font("Segoe UI Semibold", 9.5f),
            Location = new Point(22, 78),
            AutoSize = true
        };
        _txtName = new TextBox
        {
            Text = !string.IsNullOrWhiteSpace(p?.ClientName) ? p!.ClientName : Path.GetFileName(item.Directory),
            Location = new Point(24, 102),
            Size = new Size(496, 28),
            Font = new Font("Segoe UI", 10f)
        };

        var lblJsonCap = new Label
        {
            Text = I18n.T("wiz_lbl_json"),
            Font = new Font("Segoe UI Semibold", 9.5f),
            Location = new Point(22, 142),
            AutoSize = true
        };

        var lnkHelp = new LinkLabel
        {
            Text = I18n.T("wiz_lnk_help"),
            Location = new Point(345, 142),
            AutoSize = true
        };
        lnkHelp.LinkClicked += (_, _) => InfoDialogs.ShowJsonGuideDialog(this);

        var jsonPanel = new RoundedPanel
        {
            Location = new Point(24, 166),
            Size = new Size(496, 86),
            FillColor = Color.White,
            BorderColor = UiPalette.CyanAccent,
            BorderWidth = 1.6f,
            AllowDrop = true
        };

        _lblJsonStatus = new Label
        {
            Location = new Point(14, 12),
            Size = new Size(320, 62),
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = UiPalette.TextSecondary
        };

        var btnPickJson = new PillButton
        {
            Text = I18n.T("wiz_btn_pick"),
            Location = new Point(342, 24),
            Size = new Size(140, 36),
            FillColor = UiPalette.BlueBtn,
            HoverColor = Color.FromArgb(29, 78, 216)
        };
        btnPickJson.Click += (_, _) => BrowseJsonFile();

        jsonPanel.Controls.Add(_lblJsonStatus);
        jsonPanel.Controls.Add(btnPickJson);

        var lblTargetsCap = new Label
        {
            Text = I18n.T("wiz_lbl_targets"),
            Font = new Font("Segoe UI Semibold", 9.5f),
            Location = new Point(22, 266),
            AutoSize = true
        };

        var existingTargets = p?.AllowedTargets is { Count: > 0 }
            ? p.AllowedTargets
            : ProjectInitializer.InferSmartTargetsFromLocal(local);
        var allowsAll = existingTargets.Contains("*");

        _chkHosting = new CheckBox
        {
            Text = I18n.T("wiz_chk_hosting"),
            Location = new Point(28, 294),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("hosting"))
        };
        _chkDatabase = new CheckBox
        {
            Text = I18n.T("wiz_chk_db"),
            Location = new Point(28, 322),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("firestore") || t == "storage" || t == "database")
        };
        _chkFunctions = new CheckBox
        {
            Text = I18n.T("wiz_chk_fn"),
            Location = new Point(28, 350),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("functions"))
        };

        var btnQuarantine = new PillButton
        {
            Text = p?.Mode == "quarantined" ? I18n.T("wiz_btn_unquarantine") : I18n.T("wiz_btn_quarantine"),
            Location = new Point(24, 398),
            Size = new Size(180, 38),
            FillColor = Color.White,
            HoverColor = UiPalette.CardAmberBg,
            ForeColor = UiPalette.CardAmberText,
            BorderStrokeColor = UiPalette.CardAmberBorder
        };
        btnQuarantine.Click += (_, _) => ToggleQuarantine();

        var btnCancel = new PillButton
        {
            Text = I18n.T("btn_cancel"),
            Location = new Point(296, 398),
            Size = new Size(96, 38),
            FillColor = Color.White,
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        btnCancel.Click += (_, _) => Close();

        var btnSave = new PillButton
        {
            Text = I18n.T("btn_save_activate"),
            Location = new Point(400, 398),
            Size = new Size(120, 38),
            FillColor = UiPalette.GreenBtn,
            HoverColor = Color.FromArgb(21, 128, 61)
        };
        btnSave.Click += (_, _) => SaveWizard();

        Controls.AddRange(new Control[]
        {
            lblTitle, lblPath, lblNameCap, _txtName, lblJsonCap, lnkHelp,
            jsonPanel, lblTargetsCap, _chkHosting, _chkDatabase, _chkFunctions,
            btnQuarantine, btnCancel, btnSave
        });

        DragEnter += HandleDragEnter;
        DragDrop += HandleDragDrop;
        jsonPanel.DragEnter += HandleDragEnter;
        jsonPanel.DragDrop += HandleDragDrop;

        RefreshJsonStatusText();

        if (!string.IsNullOrWhiteSpace(droppedJsonFilePath) && File.Exists(droppedJsonFilePath))
        {
            LoadJsonFromPath(droppedJsonFilePath);
        }
    }

    private void RefreshJsonStatusText()
    {
        var p = _item.Report.Profile;
        if (_detectedJsonProject is not null)
        {
            _lblJsonStatus.ForeColor = UiPalette.CardGreenText;
            _lblJsonStatus.Text = I18n.Tf("wiz_json_ready", _detectedJsonProject);
            return;
        }

        if (p?.Mode == "authorized" && !string.IsNullOrWhiteSpace(p.VaultKeyId))
        {
            var meta = VaultService.GetKeyMetadata(p.VaultKeyId);
            if (meta is not null)
            {
                _lblJsonStatus.ForeColor = UiPalette.CardGreenText;
                _lblJsonStatus.Text = I18n.Tf("wiz_json_active", meta.ProjectId, meta.ClientEmail);
                return;
            }
        }

        _lblJsonStatus.ForeColor = UiPalette.TextSecondary;
        _lblJsonStatus.Text = I18n.T("wiz_json_empty");
    }

    private void HandleDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    private void HandleDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            LoadJsonFromPath(files[0]);
    }

    private void BrowseJsonFile()
    {
        using var ofd = new OpenFileDialog
        {
            Title = I18n.T("wiz_lbl_json"),
            Filter = "Firebase JSON (*.json)|*.json|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
            LoadJsonFromPath(ofd.FileName);
    }

    private void LoadJsonFromPath(string filePath)
    {
        try
        {
            var raw = File.ReadAllText(filePath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var tp) ? tp.GetString() : null;
            var proj = root.TryGetProperty("project_id", out var pp) ? pp.GetString() : null;
            if (!string.Equals(type, "service_account", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(proj))
            {
                MessageBox.Show(this, I18n.T("wiz_err_invalid_sa"), "FireGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _pendingRawJson = raw;
            _detectedJsonProject = proj;
            RefreshJsonStatusText();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "FireGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleQuarantine()
    {
        var p = _item.Report.Profile;
        if (p?.Mode == "quarantined")
        {
            RegistryService.RemoveByDirectory(_item.Directory);
        }
        else
        {
            RegistryService.UpsertProfile(new ProjectProfile
            {
                ClientName = _txtName.Text.Trim(),
                Directory = _item.Directory,
                ProjectId = _item.Report.SelectedProject,
                Mode = "quarantined",
                Notes = "Quarantined via FireGate UI"
            });
        }
        Changed = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void SaveWizard()
    {
        if (!_chkHosting.Checked && !_chkDatabase.Checked && !_chkFunctions.Checked)
        {
            MessageBox.Show(this, I18n.T("wiz_err_no_target"), "FireGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var targets = ProjectInitializer.BuildAllowedTargetsList(_chkHosting.Checked, _chkDatabase.Checked, _chkFunctions.Checked);
        var p = _item.Report.Profile;

        try
        {
            if (!string.IsNullOrWhiteSpace(_pendingRawJson))
            {
                ProjectInitializer.BindServiceAccountJsonToDirectory(
                    directory: _item.Directory,
                    rawServiceAccountJson: _pendingRawJson,
                    clientName: _txtName.Text,
                    allowedTargets: targets,
                    requireNativeApproval: true);
            }
            else if (p?.Mode == "authorized" && !string.IsNullOrWhiteSpace(p.VaultKeyId))
            {
                var keyMeta = VaultService.GetKeyMetadata(p.VaultKeyId)
                    ?? throw new InvalidOperationException(I18n.T("wiz_err_missing_json"));

                ProjectInitializer.WriteFirebaserc(_item.Directory, keyMeta.ProjectId);
                p.ClientName = _txtName.Text.Trim();
                p.ProjectId = keyMeta.ProjectId;
                p.AllowedTargets = targets;
                RegistryService.UpsertProfile(p);
            }
            else
            {
                MessageBox.Show(this, I18n.T("wiz_err_missing_json"), "FireGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Changed = true;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "FireGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
#endif
