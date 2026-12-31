# FolderLeap: specifica di progetto

Ricerca istantanea di cartelle e file per Windows 11: scorciatoia, due parole, Invio, e sei nella cartella giusta da qualsiasi programma.

- **Repository:** `folderleap`
- **Namespace:** `FolderLeap`
- **Licenza:** Apache License 2.0, repository pubblico
- **Descrizione breve (GitHub):** *Instant folder and file search for Windows. Type two words, land in the right folder, from any app.*

Stato: 31/12/2026, versione 6. Le tappe da 1 a 4 sono fatte e la prima anteprima pubblica, 0.1.0, è uscita il 30/12/2026 (sezione 10). La 0.1.1, del 31/12/2026, cambia l'indicizzazione (sezione 5): a tappe, riprendibile, con aggiornamenti mirati e modalità per archivio. La 0.1.2 cambia il modo in cui l'indice resta aggiornato: una modifica costa quanto ciò che è cambiato e non quanto l'archivio è grande ("L'indice in due parti", sezione 5), il programma riposa quando la finestra è chiusa, le cartelle di sistema di un disco intero si lasciano fuori, la memoria è circa la metà. Per riprendere il lavoro: `CLAUDE.md`, nella cartella principale, riassume regole, comandi e prossimi passi.

---

## 1. Problema e obiettivo

Chi lavora su archivi ordinati per cliente, pratica o progetto ripete ogni giorno lo stesso percorso: Esplora risorse → unità → archivio → cliente → sottocartella → file. Sono 30-60 secondi ogni volta, spesso solo per allegare un documento.

**Obiettivo:** da qualsiasi programma, scorciatoia → "rossi contratti" → Invio, in meno di 5 secondi.

### Cosa deve fare
1. Indicizzare **uno o più archivi** scelti dall'utente: dischi locali, NAS, Google Drive, OneDrive, Dropbox.
2. Cercare insieme **cartelle e file**, con una o più parole in qualsiasi ordine.
3. Proporre in cima la cartella più probabile: "rossi contratti" → `Clienti\Rossi\Contratti`.
4. Usare il risultato dove serve: Esplora risorse, finestre Apri/Salva, mail, altri programmi.
5. Rispondere mentre si scrive, senza attese percepibili.

### Principi
- **Generico.** Nessun riferimento nel codice a settori, clienti o programmi specifici. Le differenze stanno nella configurazione.
- **Nessuna struttura presupposta.** Qualsiasi profondità, qualsiasi nome di cartella.
- **Sola lettura** sugli archivi.
- **Tutto in locale.** Nessun server, nessun account, nessuna connessione.

### Fuori dalla prima versione
Ricerca nel contenuto dei documenti, sinonimi, modelli di cartelle, integrazione con le API dei servizi cloud, versioni Mac e Linux.

---

## 2. Tipi di archivio

| Tipo | Notifiche di modifica | Attenzione a |
|---|---|---|
| Disco locale | Affidabili | – |
| NAS / cartella di rete | Variabili | Può essere scollegato o lento |
| Google Drive in streaming | Da verificare: c'è chi ha segnalato problemi [1] | Aprire un file lo scarica. L'unità non è visibile ai programmi avviati come amministratore [2] |
| Google Drive in mirroring, OneDrive, Dropbox | Da verificare | File "solo online": aprirli li scarica |

La ricerca di Windows non indicizza Google Drive in streaming [3]: è uno dei casi in cui FolderLeap serve di più.

**Conseguenza di progetto:** le notifiche di Windows (`FileSystemWatcher`) accelerano l'aggiornamento, ma non sono mai l'unica fonte.

---

## 3. Verifiche da fare presto

Non bloccano le tappe 1-3. Annotare i risultati in `docs/compatibility.md`, che resta la tabella di compatibilità del progetto.

**V1. Quanti elementi e quanto dura la scansione**, per ogni tipo di archivio (PowerShell non da amministratore):
```powershell
$r = 'G:\Il mio Drive\Clienti'
Measure-Command { $script:n = (Get-ChildItem -LiteralPath $r -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object).Count }
$script:n
```

**V2. Notifiche.** Lanciare, poi creare un file da questo PC e uno da un altro:
```powershell
$w = [IO.FileSystemWatcher]::new($r); $w.IncludeSubdirectories = $true
1..10 | % { $w.WaitForChanged('All', 30000) }
```

**V3. Programmi di destinazione.** Per ciascuno: accetta il trascinamento? Accetta Ctrl+V di un file? La finestra Apri/Salva è quella standard di Windows?
Minimo da coprire: Outlook classico, nuovo Outlook, Word, Excel, Edge, Chrome, un lettore PDF, un'applicazione in desktop remoto o nel browser.
Per il nuovo Outlook le testimonianze su Ctrl+V sono contrastanti [4][5]: va provato.

| Esito | Scelta |
|---|---|
| V1 sotto 1 minuto | Scansione completa periodica (sezione 5) |
| V1 oltre 5 minuti | Dare priorità alla riscansione dei singoli rami; valutare più thread |
| V2 riceve le modifiche | Watcher come segnale, scansioni complete più rade |
| V2 non le riceve | Solo scansioni e aggiornamento mirato |

---

## 4. Architettura

**Stack:** C#, .NET 10, WinForms, **nessuna dipendenza esterna**: nessun pacchetto NuGet, nemmeno per i test. WinForms e non WPF perché la finestra è una sola e conta partire in fretta e consumare poco.

```
folderleap/
  FolderLeap.slnx        elenco dei progetti
  Directory.Build.props  impostazioni comuni a tutti i progetti
  README.md              in inglese
  README.it.md           la stessa pagina in italiano: le due vanno aggiornate insieme
  CLAUDE.md              punto di partenza per chi sviluppa: regole, comandi, stato, prossimi passi
  LICENSE                Apache License 2.0
  NOTICE                 attribuzione all'autore, da mantenere in ogni redistribuzione
  src/
    FolderLeap.Core/     net10.0          nessuna API Windows
      Search/            motore di ricerca, nomi in forma compatta, punteggio, correzione
      Indexing/          scansione a livelli, indice in due parti, file salvati, regola 3, più archivi, aggiornamento mirato, esclusioni, modalità e tempi
      Configuration/     config.json, cartelle proposte da lasciare fuori, scorciatoia, log
      Dialogs/           riconoscimento delle finestre Apri/Salva, regole di Invio, procedura
      Presentation/      righe dei risultati, testi, riga di stato, testo della diagnostica
      Resources/         testi in inglese e in italiano (.resx)
    FolderLeap.App/      net10.0-windows  finestra, tray, scorciatoia, impostazioni
  tests/
    FolderLeap.Core.Tests/   programma da console che esegue i test
  bench/
    FolderLeap.Bench/        archivio sintetico
  tools/
    FolderLeap.DialogCheck/  prova il codice delle finestre Apri/Salva su finestre vere (solo Windows)
  installer/
    folderleap.iss       installer per utente (Inno Setup)
  build/
    package.ps1          crea zip, installer e impronte da un eseguibile pubblicato
    smoke-test-*.ps1     prove automatiche dell'installer e dell'avvio, per CI
  .github/workflows/
    ci.yml               test, compilazione, pacchetti e prove a ogni push
    release.yml          bozza di rilascio a ogni tag v…
  docs/
    spec.md              questo file
    testing.md           come compilare, provare e controllare a mano
    releasing.md         come pubblicare una versione
    compatibility.md     tabella di compatibilità, da compilare con le prove
```

- Un eseguibile, istanza singola, icona vicino all'orologio, avvio con Windows (`HKCU\...\Run`, disattivabile).
- Thread: uno per archivio, che dorme quasi sempre e decide che cosa fare (`IndexService`); durante una scansione, uno che la sorveglia e uno che legge. Le decisioni sui tempi sono funzioni pure dell'orologio (`UpdateSchedule`), provate senza aspettare.
- Gira come utente normale (`asInvoker`), mai come amministratore.
- L'indice in memoria è **immutabile**: chi aggiorna ne costruisce uno nuovo e scambia il riferimento in modo atomico. La ricerca non usa mai lock. "Nuovo" non vuol dire rifatto da capo: il nuovo indice condivide con il precedente tutto ciò che non è cambiato (sezione 5, "L'indice in due parti").
- Codice, commenti e commit in inglese. Interfaccia in **italiano e inglese** tramite file di risorse, secondo la lingua di Windows.
- **Tutta la logica che si può provare sta in Core**, compresi i testi dell'interfaccia e la composizione delle righe mostrate. L'App disegna e reagisce ai tasti, niente di più: è la parte che non si può provare in automatico e deve restare piccola.

### Scelte di progetto
- **`.slnx` invece di `.sln`.** È il formato predefinito di .NET 10: poche righe di XML leggibili, senza identificativi casuali, quindi senza conflitti nei merge. Lo aprono la riga di comando e Visual Studio 2022 17.13 o successivo.
- **Test senza framework.** `FolderLeap.Core.Tests` è un normale programma da console, senza xUnit né altri pacchetti: è una scelta voluta. Si compila ed esegue ovunque ci sia l'SDK, anche senza rete, e restituisce codice 0 se tutto passa, 1 altrimenti. Per questo **`dotnet test` non si usa**: i comandi sono nella sezione 11.
- **Avvisi come errori solo in Core**, con `AnalysisLevel` fissato a 10.0: un SDK più recente non può far fallire la compilazione per regole nuove. Nessun `global.json`: va bene qualsiasi SDK 10.
- **Versione in un solo punto**: `<Version>` in `Directory.Build.props`. Da lì la leggono il programma (scheda Informazioni), i nomi dei file e l'installer; il flusso di rilascio rifiuta un tag che non corrisponde.
- **Dati sull'autore in un solo punto**: `AppInfo` in Core. Il programma li mostra nella scheda Informazioni e apre i collegamenti solo su clic, passando l'indirizzo a Windows; da solo non si collega a nulla.
- **Il progetto App è solo per Windows.** Su Linux o macOS si compilano Core, test e benchmark uno per uno; la soluzione intera lì fallisce perché contiene l'App.

### File locali, in `%LOCALAPPDATA%\FolderLeap\`
| File | Contenuto |
|---|---|
| `config.json` | archivi, scorciatoia, intervalli, esclusioni |
| `index-<id>.bin` | la parte grande dell'indice di ciascun archivio: sempre completa, scritta dopo una scansione o quando le due parti vengono riunite |
| `changes-<id>.bin` | ciò che è cambiato dopo che `index-<id>.bin` è stato scritto: piccolo, si riscrive solo lui (sezione 5) |
| `partial-<id>.bin` | prima indicizzazione non ancora finita, per riprenderla (sezione 5) |
| `scan-state.json` | per archivio: ora e durata dell'ultima scansione completa, e con quali esclusioni è stato fatto l'indice salvato |
| `usage.json` | quante volte e quando ogni percorso è stato scelto (tappa 5) |
| `log.txt` | errori e tempi, a rotazione, **senza nomi di file, cartelle o archivi**: gli archivi sono "archive 1", "archive 2", secondo l'ordine nelle Impostazioni |

