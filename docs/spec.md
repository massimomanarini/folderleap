# FolderLeap: specifica di progetto

Ricerca istantanea di cartelle e file per Windows 11: scorciatoia, due parole, Invio, e sei nella cartella giusta da qualsiasi programma.

- **Repository:** `folderleap`
- **Namespace:** `FolderLeap`
- **Licenza:** Apache License 2.0, repository pubblico
- **Descrizione breve (GitHub):** *Instant folder and file search for Windows. Type two words, land in the right folder, from any app.*

Stato: 30/12/2026, versione 3. Rispetto alla versione 2: revisione del progetto, tappe 1 e 2 realizzate e provate, tappa 3 compilata e avviata su Windows (sezione 10).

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
  LICENSE                Apache License 2.0
  NOTICE                 attribuzione all'autore, da mantenere in ogni redistribuzione
  src/
    FolderLeap.Core/     net10.0          nessuna API Windows
      Search/            indice, ricerca, punteggio, correzione
      Indexing/          scansione, indice salvato, regola 3, più archivi, aggiornamento
      Configuration/     config.json, scorciatoia, log
      Dialogs/           riconoscimento delle finestre Apri/Salva, regole di Invio, procedura
      Presentation/      righe dei risultati, testi, riga di stato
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
- Gira come utente normale (`asInvoker`), mai come amministratore.
- L'indice in memoria è **immutabile**: chi aggiorna ne costruisce uno nuovo e scambia il riferimento in modo atomico. La ricerca non usa mai lock.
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
| `index-<id>.bin` | ultimo indice valido di ciascun archivio |
| `usage.json` | quante volte e quando ogni percorso è stato scelto (tappa 5) |
| `log.txt` | errori e tempi, a rotazione, **senza nomi di file o cartelle** |

### `config.json`
```json
{
  "roots": [
    { "id": "clienti",  "label": "Clienti",  "path": "G:\\Il mio Drive\\Clienti", "kind": "cloud" },
    { "id": "progetti", "label": "Progetti", "path": "\\\\nas\\progetti",         "kind": "network" }
  ],
  "hotkey": "Ctrl+Shift+Space",
  "language": "auto",
  "minScanIntervalMinutes": 5,
  "excludeNames": ["desktop.ini", "Thumbs.db", "~$*", "*.tmp", ".git", "node_modules",
                   "$RECYCLE.BIN", "System Volume Information"],
  "prefetchMaxMB": 20,
  "dropFolder": { "enabled": false, "path": "%USERPROFILE%\\FolderLeap Drop", "cleanupHours": 24 }
}
```
- `id`: lettere minuscole, cifre, `-` e `_`, al massimo 40 caratteri. Dà il nome al file dell'indice, quindi non può contenere altro. Lo propone il programma a partire dal nome.
- `kind`: `local`, `network` o `cloud`. Per ora il programma propone `network` per i percorsi `\\server\...` e `local` per gli altri; `cloud` si imposta a mano. Servirà al precaricamento (6.5).
- `label`: il nome mostrato, e anche **cercabile**. "progetti rossi contratti" distingue due archivi che contengono entrambi "Rossi". Due archivi non possono avere lo stesso nome.
- `excludeNames`: nomi di file o cartelle da ignorare; `*` vale per qualsiasi testo, `?` per un carattere, maiuscole e minuscole sono equivalenti. In una cartella esclusa non si entra.
- `prefetchMaxMB` e `dropFolder` riguardano la tappa 5. Il programma non li usa ancora, ma li conserva quando salva il file, come ogni altra voce che non conosce.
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
- Una cartella alla volta con `FileSystemEnumerable<T>`, un thread a bassa priorità per archivio. Si leggono solo nome, tipo e attributo di collegamento.
- **Ordine stabile.** Gli elementi di una cartella sono ordinati per nome e restano vicini; ogni cartella viene dopo la propria cartella superiore. Due scansioni dello stesso contenuto danno lo stesso identico elenco: a parità di punteggio l'ordine dei risultati non cambia da una scansione all'altra, e si riconosce subito se non è cambiato nulla.
- **Ogni padre prima dei suoi figli**: l'algoritmo di ricerca si basa su questo, e la costruzione dell'indice lo verifica.
- Giunzioni e collegamenti simbolici si elencano ma non si seguono, per evitare cicli.
- I file nascosti o di sistema non si scartano in base agli attributi: decide solo `excludeNames`, che è visibile e modificabile.
- Percorsi oltre 260 caratteri: `longPathAware` nel manifest.

