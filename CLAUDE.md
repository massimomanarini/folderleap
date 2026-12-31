# FolderLeap: da leggere prima di lavorare al progetto

Ricerca istantanea di cartelle e file per Windows: scorciatoia, due parole, Invio, e si è nella cartella giusta da qualsiasi programma. Libero, gratuito e pubblico (Apache 2.0), di Massimo Manarini.

Questo file dà il quadro e i prossimi passi. I dettagli stanno in `docs/`: se qualcosa non coincide, valgono il codice e `docs/spec.md`, e questo file va corretto.

| Documento | Quando leggerlo |
|---|---|
| `docs/spec.md` | Prima di cambiare un comportamento. Spiega anche i motivi delle scelte |
| `docs/testing.md` | Per compilare e per i controlli a mano su Windows |
| `docs/compatibility.md` | Per sapere che cosa è stato provato davvero, e con quale programma |
| `docs/releasing.md` | Per pubblicare una versione |

## Regole che non si toccano

1. **Sola lettura sugli archivi.** FolderLeap non crea, sposta, rinomina o cancella nulla lì dentro. Il trascinamento offre solo la copia.
2. **Solo nomi, mai contenuti.** Durante la scansione non si apre nessun file: su un archivio cloud significherebbe scaricarlo.
3. **Mai sostituire un indice buono con uno rotto** (archivio scollegato, cartella improvvisamente vuota, calo oltre il 30%).
4. **Finestre Salva:** non si scrive mai nella casella del nome e non si preme mai un pulsante. Ci si sposta solo dalla barra dell'indirizzo. La prima versione confermava la finestra e **salvava davvero un file**: `docs/spec.md`, 6.3.
5. **Nessuna connessione di rete, nessuna telemetria, nessun tasto o clic simulato, nessun hook.** Nel log mai nomi di file o cartelle.
6. **Niente di specifico per un settore, un cliente o un programma.** Una richiesta particolare diventa un'opzione generica o non entra.
7. **Il repository è pubblico:** nessun nome, percorso o dato reale in codice, test, documenti, immagini o commit.
8. **Nessun pacchetto NuGet** senza una decisione esplicita del titolare.
9. **Tag e release solo su richiesta esplicita del titolare.**

## Dove mettere le mani

- `src/FolderLeap.Core`: tutta la logica (ricerca, scansione, configurazione, regole delle finestre, testi). Nessuna API di Windows. **La logica nuova va qui, con i suoi test.**
- `src/FolderLeap.App`: solo ciò che richiede Windows (finestra di ricerca, icona vicino all'orologio, scorciatoia, impostazioni).
- `tests/FolderLeap.Core.Tests`: normale programma da console. `dotnet test` non si usa.
- `bench/FolderLeap.Bench`: misure di velocità. Il motore di ricerca non si riscrive senza numeri che lo giustifichino.
- `tools/FolderLeap.DialogCheck`: apre vere finestre Apri e Salva e controlla che cosa succede. Da eseguire dopo ogni modifica in `Dialogs/`, `AddressBar.cs` o `FileDialogs.cs`.

Codice, commenti e messaggi di commit in inglese. Interfaccia in inglese e in italiano (`Resources/`): ogni testo nuovo va aggiunto in entrambe le lingue. `README.md` e `README.it.md` si aggiornano insieme.

## Comandi

```
dotnet run -c Release --project tests/FolderLeap.Core.Tests      test, su qualsiasi sistema: deve finire con "0 failed"
dotnet build -c Release                                          tutto, solo su Windows
dotnet run -c Release --project src/FolderLeap.App               avvia il programma, solo su Windows
dotnet run -c Release --project tools/FolderLeap.DialogCheck     finestre vere, solo su Windows: non toccare mouse e tastiera
```

Su Linux e macOS si compilano Core, test e benchmark, non l'App: una modifica all'App va quindi compilata e provata su Windows prima di considerarla finita.

Per creare installer e zip: `docs/releasing.md`, "Compilare l'installer a mano".

## Trappole già incontrate

- `InvariantGlobalization` deve restare `false`: con `true` la ricerca senza accenti smette di funzionare, senza alcun errore.
- Niente `PublishTrimmed` né `PublishAot`: con WinForms non sono una strada supportata.
- Nei commenti XML (`.csproj`, `.props`) non può comparire `--`: la compilazione fallisce.
- I pesi del punteggio si cambiano in `Scoring.cs` **e** nell'implementazione di controllo dei test (`OracleTests`).
- Le scansioni devono restare entro circa il 5% del tempo (`docs/spec.md`, sezione 5): su un disco intero, un limite più largo teneva il programma sempre al lavoro.
- `[skip ci]` va bene per le modifiche ai soli documenti, **mai sul commit a cui punterà un tag**: il flusso di rilascio non parte.
- `AppId` in `installer/folderleap.iss` non si cambia mai.

## Stato al 31/12/2026

Versione **0.1.0**, prima anteprima pubblica, creata a mano sul PC del titolare. Il numero in `Directory.Build.props` è ancora 0.1.0: va aumentato prima della prossima release.

**Funziona su Windows 11:** ricerca, icona, scorciatoia, impostazioni, finestre Apri e Salva di nuovo tipo, trascinamento, installazione con il setup e disinstallazione (sul PC del titolare). Provato anche su un intero disco di circa 680.000 elementi.

**Mai provato, o non confermato:**
- Google Drive in streaming: durata della scansione, cartelle mancanti, file creati da un altro PC;
- installazione su un PC senza .NET; aggiornamento sopra una versione precedente;
- il flusso di rilascio su GitHub (`release.yml`). CI invece funziona: su `main` passano test, pacchetti, installer, avvio e finestre vere;
- Windows 10;
- quasi tutti i programmi elencati in `docs/compatibility.md`.

## Prossimi passi

**Prima, le verifiche:** l'elenco qui sopra, cominciando da Google Drive e dall'installazione su un altro PC.

**Poi le funzioni** (`docs/spec.md`, sezioni 6 e 10):
1. voci usate di recente: più in alto nei risultati, e mostrate quando la casella è vuota;
2. file cloud scaricati in anticipo quando ci si ferma su uno di essi;
3. cartella di appoggio, per i programmi che non accettano il trascinamento;
4. parole trovate in evidenza, icone per tipo di file, tema scuro;
5. finestre di scelta cartella attraverso la barra dell'indirizzo: prima si guarda l'esito dell'esperimento in `DialogCheck`.

**Distribuzione:** firma del codice (da valutare SignPath Foundation), pubblicazione su winget, aggiornamenti.

## Come si lavora

1. Un ramo per ogni funzione. CI parte da sola su `main`, sui rami `stage-*` e sulle pull request.
2. Un difetto di ricerca segnalato diventa prima un test, poi una correzione.
3. Prima di unire: test con `0 failed`; se cambia l'App, compilazione e prova su Windows; se cambiano le finestre, anche `DialogCheck`.
4. Nello stesso lavoro si aggiornano `docs/spec.md`, gli altri documenti toccati e le sezioni "Stato" e "Prossimi passi" di questo file. **Non scrivere che qualcosa funziona se nessuno l'ha provato.**
