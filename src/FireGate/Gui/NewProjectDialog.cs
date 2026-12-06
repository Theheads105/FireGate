#if WINDOWS_GUI
using System.Diagnostics;
using System.Drawing;
using System.Media;
using System.Windows.Forms;
using FireGate.Core;
using FireGate.Security;

namespace FireGate.Gui;

/// <summary>
/// Simple dialog for "+ Nuovo Progetto" to pick/create a folder and register it in FireGate.
/// </summary>
internal sealed class NewProjectDialog : Form
{
    private readonly TextBox _txtFolder;
    private readonly TextBox _txtName;
    private readonly CheckBox _chkHosting;
    private readonly CheckBox _chkDb;
    private readonly CheckBox _chkFunctions;

    public string? CreatedDirectory { get; private set; }

    public NewProjectDialog()
    {
        Text = "Nuovo Progetto Firebase";
        Icon = GraphicsHelpers.LoadEmbeddedAppIcon();
        Size = new Size(540, 360);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiPalette.WindowBg;
        Font = new Font("Segoe UI", 9.5f);

        var lblTitle = new Label
        {
            Text = "Inizializza Nuovo Progetto Locale",
            Font = new Font("Segoe UI Semibold", 12.5f),
            Location = new Point(22, 16),
            AutoSize = true
        };

        var lblSub = new Label
        {
            Text = "Scegli o crea la cartella: comparirà in lista pronta per ricevere il file .json di Firebase.",
            ForeColor = UiPalette.TextSecondary,
            Location = new Point(22, 44),
            AutoSize = true
        };

        var lblDir = new Label { Text = "Cartella del progetto:", Font = new Font("Segoe UI Semibold", 9.5f), Location = new Point(22, 78), AutoSize = true };
        _txtFolder = new TextBox { Location = new Point(24, 102), Size = new Size(380, 28), Text = Directory.Exists(@"C:\Roby") ? @"C:\Roby\" : "" };
        _txtFolder.TextChanged += (_, _) =>
        {
            var leaf = Path.GetFileName(_txtFolder.Text.TrimEnd('\\', '/'));
            if (!string.IsNullOrWhiteSpace(leaf) && string.IsNullOrWhiteSpace(_txtName.Text))
                _txtName.Text = leaf;
        };

        var btnBrowse = new PillButton
        {
            Text = "Sfoglia...",
            Location = new Point(412, 100),
            Size = new Size(92, 30),
            FillColor = UiPalette.BlueBtn
        };
        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog
            {
                Description = "Seleziona o crea la cartella del progetto Firebase",
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(@"C:\Roby") ? @"C:\Roby" : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            if (fbd.ShowDialog(this) == DialogResult.OK)
            {
                _txtFolder.Text = fbd.SelectedPath;
                _txtName.Text = Path.GetFileName(fbd.SelectedPath.TrimEnd('\\', '/'));
            }
        };

        var lblName = new Label { Text = "Nome progetto / cliente:", Font = new Font("Segoe UI Semibold", 9.5f), Location = new Point(22, 142), AutoSize = true };
        _txtName = new TextBox { Location = new Point(24, 166), Size = new Size(480, 28) };

        _chkHosting = new CheckBox { Text = "Prepara Sito Web (Hosting)", Location = new Point(26, 206), AutoSize = true, Checked = true };
        _chkDb = new CheckBox { Text = "Prepara Regole Database (Firestore)", Location = new Point(260, 206), AutoSize = true, Checked = true };
        _chkFunctions = new CheckBox { Text = "Usa anche Cloud Functions", Location = new Point(26, 234), AutoSize = true, Checked = false };

        var btnCancel = new PillButton
        {
            Text = "Annulla",
            Location = new Point(296, 272),
            Size = new Size(94, 36),
            FillColor = Color.White,
            HoverColor = Color.FromArgb(226, 232, 240),
            ForeColor = UiPalette.TextPrimary,
            BorderStrokeColor = UiPalette.CardWhiteBorder
        };
        btnCancel.Click += (_, _) => Close();

        var btnCreate = new PillButton
        {
            Text = "Crea Progetto",
            Location = new Point(398, 272),
            Size = new Size(106, 36),
            FillColor = UiPalette.GreenBtn,
            HoverColor = Color.FromArgb(21, 128, 61)
        };
        btnCreate.Click += (_, _) =>
        {
            try
            {
                var prof = ProjectInitializer.InitializeWorkspace(
                    _txtFolder.Text.Trim(),
                    _txtName.Text.Trim(),
                    _chkHosting.Checked,
                    _chkDb.Checked,
                    _chkFunctions.Checked);
                CreatedDirectory = prof.Directory;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Errore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        Controls.AddRange(new Control[]
        {
            lblTitle, lblSub, lblDir, _txtFolder, btnBrowse, lblName, _txtName,
            _chkHosting, _chkDb, _chkFunctions, btnCancel, btnCreate
        });
    }
}

internal static class InfoDialogs
{
    public static bool ShowDeployApprovalDialog(ApprovalIpcRequest req)
    {
        SystemSounds.Exclamation.Play();

        using var f = new Form
        {
            Text = "FireGate™ — Richiesta Autorizzazione Deploy",
            Icon = GraphicsHelpers.LoadEmbeddedAppIcon(),
            Size = new Size(560, 355),
            StartPosition = FormStartPosition.CenterScreen,
            BackColor = UiPalette.WindowBg,
            Font = new Font("Segoe UI", 9.5f),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            TopMost = true,
            ShowInTaskbar = true
        };

        var banner = new RoundedPanel
        {
            Location = new Point(16, 14),
            Size = new Size(512, 62),
            FillColor = UiPalette.HeaderDark,
            BorderColor = UiPalette.HeaderDark,
            CornerRadius = 10
        };

        var pic = new PictureBox
        {
            Location = new Point(12, 9),
            Size = new Size(44, 44),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Image = GraphicsHelpers.LoadEmbeddedLogoPng()
        };

        var lblHead = new Label
        {
            Text = "CONFERMA PRE-OPERATIVA DI DEPLOY",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = UiPalette.CyanAccent,
            BackColor = Color.Transparent,
            Location = new Point(66, 10),
            AutoSize = true
        };

        var lblActor = new Label
        {
            Text = $"Richiesto da: {req.Actor.ToUpperInvariant()}  •  Controllo sicurezza superato",
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = Color.FromArgb(186, 198, 216),
            BackColor = Color.Transparent,
            Location = new Point(67, 34),
            AutoSize = true
        };
        banner.Controls.AddRange(new Control[] { pic, lblHead, lblActor });

        var detailsCard = new RoundedPanel
        {
            Location = new Point(16, 86),
            Size = new Size(512, 162),
            FillColor = Color.White,
            BorderColor = UiPalette.CardGreenBorder,
            BorderWidth = 1.5f,
            CornerRadius = 10
        };

        var targetsStr = req.Targets.Count > 0 ? string.Join(", ", req.Targets) : "Tutti i servizi";
        var lblDetails = new Label
        {
            Location = new Point(16, 14),
            Size = new Size(480, 134),
            BackColor = Color.White,
            ForeColor = UiPalette.TextPrimary,
            Font = new Font("Segoe UI", 10f),
            Text =
                $"Cliente / Nome :  {req.ClientName}\n" +
                $"Progetto Cloud :  {req.ProjectId}\n" +
                $"Bersaglio      :  --only {targetsStr}\n" +
                $"Cartella Locale:  {req.Directory}\n" +
                $"Chiave Vault   :  {req.Identity}"
        };
        detailsCard.Controls.Add(lblDetails);

        var approved = false;

        var btnReject = new PillButton
        {
            Text = "Blocca Deploy",
            Location = new Point(196, 262),
            Size = new Size(154, 42),
            FillColor = Color.FromArgb(220, 38, 38),
            HoverColor = Color.FromArgb(185, 28, 28)
        };
        btnReject.Click += (_, _) => { approved = false; f.Close(); };

        var btnApprove = new PillButton
        {
            Text = "Approva e Pubblica",
            Location = new Point(360, 262),
            Size = new Size(168, 42),
            FillColor = UiPalette.GreenBtn,
            HoverColor = Color.FromArgb(21, 128, 61)
        };
        btnApprove.Click += (_, _) => { approved = true; f.Close(); };

        f.Controls.AddRange(new Control[] { banner, detailsCard, btnReject, btnApprove });
        f.CancelButton = btnReject;
        f.Shown += (_, _) =>
        {
            f.TopMost = true;
            f.Activate();
            f.BringToFront();
            btnReject.Focus(); // Default focus on Block for safety!
        };

        f.ShowDialog();
        return approved;
    }

    public static void ShowJsonGuideDialog(IWin32Window owner)
    {
        using var f = new Form
        {
            Text = "Guida Rapida — Come scaricare il file .json da Firebase",
            Icon = GraphicsHelpers.LoadEmbeddedAppIcon(),
            Size = new Size(640, 470),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5f),
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog
        };

        var box = new RichTextBox
        {
            Dock = DockStyle.Top,
            Height = 370,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Padding = new Padding(16),
            Font = new Font("Segoe UI", 9.8f),
            Text =
                "METODO 1 — Veloce direttamente da Firebase Console:\n" +
                "  1. Apri console.firebase.google.com ed entra nel progetto.\n" +
                "  2. Clicca l'Ingranaggio in alto a sinistra -> Impostazioni progetto -> Account di servizio.\n" +
                "  3. Clicca 'Genera nuova chiave privata' per scaricare il file .json.\n" +
                "  4. IMPORTANTE per il primo deploy: nella stessa pagina clicca 'Gestisci autorizzazioni account di servizio' -> menu IAM -> matita su firebase-adminsdk e aggiungi il ruolo 'Amministratore Firebase' (o 'Amministratore Firebase Hosting').\n\n" +
                "METODO 2 — Da un Service Account già esistente o nuovo su Google Cloud:\n" +
                "  1. Apri console.cloud.google.com/iam-admin/serviceaccounts e scegli il progetto.\n" +
                "  2. Clicca sull'account (o '+ Crea account di servizio') -> scheda 'Chiavi (Keys)'.\n" +
                "  3. Clicca 'Aggiungi chiave -> Crea nuova chiave -> JSON'.\n\n" +
                "DOPO AVERLO CARICATO IN FIREGATE:\n" +
                "  • FireGate cifra il file con Windows DPAPI: cancella pure il file .json dalla cartella Download!\n" +
                "  • Quando tutti i tuoi progetti sono verdi, esegui una volta 'firebase logout' nel terminale: così nessun agente AI potrà mai pubblicare fuori da FireGate."
        };

        var btnFirebase = new PillButton
        {
            Text = "Apri Firebase Console",
            Location = new Point(18, 382),
            Size = new Size(175, 36),
            FillColor = UiPalette.BlueBtn
        };
        btnFirebase.Click += (_, _) => Process.Start(new ProcessStartInfo("cmd", "/c start https://console.firebase.google.com/") { CreateNoWindow = true });

        var btnGcp = new PillButton
        {
            Text = "Apri Google Cloud IAM",
            Location = new Point(202, 382),
            Size = new Size(175, 36),
            FillColor = UiPalette.BlueBtn
        };
        btnGcp.Click += (_, _) => Process.Start(new ProcessStartInfo("cmd", "/c start https://console.cloud.google.com/iam-admin/serviceaccounts") { CreateNoWindow = true });

        var btnClose = new PillButton
        {
            Text = "Chiudi",
            Location = new Point(510, 382),
            Size = new Size(96, 36),
            FillColor = Color.FromArgb(100, 116, 139)
        };
        btnClose.Click += (_, _) => f.Close();

        f.Controls.AddRange(new Control[] { box, btnFirebase, btnGcp, btnClose });
        f.ShowDialog(owner);
    }

    public static void ShowAuditDialog(IWin32Window owner)
    {
        using var f = new Form
        {
            Text = "Storico Verifiche e Deploy — FireGate",
            Icon = GraphicsHelpers.LoadEmbeddedAppIcon(),
            Size = new Size(780, 480),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = UiPalette.WindowBg,
            Font = new Font("Segoe UI", 9.5f)
        };

        var entries = RegistryService.ReadAudit(80);
        var lv = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            Font = new Font("Consolas", 9f)
        };
        lv.Columns.Add("Data / Ora", 170);
        lv.Columns.Add("Evento", 190);
        lv.Columns.Add("Progetto", 140);
        lv.Columns.Add("Directory", 240);

        foreach (var e in entries)
        {
            var localTime = DateTimeOffset.TryParse(e.Timestamp, out var dto) ? dto.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : e.Timestamp;
            var item = new ListViewItem(new[]
            {
                localTime,
                $"{e.Action} ({e.Actor})",
                e.ProjectId ?? e.ClientName ?? "-",
                e.Directory ?? "-"
            });
            if (e.Action.Contains("BLOCKED") || e.Action.Contains("REJECTED"))
                item.ForeColor = Color.FromArgb(185, 28, 28);
            lv.Items.Add(item);
        }

        f.Controls.Add(lv);
        f.ShowDialog(owner);
    }
}
#endif