### Errori durante la scansione
Un errore su una cartella non ferma la scansione. Cosa resta dipende dal tipo di errore:

| Errore sulla cartella | Cosa resta nell'indice |
|---|---|
| Errore di lettura (rete, dispositivo) | La cartella con **il contenuto che aveva nell'indice precedente** |
| Accesso negato | La cartella, vuota. Ciò che l'utente non può più vedere non resta (sezione 9) |
| Cartella sparita nel frattempo | La cartella, vuota; alla scansione successiva sparisce |
| Errore sulla radice, o radice sparita mentre una cartella dà errore | Nessun risultato: vale la regola 3 |

Nel log finiscono solo i conteggi (cartelle fallite, conservate, negate) e il tipo di errore, mai i nomi. Il contenuto conservato resta finché la cartella non torna leggibile.

### Più archivi, un solo indice
Ogni archivio si scansiona, si giudica e si salva per conto suo (`Catalog`). In memoria gli elenchi si accodano in un unico indice: la radice di ciascuno è un nodo con `Parent = -1` e nome uguale a `label`. Il percorso reale si ottiene sostituendo quel nodo con `path`. Un archivio non ancora letto ha comunque il suo nodo, così il nome si trova da subito.

Gli identificativi dei risultati valgono per **una** versione dell'indice. Chi cerca tiene il riferimento alla versione usata finché ha finito.

