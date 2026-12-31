# FolderLeap: pubblicare una versione

Guida breve per chi mantiene il progetto. Una versione nasce da un tag: GitHub compila, prepara i file e crea una **bozza** di rilascio. Niente diventa pubblico finché la bozza non viene controllata e pubblicata a mano.

> Stato al 31/12/2026: la versione 0.1.0 è stata creata **a mano**, sul PC del titolare, perché il 30/12 le esecuzioni di GitHub Actions restavano in coda. `build/package.ps1` e `installer/folderleap.iss` hanno quindi funzionato su Windows 11, e installazione e disinstallazione sono state provate sullo stesso PC. Nella notte CI è passata su `main`, comprese le due prove automatiche `smoke-test-*.ps1`. Il flusso di rilascio (`release.yml`) è stato eseguito la prima volta il 31/12/2026 per la 0.1.1 e ha creato la bozza con i tre file. Per rifare a mano una versione: "Compilare l'installer a mano", in fondo.

## Cosa succede da solo

| Quando | Flusso | Cosa fa |
|---|---|---|
| A ogni push su `main` o su un ramo `stage-*`, a ogni pull request, o a mano dalla scheda Actions | `ci.yml` | Esegue i test, compila tutta la soluzione, pubblica l'eseguibile, crea zip, installer e impronte e li allega all'esecuzione per 7 giorni. Poi prova l'installer sulla macchina di GitHub (vedi sotto) e avvia il programma per qualche secondo |
| Quando si invia un tag `v…` | `release.yml` | Controlla che il tag corrisponda alla versione del progetto, esegue i test, pubblica l'eseguibile, crea zip, installer e impronte con lo stesso script di CI, crea la bozza di rilascio con i file allegati |

Nessun flusso crea tag, pubblica rilasci o modifica il codice.

Zip, installer e impronte nascono sempre da `build/package.ps1`, sia in CI sia nel rilascio: un rilascio vero non è mai la prima volta che quel codice gira. I file allegati a un'esecuzione di CI (scheda Actions → l'esecuzione → Artifacts) sono quindi uguali a quelli di un rilascio, e si possono scaricare per provare l'installer prima di creare un tag.

**Prova automatica dell'installer** (`build/smoke-test-installer.ps1`, solo in CI): installazione silenziosa; controllo che `FolderLeap.exe`, `LICENSE.txt`, `NOTICE.txt` e il collegamento nel menu Start siano al loro posto; creazione di un valore `FolderLeap` in `HKCU\...\Run` e di un file nella cartella dei dati; disinstallazione silenziosa; controllo che la cartella del programma, il collegamento e il valore `Run` siano spariti e che la cartella dei dati sia rimasta. Non sostituisce la prova a mano del passo 4: non vede le finestre.

**Prova automatica dell'avvio** (`build/smoke-test-app.ps1`, solo in CI): avvia l'eseguibile con un piccolo archivio di prova e controlla che resti in esecuzione, scriva l'indice e il log, e che nel log non ci siano errori né nomi di file. È l'ultimo passo perché è il meno prevedibile su una macchina senza utente: se si rivelasse instabile, si toglie.

**Se il flusso di rilascio viene rieseguito** per lo stesso tag: aggiorna i file della bozza. Se invece il rilascio è già stato pubblicato si ferma senza toccare nulla: i file di una versione pubblicata non si sostituiscono, si fa una versione nuova.

## Passi

**1. Aggiornare il numero di versione.** Sta in un solo punto, `Directory.Build.props`:

```xml
<Version>0.2.0</Version>
```

Da lì arriva alla scheda "Informazioni" del programma, al nome dei file e all'installer. Committare e portare la modifica su `main`, **senza `[skip ci]` nel messaggio**: se il commit a cui punta il tag lo contiene, GitHub non avvia il flusso di rilascio. È successo con `v0.1.0`.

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

.\build\package.ps1 -PublishDir artifacts\publish -OutputDir artifacts\release
```

In `artifacts\release\` escono zip, installer e `SHA256SUMS.txt`, con la versione letta da `Directory.Build.props` (oppure quella indicata con `-Version`). La cartella `artifacts` non entra nel repository. I tre file si allegano poi a mano: GitHub → Releases → "Draft a new release", con il tag della versione su `main` e la spunta "Set as a pre-release". Se PowerShell rifiuta di eseguire lo script: `powershell -ExecutionPolicy Bypass -File build\package.ps1 ...`.

Gli altri due script di `build/` installano e disinstallano FolderLeap e ne riscrivono la configurazione: sono fatti per la macchina di GitHub, **non vanno eseguiti su un PC dove FolderLeap è in uso**.

Una versione con suffisso, come `0.2.0-beta.1`, è ammessa: compare per intero nei nomi dei file e nell'elenco delle app, mentre nelle proprietà del file di setup resta la sola parte numerica.

## Da non cambiare mai

- `AppId` in `installer/folderleap.iss`: è ciò che fa riconoscere a Windows un aggiornamento dello stesso programma.
- Il nome del valore `FolderLeap` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`: lo scrive il programma e lo rimuove la disinstallazione.