### `config.json`
```json
{
  "roots": [
    { "id": "clienti",  "label": "Clienti",  "path": "G:\\Il mio Drive\\Clienti", "kind": "cloud", "update": "automatic" },
    { "id": "progetti", "label": "Progetti", "path": "\\\\nas\\progetti",         "kind": "network", "update": "daily", "updateTime": "13:00" },
    { "id": "disco",    "label": "Disco",    "path": "C:\\", "kind": "local",
      "excludeFolders": ["Windows\\Temp", "Users\\*\\AppData\\Local"] }
  ],
  "hotkey": "Ctrl+Shift+Space",
  "language": "auto",
  "minScanIntervalMinutes": 5,
  "folderTimeoutSeconds": 30,
  "updateWhenClosedSeconds": 180,
  "excludeNames": ["desktop.ini", "Thumbs.db", "~$*", "*.tmp", ".git", "node_modules",
                   "$RECYCLE.BIN", "System Volume Information"],
  "prefetchMaxMB": 20,
  "dropFolder": { "enabled": false, "path": "%USERPROFILE%\\FolderLeap Drop", "cleanupHours": 24 }
}
```
- `id`: lettere minuscole, cifre, `-` e `_`, al massimo 40 caratteri. Dà il nome al file dell'indice, quindi non può contenere altro. Lo propone il programma a partire dal nome.
- `kind`: `local`, `network` o `cloud`. Per ora il programma propone `network` per i percorsi `\\server\...` e `local` per gli altri; `cloud` si imposta a mano. Servirà al precaricamento (6.5).
- `label`: il nome mostrato, e anche **cercabile**. "progetti rossi contratti" distingue due archivi che contengono entrambi "Rossi". Due archivi non possono avere lo stesso nome.
- `update`: `automatic` (se manca), `frequent`, `daily` o `manual`: sezione 5, "Modalità di aggiornamento". Un valore sconosciuto vale `automatic`, così un file scritto da una versione più nuova resta leggibile. `updateTime`: ora della scansione giornaliera, `HH:mm`.
- `folderTimeoutSeconds`: dopo quanti secondi senza ricevere nulla una cartella viene saltata (sezione 5).
- Un `config.json` della 0.1.0 si legge così com'è: tutti gli archivi risultano in automatico.
- `excludeNames`: nomi di file o cartelle da ignorare **in tutti gli archivi**; `*` vale per qualsiasi testo, `?` per un carattere, maiuscole e minuscole sono equivalenti. In una cartella esclusa non si entra.
- `excludeFolders`, dentro un archivio: cartelle **di quell'archivio** da lasciare fuori, scritte come percorso sotto la cartella dell'archivio (`Windows\Temp`). Ogni parte del percorso può usare `*` e `?` (`Users\*\AppData\Local` vale per ogni utente). Una cartella con lo stesso nome in un altro punto non è toccata. Sezione 5, "Esclusioni per cartella".
- `updateWhenClosedSeconds`: a finestra di ricerca chiusa, dopo quanti secondi dalla prima modifica segnalata si leggono, tutte insieme, le cartelle cambiate (sezione 5, "Come resta aggiornato"). 180 se manca.
- Un `config.json` della 0.1.0 o della 0.1.1 si legge così com'è: nessuna cartella lasciata fuori, e nessuna viene aggiunta da sola.
- `prefetchMaxMB` e `dropFolder` riguardano la tappa 5. Il programma non li usa ancora, ma li conserva quando salva il file, come ogni altra voce che non conosce, anche dentro un archivio.
- Gli archivi si aggiungono da una finestra di impostazioni; il file resta modificabile a mano.
- Due archivi non possono essere uno dentro l'altro: avvisare e rifiutare.
- Scorciatoia: uno o più tra `Ctrl`, `Alt`, `Shift`, `Win`, più un tasto. `Ctrl+Alt+...` viene rifiutata, perché su molte tastiere, quella italiana compresa, equivale ad AltGr. Se è occupata da un altro programma, avvisare e farne scegliere un'altra.

---

## 5. Indicizzazione

### Regole inderogabili
1. **Solo nomi, mai contenuti.** Non aprire i file durante la scansione: su un archivio cloud significherebbe scaricarli.
2. **Niente icone o anteprime lette dal file.** Usare `SHGetFileInfo` con `SHGFI_USEFILEATTRIBUTES`, che ricava l'icona dall'estensione, e tenerle in cache.
3. **Mai sostituire un indice buono con uno rotto.** Vale per ogni archivio separatamente: se la radice non è raggiungibile, o la scansione trova oltre il 30% di elementi in meno, tenere il precedente, riprovare e segnalarlo. Dopo due scansioni concordanti il calo è reale e si accetta.
4. **Sola lettura.** Il programma non crea, sposta, rinomina o cancella nulla dentro gli archivi.

### La regola 3 in dettaglio
Le quattro regole restano quelle scritte sopra. Questi sono i casi che il codice (`SnapshotGuard`) distingue, per ogni archivio:

| La scansione... | Cosa succede |
|---|---|
| non riesce a leggere la radice | L'indice precedente resta. Stato "non raggiungibile" |
| perde la radice a metà | La scansione è nulla, come sopra. Non si tiene un risultato a metà |
| trova almeno il 70% degli elementi di prima | Accettata |
| ne trova meno del 70% | L'indice precedente resta, e si ricorda il numero trovato |
| ne trova di nuovo meno del 70%, e il numero differisce al più del 10% da quello ricordato | Accettata: due scansioni concordano, il calo è reale |
| ne trova di nuovo meno del 70%, ma un numero diverso | L'indice precedente resta; si ricorda il nuovo numero |
| non trova **nulla**, e prima c'erano elementi | **Mai accettata da sola**, nemmeno se si ripete |

L'ultimo caso è stato aggiunto in fase di progetto. Un'unità cloud montata ma non ancora popolata, o una condivisione di rete collegata a un disco assente, si presentano come una cartella vuota: con la sola regola delle due scansioni concordanti, dopo pochi minuti l'indice verrebbe azzerato proprio quando serve. Chi svuota davvero un archivio lo toglie dalle impostazioni.

Le due scansioni concordanti sono consecutive, quindi distanti almeno quanto l'intervallo tra scansioni. Lo stato in attesa non si salva: dopo un riavvio si riparte dall'indice salvato e servono di nuovo due scansioni.

### Scansione
- Una cartella alla volta con `FileSystemEnumerable<T>`. Si leggono solo nome, tipo e attributo di collegamento.
- **A livelli, dall'alto.** Prima ciò che sta direttamente nell'archivio, poi il secondo livello, e così via (`TreeWalk`): i nomi dei clienti o dei progetti si trovano quasi subito anche in un archivio molto grande.
- **Ordine stabile, e indipendente dall'ordine di lettura.** L'elenco di un archivio ha sempre la stessa forma: gli elementi di una cartella sono ordinati per nome e restano vicini; ogni cartella viene dopo la propria cartella superiore. L'ordine dipende solo da ciò che l'archivio contiene (`FolderTree`): una scansione a livelli, una scansione interrotta e ripresa, e l'aggiornamento di una sola cartella danno **lo stesso identico elenco** di una scansione fatta tutta di seguito, che è anche l'elenco che produceva la 0.1.0. Quindi a parità di punteggio l'ordine dei risultati non cambia, si riconosce subito se non è cambiato nulla, e i file salvati dalla 0.1.0 restano validi. Aggiungere elementi non cambia mai l'ordine tra quelli che c'erano già.
- **Ogni padre prima dei suoi figli**: l'algoritmo di ricerca si basa su questo, e la costruzione dell'indice lo verifica.
- Giunzioni e collegamenti simbolici si elencano ma non si seguono, per evitare cicli.
- **Strutture senza fine.** Un collegamento che non è marcato come tale (succede con le scorciatoie di alcuni servizi cloud) può riportare a una cartella superiore. Due limiti lo fermano: oltre **100 livelli** di profondità non si entra, e a **5 milioni di elementi** per archivio la scansione smette di aggiungere cartelle. Entrambi i casi vengono contati e compaiono nella scheda Diagnostica.
- I file nascosti o di sistema non si scartano in base agli attributi: decidono solo `excludeNames` ed `excludeFolders`, che sono visibili e modificabili nelle Impostazioni.
- Percorsi oltre 260 caratteri: `longPathAware` nel manifest.

### Prima indicizzazione: a tappe, visibile, riprendibile
Nella 0.1.0 la prima scansione era tutto o niente: finché non finiva non si trovava nulla, e se veniva interrotta (programma chiuso, PC spento, OK nelle Impostazioni) ripartiva da capo. Su un archivio lento poteva non finire mai. Ora:

- **Ciò che è stato trovato si cerca subito.** Durante la prima indicizzazione l'elenco parziale viene messo in uso a intervalli: la prima volta appena letto il primo livello, poi non prima di 1 secondo e non prima di 20 volte il tempo che è servito l'ultima volta (su un archivio enorme ricostruire l'indice costa: resta intorno al 5% del tempo). Una cartella non ancora letta compare come cartella vuota.
- **L'avanzamento si vede.** La riga di stato della finestra di ricerca dice "Clienti: prima indicizzazione, 48.000 elementi finora, 12 min", e aggiunge "nessuna novità da 3 min" quando da più di 90 secondi non è stata completata la lettura di nessuna cartella. Niente percentuale: il totale non si conosce.
- **Un'interruzione non fa ripartire da capo.** Il lavoro fatto si salva ogni minuto, e quando il programma si chiude, in `partial-<id>.bin`: elementi trovati e, per ogni cartella, se è ancora da leggere. Al riavvio quell'elenco è cercabile subito e la scansione continua dalle cartelle non lette. Si perde al più la cartella che era in lettura. Un file più vecchio di 30 giorni, o scritto con altre esclusioni, non si usa.
- **Un indice parziale non viene mai scambiato per uno completo.** Sta in memoria con un contrassegno e su disco in un file diverso, con un'altra sigla (`FLPX`): `index-<id>.bin` contiene solo indici di scansioni complete, e nemmeno la 0.1.0 può leggere un parziale come indice. Un parziale non è mai termine di paragone per la regola 3, non sostituisce mai un indice completo (se esistono entrambi, vale il completo), e sulle sue cartelle non si fanno aggiornamenti mirati.
- Limite noto: ciò che è cambiato, in una cartella già letta, tra un'interruzione e la ripresa si vede alla scansione completa successiva. La ripresa vale per la prima indicizzazione; una scansione di controllo interrotta riparte da capo la volta dopo, ma nel frattempo l'indice precedente resta in uso.

### Cartelle che non rispondono
Una chiamata al sistema che non ritorna (un'unità cloud che non risponde) non si può annullare. Per questo la lettura avviene su un thread a parte, a bassa priorità, sorvegliato da un altro:

- se una cartella **non consegna nessun elemento per 30 secondi** (`folderTimeoutSeconds`), viene saltata: il thread fermo si abbandona, e la scansione prosegue con un thread nuovo. Una cartella enorme che continua a consegnare elementi non è bloccata, per quanto ci metta: il tempo si conta dall'ultimo elemento ricevuto;
- la cartella saltata resta nell'indice con il contenuto che aveva (o vuota, se non era mai stata letta), viene contata tra le "cartelle non leggibili" e **riprovata**: una volta alla fine della stessa scansione, se nel frattempo le chiamate ferme sono tornate, e comunque alla scansione successiva. Ciò che una chiamata abbandonata consegna in ritardo si scarta;
- **limite ai thread abbandonati: 3 per archivio.** Raggiunto il limite non si legge più nulla da quell'archivio: lo stato diventa "non risponde", ciò che è stato trovato resta cercabile, e ogni minuto si controlla se una chiamata è tornata. Se non torna nessuna, si resta così fino al riavvio del programma: a quel punto le cartelle abbandonate vengono lasciate per ultime, così il resto dell'archivio si completa comunque;
- i thread abbandonati non tengono in vita il programma: **la chiusura non aspetta** una chiamata ferma.

### Errori durante la scansione
Un errore su una cartella non ferma la scansione, di qualunque tipo sia: nella 0.1.0 un errore inatteso annullava l'intera scansione, che poi ripartiva e falliva nello stesso punto. Cosa resta dipende dal tipo di errore:

| Errore sulla cartella | Cosa resta nell'indice |
|---|---|
| Errore di lettura (rete, dispositivo), errore inatteso, nessuna risposta | La cartella con **il contenuto che aveva nell'indice precedente** |
| Accesso negato | La cartella, vuota. Ciò che l'utente non può più vedere non resta (sezione 9) |
| Cartella sparita nel frattempo | La cartella, vuota; alla scansione successiva sparisce |
| Errore sulla radice, o radice sparita mentre una cartella dà errore | Nessun risultato: vale la regola 3 |

Le cartelle con errore si riprovano una volta alla fine della scansione. Nel log e nella Diagnostica finiscono solo i conteggi e il tipo di errore, mai i nomi. Il contenuto conservato resta finché la cartella non torna leggibile.

**Una scansione che fallisce lo dice.** Se la scansione stessa si interrompe per un errore del programma, lo stato dell'archivio diventa "fallita": la riga di stato dice "l'ultimo controllo si è fermato per un errore. Prossimo tentativo: alle 14:32", e non più "scansione in corso". I tentativi si ripetono dopo 1, 2, 4... minuti, al massimo ogni ora.

### Più archivi, una sola ricerca
Ogni archivio si scansiona, si giudica e si salva per conto suo (`Catalog`), e ha **il proprio indice** (`ArchiveIndex`). Ciò che si cerca è una "vista" (`CatalogView`) che punta all'indice di ciascun archivio: metterne in uso una nuova non costa nulla che dipenda dalla grandezza degli archivi, e un archivio che cambia non tocca gli indici degli altri. La cartella dell'archivio è il primo elemento del suo indice, con nome uguale a `label`: il percorso reale si ottiene sostituendola con `path`. Un archivio non ancora letto ha comunque quell'elemento, così il nome si trova da subito.

La ricerca interroga gli archivi uno dopo l'altro e riunisce i risultati: a parità di punti viene prima l'archivio elencato per primo in `config.json`. Fino alla 0.1.1 gli elenchi di tutti gli archivi venivano copiati in un unico indice, da rifare per intero a ogni modifica di uno qualsiasi.

Gli identificativi dei risultati valgono per **una** vista. Chi cerca tiene il riferimento alla vista usata finché ha finito.

### Come resta aggiornato
Tre cose, dalla più leggera alla più pesante. Le prime due valgono in tutte le modalità tranne "Solo a richiesta".

1. **Notifiche: si rilegge solo la cartella interessata** (`Catalog.UpdateFolders`). A una notifica di creazione, eliminazione o rinomina (`FileSystemWatcher`) si rilegge la cartella che contiene l'elemento, non l'archivio. Una cartella nuova viene letta fino in fondo; se la cartella indicata non esiste più, si rilegge quella superiore. **Di ciò che viene eliminato o rinominato si annota anche il percorso stesso**: se quando si leggono le cartelle lì c'è di nuovo una cartella con quel nome, è un'altra cartella, e viene riletta **con tutto ciò che l'indice conosce sotto di lei**, così della vecchia non resta nulla. Per un file eliminato questo non costa niente: il suo percorso non è una cartella dell'indice, e si rilegge solo la cartella che lo conteneva. Si ignorano la cartella dei dati di FolderLeap e **tutto ciò che accade dentro una cartella lasciata fuori, a qualsiasi profondità**: su un disco intero è la gran parte di ciò che cambia. Se le notifiche si perdono (errore o buffer pieno) si chiede una scansione completa, nei limiti della modalità. Le notifiche si attivano solo dopo che l'archivio ha dimostrato di rispondere.
   **Quando si leggono dipende da chi guarda** (`IndexService.SetAttention`). Con la finestra di ricerca **aperta**, come nella 0.1.1: le notifiche si raccolgono per 2 secondi e poi si leggono. Con la finestra **chiusa** il programma riposa: le cartelle cambiate si raccolgono soltanto, e si leggono tutte insieme 3 minuti dopo la prima (`updateWhenClosedSeconds`). **Premere la scorciatoia le fa leggere subito**, in background: la finestra compare senza aspettare nessuna lettura, e ciò che viene trovato arriva da solo nei risultati, con le regole della sezione 6.1. Venti modifiche nella stessa cartella sono una lettura sola.
2. **Ricerca: si rileggono le prime cartelle trovate.** 0,4 secondi dopo che i risultati sono comparsi, il programma rilegge in background le prime 3 cartelle tra i risultati (per un file, la cartella che lo contiene) e fino a 30 cartelle già note al loro interno. Così un file appena arrivato si trova anche dove le notifiche non arrivano: se Google Drive segnali le modifiche fatte da un altro PC non è noto (sezione 2). La stessa cartella non si rilegge per un'altra ricerca prima di 30 secondi.
3. **Scansione completa**, come controllo di sicurezza: quando, lo decide la modalità (sotto). È l'unica che può togliere molto dall'indice, perché è l'unica giudicata per intero dalla regola 3.

In più: **il contenuto di una cartella** aperta con → viene sempre letto al momento, in ogni modalità; **F5** e "Aggiorna ora" fanno una scansione completa subito, in ogni modalità.

**Tempo speso.** Rileggere cartelle ha lo stesso limite delle scansioni: dopo un aggiornamento mirato il successivo non parte prima di 20 volte il tempo che è servito. Dalla 0.1.2 quel tempo è la sola lettura delle cartelle più pochi decimi di millisecondo: non c'è più un indice da rifare (misure nella sezione 7). Fino alla 0.1.1 un solo file nuovo costava, su un milione di elementi, circa 450 ms e 240 MB di memoria passeggera, e su un disco intero, dove qualcosa cambia sempre, questo succedeva ogni dieci secondi per tutto il giorno. A riposo il programma non fa nulla: un thread per archivio che dorme fino alla prossima scadenza. Dopo un aggiornamento mirato non si scrive subito su disco: dopo 5 minuti dalla prima modifica non salvata, e alla chiusura, si scrive **solo ciò che è cambiato** (`changes-<id>.bin`), non il file dell'indice.

**Regola 3 e aggiornamenti mirati.** Un aggiornamento mirato non deve diventare un modo per aggirarla:
- parte solo da un indice completo, mai durante la prima indicizzazione;
- se la radice non si legge, non si applica nulla;
- se la radice risulta **vuota** mentre l'indice ha elementi, non si applica nulla (è l'aspetto di un'unità collegata ma non ancora popolata);
- una cartella che dà errore o non risponde resta com'è;
- dall'ultima scansione completa gli aggiornamenti mirati possono togliere, tutti insieme, **al più il 30% degli elementi**: cioè mai più di quanto una sola scansione completa potrebbe togliere venendo accettata. Oltre, la modifica non si applica ("sembrano mancare molti elementi") e decide la scansione completa, con le sue due scansioni concordanti. Le aggiunte non hanno limite.

**Regola 3 ed esclusioni.** Lasciare fuori una cartella toglie elementi, e la scansione successiva ne troverebbe molti di meno: sarebbe trattenuta come un calo sospetto, per una cosa che l'utente ha appena chiesto. Per questo, quando il programma carica un indice salvato con esclusioni diverse da quelle in uso, **toglie subito** dall'indice ciò che le nuove esclusioni lasciano fuori, e il confronto della regola 3 parte da lì: il calo voluto non conta, **uno vero conta come sempre** (se insieme all'esclusione sparisce anche una cartella non esclusa, la scansione viene trattenuta). Ciò che invece non è più escluso torna con una scansione completa, che in questo caso parte subito in ogni modalità. Con quali esclusioni è fatto l'indice salvato sta in `scan-state.json`.

Un aggiornamento mirato può avvenire mentre una scansione completa è in corso. Se la scansione aveva già letto quella cartella, il suo risultato non contiene la modifica: per questo le cartelle aggiornate nel frattempo vengono rilette una volta a scansione finita.

### Modalità di aggiornamento, per archivio
Si sceglie nelle Impostazioni, da un elenco già su **Automatico**, con una riga che spiega la scelta. Non è mai una decisione da prendere quando si aggiunge un archivio. In `config.json`: `"update"` e, per la modalità giornaliera, `"updateTime"`.

| Modalità | Scansione completa | Notifiche e ricerca (1 e 2) | Per |
|---|---|---|---|
| **Automatico** (`automatic`) | Due minuti dopo l'avvio del programma. Poi, **dove le notifiche sono affidabili, ogni 6 ore** (mai prima di quanto chiede il limite del 5%); altrove dopo `max(minScanIntervalMinutes, 20 × durata dell'ultima)`: circa il 5% del tempo | Sì | Quasi tutti gli archivi |
| **Frequente** (`frequent`) | All'avvio, poi dopo `max(minScanIntervalMinutes, 3 × durata)`: fino a un quarto del tempo. Una scansione da 40 minuti si ripete ogni 2 ore | Sì | Archivi condivisi che cambiano di continuo |
| **Una volta al giorno** (`daily`) | Una al giorno all'ora scelta. Se a quell'ora il programma non era in funzione, 5 minuti dopo l'avvio successivo; una sola anche dopo più giorni | Sì | PC lenti, archivi molto grandi |
| **Solo a richiesta** (`manual`) | Mai da sola | No | Archivi storici |

- **Dove le notifiche bastano, la scansione completa è rara** (dalla 0.1.2, solo in Automatico). La scansione completa è un controllo di sicurezza: dove Windows segnala in modo affidabile ogni modifica, rileggere tutto il disco ogni undici minuti (è ciò che il limite del 5% dà per una scansione di 32 secondi) è lavoro buttato, ed è ciò che teneva occupato il programma tutto il giorno. Lì la scansione arriva **ogni 6 ore**: una o due volte in una giornata di lavoro, cioè per una scansione di mezzo minuto circa un settecentesimo del tempo invece di un ventesimo; e mai prima di quanto chiede il limite del 5% (una scansione di 40 minuti resta a oltre 13 ore).
  - **"Affidabili" si decide sui fatti, non su `kind`** (`NotificationTrust`): il programma scrive `local` per tutto ciò che non è `\\server\...`, quindi anche un'unità Google Drive in streaming è `local`. Vale invece ciò che Windows dice dell'unità: **disco fisso con file system NTFS o ReFS** sì (anche le cartelle che un programma cloud tiene in copia su quel disco: sono file locali veri); qualsiasi altro file system (un'unità cloud in streaming ne ha un altro), unità di rete e rimovibili no. La domanda all'unità può non tornare come ogni altra chiamata al disco: si fa durante la scansione, sul thread di lettura che si può abbandonare, mai sul thread dell'interfaccia né su quello che decide i tempi. **Senza risposta vale il calendario di prima**: quindi fino alla prima scansione della sessione, che è quella all'avvio.
  - **Affidabili vuol dire anche che non si è perso nulla.** Le notifiche devono essere attive; e se se ne sono perse (errore o buffer pieno, notifiche da riattivare), se le cartelle in attesa erano troppe, se un aggiornamento mirato è stato trattenuto, è fallito o non ha potuto leggere una cartella, la fiducia cade e **una scansione completa arriva entro il limite del 5%, come prima**. Torna dopo una scansione riuscita.
  - **Ciò che cambia mentre il programma non è in funzione** non lo segnala nessuno: per questo la scansione all'avvio resta, in Automatico. Parte **due minuti dopo l'avvio** se c'è un indice salvato (che risponde subito): all'accensione il PC è già occupato, e leggere allora un disco intero si sentirebbe. Costa una scansione per avvio: sul disco da 680.000 elementi del titolare circa 32 secondi di lettura a bassa priorità, e per quel tempo memoria in più pari a circa due volte l'indice.
  - **Sospensione del PC.** Durante la sospensione sul disco locale non cambia nulla e le notifiche riprendono da sole: non si forza una scansione a ogni risveglio (un portatile si risveglia molte volte al giorno). Le 6 ore si contano sull'orologio: dopo una notte di sospensione la scansione è dovuta al risveglio. Se al risveglio le notifiche danno errore, vale il punto sopra. Non provato su un PC vero.
  - Le Impostazioni continuano a dire il vero ("prossimo controllo alle ..." è calcolato dallo stesso calendario), e la Diagnostica dice quale calendario vale e perché: `complete scans: rare, as a safety check, every 6 hours or more; change notifications relied on: yes (fixed drive, NTFS)`, oppure `within about 5% of the time; ... no (fixed drive, FAT32)`, senza nomi né percorsi.
  - **Frequente, Una volta al giorno e Solo a richiesta non cambiano.** Frequente resta frequente: è una scelta esplicita.
- La **prima indicizzazione** è automatica in ogni modalità, e viene ritentata finché non è completa (ogni 5 minuti se l'archivio non è raggiungibile).
- Una scansione chiesta perché le notifiche si sono perse, o perché un aggiornamento mirato è stato trattenuto, rispetta il limite della modalità: non prima di `max(10 secondi, fattore × durata)` dalla fine della precedente. In "Una volta al giorno" non anticipa nulla.
- Se la regola 3 ha trattenuto l'indice precedente, la scansione che può confermare arriva con l'intervallo di Automatico, anche in "Una volta al giorno".
- Con una scansione da 40 minuti, in Automatico la successiva arriva dopo oltre 13 ore: è voluto, ed è il motivo per cui esistono i punti 1 e 2 e le altre modalità. Dove le notifiche non sono affidabili il limite del 5% non si allarga: provato il 30/12/2026 su un disco intero (circa 680.000 elementi, 32 secondi per scansione), con un limite più largo il programma passava un terzo del tempo a scansionare.
- Accanto a ogni archivio le Impostazioni dicono quanto è aggiornato e quando sarà il prossimo controllo: "Aggiornato 12 min fa, prossimo controllo alle 14:30". Durata e ora dell'ultima scansione completa si salvano in `scan-state.json`, perché il file dell'indice non si riscrive quando non cambia nulla.
- **OK nelle Impostazioni non fa ripartire l'indicizzazione** se non è cambiato nulla che la riguarda (scorciatoia, lingua, avvio automatico). Un cambio di modalità si applica al volo. Se cambia l'elenco degli archivi, un nome o una cartella, l'indice in memoria si ricompone da ciò che è salvato: gli archivi rimasti uguali non vengono scansionati di nuovo, e una prima indicizzazione in corso riprende da dove era.

Se una scansione trova esattamente gli stessi elementi, l'indice in memoria non si tocca e il file non si riscrive.

### L'indice in due parti
Fino alla 0.1.1 valeva la frase "non servono strutture incrementali: l'indice si ricostruisce per intero e si scambia". Con un archivio piccolo è vero. Con un disco intero no: a ogni file nuovo l'elenco dell'archivio diventava un albero, l'albero tornava elenco e l'indice di tutti gli archivi veniva rifatto. Misurato il 31/12/2026 su un milione di elementi: circa 450 ms e 240 MB di memoria passeggera **per un file** (sezione 7).

Dalla 0.1.2 l'indice di un archivio (`ArchiveIndex`) ha due parti:

- **la parte grande** (`BaseIndex`): costruita una volta e mai più toccata;
- **la parte piccola**: per ogni cartella che è stata riletta e trovata diversa, **il suo contenuto completo di adesso**; per ogni cartella nuova, il suo contenuto.

La ricerca guarda entrambe: nella parte grande salta i rami che non ci sono più e i file delle cartelle rilette, poi aggiunge ciò che elenca la parte piccola. Un aggiornamento crea un indice nuovo che **condivide** la parte grande con il precedente e ha una parte piccola diversa. Costa quanto le cartelle rilette, più un poco che cresce con il numero di cartelle cambiate dall'ultima riunione, e **nulla che dipenda dalla grandezza dell'archivio**: non la ricerca della cartella nell'indice (si scende per nome, senza scorrere l'archivio), non il confronto con il contenuto di prima (si carica dall'indice solo quella cartella: `FolderTree.OverIndex`), non la messa in uso (la vista punta al nuovo indice), non il salvataggio (si scrive la parte piccola).

Perché "cartella intera" e non "file aggiunto, file tolto": rileggere una cartella dà comunque il suo elenco intero, la regola è una sola (ciò che è nella parte piccola sostituisce ciò che la parte grande dice di quella cartella) e una cartella tolta porta via tutto il suo ramo con una sola annotazione. Il prezzo è che la parte piccola pesa quanto le cartelle cambiate, non quanto le modifiche: una cartella di 20.000 file in cui ne cambia uno ci entra tutta.

**Gli stessi risultati, nello stesso ordine.** Dopo qualsiasi sequenza di modifiche la ricerca dà esattamente ciò che darebbe un indice costruito da capo: stessi elementi, stessi punti, stesso ordine a parità di punti, stessa correzione degli errori di battitura. L'ordine a parità di punti è quello della scansione (sezione 5, "Scansione") e **si ricava dai soli nomi**: non dipende da quale parte contiene un elemento. Dentro ciascuna parte è già l'ordine in cui gli elementi sono tenuti; dove un elemento della parte grande e uno della piccola hanno gli stessi punti, si confrontano i loro percorsi. Le parole note alla correzione sono quelle della parte grande, più quelle della piccola, meno quelle di ciò che la piccola nasconde. È il controllo centrale dei test (`LiveIndexTests`): migliaia di passi casuali con aggiunte, eliminazioni, rinomine, spostamenti, file che diventano cartelle, riunioni e salvataggi in qualsiasi momento, più archivi, riavvii ed esclusioni, ogni volta a confronto con un indice e con un programma che partono da zero.

**Riunire le due parti** (`Merged`) dà una nuova parte grande e una parte piccola vuota. Costa come costruire l'indice e riscrive il file dell'indice, quindi è raro:

- quando la parte piccola supera un ottavo dell'archivio, con un minimo di 20.000 elementi e un massimo di 250.000 (`CatalogOptions.MergeLimit`);
- ma **non prima di un'ora dalla riunione precedente**. La parte piccola pesa quanto le cartelle cambiate: le cartelle che cambiano tutto il giorno la riempirebbero di nuovo subito dopo ogni riunione, e si tornerebbe a rifare l'indice di continuo. Solo oltre quattro volte il limite non si aspetta;
- alla scansione completa, **solo se trova molto di diverso**: se trova poco, anche lei scrive nella parte piccola (`ArchiveIndex.ChangesTo`), senza rifare nulla. Se non trova nulla di diverso l'indice resta quello, come prima.

Durante una riunione le ricerche continuano sull'indice in uso; la memoria arriva per qualche istante a circa il doppio dell'indice. Perché la grandezza della parte piccola pesi poco, la si cerca con le stesse scorciatoie della grande (sezione 7) e mantiene il suo ordine da un aggiornamento al successivo.

**Rinominare o spostare una cartella grande** cambia il percorso di tutto ciò che contiene. Non c'è un caso a parte: per l'indice è una cartella tolta (una annotazione) e una nuova, che viene letta fino in fondo come ogni cartella nuova e finisce nella parte piccola. Se è abbastanza grande da superare il limite, le due parti vengono riunite. Costa quindi quanto la cartella, e una volta sola (misure nella sezione 7).

**Una cartella sparita e un'altra con lo stesso nome al suo posto.** Fino alla 0.1.1 era un limite noto: se una cartella veniva spostata fuori dall'archivio e un'altra con lo stesso nome ne prendeva il posto prima che la cartella superiore fosse riletta, e Windows non segnalava nulla dall'interno (succede quando la nuova arriva già piena, con uno spostamento), l'indice teneva per la nuova il contenuto della vecchia fino alla scansione completa. Con i tre minuti di attesa a finestra chiusa il caso diventa meno raro, e con la scansione completa ogni 6 ore durerebbe a lungo: per questo è stato chiuso. Windows segnala comunque la sparizione della vecchia (un'eliminazione, o una rinomina se resta nell'archivio): il suo percorso viene annotato, e una cartella che si trova a quel percorso viene riletta fino in fondo ("Come resta aggiornato", punto 1). Resta scoperto solo ciò che Windows non segnala affatto, che è il caso generale delle notifiche perse.

### Esclusioni per cartella e cartelle di sistema
Su un disco intero le cartelle temporanee e le cache dei programmi cambiano di continuo e nessuno ci cerca nulla. Fino alla 0.1.1 si poteva escludere solo per nome (`excludeNames`), cioè ovunque. Ora ogni archivio ha le sue cartelle lasciate fuori (`excludeFolders`, sezione 4), per percorso.

**Che cosa si propone.** Quando si aggiunge un disco intero, o una cartella che contiene le cartelle di Windows o dei profili utente, il programma propone come già lasciate fuori le cartelle dell'elenco qui sotto che esistono davvero. L'elenco è un dato e non un comportamento: sta in un solo punto del codice (`SuggestedExclusions.WindowsLocations`), è riportato qui e si modifica nelle Impostazioni come qualsiasi altra esclusione.

| Sotto la radice del disco | Che cosa contiene |
|---|---|
| `Windows\Temp` | file temporanei del sistema |
| `Windows\Prefetch` | tracce di avvio dei programmi, riscritte a ogni avvio |
| `Windows\SoftwareDistribution` | scaricamenti di Windows Update |
| `Windows\Logs` | registri del sistema |
| `Windows\WinSxS`, `Windows\servicing`, `Windows\Installer` | componenti e pacchetti di installazione: centinaia di migliaia di file di sistema |
| `ProgramData\Microsoft\Windows\WER` | segnalazioni di errore |
| `ProgramData\Microsoft\Search` | l'indice della ricerca di Windows |
| `Users\*\AppData\Local`, `Users\*\AppData\LocalLow` | per ogni utente, i dati dei programmi che restano su questo PC: file temporanei e cache di ogni programma, browser compresi |

**Che cosa si perde, detto chiaro.** `AppData\Local` non contiene solo file temporanei e cache: ci stanno anche **i programmi installati per un solo utente** (molti programmi si installano lì quando non si hanno i diritti di amministratore), i loro dati e alcune loro impostazioni. Lasciandola fuori, quei file non si trovano più con FolderLeap. È il prezzo di non nominare nessun programma: non si può tenere "i programmi" e togliere "le cache" senza un elenco di nomi. Per questo la proposta non si applica mai da sola a un archivio che c'è già, la scheda Esclusioni **elenca le cartelle prima** che l'utente prema il pulsante e dice che lì stanno anche quei programmi, e chi cerca lì dentro cancella la riga.

Solo posizioni di Windows, con i nomi che Windows dà loro: **nessun programma è nominato** (regola 6). Le cache dei browser sono coperte perché Windows assegna a ogni programma lo stesso posto per i dati che restano sul PC, `AppData\Local`: lasciarlo fuori le copre tutte, qualunque sia il programma. `AppData\Roaming`, dove stanno le impostazioni che seguono l'utente, resta indicizzata. Se l'archivio è `C:\Users\nome`, la proposta diventa `AppData\Local`; per una cartella qualunque o una condivisione di rete non si propone nulla.

**Gli archivi già configurati non cambiano da soli.** Per loro la scheda Esclusioni dice quante di quelle cartelle contengono e offre un pulsante per lasciarle fuori: la proposta si offre, non si applica. Sotto ogni archivio, nella scheda Generale, una riga dice quante cartelle sono lasciate fuori, o che alcune si potrebbero lasciare.

**Nelle Impostazioni**, scheda Esclusioni: due caselle di testo, una voce per riga. Sopra i nomi lasciati fuori da tutti gli archivi; sotto le cartelle lasciate fuori dall'archivio scelto. Ciò che si legge è ciò che è escluso; per rimettere una cartella si cancella la sua riga. Si può incollare un percorso completo copiato da Esplora risorse: viene accorciato. La presenza delle cartelle proposte si chiede al disco da un thread a parte e per poco tempo, mai dal thread dell'interfaccia.

### `index-<id>.bin`
Formato binario, little endian: sigla `FLIX`, versione, data della scansione, percorso della radice, numero di elementi; poi per ogni elemento `parent`, `isDir` e nome; in fondo lo SHA-256 di tutto ciò che precede. I nomi sono salvati in UTF-16 così come sono, perché Windows ammette nomi che non sono Unicode valido.

Si scrive su file temporaneo e si sostituisce. Se manca, se sigla, versione, percorso o hash non tornano, o se il contenuto viola una regola dell'indice, il file si ignora senza errori e si riscansiona.

**Il formato è quello della 0.1.0, invariato** (versione 1): chi aggiorna il programma ritrova il proprio indice, e un test lo confronta byte per byte con un file costruito a mano. Contiene sempre e solo un indice completo: la parte grande, cioè l'archivio com'era all'ultima scansione che ha rifatto l'indice o all'ultima riunione delle due parti. **Non si riscrive a ogni modifica.** All'avvio si legge direttamente nella forma compatta, senza passare da un elenco di nomi che per un momento occuperebbe più memoria dell'indice stesso; un file valido ma non nell'ordine di una scansione si legge alla vecchia maniera, che lo riordina.

### `changes-<id>.bin`
Ciò che è cambiato da quando `index-<id>.bin` è stato scritto: la parte piccola dell'indice. Sigla `FLCH`, versione, **lo SHA-256 del file dell'indice a cui appartiene**, i due numeri che servono alla regola 3 (elementi all'ultima scansione completa, elementi tolti da allora dagli aggiornamenti mirati), poi per ogni cartella cambiata il percorso e l'elenco completo del contenuto; in fondo lo SHA-256 del file.

- Si scrive 5 minuti dopo la prima modifica non salvata e alla chiusura, per intero: pesa quanto le cartelle cambiate, non quanto l'archivio. **Ciò che non è ancora stato riunito non si perde all'uscita.**
- Vale solo insieme al file dell'indice che nomina: con qualsiasi altro, o se è danneggiato o non combacia, **si ignora** e resta l'indice del file grande, che è comunque uno stato completo e valido, solo meno recente; la scansione successiva lo aggiorna. Quando le due parti vengono riunite si scrive il file dell'indice e questo si cancella.
- **Chi torna alla 0.1.1** trova un `index-<id>.bin` che sa leggere e ignora questo file: vede l'archivio com'era all'ultima riunione, e alla prima scansione lo aggiorna. Non si perde nulla che una scansione non ritrovi.

### `partial-<id>.bin` e `scan-state.json`
`partial-<id>.bin` è la prima indicizzazione non ancora finita: stessa struttura dell'indice ma sigla `FLPX`, con in più il tempo già speso, le esclusioni in uso e, per ogni cartella, se è ancora da leggere o se è stata saltata. Si cancella quando l'indicizzazione finisce. `scan-state.json` tiene, per archivio, ora e durata dell'ultima scansione completa, con quali esclusioni è stato fatto l'indice salvato, e se da un cambio di esclusioni manca ancora una scansione completa. Un file della 0.1.1, che queste ultime due voci non le ha, si legge così com'è: al primo avvio l'indice viene messo in regola con le esclusioni in uso e la voce viene scritta.

---

## 6. Uso

### 6.1 Finestra
Una casella e sotto fino a 50 risultati, al centro dello schermo attivo. Si crea all'avvio e si nasconde: la scorciatoia la mostra soltanto.

```
┌──────────────────────────────────────────────────────┐
│ rossi contr_                                         │
├──────────────────────────────────────────────────────┤
│ 📁 Clienti › Rossi › Contratti                       │
│ 📁 Progetti › Rossi › Contratti                      │
│ 📄 Clienti › Rossi › Fatture › Contributo 2024.pdf   │
├──────────────────────────────────────────────────────┤
│ Invio: vai   →: contenuto   Ctrl+C: copia   Esc      │
└──────────────────────────────────────────────────────┘
```
- Parole trovate in evidenza, percorso accorciato al centro se lungo.
- Con un solo archivio configurato il suo nome non si mostra.
- Casella vuota: ultime 10 voci usate (tappa 5).
- Nessun risultato: si cerca con la correzione e si mostra "Risultati per: rossi contratti".
- Barra di stato solo quando serve: "Clienti: non raggiungibile, indice di 40 minuti fa", "Clienti: prima indicizzazione, 48.000 elementi finora, 12 min". Un controllo di routine su un archivio già indicizzato non merita una riga.
- **Risultati che si aggiornano da soli** (prima indicizzazione in corso, cartella riletta): la riga selezionata e tutte quelle sopra non si muovono e non cambiano, e nemmeno la riga sotto il puntatore del mouse; si aggiornano solo le righe più in basso. Se non è cambiato nulla non si ridisegna nulla. Invio agisce sempre sulla voce che l'utente ha visto selezionata. Le righe che compaiono da sole in una lista vuota non vengono selezionate dal programma: il primo Invio seleziona la prima, il secondo agisce. Durante un clic o un trascinamento l'aggiornamento aspetta. La regola è in Core (`ResultRefresh.Merge`).
- Lista virtuale, supporto a schermi con scale diverse (`PerMonitorV2`), tema chiaro e scuro.

### 6.2 Tasti
| Tasto | Su una cartella | Su un file |
|---|---|---|
| Invio | Vai alla cartella (6.3) | Usa il file (6.3) |
| Ctrl+Invio | Apri in Esplora risorse | Apri la cartella con il file selezionato |
| → | Mostra il contenuto | – |
| ← | Torna ai risultati | Torna ai risultati |
| Ctrl+C | Copia la cartella (o tutte le righe selezionate) | Copia il file (o tutte le righe selezionate) |
| Ctrl+Maiusc+C | Copia il percorso come testo | Copia il percorso come testo |
| Ctrl+D | – | Metti nella cartella di appoggio, se attiva (6.4) |
| Trascinamento | – | Trascina nel programma, anche più file (6.3 bis) |
| Esc | Chiudi | Chiudi |

**Il trascinamento deve offrire solo l'effetto Copia, mai Sposta**: altrimenti il programma di destinazione potrebbe far sparire l'originale.

### 6.3 Cosa fa Invio
Prima di mostrarsi, il programma memorizza la finestra attiva.

| Finestra di partenza | Cartella | File |
|---|---|---|
| Finestra **Apri** | Ci si posiziona | Scrive il percorso completo e conferma: file scelto |
| Finestra **Salva** | Ci si posiziona, **mantenendo il nome proposto** | Si posiziona nella sua cartella. **Non scrive mai il nome di un file esistente** |
| Tipo incerto (finestre di vecchio tipo) | Non viene pilotata: il percorso si copia | Come per la cartella, con la cartella che contiene il file |
| Finestra **di scelta cartella** | Non viene pilotata: il percorso si copia negli appunti e un messaggio invita a incollarlo | Come per la cartella, con la cartella che contiene il file |
| Qualsiasi altra | Apre in Esplora risorse | Apre il file |

Nella finestra di ricerca la riga in basso dice sempre, in parole, che cosa farà Invio sulla voce selezionata: per esempio "Invio: vai alla cartella di questo file nella finestra dei file (il nome del file non cambia)". **Ctrl+Invio apre sempre in Esplora risorse**, anche quando la finestra di partenza è una finestra dei file.

**Come funziona l'aggancio.** Due vie diverse, una per le finestre Apri e una per le finestre Salva, scelte con prove su Windows 11 (`tools/FolderLeap.DialogCheck`, 30/12/2026). Lo stato programma per programma è in `docs/compatibility.md`.

| Finestra | Via | Perché |
|---|---|---|
| **Apri**, di nuovo tipo | Casella del nome + pulsante di conferma | Provata due volte: cartella cambiata e verificata, casella com'era, file scelto e ricevuto dal programma |
| **Salva**, di nuovo tipo | **Barra dell'indirizzo** | L'unica via che non può salvare. Provata in ogni caso utile, vedi sotto |
| Incerta (vecchio tipo) | Nessuna: si copia il percorso | Apri e Salva sono indistinguibili, e non hanno barra dell'indirizzo |
| Scelta cartella | Nessuna: si copia il percorso | Vedi in fondo |

**Che cosa è successo con la prima via sulle finestre Salva.** La prima stesura scriveva la cartella nella casella del nome e confermava, per tutte le finestre. Sulla finestra Salva di nuovo tipo, la prova ha dato: finestra chiusa con OK, e il programma ha ricevuto `Start\existing.txt`, cioè **il nome proposto nella cartella di partenza**. La finestra tiene per sé il nome e non considera il testo scritto nella casella dall'esterno: la conferma era a tutti gli effetti un "Salva". Le finestre simulate dei test non potevano accorgersene, perché davano per scontato che la finestra leggesse la casella. Da qui due regole:

- **Il pulsante di conferma non è raggiungibile per nulla che non sia una finestra Apri.** Non è un interruttore: la funzione che decide cosa fa Invio (`DialogPlanner.Plan`) produce quella via solo per le finestre Apri, e la procedura che la esegue (`DialogOperator`) rifiuta di partire per qualsiasi altro tipo di finestra, qualunque piano riceva. Un test prova entrambe le cose per ogni tipo di finestra.
- **Ogni via nuova passa prima dalla prova su finestre vere.**

*Riconoscimento.* Quando si preme la scorciatoia, prima di mostrarsi, il programma annota la finestra in primo piano e ne legge la struttura: classe della finestra, e classe e identificativo di ogni controllo. Mai il titolo né alcun testo, quindi la lingua di Windows e del programma non conta, e non ci sono regole per singoli programmi. La decisione sta in Core (`DialogClassifier`); le strutture qui sotto sono state confermate dalla prova.

| Struttura | Esito |
|---|---|
| Finestra `#32770` di nuovo tipo, con la casella del nome dentro `ComboBoxEx32` | **Apri** |
| Finestra `#32770` di nuovo tipo, con la casella del nome dentro `FloatNotifySink` | **Salva** |
| Finestra `#32770` di nuovo tipo, con entrambe le caselle | Incerta |
| Finestra `#32770` di vecchio tipo (senza `DUIViewWndClassName`): Apri e Salva sono identiche | Incerta |
| Finestra `#32770` di nuovo tipo con una sola casella di testo libera | Scelta cartella |
| Ogni altra finestra, comprese le normali finestre di dialogo e i messaggi | Nessuna: Invio si comporta come sempre |

Per descrivere la finestra di un programma che non viene riconosciuta: `tools/FolderLeap.DialogCheck --watch`.

*In comune alle due vie.* Solo messaggi ordinari di Windows alla finestra, ciascuno con un tempo limite. **Il programma non simula né tasti né mouse, e non installa alcun hook** (per la scorciatoia basta `RegisterHotKey`): nel codice dell'applicazione la funzione di Windows per simulare l'input non c'è proprio. Non si scrivono i percorsi che una finestra leggerebbe come comandi (con `*`, `?` o virgolette) né quelli oltre 259 caratteri: in quei casi il percorso si copia.

*Finestre Salva: la barra dell'indirizzo* (`AddressBarOperator`). La finestra si sposta scrivendo la cartella nella barra dell'indirizzo e premendo Invio lì. **La casella del nome non viene mai scritta e nessun pulsante viene premuto**: il nome proposto, o quello scritto dall'utente, non entra nell'operazione. Il caso peggiore è che la finestra non si sposti.

1. Se la finestra mostra già la cartella, non si fa nulla.
2. Si legge il nome, solo per poter controllare alla fine che non sia cambiato. Se non si riesce a leggerlo non si comincia.
3. Si chiede alla barra di diventare una casella di testo: il tasto F4 inviato come messaggio alla finestra. Normalmente la barra mostra il percorso come pulsanti e la casella non esiste: si aspetta che compaia.
4. Si scrive la cartella nella casella dell'indirizzo e si rilegge.
5. **Invio viene consegnato direttamente alla casella dell'indirizzo, e solo a quella.** Il tasto è gestito dalla casella stessa e non passa dalla gestione dei tasti della finestra, che è il punto in cui Invio significherebbe "premi Salva".
6. Si aspetta che la barra mostri la cartella. Si controlla che il nome sia quello di prima; se non lo è lo si segnala, senza "ripararlo".
7. Se un passo non riesce: Esc alla casella dell'indirizzo, se è stata aperta da FolderLeap; il percorso si copia; un avviso dice come finire a mano.

Invio su un file porta la finestra nella cartella di quel file, con la stessa procedura.

La scelta è il risultato di 18 combinazioni provate su finestre Salva vere, con il nome proposto già esistente nella cartella di arrivo (così un salvataggio si sarebbe visto):

| Modo | Esito |
|---|---|
| Attivare con F4 come messaggio (alla finestra, o al controllo con il fuoco) | Funziona |
| Attivare con tasti veri simulati Ctrl+L o F4 | Funziona, ma non serve |
| Attivare con Alt+D simulato | Non funziona |
| Attivare con messaggi del mouse sulla barra | Non funziona |
| Invio consegnato alla casella, accodato alla casella, o simulato | Funzionano tutti e tre |

Tra le combinazioni riuscite è stata presa l'unica che non simula nulla e in cui Invio non può arrivare altrove: F4 come messaggio, Invio consegnato alla casella. Con questa: nome già esistente nella cartella di arrivo, nome nuovo, finestra già nella cartella, e finestra Apri hanno dato tutti finestra spostata, ancora aperta, nome identico, nessun messaggio, e il programma ha ricevuto "Annulla". Sulle finestre Salva di vecchio tipo la barra non esiste: la finestra non si sposta e resta intatta. Le altre combinazioni restano solo nello strumento di prova (`--bench`).

*Finestre Apri: casella del nome e conferma* (`DialogOperator`). Qui la conferma è ciò che l'utente vuole: aprire quel file, o entrare in quella cartella.

1. Se la finestra mostra già la cartella voluta, non si scrive e non si conferma nulla.
2. Si legge e si conserva il testo della casella del nome. Se non si riesce a leggerlo non si scrive nulla.
3. Una cartella si scrive sempre con la barra finale (`...\Contratti\`), dopo aver controllato che esista; un file con il percorso completo.
4. La conferma viene inviata e attesa, fino a 20 secondi: si prosegue solo quando la finestra ha finito di gestirla.
5. Per una cartella, solo a conferma gestita si rimette nella casella il testo di prima; poi si guarda la barra dell'indirizzo, si aspetta un momento e si ricontrolla la casella. Per un file, la finestra si chiude.
6. Se la finestra non risponde in tempo, la casella non si tocca più e l'utente viene avvisato.

La regola dietro i passi 4-6: **nella casella non si rimette nulla mentre una conferma inviata da FolderLeap può essere ancora in attesa.** È provata con finestre simulate che hanno una coda di messaggi (conferma gestita subito, tardi, dopo il tempo limite, mai) e con 5.000 combinazioni casuali.

*Quando qualcosa non va.* La finestra di ricerca a quel punto è già nascosta, quindi l'avviso compare vicino all'orologio.

| Situazione | Cosa succede |
|---|---|
| Finestra chiusa nel frattempo, programma che non risponde, programma avviato come amministratore (Windows rifiuta i messaggi) | Non si tocca nulla. Percorso copiato negli appunti, avviso |
| Finestra Salva: la barra non si attiva, o la finestra non si sposta | Esc alla casella dell'indirizzo se era stata aperta. Percorso copiato; l'avviso dice di incollarlo nella barra dell'indirizzo. **Il nome non è stato toccato** |
| Finestra Salva: dopo lo spostamento la casella del nome non mostra più ciò che mostrava | Avviso esplicito: controllare il nome prima di salvare. FolderLeap non lo riscrive |
| Finestra Apri: il percorso non viene accettato, o la conferma di sicuro non è arrivata | Si rimette il testo di prima. Percorso copiato, avviso |
| Finestra Apri: nessuna risposta alla conferma entro il tempo limite | La casella resta com'è. Avviso: guardare la finestra |
| La finestra risponde con un suo messaggio | Il messaggio resta all'utente. Percorso copiato, avviso |
| La finestra si chiude quando doveva solo cambiare cartella | Avviso esplicito. Va segnalato |

**Finestre di scelta cartella.** Non vengono pilotate: FolderLeap copia il percorso e lascia incollare e confermare all'utente. La via della casella del nome, lì, sceglierebbe la cartella e chiuderebbe la finestra al posto dell'utente. La via della barra dell'indirizzo potrebbe andare bene anche qui: la prova automatica la tenta a ogni esecuzione come esperimento, e la decisione si prenderà sui risultati.

### 6.3 bis Trascinamento e selezione multipla
- Con Ctrl o Maiusc e il mouse si selezionano più righe; le frecce tornano a una riga sola.
- Trascinando una riga selezionata si trascinano tutti i file selezionati; trascinando una riga non selezionata, solo quella. Le cartelle non si trascinano.
- **L'unico effetto offerto è Copia**: il programma di destinazione non può chiedere uno spostamento, e l'originale resta dov'è.
- Durante il trascinamento la finestra di ricerca non si nasconde, anche se un altro programma passa in primo piano; si nasconde a rilascio avvenuto.
- Ctrl+C copia tutte le righe selezionate, cartelle comprese.
- Per i documenti Google (6.5) compare un avviso quando li si trascina, li si copia o li si sceglie in una finestra Apri.

### 6.4 Cartella di appoggio (facoltativa, spenta all'inizio)
Per i programmi che non accettano il trascinamento e non usano finestre standard, come applicazioni remote o nel browser.

1. L'utente trova il file e preme Ctrl+D.
2. Il programma ne mette una copia in una cartella fissa, togliendo le copie precedenti.
3. Il programma di destinazione carica sempre da lì.

Le copie si eliminano dopo 24 ore. FolderLeap cancella **solo i file che ha creato lui**, tenendone l'elenco.

### 6.5 File particolari
- **Documenti Google** (`.gdoc`, `.gsheet`, `.gslides`): sul disco sono solo collegamenti. Si trovano e si aprono, ma se si prova ad allegarli va mostrato un avviso.
- **File cloud non in cache:** quando l'utente si ferma 300 ms su un file sotto i 20 MB, leggerlo in background, così viene scaricato e l'allegato è già pronto. Mai farlo sul primo risultato selezionato in automatico, solo su una scelta esplicita.

---

## 7. Motore di ricerca

Il codice è in `src/FolderLeap.Core/Search/` (Appendice A). Parte dal codice di riferimento della versione 2 di questo documento; le differenze sono elencate in fondo alla sezione.

### Idea
Non si confronta mai il percorso intero. Per ogni elemento si tiene la qualità con cui ogni parola è stata trovata **nel suo nome o in quello di una cartella superiore**. Poiché il padre precede i figli, basta una sola passata: il figlio eredita dal padre e aggiunge ciò che trova nel proprio nome.

Due effetti utili:
- **Velocità:** ogni nome si esamina una volta sola, e una firma a 64 bit scarta subito quelli a cui manca una lettera.
- **Risultati puliti:** un elemento compare solo se il *suo* nome contiene almeno una delle parole. "rossi contratti" mostra la cartella Contratti, non i 200 file che contiene.

### Com'è fatto l'indice (dalla 0.1.2)
Le regole qui sopra e il punteggio non sono cambiati: è cambiato il modo di tenere i dati (`BaseIndex`), per occupare la metà e per non guardare ciò che non può servire.

- **Cartelle e file separati.** Le cartelle sono numerate in modo che ognuna sia seguita subito da tutto ciò che contiene: il padre precede sempre i figli, e un ramo intero è un intervallo di numeri (così un ramo che non c'è più si salta in un colpo). I file di una cartella stanno uno accanto all'altro.
- **Una firma per cartella**, con le lettere che compaiono nei nomi dei suoi file: se a quei file manca una lettera della ricerca, la cartella si salta con un solo confronto, senza guardare i file uno per uno.
- **Un tetto al punteggio.** Quando l'elenco dei risultati è pieno, si calcola il massimo che un file di una cartella potrebbe ottenere (ciò che è stato trovato nelle cartelle superiori, più il meglio che il suo nome può dare, più l'uso recente più alto tra i file di quella cartella): se non basta per entrare, la cartella si salta. Per questo le ricerche di due o tre parole, che riempiono presto l'elenco con le cartelle giuste, sono diventate molto più veloci. Il tetto tiene conto dell'uso recente (fino a 150 punti): un test lo confronta con l'implementazione di controllo, con e senza uso.
- **Nomi in forma compatta.** Niente stringhe: il nome com'è sul disco e la sua forma normalizzata stanno in blocchi di byte, in UTF-8. Windows ammette nomi che non sono Unicode valido (un "surrogato" senza il suo compagno) e l'UTF-8 vero non li può contenere: il nome originale usa lo stesso schema esteso a quei caratteri, ognuno scritto come tre byte, così **ogni nome torna esattamente com'era**, e con quel nome si apre il file. Un test lo verifica, anche dopo le riunioni delle due parti.
- **Le parole note alla correzione** non si preparano più insieme all'indice ma subito dopo, in background; se una ricerca con un errore arriva prima, le prepara lei.

`NameIndex` resta: è lo stesso motore sopra elenchi che non cambiano, ed è ciò che usano i test delle regole di ricerca e il benchmark. Il programma usa un `ArchiveIndex` per archivio (sezione 5).

### Normalizzazione
Minuscole, senza accenti; ogni sequenza di caratteri che non sono lettere o cifre diventa un solo spazio; niente spazi all'inizio e alla fine. "Caffè_Brusà.PDF" → `caffe brusa pdf`. L'estensione è quindi una parola come le altre, e "(Rossi)" vale come "Rossi".

**Non attivare `InvariantGlobalization`**: disattiva la rimozione degli accenti senza dare errori. Per questo il programma lo controlla da solo alla costruzione dell'indice e, se gli accenti non si possono togliere, si ferma con un messaggio chiaro.

I nomi che non sono Unicode valido non bloccano l'indice: il carattere irregolare vale come separatore.

### Parole della ricerca
- Le parole ripetute contano una volta sola.
- Si considerano le prime **16 parole distinte**; le eventuali successive si ignorano. Il codice di riferimento si fermava a 8 senza dirlo: una nona parola inesistente non toglieva alcun risultato.
- Due parole diverse possono essere soddisfatte dalla stessa parola del nome: "ros rossi" trova Rossi. È voluto: mentre si scrive, l'ultima parola è quasi sempre incompleta.

### Punteggio
| Parola trovata come | Punti |
|---|---|
| nome intero | 100 |
| parola intera | 90 |
| inizio di parola | 70 |
| dentro una parola | 40 |

Media dei punti × 10, più 150 se è una cartella, meno 20 per ogni livello di profondità, più 15 per ogni uso recente fino a 10 usi (150 punti). Tutti i pesi sono in un solo file, `Scoring.cs`, per tararli con ricerche vere.

**A parità di punti** vince l'elemento che viene prima nell'indice: quindi l'archivio elencato per primo in `config.json` e, dentro una cartella, l'ordine alfabetico. Dopo qualche uso decide l'abitudine dell'utente.

**Uso recente.** Per ogni percorso si salvano un contatore e la data dell'ultimo uso. Il contatore si dimezza ogni 30 giorni e aumenta di 1 a ogni uso; alla ricerca si passa il valore arrotondato, al massimo 10. Un uso solo pesa 15 punti e dopo due mesi non pesa più; una cartella usata ogni giorno resta al massimo. Le funzioni di calcolo sono in `Scoring.cs`; il salvataggio in `usage.json` è della tappa 5.

### Errori di battitura
Solo se la ricerca non trova nulla. Ogni parola che **non compare in nessun nome** si sostituisce con la più vicina tra le parole degli archivi:
- 1 errore fino a 7 lettere, 2 da 8 in su (inserimento, cancellazione, sostituzione, scambio di due lettere vicine);
- non si correggono le parole sotto le 4 lettere, sopra le 64, o che contengono cifre: i codici non sono errori di battitura, e non sono nemmeno candidati per la correzione;
- a pari distanza vince la parola più frequente, poi l'ordine alfabetico: il risultato non dipende dall'ordine di scansione.

Se anche la ricerca corretta non trova nulla, non si mostra alcuna correzione. `SearchWithCorrection` fa tutto questo in una chiamata.

### Misure
Tutte del 31/12/2026, con `bench/FolderLeap.Bench`: archivio inventato, macchina Linux con 2 core condivisi, un solo thread di ricerca, .NET 10.0.16, build Release. **Sono misure di laboratorio**: il disco è tenuto in memoria, quindi contano il lavoro del programma e non quello di un disco vero; vanno ripetute su PC Windows reali (`docs/testing.md`, sezione 6 ter). Su questa macchina oscillano del 20-30% da un'esecuzione all'altra: dove i due numeri sono vicini, la differenza non è significativa. "Prima" è la 0.1.1, misurata con lo stesso programma compilato contro quel codice.

**Ricerca**, mediana in millisecondi (prima → ora). 100.000 elementi: mediana di cinque esecuzioni alternate; le altre misure: tre.

| Ricerca | 103.000 | 501.000 | 1.302.000 | 4.899.000 (una esecuzione) |
|---|---|---|---|---|
| `r` (una lettera: il caso peggiore) | 4,05 → 3,33 | 22,7 → 17,7 | 60-84 → 51-68 | 225 → 165 |
| `ro` | 2,26 → 2,06 | 13,0 → 10,3 | 46 → 28,5 | 172 → 104 |
| `rosa` | 0,79 → 0,81 | 4,1 → 3,2 | 19-24 → 8,8 | 90 → 3,4 |
| `rosa contratti` | 1,21 → 0,83 | 7,2 → 2,6 | 23,7 → 9,1 | 90 → 5,3 |
| `rosa fatture 2024` | 2,91 → 0,74 | 15,7 → 1,9 | 41,8 → 6,2 | 168 → 9,1 |
| `garibaldi fattura 2025 rosa` | 3,45 → 0,58 | 19,7 → 2,0 | 50-68 → 4,5 | 197 → 27 |
| `zzz` (nessun risultato) | 1,35 → 1,30 | 7,8 → 7,3 | 26 → 18 | 115 → 66 |
| con un errore di battitura (`rosa contrati 2024`) | 5,9 → 2,2 | 32 → 7,6 | 92-122 → 31 | non misurata |

Le ricerche di più parole guadagnano molto perché l'elenco dei risultati si riempie presto e quasi tutte le cartelle vengono saltate; quelle di una parola sola guardano comunque quasi tutti i nomi, e a 100.000 elementi sono uguali a prima entro l'errore di misura (`rosa`: 0,81 contro 0,79 ms). L'archivio inventato ha molte cartelle simili, il che favorisce il tetto al punteggio: su un archivio vero il guadagno può essere minore.

**Un aggiornamento**, oltre alla lettura delle cartelle (prima → ora; tra parentesi la memoria passeggera):

| Che cosa cambia | 103.000 | 501.000 | 1.302.000 | 4.899.000 |
|---|---|---|---|---|
| un file nuovo in una cartella | 41 ms (17 MB) → 0,24 ms (13 KB) | 198 ms (87 MB) → 0,26 ms (20 KB) | 550 ms (310 MB) → 0,31 ms (25 KB) | 2.285 ms (1.167 MB) → 0,31 ms (24 KB) |
| 1.000 file nuovi in una cartella | 69 → 3,1 ms | 216 → 2,9 ms | 600 → 3,1 ms | 2.147 → 3,2 ms |
| rinominata una cartella con circa 1.000 elementi sotto | 43 → 4,1 ms | 224 → 6,7 ms | 583 → 7,0 ms | 2.037 → 14 ms |
| salvare su disco ciò che è cambiato | 33 → 6 ms | 180 → 8 ms | 210 → 8 ms | 940 → 7 ms |

Il costo non dipende più dalla grandezza dell'archivio: un file nuovo costa lo stesso a 100.000 e a 4,9 milioni di elementi.

**Spostare un decimo dell'archivio in una volta** (130.000 elementi su 1,3 milioni, come rinominare una cartella vicina alla cima): la parte piccola supera il limite e le due parti vengono riunite. 756 ms e 310 MB passeggeri, compresa la scrittura del file dell'indice; la 0.1.1 ne impiegava 646. È il solo caso in cui si torna al costo di prima, ed è il costo che prima aveva **ogni** aggiornamento. A 501.000 elementi (50.000 spostati): 458 ms; a 103.000 (10.000 spostati): 202 ms.

**Memoria.** L'indice da solo: 8,2 MB a 103.000 elementi (prima 16,4), 42 MB a 501.000 (prima 88), 115 MB a 1.302.000 (prima 232): circa 88 byte per elemento contro 178. Ma l'indice non era tutto: la 0.1.1 teneva anche l'elenco di ogni archivio e le stringhe dei nomi, in tutto circa 210 byte per elemento; ora tutto ciò che il programma tiene per un archivio sono circa 90 byte per elemento, 94 con le parole per la correzione. Conta il processo intero, misurato in un processo che fa solo ciò che fa il programma all'avvio (carica l'indice salvato e cerca), senza finestre:

| Elementi | Memoria in uso dal processo, prima → ora | Di cui dati | Processo vuoto |
|---|---|---|---|
| 103.000 | 76 → 61 MB | 26 → 10 MB | 27 MB |
| 1.003.000 | 388 → 138 MB | 337 → 91 MB | 27 MB |
| 1.302.000 | 493 → 164 MB | 449 → 118 MB | 27 MB |

A un milione di elementi il processo intero usa circa 145 byte per elemento contro 405. Sotto i 100.000 elementi la differenza si vede poco, perché quasi tutto è il programma stesso. L'App ha in più la finestra e l'icona: non misurato qui.

**Avvio dall'indice salvato**: 1,0 s e 155 MB passeggeri a 1.302.000 elementi (prima 1,1 s e 432 MB); 2,0 s e 583 MB a 4.899.000 (prima 3,8 s e 1.623 MB).

**A regime, su un disco occupato: prima il solo costo di seguire le modifiche.** Un milione di elementi; venti volte al secondo un file cambia nome in una di trecento cartelle, senza sosta; **nessuna scansione completa**. I numeri comprendono il lavoro di chi produce le modifiche, uguale nei tre casi. **Non sono il costo intero**: quello è nella tabella successiva.

| | Processore (di un core) | Memoria passeggera per ora | Aggiornamenti per ora | Cartelle lette per ora |
|---|---|---|---|---|
| 0.1.1 | 6,1% | 84 GB | 360 | 50.000 |
| 0.1.2, finestra chiusa | 0,2% | 0,15 GB | 17 | 4.500 |
| 0.1.2, finestra aperta | 0,65% | 1,6 GB | 1.800 | 67.000 |

In nessuno dei due casi della 0.1.2 le due parti dell'indice sono state riunite: la parte piccola si è fermata intorno a 10.000 elementi, cioè il contenuto delle trecento cartelle. A finestra aperta gli aggiornamenti sono più frequenti di prima (uno ogni due secondi invece di uno ogni dieci) perché ognuno costa così poco che il limite del 5% non li trattiene più.

**A regime, con le scansioni complete ai loro tempi veri.** Stesso disco e stesse modifiche, finestra chiusa, 25 minuti misurati, con il calendario che il programma sceglie da solo. Ipotesi: una scansione completa è fatta durare 42 secondi, quasi tutti di attesa come su un disco vero (sul disco da 680.000 elementi del titolare ne dura 32); l'unità si presenta come disco fisso NTFS con le notifiche attive.

| | Processore (di un core) | Memoria passeggera per ora | Scansioni complete | Tempo passato a leggere tutto il disco |
|---|---|---|---|---|
| 0.1.1 | 5,0% | 69 GB | una ogni 14,7 minuti (una nei 25 minuti misurati) | 4,8% |
| 0.1.2 | 0,18% | 0,18 GB | nessuna nei 25 minuti: la successiva dopo 6 ore | 0,2% |

Per la 0.1.2 nessuna scansione cade nel tempo misurato, quindi va aggiunta a mano: una scansione costa qui 2,1 secondi di processore e 150 MB passeggeri, e una ogni 6 ore sposta il totale di un centesimo di punto. A queste si aggiunge **una scansione per ogni avvio del programma**. Con la scansione da 32 secondi del disco vero la 0.1.1 ne farebbe una ogni 11 minuti, la 0.1.2 quattro al giorno più quella dell'avvio. **Ciò che il benchmark non può dire**: quanto processore costa una scansione su un disco vero (qui il disco è in memoria: su Windows l'elenco delle cartelle ha un costo suo), e quanto spesso sui PC veri la fiducia nelle notifiche cade e riporta il calendario al 5%. Dove le notifiche non sono affidabili (cloud in streaming, rete, unità rimovibili) le scansioni restano com'erano, e il costo è quello della prima riga per la parte delle scansioni.

**Una scansione completa** (disco in memoria, quindi solo il lavoro del programma): a 1.302.000 elementi circa 1,0 s e 195 MB passeggeri, prima circa 1,0 s e 215 MB; a 103.000 elementi 0,23-0,37 s contro 0,19-0,26. **Non è migliorata**, e sulle misure piccole è un poco più lenta: costruisce ancora l'albero intero dell'archivio, e lo confronta con l'indice in forma compatta. È diventata rara dove le notifiche sono affidabili (sezione 5, "Modalità di aggiornamento"), non più leggera; su un disco vero il suo tempo è quasi tutto lettura del disco (32 secondi sul disco da 680.000 elementi del 30/12/2026).

Da qui le scelte: **niente SQLite, niente indice a trigrammi, ricerca su un solo thread** ("Valutato e lasciato com'è", più sotto). Il limite indicato agli utenti resta "circa un milione di elementi in totale": oltre, le ricerche di una sola lettera superano i 100 ms e la memoria i 400 MB.

### Collegamento con la casella
Ricerca fuori dal thread dell'interfaccia; ogni tasto annulla la ricerca precedente (`CancellationToken`). Nessun ritardo artificiale tra tasto e ricerca.

### Cosa è cambiato rispetto al codice di riferimento
| Cambiamento | Motivo |
|---|---|
| L'indice si costruisce solo con `NameIndexBuilder`, che controlla: padre prima dei figli, solo le cartelle hanno figli, le radici sono cartelle, nomi non vuoti | Prima gli array erano pubblici e modificabili, e un ordine sbagliato dava risultati errati senza alcun errore |
| La profondità si calcola, non si riceve; oltre 255 livelli resta 255 | Non può più essere incoerente con i padri, né andare in overflow |
| 16 parole invece di 8, senza ripetizioni | Vedi "Parole della ricerca" |
| Separatori compressi, niente spazi ai bordi | "(Rossi)" e "_Rossi_" ora valgono come nome intero |
| Nomi non Unicode validi | Prima bloccavano la costruzione di tutto l'indice |
| Tutti i segni diacritici si tolgono, non solo quelli senza spaziatura | In alcune scritture le parole venivano spezzate |
| Firma con un bit per ogni lettera e per ogni cifra | Prima le cifre condividevano i bit con le lettere da `p` a `y`: cercando "2024" passavano il filtro anche nomi senza cifre. Il risultato non cambia, il filtro è più preciso (effetto non misurato a parte) |
| Correzione: una parola è "nota" se compare in un nome qualsiasi; scelta deterministica; niente codici | Prima "fattura", presente solo in "Fattura2024", poteva diventare "fatture" |
| Controllo sugli argomenti: `usage` della lunghezza giusta, `max` non negativo | Prima un errore di chi chiama diventava un'eccezione incomprensibile o un'allocazione enorme |
| Costruzione senza stringhe intermedie | Da 1,4 a 2 volte più veloce nelle misure qui sopra, e senza le copie temporanee di tutto il testo |

### Valutato e lasciato com'è
- **I quattro livelli di qualità e i pesi.** Non ci sono ancora ricerche vere su cui tararli.
- **La regola del "proprio nome".** Ha un effetto discutibile: cercando "rossi", un file `Lettera Rossi.pdf` dentro la cartella Rossi eredita i 100 punti della cartella e può precedere una cartella `Rossini` di un altro cliente. Resta sotto la cartella Rossi, e di solito è ciò che si vuole; va rivisto con dati reali.
- **Gli apostrofi diventano spazi.** "D'Angelo" si trova con "angelo" o "d'angelo"; "dangelo" passa dalla correzione.
- **La correzione vale per parole complete.** Mentre si scrive una parola con un errore, finché non è finita la lista può restare vuota. Correggere anche i prefissi è possibile ma con parole corte produce troppe false corrispondenze: da decidere dopo le prime prove d'uso.
- **Più thread per la ricerca: no, per ora.** Lo studio fatto prima della 0.1.2 dava, a 5 milioni di elementi e per la ricerca di una sola lettera, 173 ms con un thread e 96 con due. È il solo caso in cui servono: le ricerche di più parole sono già scese a pochi millisecondi con un thread solo, e sotto il milione di elementi tutte le ricerche stanno nei tempi della sezione 8. Costano però un secondo processore proprio mentre l'utente scrive, e una parte in più da tenere corretta (unire i risultati dei pezzi nello stesso ordine). Da rivedere se arrivano archivi molto oltre il milione.
- **Vocabolario delle parole in un dizionario di stringhe.** È l'unica parte dell'indice ancora tenuta come stringhe: su archivi con moltissime parole diverse può pesare. Non misurato su un disco vero.

---

## 8. Obiettivi di prestazione

Obiettivi da verificare, non misure.

| Cosa | Obiettivo |
|---|---|
| Scorciatoia → finestra pronta | < 100 ms |
| Tasto → risultati, 100.000 elementi | < 30 ms |
| Avvio → ricerca possibile, da indice salvato | < 1 s |
| CPU a riposo | circa 0% |
| Memoria con 100.000 elementi | < 150 MB (tutto ciò che si tiene per l'archivio occupa circa 9 MB, sezione 7) |
| File cloud scaricati durante la scansione | 0 |

---

## 9. Sicurezza e privacy
- Nessuna connessione di rete propria, nessuna telemetria. L'indice contiene nomi di file e cartelle e resta nel profilo dell'utente.
- **Diagnostica.** La scheda Diagnostica delle Impostazioni mostra lo stato di ogni archivio e le ultime righe del log; "Copia tutto" mette negli appunti lo stesso testo **senza nomi di archivi, cartelle o file e senza percorsi**: solo numeri, tempi, stati e tipi di errore. Gli archivi vi compaiono come "Archive 1", "Archive 2"; il nome dato dall'utente si vede solo sullo schermo. Il testo è in inglese, come il log. Non viene inviato da nessuna parte: lo manda l'utente, se vuole.
- Nel log gli archivi sono indicati per numero: l'identificativo deriva dal nome scelto dall'utente, quindi è un nome.
- Sola lettura sugli archivi; si scrive solo in `%LOCALAPPDATA%\FolderLeap`, nella cartella di appoggio e nella chiave di avvio.
- Delle finestre degli altri programmi si leggono solo la struttura (classi e identificativi dei controlli) e, per le finestre dei file, il testo della casella del nome e della barra dell'indirizzo. Non si registra nulla di ciò che si legge; nel log finiscono solo il tipo di finestra e l'esito. Nessun tasto viene intercettato o simulato.
- Valgono i permessi di Windows e del servizio cloud: ciò che l'utente non può vedere non entra nel suo indice.
- L'eseguibile non firmato può far scattare SmartScreen. Per pochi PC basta sbloccarlo; per distribuirlo serve un certificato di firma.
- Nel repository non devono mai finire percorsi, nomi o indici reali: solo dati di prova inventati. Mettere `*.bin` e `config.json` in `.gitignore`.

---

## 10. Tappe

| # | Contenuto | È finita quando | Stato al 30/12/2026 |
|---|---|---|---|
| 1 | Core: indice, ricerca, test, benchmark | Tutti i test dell'Appendice B passano | **Fatta e provata** (Linux) |
| 2 | Scansione, più archivi, indice salvato, aggiornamento | Scollegando un archivio il suo indice resta e gli altri continuano ad aggiornarsi | **Fatta e provata** (Linux, con cartelle temporanee). Da ripetere su Windows e su archivi veri |
| 3 | Finestra, tray, scorciatoia, impostazioni, apertura in Esplora risorse, copia | **Prima versione usabile: farla provare qui** | **Compilata e avviata su Windows** dal titolare il 30/12/2026 (SDK 10.0.405): funziona, la ricerca è veloce. I controlli di `docs/testing.md` non sono ancora stati riportati uno per uno |
| 4 | Trascinamento e aggancio Apri/Salva | Tabella di compatibilità compilata; il nome proposto in Salva non cambia mai | **Fatta** (30/12/2026). Finestre Apri, finestre Salva e trascinamento funzionano su Windows 11: la prova automatica passa e il titolare le ha provate a mano. Resta da compilare la tabella di compatibilità, programma per programma |
| 2 bis | Indicizzazione a tappe e riprendibile, avanzamento visibile, diagnostica, cartelle che non rispondono, aggiornamenti mirati, modalità per archivio (versione 0.1.1) | Su un archivio lento si cerca durante la prima indicizzazione, e dopo un'interruzione non si riparte da capo | **Scritta e provata in automatico** (31/12/2026): test di Core su Linux e su Windows (CI), dove passano anche compilazione dell'App, installer, finestre vere e avvio con un file nuovo raccolto rileggendo la sua cartella. Inclusa nella 0.1.2, che il titolare ha provato sul suo PC; i singoli controlli (`docs/testing.md`, sezione 6 bis) sono da riportare. Nessun esito riferito su Google Drive |
| 2 ter | Indice in due parti, riposo a finestra chiusa, esclusioni per cartella e cartelle di sistema proposte, memoria dimezzata (versione 0.1.2) | Su un disco intero un file nuovo non fa rifare l'indice, e a finestra chiusa il programma non consuma | **Scritta e provata in automatico** (31/12/2026): test di Core su Linux e su Windows (CI), compresi i confronti casuali con un indice costruito da capo; su GitHub anche compilazione dell'App, installer, finestre vere e avvio con un file nuovo raccolto senza rifare l'indice. Misure nella sezione 7, su un disco inventato in memoria. Provata dal titolare sul suo PC con Windows 11 lo stesso giorno: riferisce che funziona bene. Nulla è ancora stato **misurato** su un disco vero: i controlli con i numeri da annotare sono in `docs/testing.md`, sezione 6 ter |
| 5 | Uso recente, precaricamento, cartella di appoggio | Obiettivi della sezione 8 misurati su un PC reale | Da fare |
| 6 | Distribuzione: installer, firma, aggiornamenti, README | Installazione pulita su un PC senza strumenti di sviluppo | **Iniziata.** Anteprima 0.1.0 pubblicata il 30/12/2026 come pre-release, con installer, zip e impronte creati sul PC del titolare da `build/package.ps1`. CI su GitHub passa per intero dal 31/12/2026; lo stesso giorno il flusso di rilascio ha creato la bozza della 0.1.1, vedi `docs/releasing.md`. Installazione e disinstallazione sono state provate sullo stesso PC e funzionano. Mancano: la stessa prova su un PC senza strumenti di sviluppo, firma del codice, aggiornamenti automatici |

### Cosa manca rispetto alla sezione 6
Rinviato di proposito, per tenere piccola la parte che non si può provare in automatico:
- parole trovate in evidenza: le cartelle sono in grassetto, i file in carattere normale;
- icone per tipo di file nelle righe (regola 2 della sezione 5);
- tema scuro;
- ultime 10 voci usate a casella vuota: dipende dall'uso recente, tappa 5;
- finestre di scelta cartella: non pilotate, il percorso si copia (6.3).

---

## 11. Compilazione

Istruzioni passo passo, con la lista dei controlli manuali, in `docs/testing.md`. In breve, da PowerShell nella cartella del repository:

```powershell
winget install Microsoft.DotNet.SDK.10

dotnet run -c Release --project tests/FolderLeap.Core.Tests     # test: deve finire con "0 failed"
dotnet run -c Release --project bench/FolderLeap.Bench          # benchmark, circa un minuto
dotnet build -c Release                                         # tutto, App compresa (solo Windows)
dotnet run -c Release --project tools/FolderLeap.DialogCheck    # finestre Apri/Salva vere (solo Windows)

dotnet publish src/FolderLeap.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishReadyToRun=true `
  -p:IncludeNativeLibrariesForSelfExtract=true
```

- **Non si usa `dotnet test`**: i test sono un programma da console (sezione 4).
- Su Linux e macOS funzionano i primi due comandi e `dotnet build src/FolderLeap.Core`. `dotnet build` sull'intera soluzione fallisce con l'errore `NETSDK1100`, perché comprende il progetto per Windows.
- Non usare `PublishTrimmed` né `PublishAot`: con WinForms non sono una strada supportata.
- Il progetto non usa pacchetti NuGet. La pubblicazione `--self-contained` scarica però da nuget.org i componenti di .NET da includere nell'eseguibile: serve la rete.
- Gli stessi comandi girano su GitHub a ogni push (`.github/workflows/ci.yml`, su Windows). Lì `build/package.ps1` crea anche zip, installer e impronte SHA-256, e l'installer viene installato e disinstallato per prova. Un tag `v…` prepara la bozza di un rilascio con gli stessi file, creati dallo stesso script (`release.yml`). La procedura è in `docs/releasing.md`.

**Cosa è stato provato davvero.** Core, test e benchmark sono compilati ed eseguiti su Linux a ogni modifica. Il progetto App è stato scritto su Linux, dove non si può compilare; il titolare lo ha compilato e avviato su Windows il 30/12/2026. Lo stesso giorno, sempre su Windows 11, ha provato l'aggancio alle finestre Apri e Salva (prova automatica con `0 failed`, poi il Blocco note) e il trascinamento, e ha creato i pacchetti della 0.1.0. I controlli manuali di `docs/testing.md` non sono stati riportati uno per uno: ciò che non è scritto qui o in `docs/compatibility.md` va considerato non verificato. Il 31/12/2026 la 0.1.0 è stata installata su alcuni PC con Google Drive in streaming: su quasi tutti funziona, su uno la prima scansione non finiva. Non sono mai stati provati: la 0.1.1 su Google Drive, Windows 10.

---

## 12. Decisioni aperte
1. **Configurazione condivisa** tra i PC di uno stesso ufficio: per ora ogni PC ha la sua, copiabile a mano.
2. **Firma del codice.** Eseguibile e installer non sono firmati: SmartScreen può avvisare al primo avvio. Un certificato di firma ha un costo annuale; da valutare SignPath Foundation, che offre la firma gratuita ai progetti open source che accetta. Finché la firma non c'è, le note di rilascio lo dicono e riportano le impronte SHA-256.

**Decisa il 30/12/2026: distribuzione.** FolderLeap resta libero, gratuito e pubblico. Nessuna versione privata o a pagamento.

---

## 13. Istruzioni per chi sviluppa (anche Claude Code)
- Seguire le tappe in ordine.
- Il motore di ricerca non si riscrive senza un benchmark che lo giustifichi, e senza che il confronto casuale con l'implementazione di controllo (`OracleTests`) continui a passare.
- Non negoziabili: le quattro regole della sezione 5, il trascinamento in sola copia, la regola sulle finestre Salva.
- Una richiesta specifica di un cliente si risolve con un'opzione generica, o non entra nel progetto.
- Il repository è pubblico: nessun dato, nome o percorso reale in codice, test, issue o commit.
- Ogni difetto di ricerca segnalato diventa prima un test, poi una correzione.
- La logica nuova va in Core con i suoi test. Nell'App entra solo ciò che richiede Windows.
- I pesi del punteggio si cambiano in `Scoring.cs` **e** nell'implementazione di controllo dei test, che li riporta apposta come numeri: una modifica involontaria fa fallire i test.
- Nessun pacchetto NuGet senza una decisione esplicita.

---

## Fonti
1. Forum Directory Opus, Drive e notifiche: https://resource.dopus.com/t/no-automatic-update-of-folder-contents-with-google-drive-file-stream/27575
2. Forum voidtools (Everything), Drive in streaming: https://ns1.voidtools.com/forum/viewtopic.php?p=64655
3. Microsoft Q&A, indicizzazione di Google Drive: https://learn.microsoft.com/en-us/answers/a/6668022
4. Microsoft Q&A, incolla file nel nuovo Outlook (funziona): https://learn.microsoft.com/en-us/answers/a/9374458
5. Microsoft Q&A, incolla PDF nel nuovo Outlook (non funziona): https://learn.microsoft.com/en-us/answers/questions/5765212/cannot-copy-pdf-and-paste-into-new-outlook

---

## Appendice A: motore di ricerca

Il codice non è più riportato qui: vive in `src/FolderLeap.Core/Search/`.

| File | Contenuto |
|---|---|
| `BaseIndex.cs` | il motore: cartelle e file separati, firme, tetto al punteggio; la costruzione |
| `SearchCore.cs` | le parole di una ricerca, l'elenco dei migliori, la correzione degli errori di battitura |
| `EntryText.cs` | i nomi come byte, compresi quelli che non sono Unicode valido |
| `NameIndex.cs`, `NameIndexBuilder.cs` | lo stesso motore sopra semplici elenchi, con il controllo delle regole dell'indice: per i test e il benchmark |
| `TextNormalizer.cs` | minuscole, accenti, separatori |
| `Scoring.cs` | tutti i pesi e il calcolo dell'uso recente |

E in `src/FolderLeap.Core/Indexing/`, per ciò che riguarda la ricerca:

| File | Contenuto |
|---|---|
| `ArchiveIndex.cs` | l'indice di un archivio in due parti: ricerca, modifiche, riunione |
| `Catalog.cs` (`CatalogView`) | la ricerca su tutti gli archivi, i percorsi reali |

Uso:
```csharp
var builder = new NameIndexBuilder();
int root = builder.Add("Clienti", -1, isDirectory: true);      // -1: radice di un archivio
int rossi = builder.Add("Rossi", root, isDirectory: true);     // il padre va aggiunto prima dei figli
builder.Add("Contratto.pdf", rossi, isDirectory: false);
NameIndex index = builder.Build();

SearchResult result = index.SearchWithCorrection("rossi contrato", max: 50);
// result.Hits: elementi e punteggi, dal migliore
// result.CorrectedQuery: "rossi contratto" se è servita la correzione, altrimenti null
```

Nell'applicazione non si usa `NameIndex` ma `Catalog`, che tiene un `ArchiveIndex` per archivio e ne dà una vista (`catalog.Current.SearchWithCorrection(...)`), e `ResultBuilder`, che trasforma i risultati in righe con il percorso reale.

L'uso recente si passa alla ricerca come elenco delle sole voci usate (`identificativo → numero di usi`), non più come un valore per ogni elemento: le voci usate sono poche, gli elementi possono essere milioni. `ArchiveIndex.FindEntry` trova l'identificativo di una voce dal suo percorso.

---

## Appendice B: test di accettazione della ricerca

Dati di prova, con due archivi (`Clienti` e `Progetti`, in quest'ordine):
```
Clienti/Rossi/Contratti/Contratto fornitura.pdf
Clienti/Rossi/Fatture/2024/Nota credito.pdf
Clienti/Studio Rossi Bianchi/Contratti/
Clienti/Studio Rossi Bianchi/Fatture/
Clienti/Derossi/Contratti/
Clienti/Caffè Brusà/Società servizi.pdf
Progetti/Rossi/Contratti/
```

| Si scrive | Primo risultato atteso |
|---|---|
| `rossi` | Clienti\Rossi |
| `rossi contratti` | Clienti\Rossi\Contratti |
| `contratti rossi` | Clienti\Rossi\Contratti |
| `  ROSSI   Contratti ` | Clienti\Rossi\Contratti |
| `progetti rossi contratti` | Progetti\Rossi\Contratti |
| `rossi fat` | Clienti\Rossi\Fatture |
| `rossi bianchi fatture` | Clienti\Studio Rossi Bianchi\Fatture |
| `rossi fatture 2024` | Clienti\Rossi\Fatture\2024 |
| `rossi credito` | Clienti\Rossi\Fatture\2024\Nota credito.pdf |
| `brusa` | Clienti\Caffè Brusà |
| `caffe brusa societa` | Clienti\Caffè Brusà\Società servizi.pdf |
| `dero contr` | Clienti\Derossi\Contratti |
| `progetti` | Progetti |
| `rossi fatutre` | Clienti\Rossi\Fatture |
| `rossi contrati` | Clienti\Rossi\Contratti |
| `derosssi contratti` | Clienti\Derossi\Contratti |
| `xyz` | nessun risultato |

Sono i test `B01`-`B17` di `tests/FolderLeap.Core.Tests/AcceptanceTests.cs`: passano tutti e 17. Per i tre casi con errore di battitura il test controlla anche la ricerca corretta mostrata ("rossi fatture", "rossi contratti", "derossi contratti").