### Come resta aggiornato
1. **All'avvio** carica gli `index-<id>.bin` e si può cercare subito; poi parte una scansione completa di ogni archivio.
2. **Scansione periodica** con intervallo adattivo per archivio: `max(minScanIntervalMinutes, 20 × durata dell'ultima scansione)`, così non occupa mai più del 5% circa del tempo.
3. **Contenuto di una cartella:** quando l'utente apre una cartella nei risultati (→), il programma la rilegge al momento. Ciò che si vede dentro è quindi sempre attuale, anche se l'indice non lo è ancora.
4. **`FileSystemWatcher`** come accelerazione: una notifica di creazione, eliminazione o rinomina **anticipa la scansione completa** di quell'archivio. Gli eventi si raggruppano per 2 secondi. Una scansione da notifica rispetta **lo stesso limite di tempo delle scansioni periodiche**: non parte prima di `max(10 secondi, 20 × durata dell'ultima scansione)` dalla fine della precedente. Si ignorano le notifiche su nomi esclusi e quelle che vengono dalla cartella dei dati di FolderLeap (`%LOCALAPPDATA%\FolderLeap`), quando si trova dentro un archivio: altrimenti ogni scansione, salvando l'indice, provocherebbe la successiva. La cartella resta comunque nell'indice come ogni altra. In caso di errore o overflow del buffer: scansione completa e nuovo watcher.

   Il limite conta soprattutto sugli archivi grandi e sempre in movimento. Provato il 30/12/2026 indicizzando un intero disco di sistema (circa 680.000 elementi, 32 secondi per scansione): con la regola precedente, due volte la durata, il programma passava a scansionare circa un terzo del tempo. Ora, su un archivio così, tra una scansione e l'altra passano almeno 10-11 minuti, e una modifica può comparire nei risultati con quel ritardo; il contenuto di una cartella aperta con → è sempre attuale, e F5 scansiona subito. Dopo una prima scansione più lenta del solito (a freddo), l'attesa si calcola su quella: si corregge da sola alla scansione successiva.
5. **"Aggiorna ora"** nel menu e con F5.

Se una scansione trova esattamente gli stessi elementi, l'indice in memoria non si tocca e il file non si riscrive.

Rispetto alla prima stesura, la notifica non fa riscansionare il singolo ramo ma tutto l'archivio. È più semplice, e coerente con il fatto che le notifiche non sono affidabili ovunque (sezione 2). La riscansione per rami conviene solo se la verifica V1 mostra scansioni lunghe: in quel caso si aggiunge.

Non servono strutture incrementali: costruire l'indice in memoria da 100.000 nomi già letti richiede circa 60 ms (sezione 7). Si ricostruisce per intero e si scambia.

### `index-<id>.bin`
Formato binario, little endian: sigla `FLIX`, versione, data della scansione, percorso della radice, numero di elementi; poi per ogni elemento `parent`, `isDir` e nome; in fondo lo SHA-256 di tutto ciò che precede. I nomi sono salvati in UTF-16 così come sono, perché Windows ammette nomi che non sono Unicode valido e in UTF-8 andrebbero persi.

Si scrive su file temporaneo e si sostituisce. Se manca, se sigla, versione, percorso o hash non tornano, o se il contenuto viola una regola dell'indice, il file si ignora senza errori e si riscansiona.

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
- Barra di stato solo quando serve: "Clienti: non raggiungibile, indice di 40 minuti fa".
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
| Tipo incerto | Come Salva | Come Salva |
| Finestra **di scelta cartella** | Non viene pilotata: il percorso si copia negli appunti e un messaggio invita a incollarlo | Come per la cartella, con la cartella che contiene il file |
| Qualsiasi altra | Apre in Esplora risorse | Apre il file |

Nella finestra di ricerca la riga in basso dice sempre, in parole, che cosa farà Invio sulla voce selezionata: per esempio "Invio: vai alla cartella di questo file nella finestra dei file (il nome del file non cambia)". **Ctrl+Invio apre sempre in Esplora risorse**, anche quando la finestra di partenza è una finestra dei file.

**Stato reale al 30/12/2026.** La prova su Windows 11 con `tools/FolderLeap.DialogCheck` ha dato questi risultati, che contano più di ogni ragionamento fatto prima:

| Finestra | Via usata | Risultato |
|---|---|---|
| Apri, di nuovo tipo | Casella del nome + conferma | **Funziona**: riconosciuta, cartella cambiata e verificata sulla barra dell'indirizzo, casella com'era, file scelto e ricevuto dal programma |
| Apri e Salva di vecchio tipo | Casella del nome + conferma | Funziona: cartella cambiata, finestra aperta, nome com'era |
| **Salva, di nuovo tipo** | Casella del nome + conferma | **Sbagliato e pericoloso: la finestra si chiude con OK, cioè conferma il salvataggio.** Il testo scritto nella casella dall'esterno non viene considerato |
| Salva, già nella cartella voluta | Nessuna azione | Corretto: nulla viene toccato |
| Scelta cartella | – | Riconosciuta come tale |

Conseguenze, in vigore nel programma:
- **Le finestre Salva e quelle incerte non vengono pilotate.** Invio copia il percorso della cartella, e la riga in basso dice di incollarlo nella barra dell'indirizzo della finestra. Le righe "Finestra Salva" e "Tipo incerto" della tabella qui sopra descrivono l'obiettivo, non il comportamento di oggi.
- Le finestre Apri di nuovo tipo vengono pilotate come descritto sotto.
- Per le finestre Salva si sta provando un'altra via, che per costruzione non può salvare: **la barra dell'indirizzo** (più sotto). Resta chiusa nel programma finché la prova su finestre vere non indica una combinazione che funziona.

Che cosa abbia ricevuto il programma nel caso sbagliato (quale file, in quale cartella) non è ancora stato misurato: la nuova versione della prova lo stampa.

**Come funziona l'aggancio.** Lo stato programma per programma è in `docs/compatibility.md`.

*Riconoscimento.* Quando si preme la scorciatoia, prima di mostrarsi, il programma annota la finestra in primo piano e ne legge la struttura: classe della finestra, e classe e identificativo di ogni controllo. Mai il titolo né alcun testo, quindi la lingua di Windows e del programma non conta, e non ci sono regole per singoli programmi. La decisione sta in Core (`DialogClassifier`):

| Struttura | Esito |
|---|---|
| Finestra `#32770` di nuovo tipo, con la casella del nome dentro `ComboBoxEx32` | **Apri** |
| Finestra `#32770` di nuovo tipo, con la casella del nome dentro `FloatNotifySink` | **Salva** |
| Finestra `#32770` di nuovo tipo, con entrambe le caselle | Incerta |
| Finestra `#32770` di vecchio tipo (senza `DUIViewWndClassName`): Apri e Salva sono identiche | Incerta |
| Finestra `#32770` di nuovo tipo con una sola casella di testo libera | Scelta cartella |
| Ogni altra finestra, comprese le normali finestre di dialogo e i messaggi | Nessuna: Invio si comporta come sempre |

