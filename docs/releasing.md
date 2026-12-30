# FolderLeap: pubblicare una versione

Guida breve per chi mantiene il progetto. Una versione nasce da un tag: GitHub compila, prepara i file e crea una **bozza** di rilascio. Niente diventa pubblico finché la bozza non viene controllata e pubblicata a mano.

> Stato al 30/12/2026: i due flussi di lavoro (`.github/workflows/`) e lo script dell'installer (`installer/folderleap.iss`) sono scritti ma **non ancora eseguiti**. La prima esecuzione può richiedere correzioni: guardare l'esito nella scheda Actions.

## Cosa succede da solo

| Quando | Flusso | Cosa fa |
|---|---|---|
| A ogni push su `main` o su un ramo `stage-*`, a ogni pull request, o a mano dalla scheda Actions | `ci.yml` | Esegue i test, compila tutta la soluzione, pubblica l'eseguibile e lo allega all'esecuzione per 7 giorni |
| Quando si invia un tag `v…` | `release.yml` | Controlla che il tag corrisponda alla versione del progetto, esegue i test, pubblica l'eseguibile, crea zip e installer, calcola le impronte SHA-256, crea la bozza di rilascio con i file allegati |

Nessun flusso crea tag, pubblica rilasci o modifica il codice.

## Passi

**1. Aggiornare il numero di versione.** Sta in un solo punto, `Directory.Build.props`:

```xml
<Version>0.2.0</Version>
```

Da lì arriva alla scheda "Informazioni" del programma, al nome dei file e all'installer. Committare e portare la modifica su `main`.

**2. Controllare che `main` sia a posto.** L'ultima esecuzione di CI su `main` deve essere verde. Conviene scaricare l'eseguibile allegato a quell'esecuzione e provarlo (`docs/testing.md`).

**3. Creare e inviare il tag**, uguale alla versione con una `v` davanti:

```powershell
git switch main
git pull
git tag v0.2.0
git push origin v0.2.0
```

Se tag e versione non coincidono il flusso si ferma subito con un messaggio chiaro. In quel caso: cancellare il tag (`git push origin :refs/tags/v0.2.0` e `git tag -d v0.2.0`), correggere, rifare.

**4. Controllare la bozza.** In GitHub → Releases compare una bozza "FolderLeap 0.2.0", segnata come pre-release, con tre file:

| File | Cos'è |
|---|---|
| `FolderLeap-0.2.0-setup.exe` | Installer per l'utente corrente, senza diritti di amministratore |
| `FolderLeap-0.2.0-win-x64.zip` | Il solo programma, con LICENSE e NOTICE: si avvia da qualsiasi cartella |
| `SHA256SUMS.txt` | Impronte dei due file, per verificarne l'integrità |

Prima di pubblicare, su un PC pulito o in una macchina virtuale:
- installare con il setup: non deve chiedere l'amministratore, deve comparire nel menu Start e avviarsi;
- installare di nuovo sopra con FolderLeap in esecuzione: lo chiude e lo aggiorna; impostazioni e indici restano;
- disinstallare: chiede se rimuovere anche i dati; rispondendo No la cartella `%LOCALAPPDATA%\FolderLeap` resta;
- provare lo zip: `FolderLeap.exe` si avvia da solo.

**5. Pubblicare.** Nella bozza: scrivere le novità, togliere la spunta "pre-release" quando la versione è da considerare stabile, premere "Publish release".

## Dove finiscono le cose sul PC dell'utente

| Cartella | Contenuto | Chi la gestisce |
|---|---|---|
| `%LOCALAPPDATA%\Programs\FolderLeap` | Il programma | L'installer: la crea, la aggiorna, la toglie |
| `%LOCALAPPDATA%\FolderLeap` | Impostazioni, indici, log | Il programma. L'installer non la tocca; la disinstallazione la rimuove solo se l'utente lo chiede |

Sono due cartelle diverse di proposito. Gli archivi indicizzati non vengono mai toccati né dall'installer né dalla disinstallazione.

## File non firmati

I file non hanno firma digitale. Windows SmartScreen può mostrare "PC protetto da Windows" al primo avvio: "Ulteriori informazioni" → "Esegui comunque". Alcuni antivirus possono segnalare un eseguibile sconosciuto. L'avviso sparisce solo con un certificato di firma del codice, che ha un costo annuale: è una decisione aperta (`spec.md`, sezione 12). Fino ad allora conviene dirlo chiaramente nelle note di rilascio, come fa già il testo predefinito, e indicare le impronte SHA-256.

## Compilare l'installer a mano

Serve Inno Setup 6.3 o successivo (`winget install JRSoftware.InnoSetup`).

```powershell
dotnet publish src/FolderLeap.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishReadyToRun=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish

& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=0.2.0 installer\folderleap.iss
```

L'installer esce in `artifacts\release\`. La cartella `artifacts` non entra nel repository.

## Da non cambiare mai

- `AppId` in `installer/folderleap.iss`: è ciò che fa riconoscere a Windows un aggiornamento dello stesso programma.
- Il nome del valore `FolderLeap` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`: lo scrive il programma e lo rimuove la disinstallazione.
