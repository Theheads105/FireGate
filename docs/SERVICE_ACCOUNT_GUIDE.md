# How to get a Firebase Service Account JSON key

FireGate authenticates deployments without opening a browser by using **Google Cloud Service Account** keys encrypted inside your local DPAPI / AES-256-GCM vault.

You have three ways to obtain the `.json` file for a Firebase project, depending on how strict you want permissions to be.

---

## Option 1: Dedicated deploy Service Account (recommended, least privilege)

Creating a dedicated Service Account for FireGate gives that key **only** the permissions needed to deploy specific services, instead of full owner access to your entire Google Cloud project.

1. Open the [Google Cloud IAM Service Accounts page](https://console.cloud.google.com/iam-admin/serviceaccounts) and select your Firebase project in the top project picker.
2. Click **+ Create service account**.
   - **Service account name**: `firegate-deployer`
   - **Description**: `Scoped local deploy key for FireGate`
   - Click **Create and continue**.
3. Grant **only** the roles matching what you intend to deploy on this project:
   - Always add: **Firebase Viewer** (`roles/firebase.viewer`) and **Service Usage Consumer** (`roles/serviceusage.serviceUsageConsumer`) so Firebase CLI can inspect project metadata.
   - To deploy **Firebase Hosting**: add **Firebase Hosting Admin** (`roles/firebasehosting.admin`).
   - To deploy **Firestore & Storage security rules**: add **Firebase Rules Admin** (`roles/firebaserules.admin`) and **Cloud Datastore Index Admin** (`roles/datastore.indexAdmin`).
   - To deploy **Cloud Functions (1st or 2nd gen)**: add **Cloud Functions Developer** (`roles/cloudfunctions.developer`), **Cloud Run Admin** (`roles/run.admin`), **Artifact Registry Writer** (`roles/artifactregistry.writer`), and **Service Account User** (`roles/iam.serviceAccountUser`).
   - *(Shortcut if you deploy all Firebase services)*: add **Firebase Admin** (`roles/firebase.admin`) + **Service Account User** (`roles/iam.serviceAccountUser`).
4. Click **Continue**, then **Done**.
5. In the Service Accounts table, click your new `firegate-deployer@...` email, open the **Keys** tab, and select **Add key -> Create new key -> JSON -> Create**.
6. Your browser downloads a `.json` file.
7. Open FireGate (`fbm ui`), click **+ Carica Service Account (.json)**, import the file, and **permanently delete the `.json` file from your `Downloads` folder** (empty the Recycle Bin / Trash too).

---

## Option 2: Download a key from an existing Service Account

If your team or project already has a deploy Service Account in Google Cloud:

1. Go to [Google Cloud Console -> IAM & Admin -> Service Accounts](https://console.cloud.google.com/iam-admin/serviceaccounts) and select the Firebase project.
2. Click the existing Service Account email you want to use.
3. Switch to the **Keys** tab.
   - *Note*: Google does not let anyone re-download the private key of an old key ID. Instead, you generate a fresh key pair on the same Service Account without breaking existing keys (up to 10 keys per account).
4. Click **Add key -> Create new key**, choose **JSON**, and click **Create**.
5. Import the downloaded `.json` into FireGate (`fbm ui` or `fbm vault import --file key.json`) and delete the plaintext file from disk.

---

## Option 3: Quick download directly from the Firebase Console

If you want the fastest path from inside the Firebase Console:

1. Open the [Firebase Console](https://console.firebase.google.com/) and enter your project.
2. Click the **Gear icon** next to *Project Overview* and choose **Project settings**.
3. Open the **Service accounts** tab.
4. Under *Firebase Admin SDK*, click **Generate new private key**, then confirm with **Generate key**.
5. **Important check on roles**: the default `firebase-adminsdk-...` account has database/auth access out of the box, which may not include Hosting or Functions deployment permissions. If your first deploy returns `403 Permission Denied`:
   - Click **Manage service account permissions** in the top-right corner of that same tab (opens Google Cloud IAM).
   - Go to **IAM** in the left sidebar, find `firebase-adminsdk-...`, click the pencil icon (**Edit principal**), and add **Firebase Hosting Admin** or **Firebase Admin**.
6. Import the `.json` file into FireGate and delete the downloaded file.

---

## Security checklist after importing

- **Delete the downloaded `.json` file**: once imported, FireGate stores the encrypted copy inside `~/.firegate/vault.json`. Keeping the unencrypted file in `Downloads` or inside your repository defeats the purpose of the vault.
- **Never place keys inside your project folder**: `.gitignore` blocks common filenames, yet accidentally placing a key inside `public/` could publish it to Firebase Hosting.
- **Run `firebase logout` once globally**: after all your projects use Vault Service Accounts, logging out of global `firebase-tools` guarantees that raw `firebase deploy` commands outside FireGate fail immediately with zero credentials.

---

# Guida in italiano: come scaricare o creare il file JSON su Firebase

Per funzionare senza aprire il browser e isolare ogni cliente, FireGate usa le chiavi `.json` dei **Service Account** di Firebase / Google Cloud, cifrandole subito con Windows DPAPI.

Ecco i tre modi per ottenere il file `.json`, dal più rapido al più blindato.

---

## Metodo A (Veloce): scaricarlo dalla Console Firebase

1. Apri la [Console Firebase](https://console.firebase.google.com/) ed entra nel progetto del cliente.
2. Clicca sull'**icona dell'ingranaggio** in alto a sinistra (*Impostazioni progetto*).
3. Vai nella scheda **Account di servizio**.
4. In basso, nella sezione *Firebase Admin SDK*, clicca **Genera nuova chiave privata** e conferma su **Genera chiave**.
5. **Nota fondamentale sui permessi di deploy**: l'account `firebase-adminsdk` nasce per leggere e scrivere sul database, ma spesso non ha ancora il permesso di pubblicare siti Hosting o Cloud Functions. Per abilitarlo in 20 secondi:
   - Nella stessa scheda clicca in alto a destra su **Gestisci autorizzazioni account di servizio** (si apre Google Cloud).
   - Nel menu a sinistra clicca **IAM**, trova la riga `firebase-adminsdk-...`, clicca la matita a destra (**Modifica entità**), clicca **Aggiungi un altro ruolo** e aggiungi **Amministratore Firebase** (`Firebase Admin`) oppure solo **Amministratore Firebase Hosting** (`Firebase Hosting Admin`).
6. Apri `FireGate.exe` (`fbm ui`), clicca **+ Carica Service Account (.json)**, importa il file e **cancella subito il file `.json` dalla cartella `Download`** (svuotando anche il Cestino).

---

## Metodo B: scaricare il JSON da un Service Account già esistente

Se su quel progetto avevi già creato un account di servizio:

1. Apri [Google Cloud -> IAM e amministrazione -> Account di servizio](https://console.cloud.google.com/iam-admin/serviceaccounts) e seleziona il progetto in alto.
2. Clicca sull'indirizzo email dell'account di servizio esistente.
3. Entra nella scheda **Chiavi** (*Keys*). Google per sicurezza non permette di riscaricare una chiave vecchia, ma ti fa generare una nuova chiave sullo stesso account senza invalidare le altre.
4. Clicca **Aggiungi chiave -> Crea nuova chiave -> JSON -> Crea**.
5. Importa il file in FireGate e cancella la copia scaricata.

---

## Metodo C (Consigliato per i clienti): creare un Service Account dedicato con permessi minimi

Questo è il metodo migliore quando vuoi che la chiave possa aggiornare, ad esempio, solo le Functions o le regole Firestore senza poter toccare il resto dell'infrastruttura Google Cloud del cliente:

1. Vai su [Google Cloud -> Account di servizio](https://console.cloud.google.com/iam-admin/serviceaccounts) e verifica in alto di essere sul progetto giusto.
2. Clicca **+ Crea account di servizio**.
   - **Nome**: `firegate-deployer`
   - Clicca **Crea e continua**.
3. Assegna **solo** i ruoli che ti servono:
   - Ruoli base sempre richiesti da Firebase CLI: **Visualizzatore Firebase** (`Firebase Viewer`) + **Consumer Service Usage** (`Service Usage Consumer`).
   - Se devi pubblicare l'Hosting web: **Amministratore Firebase Hosting** (`Firebase Hosting Admin`).
   - Se devi pubblicare regole/indici Firestore o Storage: **Amministratore regole Firebase** (`Firebase Rules Admin`) + **Amministratore indici Cloud Datastore**.
   - Se devi pubblicare Cloud Functions: **Sviluppatore Cloud Functions**, **Amministratore Cloud Run**, **Writer Artifact Registry** e **Utente account di servizio** (`Service Account User`).
4. Clicca **Continua** e poi **Fine**.
5. Clicca sull'account appena creato, vai nella scheda **Chiavi -> Aggiungi chiave -> Crea nuova chiave -> JSON**, importa il file nel Vault di FireGate ed elimina il file scaricato.
