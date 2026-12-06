#if WINDOWS_GUI
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Gui;

/// <summary>
/// Clean, dead-simple Wizard opened when clicking a project row (or dropping a .json file onto it).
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

        Text = $"Configurazione Progetto — {Path.GetFileName(item.Directory)}";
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
            Text = p?.Mode == "authorized" ? "Progetto Protetto · Modifica Impostazioni" : "Collega File JSON di Firebase",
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

        // 1. Nome Progetto
        var lblNameCap = new Label
        {
            Text = "1. Nome Progetto / Cliente:",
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

        // 2. Drop / Pick JSON Box
        var lblJsonCap = new Label
        {
            Text = "2. File Chiave JSON di Firebase (Service Account):",
            Font = new Font("Segoe UI Semibold", 9.5f),
            Location = new Point(22, 142),
            AutoSize = true
        };

        var lnkHelp = new LinkLabel
        {
            Text = "Come scarico il .json da Firebase?",
            Location = new Point(335, 142),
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
            Size = new Size(325, 62),
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = UiPalette.TextSecondary
        };

        var btnPickJson = new PillButton
        {
            Text = "Scegli file .json...",
            Location = new Point(348, 24),
            Size = new Size(134, 36),
            FillColor = UiPalette.BlueBtn,
            HoverColor = Color.FromArgb(29, 78, 216)
        };
        btnPickJson.Click += (_, _) => BrowseJsonFile();

        jsonPanel.Controls.Add(_lblJsonStatus);
        jsonPanel.Controls.Add(btnPickJson);

        // 3. Tre spunte umane!
        var lblTargetsCap = new Label
        {
            Text = "3. Cosa è autorizzato a pubblicare questo progetto?",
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
            Text = "Sito Web (Firebase Hosting)",
            Location = new Point(28, 294),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("hosting"))
        };
        _chkDatabase = new CheckBox
        {
            Text = "Database e Regole di Sicurezza (Firestore / Storage)",
            Location = new Point(28, 322),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("firestore") || t == "storage" || t == "database")
        };
        _chkFunctions = new CheckBox
        {
            Text = "Codice Backend (Cloud Functions)",
            Location = new Point(28, 350),
            AutoSize = true,
            Checked = allowsAll || existingTargets.Any(t => t.StartsWith("functions"))
        };

        // Bottom Buttons
        var btnQuarantine = new PillButton
        {
            Text = p?.Mode == "quarantined" ? "Sblocca Archivio" : "Blocca (Vecchia / _OLD)",
            Location = new Point(24, 398),
            Size = new Size(175, 38),
            FillColor = Color.White,
            HoverColor = UiPalette.CardAmberBg,
            ForeColor = UiPalette.CardAmberText,
            BorderStrokeColor = UiPalette.CardAmberBorder
        };
        btnQuarantine.Click += (_, _) => ToggleQuarantine();

        var btnCancel = new PillButton
        {
            Text = "Annulla",
            Location = new Point(304, 398),
            Size = new Size(92, 38),
            FillColor = Color.White,
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        btnCancel.Click += (_, _) => Close();

        var btnSave = new PillButton
        {
            Text = "Salva e Attiva",
            Location = new Point(404, 398),
            Size = new Size(116, 38),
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
            _lblJsonStatus.Text = $"File JSON pronto!\nProgetto rilevato: {_detectedJsonProject}\n(Dopo il salvataggio puoi cestinare il file scaricato)";
            return;
        }

        if (p?.Mode == "authorized" && !string.IsNullOrWhiteSpace(p.VaultKeyId))
        {
            var meta = VaultService.GetKeyMetadata(p.VaultKeyId);
            if (meta is not null)
            {
                _lblJsonStatus.ForeColor = UiPalette.CardGreenText;
                _lblJsonStatus.Text = $"Chiave cifrata già attiva nel Vault DPAPI!\nProgetto: {meta.ProjectId}\n({meta.ClientEmail})";
                return;
            }
        }

        _lblJsonStatus.ForeColor = UiPalette.TextSecondary;
        _lblJsonStatus.Text = "Trascina qui sopra il file .json scaricato da Firebase\noppure clicca 'Scegli file .json...' a destra.";
    }

    private void HandleDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    private void HandleDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            LoadJsonFromPath(files[0]);
        }
    }

    private void BrowseJsonFile()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Seleziona il file JSON del Service Account Firebase",
            Filter = "File JSON Firebase (*.json)|*.json|Tutti i file (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            LoadJsonFromPath(ofd.FileName);
        }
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
                MessageBox.Show(this,
                    "Questo file non sembra una chiave Service Account di Firebase (manca 'type: service_account' o 'project_id').\n\nClicca su 'Come scarico il .json da Firebase?' per vedere dove scaricarlo.",
                    "File JSON non valido",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            _pendingRawJson = raw;
            _detectedJsonProject = proj;
            RefreshJsonStatusText();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Impossibile leggere il file JSON:\n{ex.Message}", "Errore lettura file", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                Notes = "Cartella archiviata / bloccata dall'utente"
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
            MessageBox.Show(this, "Spunta almeno un servizio autorizzato (es. Sito Web o Database).", "Attenzione", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                    ?? throw new InvalidOperationException("Chiave Vault non trovata. Ricarica il file .json.");

                ProjectInitializer.WriteFirebaserc(_item.Directory, keyMeta.ProjectId);
                p.ClientName = _txtName.Text.Trim();
                p.ProjectId = keyMeta.ProjectId;
                p.AllowedTargets = targets;
                RegistryService.UpsertProfile(p);
            }
            else
            {
                MessageBox.Show(this,
                    "Prima di attivare la protezione devi scegliere o trascinare il file .json scaricato da Firebase!",
                    "Manca il file .json",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            Changed = true;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Errore salvataggio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
#endif