"Apri" si assegna a una sola struttura, perché è l'unico caso in cui si scrive il nome di un file e si conferma. In ogni dubbio la risposta è "incerta", che vale come Salva. Questa tabella nasce da ciò che si sa delle finestre standard e va confermata sul campo: `tools/FolderLeap.DialogCheck` la verifica su finestre vere e, con `--watch`, descrive la finestra di qualsiasi programma.

*Azione.* Solo messaggi ordinari di Windows alla finestra, ciascuno con un tempo limite: leggere e scrivere il testo della casella del nome, e comunicare alla finestra che il suo pulsante di conferma è stato premuto. **Nessun tasto simulato, nessun clic a coordinate, nessun hook della tastiera** (per la scorciatoia basta `RegisterHotKey`): meno fragile e meno sospetto per gli antivirus. La procedura sta in Core (`DialogOperator`).

Questa procedura oggi si applica solo alle finestre Apri di nuovo tipo. La regola che segue resta scritta nel codice e nei test, perché vale per qualunque finestra in cui si scriva nella casella del nome.

**La regola su cui si regge tutto: nella casella non c'è mai un vero nome di file mentre una conferma inviata da FolderLeap può essere ancora in attesa.** Una finestra Salva agisce su ciò che trova nella casella nel momento in cui gestisce la conferma: se il nome proposto tornasse al suo posto troppo presto, FolderLeap avrebbe premuto "Salva". Da qui i passi, in quest'ordine:

