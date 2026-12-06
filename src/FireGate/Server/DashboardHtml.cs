namespace FireGate.Server;

public static class DashboardHtml
{
    public static string Render(string sessionToken) => Template.Replace("__FIREGATE_TOKEN__", sessionToken);

    private const string Template = """
<!DOCTYPE html>
<html lang="it">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <link rel="icon" type="image/x-icon" href="/favicon.ico" />
  <title>FireGate · Firebase Deploy Safety Gate & DPAPI Vault</title>
  <style>
    :root {
      --bg: #0b0d12;
      --panel: #131720;
      --panel-2: #1a202c;
      --border: #2a3346;
      --text: #e8edf5;
      --muted: #93a0b8;
      --ok: #10b981;
      --ok-bg: rgba(16, 185, 129, 0.12);
      --danger: #ef4444;
      --danger-bg: rgba(239, 68, 68, 0.12);
      --warn: #f59e0b;
      --warn-bg: rgba(245, 158, 11, 0.12);
      --quarantine: #a855f7;
      --quarantine-bg: rgba(168, 85, 247, 0.12);
      --accent: #38bdf8;
      --mono: "Cascadia Code", "JetBrains Mono", Consolas, monospace;
      --sans: "Segoe UI", system-ui, -apple-system, sans-serif;
    }
    * { box-sizing: border-box; }
    body { margin: 0; background: var(--bg); color: var(--text); font-family: var(--sans); line-height: 1.45; }
    header {
      background: #0f131b; border-bottom: 1px solid var(--border);
      padding: 16px 28px; display: flex; justify-content: space-between; align-items: center; gap: 16px; flex-wrap: wrap;
    }
    .brand { display: flex; align-items: center; gap: 14px; }
    .stamp {
      font-family: var(--mono); font-size: 11px; font-weight: 700; text-transform: uppercase;
      letter-spacing: 0.1em; padding: 5px 10px; border-radius: 4px;
      border: 1px solid var(--warn); color: var(--warn); background: var(--warn-bg);
    }
    h1 { margin: 0; font-size: 20px; }
    .sub { font-size: 13px; color: var(--muted); }
    main { max-width: 1300px; margin: 0 auto; padding: 24px 28px 64px; display: flex; flex-direction: column; gap: 22px; }
    .card { background: var(--panel); border: 1px solid var(--border); border-radius: 8px; padding: 18px 20px; }
    .sec-title {
      font-family: var(--mono); font-size: 12.5px; text-transform: uppercase; letter-spacing: 0.08em;
      color: var(--muted); margin-bottom: 12px; display: flex; justify-content: space-between; align-items: center; gap: 10px;
    }
    button {
      background: var(--panel-2); color: var(--text); border: 1px solid var(--border);
      padding: 7px 13px; border-radius: 5px; font-size: 13px; cursor: pointer; font-weight: 500;
    }
    button:hover { border-color: var(--accent); background: #232b3b; }
    button.primary { background: #0284c7; border-color: #38bdf8; color: #fff; }
    button.primary:hover { background: #0369a1; }
    button.danger-btn { border-color: rgba(239,68,68,0.5); color: #fca5a5; }
    button.danger-btn:hover { background: var(--danger-bg); border-color: var(--danger); }
    .badge {
      font-family: var(--mono); font-size: 11px; font-weight: 700; padding: 3px 8px;
      border-radius: 4px; text-transform: uppercase;
    }
    .badge.ok { background: var(--ok-bg); color: var(--ok); border: 1px solid rgba(16,185,129,0.35); }
    .badge.danger { background: var(--danger-bg); color: var(--danger); border: 1px solid rgba(239,68,68,0.35); }
    .badge.quarantine { background: var(--quarantine-bg); color: var(--quarantine); border: 1px solid rgba(168,85,247,0.35); }
    .badge.info { background: rgba(56,189,248,0.12); color: var(--accent); border: 1px solid rgba(56,189,248,0.35); }
    .vault-grid { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
    .key-chip {
      background: var(--panel-2); border: 1px solid var(--border); border-radius: 6px;
      padding: 9px 13px; display: flex; align-items: center; gap: 12px; font-size: 13px;
    }
    .mono { font-family: var(--mono); }
    .proj-grid { display: grid; gap: 16px; }
    .proj-card {
      background: var(--panel); border: 1px solid var(--border); border-left: 4px solid var(--danger);
      border-radius: 8px; padding: 18px 20px; display: grid; grid-template-columns: 1.35fr 1fr; gap: 20px;
    }
    .proj-card.verified { border-left-color: var(--ok); }
    .proj-card.quarantined { border-left-color: var(--quarantine); opacity: 0.88; }
    @media (max-width: 980px) { .proj-card { grid-template-columns: 1fr; } }
    .checks { margin-top: 12px; display: grid; gap: 7px; font-size: 13px; }
    .check-row {
      background: var(--panel-2); border: 1px solid var(--border); border-radius: 5px;
      padding: 8px 11px; display: grid; grid-template-columns: 165px 1fr; gap: 10px;
    }
    .verdict {
      background: #0e1219; border: 1px solid var(--border); border-radius: 6px; padding: 14px 16px;
      font-family: var(--mono); font-size: 12.5px; display: flex; flex-direction: column; justify-content: space-between; gap: 10px;
    }
    .verdict.suspended { border-color: rgba(239,68,68,0.5); background: rgba(239,68,68,0.05); }
    .verdict.verified { border-color: rgba(16,185,129,0.5); background: rgba(16,185,129,0.05); }
    .quote {
      padding: 9px 12px; border-left: 3px solid var(--danger); background: rgba(0,0,0,0.35);
      color: #fecaca; font-style: italic;
    }
    .trap-banner {
      background: var(--warn-bg); border: 1px solid var(--warn); border-radius: 8px; padding: 14px 18px;
      display: flex; flex-direction: column; gap: 8px;
    }
    .modal-bg {
      position: fixed; inset: 0; background: rgba(0,0,0,0.75); display: none;
      align-items: center; justify-content: center; z-index: 50; padding: 16px;
    }
    .modal-bg.open { display: flex; }
    .modal {
      background: var(--panel); border: 1px solid var(--border); border-radius: 8px;
      width: 100%; max-width: 580px; padding: 22px; max-height: 92vh; overflow-y: auto;
    }
    .field { margin-bottom: 13px; display: flex; flex-direction: column; gap: 5px; }
    .field label { font-size: 12px; color: var(--muted); font-family: var(--mono); text-transform: uppercase; }
    .field input[type="text"], .field select, .field textarea {
      background: #0b0d12; border: 1px solid var(--border); color: var(--text);
      padding: 8px 11px; border-radius: 5px; font-family: var(--mono); font-size: 13px;
    }
    .targets-box {
      display: flex; flex-wrap: wrap; gap: 10px; background: #0b0d12; border: 1px solid var(--border);
      padding: 10px 12px; border-radius: 5px;
    }
    .targets-box label {
      text-transform: none; color: var(--text); font-size: 13px; display: flex; align-items: center; gap: 6px; cursor: pointer;
    }
    .audit-list { font-family: var(--mono); font-size: 12px; display: flex; flex-direction: column; gap: 6px; max-height: 250px; overflow-y: auto; }
    .audit-row { padding: 7px 10px; background: var(--panel-2); border-radius: 4px; border-left: 3px solid var(--border); }
    .audit-row.blocked { border-left-color: var(--danger); }
    .audit-row.ok { border-left-color: var(--ok); }
  </style>
</head>
<body>
  <header>
    <div class="brand">
      <img src="/logo.png" alt="FireGate Logo" style="width:44px; height:44px; border-radius:10px; box-shadow:0 0 14px rgba(245,158,11,0.35);" />
      <span class="stamp">FireGate v1.0</span>
      <div>
        <h1>Firebase Safety Gate &amp; DPAPI Vault</h1>
        <div class="sub">3-Way Verification + Service Account Encryption + Allowed Targets Gate + MCP Server</div>
      </div>
    </div>
    <div style="display:flex; gap:10px; align-items:center;">
      <span id="platformBadge" class="badge info"></span>
      <button onclick="openGuideModal()">? Guida JSON Firebase</button>
      <button class="primary" onclick="openVaultModal()">+ Carica Service Account (.json)</button>
      <button onclick="loadOverview()">Aggiorna Scansione</button>
    </div>
  </header>

  <main>
    <div id="trapsBox" style="display:none;"></div>

    <section class="card">
      <div class="sec-title">
        <span>1. Cassaforte Service Account Cifrati (DPAPI Vault)</span>
        <span>Le chiavi private non vengono mai salvate in chiaro su disco</span>
      </div>
      <div id="vaultBar" class="vault-grid">Caricamento...</div>
    </section>

    <section>
      <div class="sec-title">
        <span>2. Progetti Firebase Locali &amp; Policy Allowed Targets</span>
        <span id="projCount"></span>
      </div>
      <div id="projGrid" class="proj-grid"></div>
    </section>

    <section class="card">
      <div class="sec-title"><span>3. Registro Storico Verifiche, Blocchi &amp; Richieste MCP (audit.jsonl)</span></div>
      <div id="auditList" class="audit-list"></div>
    </section>
  </main>

  <!-- Modal Import Service Account -->
  <div id="vaultModal" class="modal-bg">
    <div class="modal">
      <h3 style="margin-top:0;">Importa Service Account Firebase nel Vault Cifrato</h3>
      <p style="font-size:13px; color:var(--muted);">
        Seleziona il file <code>.json</code> scaricato da Firebase Console (<em>Impostazioni Progetto &rarr; Account di servizio</em>).
        FireGate lo cifra immediatamente con Windows DPAPI: dopo l'importazione puoi eliminare il file scaricato.
        <a href="#" onclick="closeModals(); openGuideModal(); return false;" style="color:var(--accent);">Non sai dove scaricarlo o che permessi dare? Apri la guida passo-passo.</a>
      </p>
      <div class="field">
        <label>Etichetta Cliente (opzionale)</label>
        <input id="vLabel" type="text" placeholder="Es. Cliente B - Produzione" />
      </div>
      <div class="field">
        <label>Seleziona file .json Service Account</label>
        <input id="vFile" type="file" accept=".json,application/json" onchange="handleSaFile(this)" />
      </div>
      <div class="field">
        <label>Oppure incolla il contenuto JSON</label>
        <textarea id="vJson" rows="5" placeholder='{"type": "service_account", "project_id": "...", ...}'></textarea>
      </div>
      <div style="display:flex; justify-content:flex-end; gap:10px;">
        <button onclick="closeModals()">Annulla</button>
        <button class="primary" onclick="submitVaultImport()">Cifra &amp; Salva nel Vault</button>
      </div>
    </div>
  </div>

  <!-- Modal Guida Service Account -->
  <div id="guideModal" class="modal-bg">
    <div class="modal" style="max-width:700px;">
      <h3 style="margin-top:0;">Come ottenere il file .json del Service Account</h3>
      <div style="font-size:13px; line-height:1.55; display:flex; flex-direction:column; gap:14px;">
        <div style="background:var(--panel-2); border:1px solid var(--border); padding:12px 14px; border-radius:6px;">
          <strong style="color:var(--accent);">1. Metodo Veloce (da Firebase Console)</strong>
          <ol style="margin:6px 0 0 18px; padding:0;">
            <li>Apri <code>console.firebase.google.com</code> ed entra nel progetto del cliente.</li>
            <li>Clicca l'<strong>Ingranaggio &rarr; Impostazioni progetto &rarr; Account di servizio</strong>.</li>
            <li>Clicca <strong>Genera nuova chiave privata</strong> sotto <em>Firebase Admin SDK</em>.</li>
            <li><strong>Importante per il deploy</strong>: clicca in alto a destra <em>Gestisci autorizzazioni account di servizio</em> &rarr; menu <strong>IAM</strong> a sinistra &rarr; matita su <code>firebase-adminsdk-...</code> e aggiungi il ruolo <strong>Amministratore Firebase</strong> (o <em>Amministratore Firebase Hosting</em>).</li>
          </ol>
        </div>

        <div style="background:var(--panel-2); border:1px solid var(--border); padding:12px 14px; border-radius:6px;">
          <strong style="color:var(--ok);">2. Da un Service Account già esistente (Google Cloud)</strong>
          <ol style="margin:6px 0 0 18px; padding:0;">
            <li>Vai su <code>console.cloud.google.com/iam-admin/serviceaccounts</code> e scegli il progetto in alto.</li>
            <li>Clicca sull'email del Service Account esistente &rarr; scheda <strong>Chiavi (Keys)</strong>.</li>
            <li>Clicca <strong>Aggiungi chiave &rarr; Crea nuova chiave &rarr; JSON</strong> (crea una nuova coppia crittografica senza disattivare quelle già in uso).</li>
          </ol>
        </div>

        <div style="background:var(--panel-2); border:1px solid var(--border); padding:12px 14px; border-radius:6px;">
          <strong style="color:var(--warn);">3. Creare un Service Account nuovo a permessi minimi (Consigliato)</strong>
          <ol style="margin:6px 0 0 18px; padding:0;">
            <li>Su <code>console.cloud.google.com/iam-admin/serviceaccounts</code> clicca <strong>+ Crea account di servizio</strong> (es. <code>firegate-deployer</code>).</li>
            <li>Assegna i ruoli base <strong>Firebase Viewer</strong> + <strong>Service Usage Consumer</strong>, più solo ciò che ti serve pubblicare:
              <br/>&bull; Hosting: <code>Firebase Hosting Admin</code>
              <br/>&bull; Regole DB/Storage: <code>Firebase Rules Admin</code> + <code>Cloud Datastore Index Admin</code>
              <br/>&bull; Cloud Functions: <code>Cloud Functions Developer</code> + <code>Cloud Run Admin</code> + <code>Artifact Registry Writer</code> + <code>Service Account User</code>
            </li>
            <li>Apri la scheda <strong>Chiavi &rarr; Aggiungi chiave &rarr; JSON</strong>, importala qui in FireGate e <strong>cancella subito il file scaricato da Download</strong>.</li>
          </ol>
        </div>
      </div>
      <div style="display:flex; justify-content:flex-end; gap:10px; margin-top:16px;">
        <button onclick="closeModals()">Chiudi</button>
        <button class="primary" onclick="closeModals(); openVaultModal();">Importa .json Ora</button>
      </div>
    </div>
  </div>

  <!-- Modal Configure Profile -->
  <div id="profModal" class="modal-bg">
    <div class="modal">
      <h3 style="margin-top:0;">Configura &amp; Blindatura Progetto</h3>
      <div class="field">
        <label>Nome Cliente / Ambiente</label>
        <input id="pClient" type="text" placeholder="Es. Armonia e Benessere" />
      </div>
      <div class="field">
        <label>Directory Locale</label>
        <input id="pDir" type="text" readonly />
      </div>
      <div class="field">
        <label>Progetto Firebase Atteso (.firebaserc)</label>
        <input id="pProject" type="text" />
      </div>
      <div class="field">
        <label>Modalità Autenticazione</label>
        <select id="pAuthMode" onchange="toggleAuthFields()">
          <option value="service_account">Service Account Cifrato nel Vault DPAPI (Consigliato · Zero Browser)</option>
          <option value="oauth_account">Account Google OAuth salvato in Firebase CLI</option>
        </select>
      </div>
      <div class="field" id="fieldVaultKey">
        <label>Chiave Service Account (dal Vault)</label>
        <select id="pVaultKey" onchange="syncProjectFromSelectedKey()"></select>
      </div>
      <div class="field" id="fieldOAuth" style="display:none;">
        <label>Email Account Google OAuth</label>
        <input id="pOAuthEmail" type="text" placeholder="cliente@gmail.com" />
      </div>
      <div class="field">
        <label>Allowed Targets (blocca automaticamente tutto ciò che NON è spuntato!)</label>
        <div class="targets-box">
          <label><input type="checkbox" class="t-chk" value="functions" /> functions</label>
          <label><input type="checkbox" class="t-chk" value="firestore:rules" /> firestore:rules</label>
          <label><input type="checkbox" class="t-chk" value="firestore:indexes" /> firestore:indexes</label>
          <label><input type="checkbox" class="t-chk" value="storage" /> storage</label>
          <label><input type="checkbox" class="t-chk" value="database" /> database</label>
          <label style="color:var(--warn);"><input type="checkbox" class="t-chk" value="hosting" /> hosting (Sito Web!)</label>
          <label style="color:var(--danger);"><input type="checkbox" class="t-chk" value="*" /> * (Tutti i target)</label>
        </div>
      </div>
      <div class="field">
        <label style="text-transform:none; color:var(--text); display:flex; align-items:center; gap:8px; cursor:pointer;">
          <input id="pSyncRc" type="checkbox" checked />
          Crea o riallinea automaticamente il file <code>.firebaserc</code> nella cartella col progetto scelto
        </label>
      </div>
      <div class="field">
        <label style="text-transform:none; color:var(--text); display:flex; align-items:center; gap:8px; cursor:pointer;">
          <input id="pPopup" type="checkbox" checked />
          Richiedi Popup Nativo Windows di conferma prima di ogni deploy (blocca agenti AI autonomi)
        </label>
      </div>
      <div class="field">
        <label>Note</label>
        <input id="pNotes" type="text" placeholder="Opzionale" />
      </div>
      <div style="display:flex; justify-content:flex-end; gap:10px; margin-top:16px;">
        <button onclick="closeModals()">Annulla</button>
        <button class="primary" onclick="submitProfile()">Salva Regole Progetto</button>
      </div>
    </div>
  </div>

  <script>
    const TOKEN = "__FIREGATE_TOKEN__";
    let STATE = null;

    function esc(s) {
      return String(s ?? "").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/"/g,"&quot;");
    }

    async function api(path, body = null) {
      const opts = {
        method: body ? "POST" : "GET",
        headers: { "X-FireGate-Token": TOKEN, "Content-Type": "application/json" }
      };
      if (body) opts.body = JSON.stringify(body);
      const res = await fetch(path, opts);
      const data = await res.json();
      if (!res.ok || data.ok === false) throw new Error(data.error || "Errore API");
      return data;
    }

    async function loadOverview() {
      const data = await api("/api/overview");
      STATE = data;
      document.getElementById("platformBadge").textContent = data.platform;
      renderTraps(data.scan.orphanTraps);
      renderVault(data.vaultKeys);
      renderProjects(data.scan.projects);
      renderAudit(data.audit);
    }

    function renderTraps(traps) {
      const el = document.getElementById("trapsBox");
      if (!traps || !traps.length) { el.style.display = "none"; return; }
      el.style.display = "block";
      el.innerHTML = `
        <div class="trap-banner">
          <strong style="color:var(--warn);">ATTENZIONE: Rilevate associazioni activeProjects orfane in firebase-tools (rischio deploy nel progetto sbagliato!)</strong>
          ${traps.map(t => `
            <div style="display:flex; justify-content:space-between; align-items:center; font-family:var(--mono); font-size:13px;">
              <span>${esc(t.rawDirectory)} &rarr; <strong>${esc(t.projectId)}</strong></span>
              <button class="danger-btn" data-p="${esc(t.rawDirectory)}" onclick="cleanTrap(this.dataset.p)">Rimuovi Trappola</button>
            </div>
          `).join("")}
        </div>`;
    }

    function renderVault(keys) {
      const bar = document.getElementById("vaultBar");
      if (!keys || !keys.length) {
        bar.innerHTML = `<span style="color:var(--muted); font-size:13px;">Nessun Service Account ancora caricato. Clicca "+ Carica Service Account (.json)" in alto a destra.</span>`;
        return;
      }
      bar.innerHTML = keys.map(k => `
        <div class="key-chip">
          <div>
            <div style="font-weight:700;">${esc(k.label)} <span class="badge ok">${esc(k.encryptionScheme)}</span></div>
            <div class="mono" style="font-size:12px; color:var(--muted);">Progetto: <strong>${esc(k.projectId)}</strong> · ${esc(k.clientEmail)}</div>
          </div>
          <button class="danger-btn" data-id="${esc(k.keyId)}" onclick="deleteVaultKey(this.dataset.id)">Elimina</button>
        </div>
      `).join("");
    }

    function renderProjects(projects) {
      document.getElementById("projCount").textContent = `${projects.length} cartelle rilevate`;
      const grid = document.getElementById("projGrid");
      grid.innerHTML = projects.map((item, idx) => {
        const r = item.report;
        const p = r.profile;
        const isQ = p && p.mode === "quarantined";
        const cls = r.passed ? "verified" : isQ ? "quarantined" : "";
        const badge = r.passed
          ? `<span class="badge ok">Conforme · Protetto</span>`
          : isQ
          ? `<span class="badge quarantine">Quarantena · Vietato</span>`
          : `<span class="badge danger">Sospeso · Non Verificato</span>`;

        const allowedText = p && p.allowedTargets && p.allowedTargets.length
          ? p.allowedTargets.join(", ")
          : "Non configurato";

        return `
          <div class="proj-card ${cls}">
            <div>
              <div style="display:flex; justify-content:space-between; align-items:flex-start; gap:10px; flex-wrap:wrap;">
                <div>
                  <div style="font-size:16px; font-weight:700;">${p ? esc(p.clientName) : esc(item.directory.split(/[\\\\/]/).pop())}</div>
                  <div class="mono" style="font-size:12.5px; color:var(--accent);">${esc(item.directory)}</div>
                </div>
                ${badge}
              </div>

              <div class="checks">
                <div class="check-row">
                  <span class="mono" style="color:${r.accountCheck.ok ? "var(--ok)" : "var(--danger)"}">${r.accountCheck.ok ? "[OK]" : "[NO]"} 1. Identità</span>
                  <span><strong>${esc(r.authenticatedIdentity)}</strong></span>
                </div>
                <div class="check-row">
                  <span class="mono" style="color:${r.projectCheck.ok ? "var(--ok)" : "var(--danger)"}">${r.projectCheck.ok ? "[OK]" : "[NO]"} 2. Progetto</span>
                  <span><strong>${esc(r.selectedProject || "Nessuno")}</strong></span>
                </div>
                <div class="check-row">
                  <span class="mono" style="color:${r.directoryCheck.ok ? "var(--ok)" : "var(--danger)"}">${r.directoryCheck.ok ? "[OK]" : "[NO]"} 3. Directory</span>
                  <span class="mono" style="font-size:12px;">${esc(r.publishTargetsSummary.join(" | ") || "Nessun target")}</span>
                </div>
                <div class="check-row">
                  <span class="mono" style="color:${p && p.mode === "authorized" ? "var(--ok)" : "var(--muted)"}">Allowed Targets</span>
                  <span class="mono" style="font-size:12px;">
                    <strong>[${esc(allowedText)}]</strong>
                    ${p && p.requireNativeApproval ? ` · <span style="color:var(--accent);">Popup Conferma Attivo</span>` : ""}
                  </span>
                </div>
              </div>

              ${r.warnings.length ? `<div style="margin-top:9px; font-size:12px; color:var(--warn);">${r.warnings.map(w => `<div>&#9888; ${esc(w.message)}</div>`).join("")}</div>` : ""}

              <div style="margin-top:14px; display:flex; flex-wrap:wrap; gap:8px;">
                <button class="primary" onclick="openProfileModal(${idx})">${p && p.mode === "authorized" ? "Modifica Policy &amp; Chiave" : "Configura &amp; Autorizza"}</button>
                <button onclick="simulateDeploy(${idx}, 'functions')">Test --only functions</button>
                <button onclick="simulateDeploy(${idx}, 'hosting')">Test --only hosting</button>
                ${!isQ ? `<button class="danger-btn" onclick="quarantineDir(${idx})">Metti in Quarantena</button>` : `<button onclick="removeProfile(${idx})">Sblocca Quarantena</button>`}
              </div>
            </div>

            <div class="verdict ${r.passed ? "verified" : "suspended"}">
              ${r.passed ? `
                <div>
                  <div style="color:var(--ok); font-weight:700; margin-bottom:8px;">VERIFICA PRE-OPERATIVA: CONFORME</div>
                  <div>IDENTITÀ: <strong>${esc(r.authenticatedIdentity)}</strong></div>
                  <div style="margin-top:6px;">PROGETTO: <strong>${esc(r.selectedProject)}</strong></div>
                  <div style="margin-top:6px;">ALLOWED TARGETS: <strong>[${esc(allowedText)}]</strong></div>
                </div>
                <div style="color:var(--muted); font-size:11.5px;">Pronto per CLI (fbm deploy) e MCP (fbm_safe_deploy)</div>
              ` : `
                <div>
                  <div style="color:var(--danger); font-weight:700;">VERIFICA PRE-OPERATIVA · Anomalia</div>
                  <div style="margin-top:6px; color:var(--muted);">ACCOUNT AUTENTICATO</div>
                  <div><strong>${esc(r.authenticatedIdentity)}</strong></div>
                  <div style="margin-top:6px; color:var(--muted);">PROGETTO SELEZIONATO</div>
                  <div><strong>${esc(r.selectedProject || "NESSUNO")}</strong></div>
                  <div style="margin-top:8px; color:var(--danger); font-weight:700;">CORRISPONDENZA NON VERIFICATA</div>
                  <div style="margin-top:4px; font-size:11.5px;">${r.anomalies.map(a => `&bull; (${esc(a.code)}) ${esc(a.message)}`).join("<br/>")}</div>
                </div>
                <div class="quote">${esc(r.officialMessage)}</div>
              `}
            </div>
          </div>`;
      }).join("");
    }

    function renderAudit(audit) {
      const el = document.getElementById("auditList");
      if (!audit || !audit.length) { el.innerHTML = `<span style="color:var(--muted);">Nessun evento registrato.</span>`; return; }
      el.innerHTML = audit.map(a => {
        const blocked = String(a.action).includes("BLOCKED") || String(a.action).includes("REJECTED");
        return `<div class="audit-row ${blocked ? "blocked" : "ok"}">
          <span style="color:var(--muted);">${esc(a.timestamp)}</span> · <strong>${esc(a.action)}</strong> (${esc(a.actor)}) ·
          ${esc(a.clientName || "-")} · ${esc(a.projectId || "-")} · [${esc((a.targets || []).join(","))}]
          <span style="color:var(--muted);">${esc(a.directory || "")}</span>
        </div>`;
      }).join("");
    }

    function closeModals() {
      document.querySelectorAll(".modal-bg").forEach(m => m.classList.remove("open"));
    }

    function openGuideModal() {
      document.getElementById("guideModal").classList.add("open");
    }

    function openVaultModal() {
      document.getElementById("vLabel").value = "";
      document.getElementById("vFile").value = "";
      document.getElementById("vJson").value = "";
      document.getElementById("vaultModal").classList.add("open");
    }

    function handleSaFile(input) {
      const f = input.files && input.files[0];
      if (!f) return;
      const reader = new FileReader();
      reader.onload = () => { document.getElementById("vJson").value = reader.result; };
      reader.readAsText(f);
    }

    async function submitVaultImport() {
      try {
        const raw = document.getElementById("vJson").value;
        const label = document.getElementById("vLabel").value;
        await api("/api/vault/import", { serviceAccountJson: raw, label });
        closeModals();
        await loadOverview();
      } catch (e) { alert(e.message); }
    }

    async function deleteVaultKey(keyId) {
      if (!confirm("Eliminare questa chiave cifrata dal Vault?")) return;
      await api("/api/vault/delete", { keyId });
      await loadOverview();
    }

    function toggleAuthFields() {
      const mode = document.getElementById("pAuthMode").value;
      document.getElementById("fieldVaultKey").style.display = mode === "service_account" ? "flex" : "none";
      document.getElementById("fieldOAuth").style.display = mode === "oauth_account" ? "flex" : "none";
    }

    function syncProjectFromSelectedKey() {
      const keyId = document.getElementById("pVaultKey").value;
      const found = (STATE.vaultKeys || []).find(k => k.keyId === keyId);
      if (found && !document.getElementById("pProject").value.trim()) {
        document.getElementById("pProject").value = found.projectId;
      }
    }

    function openProfileModal(idx) {
      const item = STATE.scan.projects[idx];
      const r = item.report;
      const p = r.profile;

      document.getElementById("pDir").value = item.directory;
      document.getElementById("pClient").value = (p && p.clientName) || item.directory.split(/[\\\\/]/).pop();
      document.getElementById("pProject").value = (p && p.projectId) || r.rcDefaultProject || r.selectedProject || "";
      document.getElementById("pAuthMode").value = (p && p.authMode) || (STATE.vaultKeys.length ? "service_account" : "oauth_account");
      document.getElementById("pOAuthEmail").value = (p && p.googleAccount) || STATE.scan.globalDefaultOAuthEmail || "";
      document.getElementById("pSyncRc").checked = !r.rcDefaultProject;
      document.getElementById("pPopup").checked = p ? p.requireNativeApproval : true;
      document.getElementById("pNotes").value = (p && p.notes) || "";

      const sel = document.getElementById("pVaultKey");
      const matchingProj = document.getElementById("pProject").value;
      sel.innerHTML = STATE.vaultKeys.length
        ? STATE.vaultKeys.map(k => `<option value="${esc(k.keyId)}" ${(p && p.vaultKeyId === k.keyId) || (!p && k.projectId === matchingProj) ? "selected" : ""}>${esc(k.label)} [${esc(k.projectId)}]</option>`).join("")
        : `<option value="">-- Nessuna chiave nel Vault (caricala prima!) --</option>`;

      syncProjectFromSelectedKey();

      const activeTargets = (p && p.allowedTargets && p.allowedTargets.length) ? p.allowedTargets : ["functions", "firestore:rules"];
      document.querySelectorAll(".t-chk").forEach(chk => {
        chk.checked = activeTargets.includes(chk.value);
      });

      toggleAuthFields();
      document.getElementById("profModal").classList.add("open");
    }

    async function submitProfile() {
      try {
        const allowedTargets = [...document.querySelectorAll(".t-chk:checked")].map(c => c.value);
        if (!allowedTargets.length) { alert("Seleziona almeno un target consentito (es. functions o firestore:rules)."); return; }

        await api("/api/profile/save", {
          directory: document.getElementById("pDir").value,
          clientName: document.getElementById("pClient").value,
          projectId: document.getElementById("pProject").value,
          authMode: document.getElementById("pAuthMode").value,
          vaultKeyId: document.getElementById("pVaultKey").value,
          googleAccount: document.getElementById("pOAuthEmail").value,
          allowedTargets,
          syncFirebaserc: document.getElementById("pSyncRc").checked,
          requireNativeApproval: document.getElementById("pPopup").checked,
          notes: document.getElementById("pNotes").value
        });
        closeModals();
        await loadOverview();
      } catch (e) { alert(e.message); }
    }

    async function quarantineDir(idx) {
      const item = STATE.scan.projects[idx];
      const notes = prompt("Motivo quarantena:", "Directory obsoleta / backup vietato al deploy");
      if (notes === null) return;
      await api("/api/profile/quarantine", { directory: item.directory, notes });
      await loadOverview();
    }

    async function removeProfile(idx) {
      const item = STATE.scan.projects[idx];
      await api("/api/profile/remove", { directory: item.directory });
      await loadOverview();
    }

    async function cleanTrap(path) {
      await api("/api/clean-trap", { path });
      await loadOverview();
    }

    async function simulateDeploy(idx, target) {
      const item = STATE.scan.projects[idx];
      const res = await api("/api/simulate-deploy", { directory: item.directory, target });
      alert(res.result.humanOutput);
      await loadOverview();
    }

    loadOverview();
  </script>
</body>
</html>
""";
}
