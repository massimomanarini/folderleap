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

- `src/FolderLeap.Core`: tutta la logica (ricerca, scansione, configurazione, regole delle finestre, testi). Nessuna API di Windows. **La logica nuova va qui, con i suoi test.** Le classi da conoscere per l'indice: `BaseIndex` (motore di ricerca, nomi in forma compatta), `ArchiveIndex` (l'indice di un archivio in due parti), `FolderTree` (albero di una scansione, o vista sull'indice che carica solo le cartelle che servono), `Catalog` (gli archivi, i file, la regola 3), `IndexService` (i tempi).
- `src/FolderLeap.App`: solo ciò che richiede Windows (finestra di ricerca, icona vicino all'orologio, scorciatoia, impostazioni).
- `tests/FolderLeap.Core.Tests`: normale programma da console. `dotnet test` non si usa.
- `bench/FolderLeap.Bench`: misure di velocità. Il motore di ricerca non si riscrive senza numeri che lo giustifichino. Con `live` misura il programma intero su un disco inventato: avvio, memoria, un aggiornamento, una scansione, il consumo a regime.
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
- Un indice parziale (prima indicizzazione non finita) non deve mai passare per completo: sta in `partial-<id>.bin`, non in `index-<id>.bin`, e non è mai termine di paragone per la regola 3. Il formato di `index-<id>.bin` è quello della 0.1.0 e non si cambia senza continuare a leggere il vecchio.
- L'ordine dell'elenco di un archivio dipende solo dal contenuto (`FolderTree`), non dall'ordine di lettura: chi cambia la scansione deve far passare i test che la confrontano con l'ordine della 0.1.0.
- Nel log e nel testo della Diagnostica gli archivi si chiamano `archive 1`, `archive 2`: l'identificativo deriva dal nome scelto dall'utente. `build/smoke-test-app.ps1` lo controlla.
- Una chiamata al disco può non tornare mai: non si fa sul thread dell'interfaccia né su quello che decide i tempi, ma su un thread che si può abbandonare (`TreeWalk`), e mai più di 3 per archivio.
- Nei test, su Windows una pausa breve dura almeno 15 ms: i tempi limite troppo stretti falliscono solo lì.
- `[skip ci]` va bene per le modifiche ai soli documenti, **mai sul commit a cui punterà un tag**: il flusso di rilascio non parte.
- `AppId` in `installer/folderleap.iss` non si cambia mai.
- **Un aggiornamento non deve mai costare quanto l'archivio è grande** (`docs/spec.md`, "L'indice in due parti"): niente che scorra tutto l'indice sul percorso di `Catalog.UpdateFolders`, della messa in uso della vista o del salvataggio delle modifiche. Il benchmark `live` lo misura: un file nuovo costa lo stesso a 100.000 e a 5 milioni di elementi.
- **Il risultato di una ricerca non deve dipendere da quale parte dell'indice contiene un elemento.** Chi tocca `ArchiveIndex`, `FolderTree.OverIndex` o `BaseIndex` deve far passare i test casuali (`LiveIndexTests`, `LiveCatalogTests`): confrontano ogni passo con un indice costruito da capo.
- La parte piccola dell'indice pesa quanto le **cartelle** cambiate, non quanto le modifiche: le cartelle che cambiano tutto il giorno la riempiono di nuovo subito dopo ogni riunione. Per questo tra due riunioni passa almeno un'ora (`CatalogOptions.MergeMinGap`): toglierlo riporta a rifare l'indice di continuo.
- I nomi sono tenuti in UTF-8, con i surrogati spaiati scritti come tre byte (`EntryText`): un `Encoding.UTF8` normale li perderebbe, e quel nome serve per aprire il file. Il file dell'indice resta in UTF-16.
- `index-<id>.bin` non si riscrive a ogni modifica: ciò che cambia va in `changes-<id>.bin`, legato al file dell'indice dal suo SHA-256. Un test che vuole "ciò che è salvato" deve caricare entrambi (un nuovo `Catalog` e `LoadSaved`).
- A finestra chiusa le modifiche si raccolgono e si leggono dopo `updateWhenClosedSeconds` (180): un test o una prova automatica che crea un file e aspetta di vederlo deve aprire la finestra (`SetAttention(true)`) o accorciare quel tempo, come fa `build/smoke-test-app.ps1`.
- La fiducia nelle notifiche (`NotificationTrust`) si decide su ciò che Windows dice dell'unità, **non su `kind`**: un'unità cloud con una lettera risulta `local`. E la domanda all'unità si fa solo sul thread di lettura di una scansione, mai altrove.
- L'elenco delle cartelle proposte da lasciare fuori (`SuggestedExclusions`) contiene solo posizioni di Windows: nessun nome di programma (regola 6). Va tenuto uguale alla tabella in `docs/spec.md`.

## Stato al 31/12/2026

Versioni: **0.1.0**, prima anteprima pubblica, creata a mano sul PC del titolare il 30/12/2026; **0.1.1**, unita a `main` il 31/12/2026, con i file creati dal flusso di rilascio di GitHub; **0.1.2**, unita a `main` lo stesso giorno. La pubblicazione la decide il titolare: lo stato vero è nella pagina delle release.

La **0.1.1** rifà l'indicizzazione (`docs/spec.md`, sezione 5): a livelli e cercabile mentre procede, riprendibile dopo un'interruzione, avanzamento nella riga di stato, cartelle che non rispondono saltate e riprovate, notifiche e ricerche che fanno rileggere solo le cartelle interessate, modalità di aggiornamento per archivio, scheda Diagnostica.

La **0.1.2** cambia il modo in cui l'indice resta aggiornato (`docs/spec.md`, sezione 5, "L'indice in due parti" ed "Esclusioni per cartella"; sezione 7 per il motore e le misure):
- l'indice di un archivio ha una parte grande che non si tocca e una piccola con ciò che è cambiato: un file nuovo costa quanto la sua cartella, non quanto l'archivio; le due parti si riuniscono di rado;
- ciò che cambia si salva in `changes-<id>.bin`; `index-<id>.bin` resta nel formato della 0.1.0 e non si riscrive a ogni modifica;
- a finestra di ricerca chiusa le cartelle cambiate si raccolgono e si leggono ogni tre minuti, o appena si preme la scorciatoia;
- in Automatico, dove le notifiche sono affidabili (disco fisso NTFS o ReFS, notifiche attive, nulla perso) la scansione completa arriva ogni 6 ore invece che entro il 5% del tempo; all'avvio parte dopo due minuti;
- cartelle lasciate fuori per archivio (`excludeFolders`), con le cartelle di sistema e temporanee proposte per un disco intero e una scheda Esclusioni nelle Impostazioni;
- nomi in forma compatta e ricerca con cartelle e file separati: circa metà della memoria, ricerche di più parole molto più veloci.

**Funziona su Windows 11 (0.1.0, provato dal titolare):** ricerca, icona, scorciatoia, impostazioni, finestre Apri e Salva di nuovo tipo, trascinamento, installazione con il setup e disinstallazione. Provato anche su un intero disco di circa 680.000 elementi, e installato su alcuni PC con Google Drive in streaming: su quasi tutti indicizza e funziona; su uno dopo 40 minuti la prima scansione non era finita, senza modo di capire perché (da qui la 0.1.1). Il log di quel PC non è ancora stato visto: la causa non è nota.

**0.1.2:** il titolare l'ha provata sul suo PC con Windows 11 il 31/12/2026 e ha riferito che funziona bene, senza riportare i singoli controlli né i numeri della Diagnostica. **Provato in automatico, per la 0.1.1 e la 0.1.2:** i test di Core (Linux e Windows) e, su GitHub, compilazione dell'App, pacchetti, installer, finestre vere e avvio, compreso un file nuovo raccolto rileggendo la sua cartella senza rifare l'indice. **Restano da riportare uno per uno**: finestra di ricerca durante l'indicizzazione, impostazioni con le modalità, scheda Diagnostica (`docs/testing.md`, sezione 6 bis); riposo a finestra chiusa, scheda Esclusioni, memoria (sezione 6 ter). Le misure della 0.1.2 nella sezione 7 della specifica vengono dal benchmark, con un disco inventato tenuto in memoria: **nulla è stato misurato su un disco vero**.

**Mai provato, o non confermato:**
- la 0.1.1 e la 0.1.2 su Google Drive in streaming, e sul PC lento che ha fatto nascere la 0.1.1;
- se Google Drive segnala le modifiche fatte da un altro PC (`docs/testing.md`, controllo 111);
- una cartella che davvero non risponde mai: solo simulata nei test;
- quanto consuma davvero il programma a finestra chiusa su un disco di sistema, quante scansioni complete fa in un'ora (controlli 153-154) e quante volte al giorno riunisce le due parti dell'indice (controlli 130-136): il limite e l'ora di attesa tra due riunioni sono scelti sui numeri del benchmark;
- la memoria del programma intero su Windows, con la finestra e l'icona (controllo 139): il benchmark misura un processo con il solo archivio;
- se l'elenco delle cartelle proposte da lasciare fuori è quello giusto su PC veri, e se i testi della scheda Esclusioni si capiscono;
- installazione su un PC senza .NET; aggiornamento dalla 0.1.0 e dalla 0.1.1 alla 0.1.2, e ritorno alla 0.1.1;
- Windows 10;
- quasi tutti i programmi elencati in `docs/compatibility.md`.

## Prossimi passi

**Prima, le prove a mano**: della 0.1.2 (`docs/testing.md`, sezione 6 ter, a partire dai controlli 130-137) e, se non sono state fatte, della 0.1.1 (sezione 6 bis, 100-105). Dal PC del titolare, e poi dal PC lento, serve il testo della scheda Diagnostica dopo almeno un'ora di uso.

**Poi le verifiche** rimaste nell'elenco qui sopra.

**Poi le funzioni** (`docs/spec.md`, sezioni 6 e 10):
1. voci usate di recente: più in alto nei risultati, e mostrate quando la casella è vuota. La ricerca accetta già l'uso recente come elenco delle voci usate (`CatalogView.Search`, `ArchiveIndex.FindEntry`), e il tetto al punteggio ne tiene conto: mancano `usage.json` e la casella vuota;
2. file cloud scaricati in anticipo quando ci si ferma su uno di essi;
3. cartella di appoggio, per i programmi che non accettano il trascinamento;
4. parole trovate in evidenza, icone per tipo di file, tema scuro;
5. finestre di scelta cartella attraverso la barra dell'indirizzo: prima si guarda l'esito dell'esperimento in `DialogCheck`.

Rimasto fuori dalla 0.1.2, da valutare con i dati dei PC veri:
- **una scansione completa** costruisce ancora l'albero intero dell'archivio (memoria passeggera pari a circa due volte l'indice). È diventata rara dove le notifiche sono affidabili, ma dove non lo sono (cloud in streaming, rete) resta al 5% del tempo. Da fare: confrontarla con l'indice cartella per cartella senza costruire l'albero. Non è semplice oggi: `TreeWalk` scrive in un `FolderTree`, e un albero sopra l'indice che legge tutte le cartelle finisce per caricarlo tutto;
- se "disco fisso NTFS o ReFS" è la regola giusta per fidarsi delle notifiche: decisa a tavolino, da confrontare con ciò che la Diagnostica riferisce sui PC veri (controllo 155), in particolare per Google Drive in streaming e in copia locale;
- riprendere dopo un'interruzione anche una scansione di controllo; più thread di lettura per gli archivi lenti;
- più thread per la ricerca: solo oltre il milione di elementi e per le ricerche di una lettera (`docs/spec.md`, sezione 7);
- l'elenco delle parole per la correzione è ancora un dizionario di stringhe: da misurare su un disco vero;

**Distribuzione:** firma del codice (da valutare SignPath Foundation), pubblicazione su winget, aggiornamenti.

## Come si lavora

1. Un ramo per ogni funzione. CI parte da sola su `main`, sui rami `stage-*` e sulle pull request.
2. Un difetto di ricerca segnalato diventa prima un test, poi una correzione.
3. Prima di unire: test con `0 failed`; se cambia l'App, compilazione e prova su Windows; se cambiano le finestre, anche `DialogCheck`.
4. Nello stesso lavoro si aggiornano `docs/spec.md`, gli altri documenti toccati e le sezioni "Stato" e "Prossimi passi" di questo file. **Non scrivere che qualcosa funziona se nessuno l'ha provato.**