1. **Se la finestra mostra già la cartella voluta, non si scrive e non si conferma nulla.** È il caso più frequente, ed è anche quello in cui un errore costerebbe di più.
2. **Si legge e si conserva il testo della casella del nome.** Se non si riesce a leggerlo non si scrive nulla.
3. **Una cartella si scrive sempre con la barra finale** (`...\Contratti\`), dopo aver controllato che esista. Un testo così può solo far cambiare cartella, in qualunque momento venga letto.
4. **La conferma viene inviata e attesa**, fino a 20 secondi: FolderLeap prosegue solo quando la finestra ha finito di gestirla. Non viene "accodata": una conferma accodata verrebbe gestita in un momento qualsiasi, anche dopo.
5. **Solo a conferma gestita si rimette nella casella il testo di prima.** Poi si guarda la barra dell'indirizzo, per al massimo 3 secondi, solo per dire se lo spostamento è verificato; si aspetta un momento e si ricontrolla la casella, perché alcune finestre la riscrivono mentre finiscono di caricare la cartella. Vale anche se l'utente aveva già modificato il nome.
6. **Se la finestra non risponde in tempo, la casella non si tocca più**: resta il percorso della cartella, e l'utente viene avvisato di guardare la finestra e riscrivere il nome. Nessun segno successivo vale come prova: la barra dell'indirizzo che cambia o la casella che cambia potrebbero essere opera dell'utente mentre la conferma è ancora in attesa.
7. Un file si scrive solo in una finestra riconosciuta come Apri: percorso completo, conferma, e la finestra si chiude.

Non si scrivono nella casella i percorsi che una finestra leggerebbe come comandi (con `*`, `?` o virgolette) né quelli oltre 259 caratteri: in quei casi il percorso si copia.

La procedura è provata con finestre simulate che hanno una coda di messaggi: la conferma può essere gestita subito, tardi, dopo il tempo limite o mai, e in 5.000 combinazioni casuali una finestra Salva o incerta non deve mai gestire una conferma con un nome di file nella casella. **Le finestre simulate però non bastavano**: davano per scontato che la finestra leggesse la casella, e la finestra Salva vera non lo fa. È il motivo per cui ogni via nuova passa prima dalla prova su Windows.

*La via della barra dell'indirizzo (in prova).* La finestra si sposta scrivendo la cartella nella barra dell'indirizzo e premendo Invio lì. **La casella del nome non viene mai scritta e il pulsante di conferma non viene mai premuto**: il nome proposto, o quello scritto dall'utente, non entra nell'operazione. Il caso peggiore è che la finestra non si sposti. La procedura è in Core (`AddressBarOperator`):

1. Se la finestra mostra già la cartella, non si fa nulla.
2. Si legge il nome, solo per poter controllare alla fine che non sia cambiato.
3. Si chiede alla barra di diventare una casella di testo, e si aspetta che la casella compaia (normalmente la barra mostra il percorso come pulsanti, e la casella non esiste).
4. Si scrive la cartella nella casella e si rilegge.
5. Invio nella casella dell'indirizzo, e solo lì.
6. Si aspetta che la barra mostri la cartella; si controlla che il nome sia quello di prima. Se è cambiato lo si segnala, senza "ripararlo": scrivere nella casella del nome è proprio ciò che questa via evita.

Ci sono più modi di fare i passi 3 e 5, e nessuno è stato ancora provato:

| Passo | Modi in prova |
|---|---|
| Attivare la barra | Tasto F4 come messaggio alla finestra, o al controllo che ha il fuoco; pressione del mouse come messaggio alla barra stessa; tasti veri simulati (Ctrl+L, Alt+D, F4) |
| Invio | Consegnato direttamente alla casella dell'indirizzo; accodato alla casella; tasto vero simulato |

Il modo preferito per Invio è la consegna diretta alla casella: il tasto non passa dalla gestione dei tasti della finestra, che è il punto in cui Invio significa "premi il pulsante predefinito". Gli altri due si usano solo se il fuoco è nella casella dell'indirizzo, controllato un attimo prima. **I tasti veri simulati sono ammessi solo qui, solo se la finestra verificata è in primo piano, e solo se i modi senza tasti non funzionano**: in ogni altro caso si rinuncia e si copia il percorso. La prova esegue tutte le combinazioni su finestre Salva vere e stampa una tabella; il programma userà una sola combinazione, quella che la tabella indicherà, per tutte le finestre in cui serve.

*Quando qualcosa non va.* La finestra di ricerca a quel punto è già nascosta, quindi l'avviso compare vicino all'orologio.

| Situazione | Cosa succede |
|---|---|
| Finestra chiusa nel frattempo, programma che non risponde, programma avviato come amministratore (Windows rifiuta i messaggi) | Non si tocca nulla. Percorso copiato negli appunti, avviso |
| La finestra non accetta il percorso, o la conferma di sicuro non le è arrivata | Si rimette il testo di prima. Percorso copiato, avviso |
| La conferma è stata gestita e la finestra mostra un suo messaggio | Si rimette il testo di prima sotto il messaggio, che resta all'utente. Percorso copiato, avviso |
| **Nessuna risposta alla conferma entro il tempo limite** (finestra lenta, oppure ferma su un suo messaggio) | **La casella resta com'è, con il percorso della cartella.** Avviso: guardare la finestra e riscrivere il nome prima di salvare |
| Non si riesce a rimettere il nome com'era | Avviso esplicito: controllare il nome prima di salvare |
| La finestra si chiude quando doveva solo cambiare cartella | Avviso esplicito. Non dovrebbe poter accadere, per la barra finale; se accade va segnalato |

**Finestre di scelta cartella.** Non vengono pilotate. Scrivere un percorso e confermare, lì, non sposta la vista: sceglie la cartella e chiude la finestra, cioè conferma al posto dell'utente. Finché non è provato su finestre vere, FolderLeap copia il percorso e lascia incollare e confermare all'utente.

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
Archivio sintetico, macchina Linux con 2 core, un solo thread, .NET 10.0.16, build Release. Misurate il 30/12/2026 con `bench/FolderLeap.Bench`. Indicative: vanno ripetute su PC Windows reali, e su questa macchina oscillano del 20-30% da un'esecuzione all'altra.

| Elementi | Costruzione indice | Memoria dell'indice | 2 parole | 3 parole | 1 lettera (caso peggiore) | Con correzione |
|---|---|---|---|---|---|---|
| 103.000 | 63 ms | 16 MB | 0,9 ms | 2,2 ms | 3,1 ms | 4,7 ms |
| 501.000 | 124 ms | 88 MB | 7,3 ms | 13 ms | 24 ms | 27 ms |
| 1.302.000 | 328 ms | 232 MB | 27 ms | 41 ms | 46 ms | 82 ms |

(Mediane su 200 ricerche, 20 per la correzione. La costruzione esclude la lettura dal disco. La memoria comprende i nomi originali. "Con correzione" è una ricerca di 3 parole con un errore: ricerca a vuoto, correzione e seconda ricerca.)

Nella stessa sessione il codice di riferimento, sul suo archivio sintetico quasi identico, ha dato per 2 parole 2,1 / 12 / 33 ms e per la costruzione 87 / 271 / 635 ms.

Da qui la scelta: **niente SQLite, niente indice a trigrammi, niente multi-thread**. Aggiungerebbero complessità senza un vantaggio percepibile. Solo oltre il milione di elementi conviene dividere il lavoro per rami su più core, e ridurre la memoria (oggi circa 170 byte per elemento).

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
- **Testo normalizzato in UTF-16.** In Latin-1 occuperebbe la metà, ma servirebbe un secondo percorso per gli altri alfabeti.

---

## 8. Obiettivi di prestazione

Obiettivi da verificare, non misure.

| Cosa | Obiettivo |
|---|---|
| Scorciatoia → finestra pronta | < 100 ms |
| Tasto → risultati, 100.000 elementi | < 30 ms |
| Avvio → ricerca possibile, da indice salvato | < 1 s |
| CPU a riposo | circa 0% |
| Memoria con 100.000 elementi | < 150 MB (l'indice da solo ne occupa circa 16, sezione 7) |
| File cloud scaricati durante la scansione | 0 |

---

## 9. Sicurezza e privacy
- Nessuna connessione di rete propria, nessuna telemetria. L'indice contiene nomi di file e cartelle e resta nel profilo dell'utente.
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
| 4 | Trascinamento e aggancio Apri/Salva | Tabella di compatibilità compilata; il nome proposto in Salva non cambia mai | **In corso, compilata e provata in parte su Windows 11 il 30/12/2026.** Finestre Apri: la prova automatica passa, e il titolare ha riferito che finestre Apri e trascinamento funzionano (senza l'elenco dei programmi: la tabella di compatibilità resta da compilare). Finestre Salva: la prima via confermava il salvataggio, quindi **non vengono pilotate** (il percorso si copia) finché la via della barra dell'indirizzo non è provata su finestre vere (6.3) |
| 5 | Uso recente, precaricamento, cartella di appoggio | Obiettivi della sezione 8 misurati su un PC reale | Da fare |
| 6 | Distribuzione: installer, firma, aggiornamenti, README | Installazione pulita su un PC senza strumenti di sviluppo | **Iniziata.** Scritti l'installer per utente (Inno Setup), lo script che crea i pacchetti e i flussi di compilazione e rilascio su GitHub, con prova automatica dell'installer: **da verificare con la prima esecuzione di CI**, vedi `docs/releasing.md`. Mancano firma del codice e aggiornamenti automatici |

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

**Cosa è stato provato davvero.** Core, test e benchmark sono compilati ed eseguiti su Linux a ogni modifica. Il progetto App è stato scritto su Linux, dove non si può compilare; il titolare lo ha compilato e avviato su Windows il 30/12/2026. I controlli manuali di `docs/testing.md` non sono ancora stati riportati uno per uno: fino ad allora le singole funzioni dell'App vanno considerate non verificate. L'aggancio alle finestre Apri/Salva e il trascinamento (tappa 4) sono stati scritti dopo quella prova e non sono ancora stati compilati né eseguiti su Windows.

---

## 12. Decisioni aperte
1. **Modello di distribuzione.** Il codice è aperto; resta da decidere se offrire a pagamento installazione, assistenza o versioni pronte. Incide solo sulla tappa 6.
2. **Configurazione condivisa** tra i PC di uno stesso ufficio: per ora ogni PC ha la sua, copiabile a mano.
3. **Firma del codice.** Eseguibile e installer non sono firmati: SmartScreen può avvisare al primo avvio. Un certificato di firma ha un costo annuale; finché non c'è, le note di rilascio lo dicono e riportano le impronte SHA-256.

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
| `NameIndex.cs` | l'indice e la ricerca |
| `NameIndex.Correction.cs` | correzione degli errori di battitura |
| `NameIndexBuilder.cs` | costruzione dell'indice e controllo delle sue regole |
| `TextNormalizer.cs` | minuscole, accenti, separatori |
| `Scoring.cs` | tutti i pesi e il calcolo dell'uso recente |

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

Nell'applicazione non si usa `NameIndex` direttamente ma `Catalog`, che lo costruisce da più archivi, e `ResultBuilder`, che trasforma i risultati in righe con il percorso reale.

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
