using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FireGate.Core;

public sealed record LanguageOption(string Code, string DisplayName);

/// <summary>
/// Built-in 8-language localization engine (IT, EN, ES, FR, DE, PT, JA, ZH)
/// with automatic OS UI culture detection and user-extensible ~/.firegate/lang/*.json packs.
/// </summary>
public static class I18n
{
    private static readonly List<LanguageOption> BuiltInLanguages = new()
    {
        new("it", "Italiano"),
        new("en", "English"),
        new("es", "Español"),
        new("fr", "Français"),
        new("de", "Deutsch"),
        new("pt", "Português"),
        new("ja", "日本語"),
        new("zh", "简体中文")
    };

    private static string? _cachedLangCode;
    private static readonly Dictionary<string, Dictionary<string, string>> CustomPacks = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<LanguageOption> GetAvailableLanguages()
    {
        LoadCustomPacks();
        var list = new List<LanguageOption>(BuiltInLanguages);
        foreach (var code in CustomPacks.Keys)
        {
            if (!list.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
            {
                var name = CustomPacks[code].TryGetValue("_language_name", out var dn) ? dn : code.ToUpperInvariant();
                list.Add(new LanguageOption(code.ToLowerInvariant(), name));
            }
        }
        return list;
    }

    public static string CurrentLanguage
    {
        get
        {
            if (_cachedLangCode is not null) return _cachedLangCode;
            var configured = RegistryService.Load().Language;
            _cachedLangCode = ResolveLanguageCode(configured);
            return _cachedLangCode;
        }
    }

    public static void SetLanguage(string code, bool persist = true)
    {
        var normalized = string.IsNullOrWhiteSpace(code) ? "auto" : code.Trim().ToLowerInvariant();
        _cachedLangCode = ResolveLanguageCode(normalized);
        if (persist)
        {
            var store = RegistryService.Load();
            store.Language = normalized;
            RegistryService.Save(store);
        }
    }

    public static void ReloadFromRegistry()
    {
        var configured = RegistryService.Load().Language;
        _cachedLangCode = ResolveLanguageCode(configured);
    }

    public static string ResolveLanguageCode(string? configured)
    {
        LoadCustomPacks();
        if (!string.IsNullOrWhiteSpace(configured) && !string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var c = configured.Trim().ToLowerInvariant();
            if (Translations.ContainsKey(c) || CustomPacks.ContainsKey(c))
                return c;
        }

        var osIso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        if (Translations.ContainsKey(osIso) || CustomPacks.ContainsKey(osIso))
            return osIso;

        return "en";
    }

    public static string T(string key)
    {
        var lang = CurrentLanguage;
        if (CustomPacks.TryGetValue(lang, out var custom) && custom.TryGetValue(key, out var cv))
            return cv;
        if (Translations.TryGetValue(lang, out var dict) && dict.TryGetValue(key, out var val))
            return val;
        if (Translations["en"].TryGetValue(key, out var enVal))
            return enVal;
        return key;
    }

    public static string Tf(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    private static void LoadCustomPacks()
    {
        try
        {
            var langDir = Path.Combine(PathUtils.EnsureDataDir(), "lang");
            if (!Directory.Exists(langDir)) return;
            foreach (var file in Directory.GetFiles(langDir, "*.json"))
            {
                var code = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8), JsonDefaults.Options);
                if (dict is not null) CustomPacks[code] = dict;
            }
        }
        catch { }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["it"] = new()
        {
            ["official_quote"] = "«Il deploy è stato sospeso per evitare che il programmatore pubblichi nuovamente nel posto sbagliato.»",
            ["verified_msg"] = "Ambiente verificato. Identità, progetto, directory e policy target coincidono.",
            ["app_title"] = "FireGate™ — Gestore Progetti Firebase e Scudo Deploy",
            ["shield_active"] = "SCUDO FIREGATE: ATTIVO",
            ["badge_protected"] = "  {0} / {1} PROTETTI  ",
            ["header_sub"] = "Cassaforte DPAPI  |  MCP & CLI attivi  |  Trascina il file .json sulla riga del progetto",
            ["btn_new_project"] = "+ Nuovo Progetto",
            ["btn_scan"] = "Scansiona Cartelle",
            ["legend_title"] = "Legenda:",
            ["legend_white"] = "Bianco = Manca JSON",
            ["legend_green"] = "Verdino = Protetta (Sicura)",
            ["legend_amber"] = "Arancio = Bloccata (_OLD)",
            ["chk_startup"] = "Avvia con Windows (Tray)",
            ["chk_popup"] = "Conferma popup pre-deploy",
            ["btn_traps"] = "Trappole ({0})",
            ["btn_guide"] = "Guida JSON",
            ["btn_audit"] = "Storico",
            ["tag_protected"] = "  • PROTETTO",
            ["tag_quarantined"] = "  • BLOCCATO (ARCHIVIO)",
            ["tag_pending"] = "  • NUOVO (IN ATTESA DI JSON)",
            ["row_protected_line2"] = "Progetto Firebase: {0}   |   Autorizzato: {1}",
            ["row_quarantined_line2"] = "Qualsiasi deploy da questa cartella è bloccato. ({0})",
            ["row_detected_prefix"] = "Progetto rilevato: {0}  —  ",
            ["row_drop_hint"] = "Clicca su questa riga o trascina qui il file .json per proteggere il progetto",
            ["row_btn_protected"] = "Protetta · JSON Attivo",
            ["row_btn_quarantined"] = "Bloccata (Gestisci)",
            ["row_btn_unlinked"] = "Non configurata (Carica JSON)",
            ["perm_all"] = "Tutto (Sito, DB, Functions)",
            ["perm_hosting"] = "Sito Web",
            ["perm_db"] = "Regole DB",
            ["perm_fn"] = "Functions",
            ["tray_open"] = "Apri FireGate",
            ["tray_new"] = "+ Nuovo Progetto...",
            ["tray_rescan"] = "Riscansiona Cartelle",
            ["tray_exit"] = "Esci definitivamente",
            ["tray_balloon_title"] = "FireGate resta attivo in System Tray",
            ["tray_balloon_body"] = "Doppio clic sull'icona per riaprire, oppure tasto destro -> Esci definitivamente.",
            ["wiz_win_title"] = "Configurazione Progetto — {0}",
            ["wiz_head_edit"] = "Progetto Protetto · Modifica Impostazioni",
            ["wiz_head_link"] = "Collega File JSON di Firebase",
            ["wiz_lbl_name"] = "1. Nome Progetto / Cliente:",
            ["wiz_lbl_json"] = "2. File Chiave JSON di Firebase (Service Account):",
            ["wiz_lnk_help"] = "Come scarico il .json?",
            ["wiz_btn_pick"] = "Scegli file .json...",
            ["wiz_json_ready"] = "File JSON pronto!\nProgetto rilevato: {0}\n(Dopo il salvataggio puoi eliminare il file scaricato)",
            ["wiz_json_active"] = "Chiave cifrata attiva nel Vault DPAPI!\nProgetto: {0}\n({1})",
            ["wiz_json_empty"] = "Trascina qui sopra il file .json scaricato da Firebase\noppure clicca 'Scegli file .json...' a destra.",
            ["wiz_lbl_targets"] = "3. Cosa è autorizzato a pubblicare questo progetto?",
            ["wiz_chk_hosting"] = "Sito Web (Firebase Hosting)",
            ["wiz_chk_db"] = "Database e Regole di Sicurezza (Firestore / Storage)",
            ["wiz_chk_fn"] = "Codice Backend (Cloud Functions)",
            ["wiz_btn_quarantine"] = "Blocca (Vecchia / _OLD)",
            ["wiz_btn_unquarantine"] = "Sblocca Archivio",
            ["btn_cancel"] = "Annulla",
            ["btn_save_activate"] = "Salva e Attiva",
            ["btn_close"] = "Chiudi",
            ["wiz_err_invalid_sa"] = "Questo file non è una chiave Service Account valida di Firebase (manca 'type: service_account' o 'project_id').",
            ["wiz_err_no_target"] = "Spunta almeno un servizio autorizzato (es. Sito Web o Database).",
            ["wiz_err_missing_json"] = "Prima di attivare la protezione devi scegliere o trascinare il file .json di Firebase!",
            ["new_win_title"] = "Nuovo Progetto Firebase",
            ["new_head"] = "Inizializza Nuovo Progetto Locale",
            ["new_sub"] = "Scegli o crea la cartella: comparirà in lista pronta per ricevere il file .json.",
            ["new_lbl_dir"] = "Cartella del progetto:",
            ["new_btn_browse"] = "Sfoglia...",
            ["new_lbl_name"] = "Nome progetto / cliente:",
            ["new_chk_hosting"] = "Prepara Sito Web (Hosting)",
            ["new_chk_db"] = "Prepara Regole Database (Firestore)",
            ["new_chk_fn"] = "Usa anche Cloud Functions",
            ["new_btn_create"] = "Crea Progetto",
            ["pop_win_title"] = "FireGate™ — Richiesta Autorizzazione Deploy",
            ["pop_head"] = "CONFERMA PRE-OPERATIVA DI DEPLOY",
            ["pop_actor"] = "Richiesto da: {0}  •  Controllo sicurezza superato",
            ["pop_details"] = "Cliente / Nome :  {0}\nProgetto Cloud :  {1}\nBersaglio      :  --only {2}\nCartella Locale:  {3}\nChiave Vault   :  {4}",
            ["pop_btn_block"] = "Blocca Deploy",
            ["pop_btn_approve"] = "Approva e Pubblica",
            ["pop_msgbox_deploy"] = "RICHIESTA DI DEPLOY FIREBASE ({0})\n\nCliente:    {1}\nProgetto:   {2}\nIdentità:   {3}\nDirectory:  {4}\nBersagli:   {5}\n\nConfermi l'esecuzione effettiva del deploy?",
            ["pop_msgbox_policy"] = "RICHIESTA MODIFICA POLICY DI SICUREZZA ({0})\n\nOperazione: {1}\nDirectory:  {2}\nDettagli:   {3}\n\nConfermi questa modifica alle regole FireGate?",
            ["rep_header_fail"] = "VERIFICA PRE-OPERATIVA\nAnomalia",
            ["rep_lbl_account"] = "ACCOUNT AUTENTICATO",
            ["rep_lbl_project"] = "PROGETTO SELEZIONATO",
            ["rep_lbl_dir"] = "DIRECTORY LOCALE",
            ["rep_unverified"] = "CORRISPONDENZA NON VERIFICATA",
            ["rep_suspended_desc"] = "Operazione sospesa. Prima di procedere, verificare l'identità dell'ambiente.",
            ["rep_header_ok"] = "VERIFICA PRE-OPERATIVA: CONFORME [OK]",
            ["guide_win_title"] = "Guida Rapida — Come scaricare il file .json da Firebase",
            ["guide_body"] = "METODO 1 — Rapido da Firebase Console:\n  1. Apri console.firebase.google.com ed entra nel progetto.\n  2. Clicca Ingranaggio -> Impostazioni progetto -> Account di servizio.\n  3. Clicca 'Genera nuova chiave privata' per scaricare il file .json.\n  4. Per il primo deploy: clicca 'Gestisci autorizzazioni account di servizio' -> IAM -> aggiungi il ruolo 'Firebase Admin' (o 'Firebase Hosting Admin').\n\nMETODO 2 — Da Google Cloud IAM (Permessi minimi):\n  1. Apri console.cloud.google.com/iam-admin/serviceaccounts e scegli il progetto.\n  2. Clicca sull'account (o '+ Crea account di servizio') -> scheda 'Chiavi (Keys)'.\n  3. Clicca 'Aggiungi chiave -> Crea nuova chiave -> JSON'.\n\nDOPO IL CARICAMENTO IN FIREGATE:\n  • Il file è cifrato con Windows DPAPI: elimina pure il .json dalla cartella Download!\n  • Esegui una volta 'firebase logout' nel terminale per bloccare ogni accesso esterno.",
            ["audit_win_title"] = "Storico Verifiche e Deploy — FireGate"
        },

        ["en"] = new()
        {
            ["official_quote"] = "\"Deployment suspended to prevent the developer from publishing to the wrong place yet again.\"",
            ["verified_msg"] = "Environment verified. Identity, project, directory, and target policy match.",
            ["app_title"] = "FireGate™ — Firebase Project Manager & Deploy Shield",
            ["shield_active"] = "FIREGATE SHIELD: ACTIVE",
            ["badge_protected"] = "  {0} / {1} PROTECTED  ",
            ["header_sub"] = "DPAPI Vault Active  |  MCP & CLI Connected  |  Drop a .json key onto any project row",
            ["btn_new_project"] = "+ New Project",
            ["btn_scan"] = "Scan Folders",
            ["legend_title"] = "Legend:",
            ["legend_white"] = "White = Needs JSON Key",
            ["legend_green"] = "Green = Protected (Safe)",
            ["legend_amber"] = "Orange = Quarantined (_OLD)",
            ["chk_startup"] = "Start with Windows (Tray)",
            ["chk_popup"] = "Confirm popup before deploy",
            ["btn_traps"] = "Traps ({0})",
            ["btn_guide"] = "JSON Guide",
            ["btn_audit"] = "Audit Log",
            ["tag_protected"] = "  • PROTECTED",
            ["tag_quarantined"] = "  • BLOCKED (ARCHIVE)",
            ["tag_pending"] = "  • NEW (WAITING FOR JSON)",
            ["row_protected_line2"] = "Firebase Project: {0}   |   Allowed: {1}",
            ["row_quarantined_line2"] = "All deployments from this folder are permanently blocked. ({0})",
            ["row_detected_prefix"] = "Detected project: {0}  —  ",
            ["row_drop_hint"] = "Click this row or drag & drop its Firebase .json key here to protect it",
            ["row_btn_protected"] = "Protected · JSON Active",
            ["row_btn_quarantined"] = "Blocked (Manage)",
            ["row_btn_unlinked"] = "Unconfigured (Load JSON)",
            ["perm_all"] = "All Targets (Web, DB, Functions)",
            ["perm_hosting"] = "Website",
            ["perm_db"] = "DB Rules",
            ["perm_fn"] = "Functions",
            ["tray_open"] = "Open FireGate",
            ["tray_new"] = "+ New Project...",
            ["tray_rescan"] = "Rescan Folders",
            ["tray_exit"] = "Exit FireGate",
            ["tray_balloon_title"] = "FireGate is running in the System Tray",
            ["tray_balloon_body"] = "Double-click the tray icon to reopen, or right-click -> Exit FireGate.",
            ["wiz_win_title"] = "Project Setup — {0}",
            ["wiz_head_edit"] = "Protected Project · Edit Settings",
            ["wiz_head_link"] = "Link Firebase Service Account JSON",
            ["wiz_lbl_name"] = "1. Project / Client Name:",
            ["wiz_lbl_json"] = "2. Firebase Service Account Key (.json):",
            ["wiz_lnk_help"] = "How do I get the .json?",
            ["wiz_btn_pick"] = "Choose .json file...",
            ["wiz_json_ready"] = "JSON key ready!\nDetected project: {0}\n(Delete the downloaded file after saving)",
            ["wiz_json_active"] = "Encrypted key active in DPAPI Vault!\nProject: {0}\n({1})",
            ["wiz_json_empty"] = "Drag & drop your Firebase .json file here\nor click 'Choose .json file...' on the right.",
            ["wiz_lbl_targets"] = "3. What is this project allowed to deploy?",
            ["wiz_chk_hosting"] = "Website (Firebase Hosting)",
            ["wiz_chk_db"] = "Database & Storage Security Rules (Firestore / Storage)",
            ["wiz_chk_fn"] = "Backend Code (Cloud Functions)",
            ["wiz_btn_quarantine"] = "Quarantine (Old / _OLD)",
            ["wiz_btn_unquarantine"] = "Release Quarantine",
            ["btn_cancel"] = "Cancel",
            ["btn_save_activate"] = "Save & Protect",
            ["btn_close"] = "Close",
            ["wiz_err_invalid_sa"] = "This file is not a valid Firebase Service Account key (missing 'type: service_account' or 'project_id').",
            ["wiz_err_no_target"] = "Select at least one allowed service (e.g. Website or Database Rules).",
            ["wiz_err_missing_json"] = "Please select or drop the Firebase Service Account .json file first!",
            ["new_win_title"] = "New Firebase Project",
            ["new_head"] = "Initialize Local Firebase Project",
            ["new_sub"] = "Pick or create a folder: it will appear in the list ready for its Firebase .json key.",
            ["new_lbl_dir"] = "Project folder:",
            ["new_btn_browse"] = "Browse...",
            ["new_lbl_name"] = "Project / client name:",
            ["new_chk_hosting"] = "Scaffold Website (Hosting)",
            ["new_chk_db"] = "Scaffold Database Rules (Firestore)",
            ["new_chk_fn"] = "Include Cloud Functions",
            ["new_btn_create"] = "Create Project",
            ["pop_win_title"] = "FireGate™ — Deployment Approval Required",
            ["pop_head"] = "PRE-DEPLOYMENT CONFIRMATION",
            ["pop_actor"] = "Requested by: {0}  •  Safety policy checks passed",
            ["pop_details"] = "Client / Name  :  {0}\nCloud Project  :  {1}\nTarget         :  --only {2}\nLocal Folder   :  {3}\nVault Identity :  {4}",
            ["pop_btn_block"] = "Block Deploy",
            ["pop_btn_approve"] = "Approve & Deploy",
            ["pop_msgbox_deploy"] = "FIREBASE DEPLOY REQUEST ({0})\n\nClient:     {1}\nProject:    {2}\nIdentity:   {3}\nDirectory:  {4}\nTargets:    {5}\n\nDo you approve executing this deployment?",
            ["pop_msgbox_policy"] = "SECURITY POLICY CHANGE REQUEST ({0})\n\nOperation:  {1}\nDirectory:  {2}\nDetails:    {3}\n\nDo you approve changing these FireGate protection rules?",
            ["rep_header_fail"] = "PRE-OPERATIVE VERIFICATION\nAnomaly",
            ["rep_lbl_account"] = "AUTHENTICATED IDENTITY",
            ["rep_lbl_project"] = "SELECTED PROJECT",
            ["rep_lbl_dir"] = "LOCAL DIRECTORY",
            ["rep_unverified"] = "UNVERIFIED BINDING",
            ["rep_suspended_desc"] = "Operation suspended. Verify environment identity before proceeding.",
            ["rep_header_ok"] = "PRE-OPERATIVE VERIFICATION: VERIFIED [OK]",
            ["guide_win_title"] = "Quick Guide — How to get your Firebase .json key",
            ["guide_body"] = "METHOD 1 — Quick download from Firebase Console:\n  1. Open console.firebase.google.com and select your project.\n  2. Click Gear icon -> Project settings -> Service accounts.\n  3. Click 'Generate new private key' to download the .json file.\n  4. For deployments: click 'Manage service account permissions' -> IAM -> add 'Firebase Admin' (or 'Firebase Hosting Admin').\n\nMETHOD 2 — Least-privilege Service Account in Google Cloud IAM:\n  1. Open console.cloud.google.com/iam-admin/serviceaccounts and pick the project.\n  2. Select an account (or '+ Create service account') -> 'Keys' tab.\n  3. Click 'Add key -> Create new key -> JSON'.\n\nAFTER IMPORTING INTO FIREGATE:\n  • Your key is encrypted via Windows DPAPI: delete the plaintext .json from Downloads!\n  • Run 'firebase logout' once globally so raw CLI runs outside FireGate have zero credentials.",
            ["audit_win_title"] = "Deployment & Security Audit Log — FireGate"
        },

        ["es"] = new()
        {
            ["official_quote"] = "«El despliegue ha sido suspendido para evitar que el programador vuelva a publicar en el lugar equivocado.»",
            ["verified_msg"] = "Entorno verificado. Identidad, proyecto, directorio y política coinciden.",
            ["app_title"] = "FireGate™ — Gestor de Proyectos Firebase y Escudo de Despliegue",
            ["shield_active"] = "ESCUDO FIREGATE: ACTIVO",
            ["badge_protected"] = "  {0} / {1} PROTEGIDOS  ",
            ["header_sub"] = "Bóveda DPAPI Activa  |  MCP y CLI conectados  |  Arrastra el archivo .json a una fila",
            ["btn_new_project"] = "+ Nuevo Proyecto",
            ["btn_scan"] = "Escanear Carpetas",
            ["legend_title"] = "Leyenda:",
            ["legend_white"] = "Blanco = Falta JSON",
            ["legend_green"] = "Verde = Protegido (Seguro)",
            ["legend_amber"] = "Naranja = Bloqueado (_OLD)",
            ["chk_startup"] = "Iniciar con Windows (Tray)",
            ["chk_popup"] = "Confirmar popup antes de desplegar",
            ["btn_traps"] = "Trampas ({0})",
            ["btn_guide"] = "Guía JSON",
            ["btn_audit"] = "Historial",
            ["tag_protected"] = "  • PROTEGIDO",
            ["tag_quarantined"] = "  • BLOQUEADO (ARCHIVO)",
            ["tag_pending"] = "  • NUEVO (ESPERANDO JSON)",
            ["row_protected_line2"] = "Proyecto Firebase: {0}   |   Permitido: {1}",
            ["row_quarantined_line2"] = "Cualquier despliegue desde esta carpeta está bloqueado. ({0})",
            ["row_detected_prefix"] = "Proyecto detectado: {0}  —  ",
            ["row_drop_hint"] = "Haz clic aquí o arrastra el archivo .json de Firebase para proteger el proyecto",
            ["row_btn_protected"] = "Protegido · JSON Activo",
            ["row_btn_quarantined"] = "Bloqueado (Gestionar)",
            ["row_btn_unlinked"] = "Sin configurar (Cargar JSON)",
            ["perm_all"] = "Todo (Web, BD, Functions)",
            ["perm_hosting"] = "Sitio Web",
            ["perm_db"] = "Reglas BD",
            ["perm_fn"] = "Functions",
            ["wiz_head_edit"] = "Proyecto Protegido · Editar Ajustes",
            ["wiz_head_link"] = "Vincular Archivo JSON de Firebase",
            ["wiz_lbl_name"] = "1. Nombre del Proyecto / Cliente:",
            ["wiz_lbl_json"] = "2. Clave JSON de Cuenta de Servicio Firebase:",
            ["wiz_lnk_help"] = "¿Cómo descargo el .json?",
            ["wiz_btn_pick"] = "Elegir .json...",
            ["wiz_lbl_targets"] = "3. ¿Qué servicios puede publicar este proyecto?",
            ["wiz_chk_hosting"] = "Sitio Web (Firebase Hosting)",
            ["wiz_chk_db"] = "Base de Datos y Reglas (Firestore / Storage)",
            ["wiz_chk_fn"] = "Backend (Cloud Functions)",
            ["wiz_btn_quarantine"] = "Bloquear (_OLD)",
            ["wiz_btn_unquarantine"] = "Desbloquear",
            ["btn_cancel"] = "Cancelar",
            ["btn_save_activate"] = "Guardar y Activar",
            ["btn_close"] = "Cerrar",
            ["pop_win_title"] = "FireGate™ — Confirmación de Despliegue",
            ["pop_head"] = "CONFIRMACIÓN PREVIA AL DESPLIEGUE",
            ["pop_btn_block"] = "Bloquear",
            ["pop_btn_approve"] = "Aprobar y Publicar"
        },

        ["fr"] = new()
        {
            ["official_quote"] = "« Le déploiement a été suspendu pour éviter que le développeur ne publie encore une fois au mauvais endroit. »",
            ["verified_msg"] = "Environnement vérifié. Identité, projet, répertoire et politique concordent.",
            ["app_title"] = "FireGate™ — Gestionnaire Firebase & Bouclier de Déploiement",
            ["shield_active"] = "BOUCLIER FIREGATE : ACTIF",
            ["badge_protected"] = "  {0} / {1} PROTÉGÉS  ",
            ["header_sub"] = "Coffre DPAPI Actif  |  MCP & CLI connectés  |  Glissez le fichier .json sur une ligne",
            ["btn_new_project"] = "+ Nouveau Projet",
            ["btn_scan"] = "Scanner Dossiers",
            ["legend_title"] = "Légende :",
            ["legend_white"] = "Blanc = JSON manquant",
            ["legend_green"] = "Vert = Protégé (Sûr)",
            ["legend_amber"] = "Orange = Bloqué (_OLD)",
            ["chk_startup"] = "Démarrer avec Windows (Tray)",
            ["chk_popup"] = "Popup de confirmation avant déploiement",
            ["btn_traps"] = "Pièges ({0})",
            ["btn_guide"] = "Guide JSON",
            ["btn_audit"] = "Historique",
            ["tag_protected"] = "  • PROTÉGÉ",
            ["tag_quarantined"] = "  • BLOQUÉ (ARCHIVE)",
            ["tag_pending"] = "  • NOUVEAU (ATTENTE JSON)",
            ["row_protected_line2"] = "Projet Firebase : {0}   |   Autorisé : {1}",
            ["row_drop_hint"] = "Cliquez sur cette ligne ou déposez le fichier .json Firebase ici",
            ["row_btn_protected"] = "Protégé · JSON Actif",
            ["row_btn_quarantined"] = "Bloqué (Gérer)",
            ["row_btn_unlinked"] = "Non configuré (Charger JSON)",
            ["perm_hosting"] = "Site Web",
            ["perm_db"] = "Règles BD",
            ["perm_fn"] = "Functions",
            ["btn_cancel"] = "Annuler",
            ["btn_save_activate"] = "Enregistrer",
            ["btn_close"] = "Fermer",
            ["pop_head"] = "CONFIRMATION DE DÉPLOIEMENT",
            ["pop_btn_block"] = "Bloquer",
            ["pop_btn_approve"] = "Approuver et Publier"
        },

        ["de"] = new()
        {
            ["official_quote"] = "„Deployment ausgesetzt, um zu verhindern, dass der Entwickler erneut am falschen Ort veröffentlicht.“",
            ["verified_msg"] = "Umgebung verifiziert. Identität, Projekt, Verzeichnis und Richtlinie stimmen überein.",
            ["app_title"] = "FireGate™ — Firebase-Projektmanager & Deployment-Schutz",
            ["shield_active"] = "FIREGATE-SCHUTZ: AKTIV",
            ["badge_protected"] = "  {0} / {1} GESCHÜTZT  ",
            ["header_sub"] = "DPAPI-Tresor Aktiv  |  MCP & CLI verbunden  |  .json-Datei auf eine Zeile ziehen",
            ["btn_new_project"] = "+ Neues Projekt",
            ["btn_scan"] = "Ordner Scannen",
            ["legend_title"] = "Legende:",
            ["legend_white"] = "Weiß = JSON fehlt",
            ["legend_green"] = "Grün = Geschützt (Sicher)",
            ["legend_amber"] = "Orange = Gesperrt (_OLD)",
            ["chk_startup"] = "Mit Windows starten (Tray)",
            ["chk_popup"] = "Popup-Bestätigung vor Deploy",
            ["btn_traps"] = "Fallen ({0})",
            ["btn_guide"] = "JSON-Hilfe",
            ["btn_audit"] = "Protokoll",
            ["tag_protected"] = "  • GESCHÜTZT",
            ["tag_quarantined"] = "  • GESPERRT (ARCHIV)",
            ["tag_pending"] = "  • NEU (WARTET AUF JSON)",
            ["row_protected_line2"] = "Firebase-Projekt: {0}   |   Erlaubt: {1}",
            ["row_drop_hint"] = "Zeile anklicken oder Firebase-.json-Schlüssel hierher ziehen",
            ["row_btn_protected"] = "Geschützt · JSON Aktiv",
            ["row_btn_quarantined"] = "Gesperrt (Verwalten)",
            ["row_btn_unlinked"] = "Nicht konfiguriert (JSON laden)",
            ["perm_hosting"] = "Webseite",
            ["perm_db"] = "DB-Regeln",
            ["perm_fn"] = "Functions",
            ["btn_cancel"] = "Abbrechen",
            ["btn_save_activate"] = "Speichern & Schützen",
            ["btn_close"] = "Schließen",
            ["pop_head"] = "DEPLOYMENT-BESTÄTIGUNG",
            ["pop_btn_block"] = "Blockieren",
            ["pop_btn_approve"] = "Freigeben & Deployen"
        },

        ["pt"] = new()
        {
            ["official_quote"] = "«O deploy foi suspenso para evitar que o programador publique novamente no lugar errado.»",
            ["verified_msg"] = "Ambiente verificado. Identidade, projeto, diretório e política coincidem.",
            ["app_title"] = "FireGate™ — Gerenciador Firebase e Escudo de Deploy",
            ["shield_active"] = "ESCUDO FIREGATE: ATIVO",
            ["badge_protected"] = "  {0} / {1} PROTEGIDOS  ",
            ["header_sub"] = "Cofre DPAPI Ativo  |  MCP e CLI conectados  |  Arraste o arquivo .json para uma linha",
            ["btn_new_project"] = "+ Novo Projeto",
            ["btn_scan"] = "Escanear Pastas",
            ["legend_title"] = "Legenda:",
            ["legend_white"] = "Branco = Falta JSON",
            ["legend_green"] = "Verde = Protegido (Seguro)",
            ["legend_amber"] = "Laranja = Bloqueado (_OLD)",
            ["chk_startup"] = "Iniciar com Windows (Tray)",
            ["chk_popup"] = "Confirmar popup antes do deploy",
            ["btn_traps"] = "Armadilhas ({0})",
            ["btn_guide"] = "Guia JSON",
            ["btn_audit"] = "Histórico",
            ["tag_protected"] = "  • PROTEGIDO",
            ["tag_quarantined"] = "  • BLOQUEADO (ARQUIVO)",
            ["tag_pending"] = "  • NOVO (AGUARDANDO JSON)",
            ["row_protected_line2"] = "Projeto Firebase: {0}   |   Permitido: {1}",
            ["row_drop_hint"] = "Clique nesta linha ou arraste o arquivo .json do Firebase aqui",
            ["row_btn_protected"] = "Protegido · JSON Ativo",
            ["row_btn_quarantined"] = "Bloqueado (Gerenciar)",
            ["row_btn_unlinked"] = "Não configurado (Carregar JSON)",
            ["perm_hosting"] = "Site Web",
            ["perm_db"] = "Regras BD",
            ["perm_fn"] = "Functions",
            ["btn_cancel"] = "Cancelar",
            ["btn_save_activate"] = "Salvar e Ativar",
            ["btn_close"] = "Fechar",
            ["pop_head"] = "CONFIRMAÇÃO DE DEPLOY",
            ["pop_btn_block"] = "Bloquear Deploy",
            ["pop_btn_approve"] = "Aprovar e Publicar"
        },

        ["ja"] = new()
        {
            ["official_quote"] = "「開発者がまた間違った場所に公開してしまうのを防ぐため、デプロイは一時停止されました。」",
            ["verified_msg"] = "環境が確認されました。ID、プロジェクト、ディレクトリ、ターゲットポリシーが一致しています。",
            ["app_title"] = "FireGate™ — Firebase プロジェクト管理 & デプロイ保護シールド",
            ["shield_active"] = "FIREGATE シールド: 有効",
            ["badge_protected"] = "  {0} / {1} 保護済み  ",
            ["header_sub"] = "DPAPI 暗号化ボールト有効  |  MCP & CLI 接続済み  |  行に .json キーをドロップ",
            ["btn_new_project"] = "+ 新規プロジェクト",
            ["btn_scan"] = "フォルダスキャン",
            ["legend_title"] = "凡例:",
            ["legend_white"] = "白 = JSON 未設定",
            ["legend_green"] = "緑 = 保護済み (安全)",
            ["legend_amber"] = "橙 = 隔離ブロック (_OLD)",
            ["chk_startup"] = "Windows 起動時に常駐",
            ["chk_popup"] = "デプロイ前に確認ポップアップを表示",
            ["btn_traps"] = "罠 ({0})",
            ["btn_guide"] = "JSON ガイド",
            ["btn_audit"] = "監査ログ",
            ["tag_protected"] = "  • 保護済み",
            ["tag_quarantined"] = "  • ブロック済み (アーカイブ)",
            ["tag_pending"] = "  • 新規 (JSON 待機中)",
            ["row_protected_line2"] = "Firebase プロジェクト: {0}   |   許可ターゲット: {1}",
            ["row_drop_hint"] = "この行をクリックするか Firebase .json キーをここにドロップして保護を有効化",
            ["row_btn_protected"] = "保護済み · JSON 有効",
            ["row_btn_quarantined"] = "ブロック中 (管理)",
            ["row_btn_unlinked"] = "未設定 (JSON を登録)",
            ["perm_hosting"] = "Webサイト",
            ["perm_db"] = "DBルール",
            ["perm_fn"] = "Functions",
            ["btn_cancel"] = "キャンセル",
            ["btn_save_activate"] = "保存して有効化",
            ["btn_close"] = "閉じる",
            ["pop_head"] = "デプロイ前の最終確認",
            ["pop_btn_block"] = "ブロック",
            ["pop_btn_approve"] = "承認してデプロイ"
        },

        ["zh"] = new()
        {
            ["official_quote"] = "“部署已暂停，以防止程序员再次发布到错误的地方。”",
            ["verified_msg"] = "环境已验证。身份、项目、目录及目标策略均匹配。",
            ["app_title"] = "FireGate™ — Firebase 项目管理与部署安全盾",
            ["shield_active"] = "FIREGATE 安全盾：已激活",
            ["badge_protected"] = "  {0} / {1} 已保护  ",
            ["header_sub"] = "DPAPI 加密金库已启用  |  MCP 与 CLI 已连接  |  将 .json 密钥拖放到项目行",
            ["btn_new_project"] = "+ 新建项目",
            ["btn_scan"] = "扫描文件夹",
            ["legend_title"] = "图例：",
            ["legend_white"] = "白色 = 待绑定 JSON",
            ["legend_green"] = "绿色 = 已保护 (安全)",
            ["legend_amber"] = "橙色 = 已隔离 (_OLD)",
            ["chk_startup"] = "随 Windows 启动 (托盘)",
            ["chk_popup"] = "部署前弹窗确认",
            ["btn_traps"] = "陷阱 ({0})",
            ["btn_guide"] = "JSON 指南",
            ["btn_audit"] = "审计日志",
            ["tag_protected"] = "  • 已保护",
            ["tag_quarantined"] = "  • 已封锁 (归档)",
            ["tag_pending"] = "  • 新项目 (等待 JSON)",
            ["row_protected_line2"] = "Firebase 项目: {0}   |   允许部署: {1}",
            ["row_drop_hint"] = "点击此行或将 Firebase .json 服务账号文件拖放到此处以启用保护",
            ["row_btn_protected"] = "已保护 · JSON 已激活",
            ["row_btn_quarantined"] = "已封锁 (管理)",
            ["row_btn_unlinked"] = "未配置 (加载 JSON)",
            ["perm_hosting"] = "网站 Hosting",
            ["perm_db"] = "数据库规则",
            ["perm_fn"] = "云函数",
            ["btn_cancel"] = "取消",
            ["btn_save_activate"] = "保存并启用",
            ["btn_close"] = "关闭",
            ["pop_head"] = "部署前安全确认",
            ["pop_btn_block"] = "拦截部署",
            ["pop_btn_approve"] = "批准并发布"
        }
    };
}
