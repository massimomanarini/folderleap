# FolderLeap: compilare, provare, controllare

Guida pratica per chi ha un PC Windows 11 con l'SDK di .NET 10 e vuole verificare il lavoro delle tappe da 1 a 4. Tutti i comandi sono per PowerShell.

**Cosa è già stato provato e cosa no**

| Parte | Stato |
|---|---|
| `FolderLeap.Core` (ricerca, scansione, indice salvato, aggiornamento, testi) | Compilato ed eseguito su Linux: tutti i test passati, 1 saltato |
| Benchmark | Eseguito su Linux |
| `FolderLeap.App` (finestra, tray, scorciatoia, impostazioni, icona) | Scritto su Linux, dove non si può compilare. **Compilato e avviato su Windows il 30/12/2026**: funziona. I controlli della sezione 6 non sono ancora stati riportati uno per uno |
| Indicizzazione della 0.1.1 (a tappe, ripresa, cartelle che non rispondono, aggiornamenti mirati, modalità, diagnostica) | Logica, tempi e testi provati in Core su Linux e su Windows (CI) con archivi simulati. L'App compila e parte su GitHub, dove un file nuovo viene raccolto rileggendo la sua cartella. **Nessuna persona l'ha ancora provata: sezione 6 bis.** Mai provata su Google Drive |
| Finestre Apri/Salva e trascinamento (tappa 4) | Regole e procedure provate in Core su Linux con finestre simulate. Finestre Apri provate su Windows 11 il 30/12/2026: funzionano. Finestre Salva spostate attraverso la barra dell'indirizzo: provate lo stesso giorno con la prova automatica e con il Blocco note, funzionano. Programma per programma: vedi la sezione 7 |

Se un comando dà errore, copiare l'intero messaggio: serve così com'è per correggere.

---

## 1. Preparazione

```powershell
dotnet --list-sdks          # deve comparire una riga 10.0.xxx
git --version
```

Scaricare il progetto in una cartella nuova:

```powershell
cd $HOME\source             # o un'altra cartella a scelta
git clone https://github.com/massimomanarini/folderleap.git
cd folderleap
```

Se il repository è già stato scaricato:

```powershell
cd folderleap
git fetch origin
git switch main
git pull
```

Il progetto non usa pacchetti esterni: non c'è nulla da installare oltre all'SDK.

---

## 2. Test automatici

```powershell
dotnet run -c Release --project tests/FolderLeap.Core.Tests
```

**Atteso:** una riga `PASS` per ogni test e in fondo qualcosa come

```
244 passed, 0 failed, 1 skipped, 45 s
```

- Conta `0 failed`. Con un test fallito compare `FAIL`, il motivo, e in fondo l'elenco `FAILED: ...`.
- Il numero di `skipped` su Windows può essere diverso da quello su Linux: sono test che su quella macchina non hanno senso.
  - *links are listed but not followed*: salta se l'utente non può creare collegamenti simbolici. Per eseguirlo attivare la "Modalità sviluppatore" di Windows, oppure lasciarlo saltare.
  - *scanning does not need to read file content*: usa i permessi Unix, su Windows salta sempre.
  - *a file system notification...*: salta se in 15 secondi non arriva alcuna notifica. Su un disco locale dovrebbe passare.
- Non si usa `dotnet test`: i test sono un normale programma, senza framework.

Per eseguire solo alcuni test, passare una parte del nome:

```powershell
dotnet run -c Release --project tests/FolderLeap.Core.Tests -- "rule 3"
```

Per sapere se il comando è riuscito senza leggere tutto:

```powershell
$LASTEXITCODE      # 0 = tutti passati, 1 = almeno uno fallito
```

---

## 3. Benchmark

```powershell
dotnet run -c Release --project bench/FolderLeap.Bench
```

Dura circa un minuto e usa fino a circa 1 GB di memoria. Crea in memoria tre archivi inventati (circa 100.000, 500.000 e 1.300.000 elementi) e misura costruzione dell'indice e ricerche.

**Atteso:** per 100.000 elementi, ricerche di due parole intorno a 1 ms e costruzione sotto 100 ms. I numeri misurati su Linux sono nella sezione 7 di `spec.md`; su un PC recente dovrebbero essere simili o migliori. Sono i primi numeri su Windows: vale la pena conservarli.

Solo la misura più piccola:

```powershell
dotnet run -c Release --project bench/FolderLeap.Bench -- 300x8
```

Se compare l'avviso `WARNING: Debug build`, manca `-c Release` e i numeri non valgono.

**Il programma intero, su un disco inventato** (dalla 0.1.2). Usa le stesse classi del programma (`Catalog`, `IndexService`) con un disco tenuto in memoria, e misura: avvio dall'indice salvato, memoria tenuta per l'archivio, un file nuovo in una cartella, mille file nuovi, una cartella rinominata, lo spostamento di un decimo dell'archivio, una scansione completa e, con i due numeri in fondo, il consumo a regime per quei secondi a finestra chiusa e poi aperta (venti modifiche al secondo in trecento cartelle):

```powershell
dotnet run -c Release --project bench/FolderLeap.Bench -- live 1000x30            # circa un milione di elementi
dotnet run -c Release --project bench/FolderLeap.Bench -- live 1000x30 420 150    # anche il consumo a regime: dura dieci minuti
```

La memoria del processo intero si misura in un processo a parte, che non contiene nulla del benchmark:

```powershell
dotnet run -c Release --project bench/FolderLeap.Bench -- prepare 1000x30 C:\Temp\fl-bench
dotnet run -c Release --project bench/FolderLeap.Bench -- memory C:\Temp\fl-bench
```

**Atteso:** un file nuovo in una cartella costa una frazione di millisecondo e poche decine di KB **a qualsiasi grandezza** (a un milione di elementi la 0.1.1 impiegava circa 450 ms e 240 MB). I numeri misurati su Linux sono nella sezione 7 di `spec.md`.

---

## 4. Compilare l'applicazione

```powershell
dotnet build -c Release
```

Compila tutto: Core, test, benchmark e App. **Atteso:** `Build succeeded`, anche con avvisi (`warning`). Gli errori (`error`) vanno invece corretti: copiarli tutti.

Avvio diretto, senza pubblicare:

```powershell
dotnet run -c Release --project src/FolderLeap.App
```

Non compare alcuna finestra principale: compare un'icona vicino all'orologio (eventualmente tra le icone nascoste, sotto la freccia).

---

## 5. Pubblicare l'eseguibile

Versione che funziona anche su PC senza .NET installato, in un solo file. Scarica da nuget.org i componenti di .NET da includere: serve la rete.

```powershell
dotnet publish src/FolderLeap.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishReadyToRun=true `
  -p:IncludeNativeLibrariesForSelfExtract=true
```

L'eseguibile è `src\FolderLeap.App\bin\Release\net10.0-windows\win-x64\publish\FolderLeap.exe` (dimensione attesa: oltre 100 MB, perché contiene .NET).

Versione piccola, per PC dove .NET 10 è già installato:

```powershell
dotnet publish src/FolderLeap.App -c Release
```

Si trova in `src\FolderLeap.App\bin\Release\net10.0-windows\publish\`: copiare **tutta la cartella**, compresa la sottocartella `it` con i testi in italiano.

L'eseguibile non è firmato: al primo avvio su un altro PC Windows può mostrare l'avviso di SmartScreen ("Ulteriori informazioni" → "Esegui comunque").

---

## 6. Controlli manuali della tappa 3

Preparare una cartella di prova, per non dipendere da archivi veri:

```powershell
$p = "$HOME\FolderLeapProva"
"Clienti\Rossi\Contratti","Clienti\Rossi\Fatture\2024","Clienti\Studio Rossi Bianchi\Contratti",
"Clienti\Derossi\Contratti","Clienti\Caffè Brusà","Progetti\Rossi\Contratti" |
  ForEach-Object { New-Item -ItemType Directory -Force "$p\$_" | Out-Null }
"Clienti\Rossi\Contratti\Contratto fornitura.pdf","Clienti\Rossi\Fatture\2024\Nota credito.pdf",
"Clienti\Caffè Brusà\Società servizi.pdf" |
  ForEach-Object { New-Item -ItemType File -Force "$p\$_" | Out-Null }
```

I dati del programma stanno in `%LOCALAPPDATA%\FolderLeap` (menu dell'icona → "Apri la cartella dei dati"). Per ripartire da zero: uscire dal programma e cancellare quella cartella.

### Avvio e icona

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 1 | Guardare `FolderLeap.exe` in Esplora risorse, con icone grandi e in elenco | Ha l'icona di FolderLeap, non quella generica dei programmi |
| 2 | Avviare il programma per la prima volta | Compare l'icona vicino all'orologio. Si apre da sola la finestra Impostazioni, perché non ci sono archivi |
| 3 | Guardare l'icona vicino all'orologio con il tema chiaro e poi scuro di Windows (Impostazioni → Personalizzazione → Colori) | È l'icona di FolderLeap, nitida e leggibile su entrambi gli sfondi |
| 4 | Guardare la barra del titolo della finestra Impostazioni e la sua voce nella barra delle applicazioni | Icona di FolderLeap |
| 5 | Avviare il programma una seconda volta | Messaggio "FolderLeap è già in esecuzione"; resta una sola icona |

La finestra di ricerca non ha i pulsanti della barra del titolo e non compare nella barra delle applicazioni: lì l'icona può non vedersi, ed è normale.

### Impostazioni

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 6 | "Aggiungi cartella…" → scegliere `FolderLeapProva\Clienti` | In elenco compare "Clienti — percorso". Il nome è modificabile nella casella sotto |
| 7 | Aggiungere anche `FolderLeapProva\Progetti`, poi OK | La finestra si chiude senza errori |
| 8 | Riaprire Impostazioni, aggiungere `FolderLeapProva\Clienti\Rossi`, OK | Avviso "Un archivio non può stare dentro un altro"; la finestra resta aperta. Rimuoverlo |
| 9 | Scrivere come scorciatoia `Ctrl+Alt+K`, OK | Avviso su AltGr. Con `Space` da solo: avviso "scorciatoia non valida". Rimettere `Ctrl+Shift+Space` |
| 10 | Lasciare spuntato "Avvia con Windows", OK, poi riavviare il PC (si può fare alla fine) | Il programma parte da solo. Togliendo la spunta non parte più |
| 11 | Cambiare lingua in English, OK, uscire e riavviare il programma | Menu e finestre in inglese. Rimettere "Come Windows" |

### Informazioni

Nella finestra Impostazioni, scheda "Informazioni".

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 11a | Aprire la scheda | Icona di FolderLeap, nome, "Versione 0.1.1" (la stessa di `Directory.Build.props`), "Sviluppato da Massimo Manarini", email, LinkedIn, codice sorgente e licenza. I pulsanti OK e Annulla restano visibili sotto |
| 11b | Clic sull'indirizzo email | Si apre il programma di posta con un nuovo messaggio a info@massimomanarini.it. Su un PC senza programma di posta: Windows chiede quale usare, oppure compare un avviso con l'indirizzo da copiare. In nessun caso il programma si chiude |
| 11c | Clic su LinkedIn, su "Codice sorgente" e sulla licenza | Si aprono nel browser predefinito: il profilo LinkedIn, il repository su GitHub, il file LICENSE |
| 11d | Aprire la scheda senza fare clic su nulla, con il PC scollegato dalla rete | La scheda si vede uguale: il programma non si collega a nulla da solo |

### Ricerca

Premere `Ctrl+Shift+Space` da un programma qualsiasi (per esempio dal Blocco note).

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 12 | Premere la scorciatoia | La finestra compare subito, al centro dello schermo dove si trova il mouse, con il cursore nella casella |
| 13 | Scrivere `rossi contratti` | Prima riga: Clienti › Rossi › Contratti. Seconda: Progetti › Rossi › Contratti. Cartelle in grassetto |
| 14 | Scrivere `rossi credito` | Prima riga: Clienti › Rossi › Fatture › 2024 › Nota credito.pdf, non in grassetto |
| 15 | Scrivere `brusa` | Trova "Caffè Brusà" |
| 16 | Scrivere `rossi fatutre` | Sopra la lista "Risultati per: rossi fatture", e prima riga Clienti › Rossi › Fatture |
| 17 | Scrivere `xyz` | "Nessun risultato" |
| 18 | Scrivere `rossi`, frecce giù e su | La selezione si sposta; il cursore resta nella casella |
| 19 | Su una cartella premere Invio | Si apre in Esplora risorse; la finestra di ricerca sparisce |
| 20 | Su un file `.pdf` premere Invio | Si apre con il programma predefinito |
| 21 | Su un file premere Ctrl+Invio | Si apre la sua cartella con il file selezionato |
| 22 | Su una cartella, con il cursore a fine testo, premere → | "Contenuto di: …" e l'elenco di ciò che contiene. Con ← si torna ai risultati |
| 23 | Su un file premere Ctrl+C, poi Ctrl+V in una cartella di Esplora risorse | Compare una copia del file. **L'originale è ancora al suo posto** |
| 24 | Ctrl+Maiusc+C, poi Ctrl+V nel Blocco note | Viene incollato il percorso completo |
| 25 | Premere Esc; riaprire e fare clic fuori dalla finestra | In entrambi i casi la finestra sparisce. Il programma resta attivo |
| 25b | Aprire Impostazioni e, a finestra aperta, premere la scorciatoia | Non succede nulla finché Impostazioni è aperta |
| 26 | Clic sinistro sull'icona vicino all'orologio | Apre la ricerca. Con il destro: menu con Cerca, Aggiorna ora, Impostazioni, Apri la cartella dei dati, Esci |

### Aggiornamento e archivi non raggiungibili

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 27 | Creare in Esplora risorse `Clienti\Neri\Contratti`, attendere qualche secondo, cercare `neri` | La cartella si trova senza fare nulla, entro 3 secondi circa: dalla 0.1.1 a una notifica si rilegge solo la cartella interessata (`spec.md`, sezione 5). Se non compare, premere F5 nella finestra di ricerca e riprovare: annotare quale dei due casi |
| 28 | Uscire dal programma (menu → Esci) e riavviarlo; cercare subito `rossi` | I risultati ci sono subito: arrivano dall'indice salvato |
| 29 | Rinominare `FolderLeapProva\Progetti` in `ProgettiX`, premere F5, cercare `rossi contratti` | Progetti › Rossi › Contratti c'è ancora. In basso: "Progetti: non raggiungibile, indice di … fa". Invio su quella riga: messaggio "Impossibile aprire" |
| 30 | Nel frattempo creare `Clienti\Verdi`, F5, cercare `verdi` | Si trova: l'altro archivio continua ad aggiornarsi |
| 31 | Rinominare di nuovo in `Progetti`, F5 | L'avviso in basso sparisce |
| 32 | Cancellare `Clienti\Rossi` (più del 30% dell'archivio), F5, cercare `rossi` | I risultati sotto Clienti › Rossi restano finché due scansioni complete di seguito non trovano lo stesso calo; nel frattempo in basso c'è l'avviso "sembrano mancare molti elementi". Spariscono al primo o al secondo F5: la prima delle due scansioni può essere già partita da sola, dopo che la rilettura della cartella è stata trattenuta |
| 33 | Aprire `%LOCALAPPDATA%\FolderLeap\log.txt` | Contiene righe con conteggi e tempi. **Nessun nome di file, di cartella o di archivio**: gli archivi sono `archive 1`, `archive 2`, nell'ordine delle Impostazioni |
| 34 | Gestione attività, con il programma fermo da un minuto | CPU a 0% o quasi; annotare la memoria usata |

---

## 6 bis. Controlli manuali della versione 0.1.1: indicizzazione

Tutto ciò che segue è stato provato solo in automatico (test di Core, e l'avvio del programma su GitHub): **nessuna persona l'ha ancora visto funzionare**. I controlli sono in ordine di importanza; i primi sei bastano per capire se la versione si può dare agli altri PC.

Serve un archivio grande, per avere il tempo di guardare: va bene l'intero disco `C:\` (sul PC del titolare circa 680.000 elementi, mezzo minuto), oppure `C:\Windows`. Per ripetere una prova da capo: uscire dal programma, cancellare in `%LOCALAPPDATA%\FolderLeap` i file `index-*.bin`, `partial-*.bin` e `scan-state.json`, riavviare.

### Prima indicizzazione a tappe

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 100 | Impostazioni → "Aggiungi cartella…" → `C:\` → OK. Aprire subito la ricerca | In basso: "…: prima indicizzazione, N elementi finora, meno di un minuto". **Il numero cresce** a ogni secondo o due |
| 101 | Sempre subito, mentre il numero cresce, cercare `windows` o `program` | Le cartelle del primo livello si trovano **entro uno o due secondi dall'OK**, molto prima che l'indicizzazione finisca |
| 102 | Mentre il numero cresce: menu dell'icona → Esci. Riavviare il programma e cercare subito `windows` | Si trova subito. In basso il numero **riparte da dove era arrivato, non da zero**, e continua a crescere. Nel log (`log.txt`) c'è una riga `first indexing resumed, N entries found before` |
| 103 | Mentre il numero cresce: chiudere il programma da Gestione attività ("Termina attività"), come se il PC si spegnesse. Riavviare | Come sopra. Può mancare al più l'ultimo minuto di lavoro |
| 104 | Mentre il numero cresce: aprire Impostazioni e premere OK senza cambiare nulla. Poi riaprirle, cambiare la scorciatoia, OK | In entrambi i casi il numero **non riparte da zero**: l'indicizzazione non viene disturbata |
| 105 | Aspettare la fine | La riga in basso sparisce. Nella cartella dei dati c'è `index-….bin` e **non c'è più** `partial-….bin` |

### Risultati che si aggiornano da soli

Da fare durante una prima indicizzazione (ripartire da capo come detto sopra).

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 106 | Cercare una parola comune (`data`, `config`), scendere con ↓ alla terza riga e guardare | Le prime tre righe **non si muovono e non cambiano**; sotto la selezione le righe possono cambiare. Niente sfarfallio |
| 107 | Sulla riga selezionata premere Invio mentre le righe sotto stanno cambiando | Si apre **la voce che era selezionata**, non un'altra |
| 108 | Cercare un nome che ancora non c'è (qualcosa di molto profondo) e aspettare che compaia | Quando le righe compaiono da sole **nessuna è selezionata**. Il primo Invio seleziona la prima, il secondo la apre |

### Aggiornamento di una sola cartella

Con la cartella `FolderLeapProva` della sezione 6.

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 109 | Creare un file in `Clienti\Rossi\Contratti`, poi aprire la ricerca e cercarlo | Si trova, al più un attimo dopo che la finestra è comparsa (dalla 0.1.2 a finestra chiusa le modifiche si raccolgono soltanto: vedi la sezione 6 ter). Nel log: `archive N: folder update Updated, folders 1, added 1, removed 0`: è stata riletta **una cartella**, non l'archivio |
| 110 | Con l'intero disco `C:\` tra gli archivi: creare e cancellare qualche file sul Desktop, poi guardare Gestione attività per un minuto | CPU del programma vicina a 0%, con brevi punte. Nel log qualche riga `folder update`, nessuna scansione completa in più |
| 111 | **Google Drive**: da un altro PC o dal sito creare un file in una cartella. Su questo PC, senza toccare nulla per un minuto, cercare il nome del file | Annotare se si trova già (allora Drive manda le notifiche). Se non si trova: cercare il nome della **cartella**, aspettare due secondi, cercare di nuovo il file: deve trovarsi (la ricerca ha fatto rileggere la cartella). Annotare quale dei due casi: è la risposta a una domanda ancora aperta |
| 112 | Cancellare `Clienti\Rossi` (più del 30% dell'archivio), cercare `rossi` | I risultati restano, e in basso c'è "sembrano mancare molti elementi": una sola cartella riletta non può togliere così tanto. Spariscono dopo uno o due F5 |

### Modalità di aggiornamento

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 113 | Impostazioni, selezionare un archivio | Sotto il nome: "Aggiornamento:" con l'elenco su **Automatico**, una riga che spiega la scelta, e una riga "Aggiornato … fa, prossimo controllo alle …". La seconda riga cambia da sola |
| 114 | Scegliere una per una le quattro voci | La riga di spiegazione cambia ed è comprensibile. L'ora compare solo con "Una volta al giorno" |
| 115 | Cambiare solo la modalità, OK | Nel log **non** compare `settings changed` e non parte un nuovo controllo: gli archivi non vengono riletti |
| 116 | "Solo a richiesta", OK. Creare un file nell'archivio, aspettare un minuto, cercarlo | **Non** si trova. Aprendo la sua cartella con → si vede (quella lettura è sempre dal vivo). Dopo F5 si trova. Nelle Impostazioni: "nessun controllo automatico" |
| 117 | "Una volta al giorno" con l'ora due minuti più avanti, OK. Riaprire le Impostazioni | "prossimo controllo alle" con quell'ora. A quell'ora nel log compare `check started`; dopo, "prossimo controllo domani alle …" |
| 118 | "Una volta al giorno" con l'ora due minuti più avanti; uscire dal programma, aspettare che l'ora passi, riavviare | Il controllo perso parte **cinque minuti dopo l'avvio** (nelle Impostazioni si legge l'ora), non subito e non domani |
| 119 | "Frequente", OK | "prossimo controllo" entro pochi minuti, su un archivio piccolo |
| 120 | Rimettere "Automatico". Uscire e riavviare il programma | **Due minuti dopo l'avvio** (dalla 0.1.2; prima subito) nel log compare `check started` per quell'archivio: in automatico si controlla a ogni avvio |

### Diagnostica

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 121 | Impostazioni → scheda "Diagnostica" | Per ogni archivio: stato, elementi, ultimo controllo, prossimo controllo, cartelle non lette, notifiche. Sullo schermo accanto ad "Archive 1" c'è il nome dell'archivio. In fondo le ultime righe del log. Il testo è in inglese |
| 122 | "Copia tutto", poi Ctrl+V nel Blocco note | Lo stesso testo, ma **senza il nome degli archivi**: solo "Archive 1", "Archive 2". **Nessun nome di cartella o di file, nessun percorso**. Controllarlo con attenzione almeno una volta su un archivio vero prima di mandarlo a qualcuno |
| 123 | "Aggiorna ora" nella stessa scheda | Parte un controllo: "next complete scan: running now", poi lo stato torna normale |

### Archivi che spariscono o non rispondono

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 124 | Con una chiavetta USB o un disco di rete con molti file: aggiungerlo, e **scollegarlo durante la prima indicizzazione** | In basso: "non raggiungibile. La prima indicizzazione riprende quando torna (N elementi finora)". Ciò che era stato trovato si cerca ancora |
| 125 | Ricollegarlo | Entro cinque minuti l'indicizzazione riprende da dove era, da sola |
| 126 | Sul PC dove la 0.1.0 restava su "scansione in corso": installare la 0.1.1, aspettare qualche minuto, poi Diagnostica → "Copia tutto" | Mandare il testo allo sviluppatore così com'è. Guardare in particolare `no answer`, `calls that have not returned` e l'ultima cartella letta ("last folder read … ago") |

Una cartella che non risponde mai non si può provocare a mano: quel caso è coperto solo dai test automatici.

### Aggiornamento dalla 0.1.0

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 127 | Su un PC con la 0.1.0 già configurata e indicizzata: installare la 0.1.1 sopra, avviare, cercare subito | I risultati ci sono subito, dall'indice della 0.1.0. Archivi, scorciatoia e lingua sono quelli di prima; ogni archivio è su "Automatico" |
| 128 | Gestione attività, con il programma fermo da un minuto e nessuna modifica in corso | CPU a 0% |

---

## 6 ter. Controlli manuali della versione 0.1.2: indice in due parti, riposo, esclusioni

Il 31/12/2026 il titolare ha provato la 0.1.2 sul suo PC e ha riferito che funziona bene, senza indicare i singoli controlli: **vanno ancora riportati uno per uno**, soprattutto quelli con un numero da annotare. È provato dai test di Core (su Linux e su Windows) e dall'avvio automatico del programma su GitHub, che crea un file e controlla che venga raccolto rileggendo la sua cartella, senza rifare l'indice. I controlli sono in ordine di importanza: i primi otto dicono se la versione fa ciò per cui è nata.

Serve l'intero disco `C:\` tra gli archivi. Dove si parla di "Diagnostica" si intende Impostazioni → scheda Diagnostica: le prime righe dicono quanta memoria usa il programma, quanto tempo di processore ha consumato dall'avvio e se la finestra di ricerca è aperta o chiusa. Il log è `%LOCALAPPDATA%\FolderLeap\log.txt`.

### Il programma riposa

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 130 | Con `C:\` indicizzato e la finestra di ricerca chiusa, usare il PC normalmente per dieci minuti (navigare, aprire documenti). Poi guardare Gestione attività → Dettagli → `FolderLeap.exe`, colonna "Tempo CPU", e la Diagnostica | La CPU del programma è **0% quasi sempre**, con una punta breve ogni tre minuti circa. Nella Diagnostica: `Search window: closed`, e `processor time since start` è una frazione piccola di un processore (attesa: sotto lo 0,5% lontano dalle scansioni complete). Annotare il numero |
| 131 | Guardare il log dopo quei dieci minuti | Le righe `folder update` sono **poche, a distanza di minuti**, non una ogni dieci secondi come nella 0.1.1. **Nessuna** riga contiene `parts put together` |
| 132 | Creare un file sul Desktop con un nome riconoscibile. Senza aspettare, premere la scorciatoia e scrivere il nome | La finestra compare **subito come sempre** (nessuna attesa). Il file compare nei risultati da solo, entro un secondo o due, senza premere nulla |
| 133 | Con la finestra aperta su una ricerca, creare un altro file che corrisponde | Compare da solo entro 2-3 secondi, sotto la riga selezionata, senza spostarla (regola della sezione 6.1 della specifica) |
| 134 | Diagnostica con la finestra di ricerca chiusa da qualche minuto: riga `change notifications` | `folders waiting` può essere maggiore di zero: sono le cartelle raccolte, in attesa di essere lette insieme. Dopo aver aperto e chiuso la ricerca torna a zero |

### Scansioni complete rare

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 153 | Con `C:\` in Automatico, dopo la scansione che parte due minuti dopo l'avvio: Diagnostica | Per quell'archivio: `complete scans: rare, as a safety check, every 6 hours or more; change notifications relied on: yes (fixed drive, NTFS)`, e `next complete scan` tra circa sei ore. Nelle Impostazioni, sotto l'archivio: "prossimo controllo alle …" con la stessa ora |
| 154 | Lasciare il PC acceso un'ora e contare nel log le righe `check started` di `C:\` | **Una sola**, quella dell'avvio. Con la 0.1.1 sullo stesso disco erano cinque o sei all'ora |
| 155 | Con un archivio su **Google Drive in streaming** (o una chiavetta, o un disco di rete): Diagnostica | `within about 5% of the time; change notifications relied on: no (…)`, con il motivo: il tipo di unità o il file system. Annotare la riga: dice che cosa Windows riferisce di quell'unità, e serve a capire se la regola è giusta |
| 156 | Spostare una cartella con delle sottocartelle fuori da `C:\` (per esempio su una chiavetta), poi spostare al suo posto un'altra cartella con lo stesso nome e sottocartelle con gli stessi nomi ma altri file. Aprire la ricerca e cercare un file della vecchia e uno della nuova | Quello della nuova si trova, quello della vecchia **no** |
| 157 | Mettere il PC in sospensione per qualche minuto, riattivarlo, creare un file e cercarlo | Si trova come sempre. Nella Diagnostica `change notifications: on` e la fiducia è ancora `yes`. Se invece è `no`, annotare il motivo scritto tra parentesi |

### Un file nuovo non fa rifare l'indice

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 135 | Diagnostica dopo un'ora di uso normale: riga `changed since the index file was written` | Qualche migliaio di elementi in qualche decina o centinaio di cartelle; `parts of the index put together 0 times`, o un numero piccolo. Se dopo un'ora è già oltre 2 o 3, annotarlo: il limite va rivisto |
| 136 | Cartella dei dati (`%LOCALAPPDATA%\FolderLeap`), dopo la stessa ora | `index-….bin` ha **la data dell'ultima scansione completa**, non di pochi minuti fa. Accanto c'è `changes-….bin`, molto più piccolo, con data recente |
| 137 | Creare un file, cercarlo (si trova), uscire dal programma dal menu dell'icona, riavviarlo e cercarlo **subito** | Si trova subito, prima di qualsiasi scansione: ciò che era cambiato è stato salvato all'uscita e riletto all'avvio. Nel log: `loaded saved index, N entries, M of them from changes saved after it` con M maggiore di zero |
| 138 | Rinominare una cartella grande (qualche migliaio di file), aprire la ricerca, cercare un file che contiene | Si trova nel nuovo percorso entro pochi secondi, e non più nel vecchio. Annotare quanto ci mette e se nel log compare `parts put together` |

### Memoria

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 139 | Con `C:\` indicizzato, dieci minuti dopo l'avvio: Gestione attività → Dettagli → `FolderLeap.exe` → "Memoria (working set privato)", e la prima riga della Diagnostica | Annotare i due numeri e il numero di elementi. Attesa: **molto meno della 0.1.1 sullo stesso disco** (lì l'indice da solo occupava circa 190 byte per elemento, ora circa 90). Se si può, annotare lo stesso numero con la 0.1.1 prima di aggiornare: è il confronto che manca |
| 140 | Subito dopo una scansione completa (Diagnostica → "Aggiorna ora"), e di nuovo cinque minuti dopo | Durante e subito dopo la scansione la memoria sale; **deve ridiscendere**. Annotare di quanto sale e a quanto torna |

### Esclusioni

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 141 | Impostazioni, selezionare l'archivio `C:\` che c'era già | Sotto l'archivio una riga dice che alcune cartelle di sistema e temporanee **si possono** lasciare fuori. **Nessuna è stata lasciata fuori da sola**: nella scheda Esclusioni la casella delle cartelle di quell'archivio è vuota |
| 142 | Scheda Esclusioni | In alto i nomi lasciati fuori da tutti gli archivi, uno per riga (`desktop.ini`, `~$*`, …). Sotto, l'archivio e le sue cartelle. Un testo dice quante cartelle di sistema contiene, avverte che in `AppData\Local` stanno anche i programmi installati per un solo utente, e **le elenca tutte**; sotto c'è il pulsante "Lasciale fuori". Si legge tutto senza che il testo esca dalla finestra? |
| 143 | Premere "Lasciale fuori" | La casella si riempie: `Windows\Temp`, `Users\*\AppData\Local`, e le altre. Il pulsante sparisce. I testi si capiscono senza spiegazioni? Annotare ciò che non è chiaro |
| 144 | OK. Aprire la ricerca e cercare qualcosa che sta solo in `AppData\Local` (per esempio `INetCache`) | **Non si trova più, da subito**, senza aspettare una scansione. In basso **non** compare "sembrano mancare molti elementi": gli elementi tolti da un'esclusione appena scelta non sono un calo sospetto. Nel log: `N entries left out by the exclusions in use now`, poi `check started` |
| 145 | Annotare quanti elementi ha ora l'archivio (Diagnostica) rispetto a prima | È la misura di quanto rumore c'era: ci si aspetta una riduzione sensibile |
| 146 | Scheda Esclusioni: cancellare la riga `Windows\Temp`, OK. Aspettare la fine del controllo (parte da solo) e cercare qualcosa che sta in `C:\Windows\Temp` | Si trova di nuovo: una cartella rimessa torna con la scansione completa |
| 147 | Togliere l'archivio `C:\` e aggiungerlo di nuovo con "Aggiungi cartella…" | Questa volta le cartelle di sistema sono **già lasciate fuori**: la riga sotto l'archivio dice quante, e la scheda Esclusioni le elenca |
| 148 | Aggiungere una cartella qualunque (per esempio Documenti) | Nessuna cartella lasciata fuori, nessuna proposta |
| 149 | Nella casella delle cartelle incollare un percorso completo copiato da Esplora risorse (`C:\Users\…\Downloads`), poi cliccare altrove | Diventa il percorso sotto l'archivio (`Users\…\Downloads`). Scrivendo invece `D:\altro` e premendo OK: un messaggio spiega come va scritto |
| 150 | Con una cartella lasciata fuori: creare file lì dentro per un minuto, poi guardare la Diagnostica | `folders waiting` e `folder updates` **non crescono**: ciò che succede in una cartella lasciata fuori non fa fare nulla |

### Aggiornamento dalla 0.1.1 e ritorno

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 151 | Su un PC con la 0.1.1 configurata e indicizzata: installare la 0.1.2 sopra, avviare, cercare subito | I risultati ci sono subito, dall'indice della 0.1.1. Archivi, modalità, scorciatoia e lingua sono quelli di prima |
| 152 | Dopo qualche ora di uso con la 0.1.2, reinstallare la 0.1.1 sopra e avviarla | Parte e cerca: legge `index-….bin`, ignora `changes-….bin`. Può non conoscere i file arrivati dopo l'ultima riunione delle due parti, finché non finisce il primo controllo |

### Da riferire allo sviluppatore

Per i controlli 130, 135, 139 e 145 serve il testo della Diagnostica ("Copia tutto"), preso dopo almeno un'ora di uso normale: contiene memoria, tempo di processore, numero di aggiornamenti, grandezza della parte piccola e quante volte le parti sono state riunite, senza nomi di archivi, cartelle o file.

---

## 7. Controlli manuali della tappa 4: finestre Apri/Salva e trascinamento

Le finestre Apri e Salva sono state provate su Windows 11 con la prova automatica e con il Blocco note. In una finestra Salva il risultato atteso è: **la cartella cambia, il nome proposto resta identico, la finestra resta aperta**. Conviene seguire la sezione nell'ordine: prima la prova automatica, poi il Blocco note, poi i programmi veri. Gli esiti vanno riportati in `docs/compatibility.md`.

**Regola da tenere d'occhio in ogni prova di salvataggio: il nome del file proposto non deve mai cambiare, e nessun file deve essere salvato o sovrascritto senza che lo si chieda.** Per le prove usare la cartella `FolderLeapProva`, non documenti veri.

### 7.1 Prova automatica

```powershell
dotnet run -c Release --project tools/FolderLeap.DialogCheck
```

**Non toccare mouse e tastiera per circa un minuto**, finché non compare il riepilogo: la prova apre e chiude da sola una decina di finestre. Tutto avviene in una cartella temporanea che viene cancellata alla fine; nulla viene salvato.

Che cosa controlla:
1. **Finestra Apri**, con la casella del nome e la conferma: come fa il programma. Deve passare.
2. **Finestra Salva**, con la barra dell'indirizzo: come fa il programma. Deve passare in tutti questi casi: nome proposto che esiste già nella cartella di arrivo; nome nuovo; finestra già nella cartella voluta; nome modificato dall'utente prima di spostarsi; cartella con accenti e spazi e percorso lungo quasi quanto il massimo; cartella che non esiste (non deve spostarsi, e non deve fare danni). In ogni caso: finestra ancora aperta, nome identico, e il programma riceve "Cancel".
3. **Finestra Salva di vecchio tipo**: deve essere lasciata stare.
4. **Finestra di scelta cartella attraverso la barra dell'indirizzo**: è un esperimento, riportato nel riepilogo ma mai contato come errore.

**Atteso:** in fondo `0 failed`. **Che cosa copiare:** tutto ciò che viene dopo la riga `SUMMARY (copy from here)`: una riga per caso, con `ok` o `FAIL`.

Opzioni:

```powershell
dotnet run -c Release --project tools/FolderLeap.DialogCheck -- --bench       # anche le 18 combinazioni provate il 30/12/2026 (tre minuti in più, usa tasti simulati)
dotnet run -c Release --project tools/FolderLeap.DialogCheck -- --structure   # stampa anche la struttura di ogni finestra
dotnet run -c Release --project tools/FolderLeap.DialogCheck -- --watch       # descrive la finestra in primo piano tra 5 secondi
```

`--watch` serve quando la finestra di un programma non viene riconosciuta: stampa solo classi e numeri, nessun titolo e nessun nome di file. `--bench` non serve più per l'uso normale: le combinazioni diverse da quella scelta esistono solo nello strumento di prova, non nel programma.

### 7.2 Blocco note (il caso base)

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 40 | Blocco note → File → Apri. Con la finestra Apri in primo piano premere la scorciatoia, scrivere `rossi contratti` | La riga in basso dice "Invio: vai a questa cartella nella finestra Apri" |
| 41 | Invio sulla cartella | La finestra di ricerca sparisce; la finestra Apri mostra `Clienti\Rossi\Contratti`; la casella "Nome file" è come prima |
| 42 | Di nuovo la scorciatoia, `rossi credito`, Invio sul file `.pdf` (meglio provare con un `.txt` creato apposta) | La riga in basso diceva "scegli questo file"; la finestra Apri si chiude e il Blocco note apre quel file |
| 43 | Scrivere due righe nel Blocco note → Salva con nome. Nella casella compare un nome proposto: annotarlo. Scorciatoia, `rossi fatture`, Invio | La riga in basso diceva "vai a questa cartella nella finestra Salva (il nome del file non cambia)". La finestra Salva mostra `Clienti\Rossi\Fatture`. **Il nome proposto è identico a prima. La finestra è ancora aperta: nessun file è stato salvato** |
| 44 | Nella stessa finestra Salva cambiare il nome in `prova mia.txt`. Scorciatoia, `rossi contratti`, Invio | La cartella cambia; **nella casella c'è ancora `prova mia.txt`**; la finestra è ancora aperta |
| 45 | Stessa finestra Salva: scorciatoia, `rossi credito`, Invio su un **file** esistente | La riga in basso diceva "vai alla cartella di questo file". La finestra va nella cartella di quel file. **Il nome nella casella non diventa quello del file esistente**; nessuna richiesta di sovrascrittura; finestra ancora aperta |
| 45b | Salva con nome, andare a mano in `Clienti\Rossi\Contratti` e scrivere come nome quello di un file che lì **esiste già**. Scorciatoia, `rossi contratti`, Invio sulla stessa cartella in cui si è già | Non succede nulla nella finestra: resta aperta, il nome è identico, **nessuna domanda di sovrascrittura, nessun salvataggio** |
| 45c | Stessa finestra, stesso nome esistente, ma partendo da un'altra cartella: Invio su `Clienti\Rossi\Contratti` | La cartella cambia, il nome è identico, la finestra resta aperta, **nessuna domanda di sovrascrittura, nessun salvataggio**. Aspettare cinque secondi e ricontrollare. È il caso che con la prima via salvava: se qui la finestra si chiude, fermarsi e segnalarlo subito |
| 45d | In una finestra Salva, fare clic nella barra dell'indirizzo in alto (diventa una casella di testo) e lasciarla così. Scorciatoia, una cartella, Invio | La finestra si sposta comunque, oppure compare l'avviso con il percorso copiato. In nessun caso il nome cambia o la finestra si chiude |
| 45e | Un programma con una finestra di vecchio tipo, se capita (per riconoscerla: `--watch`, 7.1). Scorciatoia, una cartella, Invio | La riga in basso dice che il percorso verrà copiato; la finestra non viene toccata |
| 46 | Annullare la finestra Salva e controllare le cartelle di prova in Esplora risorse | Nessun file nuovo, nessun file modificato |
| 47 | In una finestra Apri o Salva: scorciatoia, una voce qualsiasi, **Ctrl+Invio** | Si apre Esplora risorse; la finestra dei file resta com'era |
| 48 | Aprire la finestra Apri, premere la scorciatoia, poi chiudere la finestra Apri con il mouse lasciando aperta la ricerca; Invio su una cartella | Avviso vicino all'orologio: finestra non raggiungibile, percorso copiato. Nessun errore |
| 49 | Avviare il Blocco note **come amministratore** → Apri → scorciatoia → Invio su una cartella | Stesso avviso: il percorso è copiato e si incolla con Ctrl+V |

### 7.3 Per programma

Per ognuno: aprire la finestra indicata, scorciatoia, due parole, Invio. Annotare in `docs/compatibility.md` che cosa diceva la riga in basso e che cosa è successo.

| # | Programma e punto di partenza | Risultato atteso |
|---|---|---|
| 50 | **Outlook classico**: nuovo messaggio → Allega file → Sfoglia questo PC. Invio su un file | Il file risulta allegato al messaggio |
| 51 | **Outlook classico**: stessa finestra, Invio su una cartella | La finestra va nella cartella; si sceglie il file a mano |
| 52 | **Nuovo Outlook**: nuovo messaggio → Allega → Sfoglia questo computer. Invio su un file | Il file risulta allegato |
| 53 | **Word**: File → Apri → Sfoglia. Invio su una cartella, poi su un `.docx` | Cartella: la finestra ci va. File: Word lo apre |
| 54 | **Word**: File → Salva con nome → Sfoglia. Invio su una cartella | La cartella cambia; **il nome del documento proposto è identico a prima** |
| 55 | **Excel**: come 53 e 54 | Come 53 e 54 |
| 56 | **Edge** e **Chrome**: una pagina con un pulsante "Scegli file". Invio su un file | Il nome del file compare accanto al pulsante |
| 57 | **Edge** o **Chrome**: Ctrl+S su una pagina (Salva con nome). Invio su una cartella | La cartella cambia; il nome proposto è identico a prima |
| 58 | **Gmail in Chrome**: nuovo messaggio → icona della graffetta. Invio su un file | Il file compare tra gli allegati del messaggio |
| 59 | **Gmail in Edge**: come 58 | Come 58 |
| 60 | **Gmail in Firefox**: come 58 | Come 58. Firefox può usare una finestra diversa: se non viene riconosciuta, usare `--watch` (7.1) |
| 61 | Una finestra del browser che accetta **più file** (la graffetta di Gmail li accetta): Invio su un file | Viene allegato quel file. Per allegarne diversi in una volta: trascinamento (7.4) |
| 62 | Un programma con "Scegli cartella" (per esempio le impostazioni di download del browser): Invio su una cartella | La riga in basso dice che il percorso verrà copiato; avviso vicino all'orologio; Ctrl+V nella finestra incolla il percorso |

In Gmail, "Inserisci file utilizzando Drive" non apre una finestra di Windows ma una pagina dentro il browser: FolderLeap non può agire lì, e non è un difetto da segnalare.

### 7.4 Trascinamento

| # | Cosa fare | Risultato atteso |
|---|---|---|
| 70 | Aprire una cartella vuota in Esplora risorse. Scorciatoia, cercare un file, trascinarlo nella cartella | Compare una **copia**. **L'originale è ancora al suo posto** |
| 71 | Ripetere tenendo premuto Maiusc durante il trascinamento (in Esplora risorse significa "sposta") | Il cursore non permette lo spostamento, oppure viene fatta comunque una copia. **L'originale resta al suo posto in ogni caso** |
| 72 | Cercare `rossi`, selezionare tre file con Ctrl+clic, trascinarne uno | Vengono copiati tutti e tre. Annotare se la selezione multipla regge all'inizio del trascinamento, o se ne parte uno solo |
| 73 | Trascinare un file su un nuovo messaggio di **Outlook classico**, poi del **nuovo Outlook** | Il file risulta allegato |
| 74 | Trascinare un file, poi tre file insieme, sulla finestra di composizione di **Gmail** (Chrome, Edge, Firefox) | I file risultano allegati |
| 75 | Durante un trascinamento, passare sopra un'altra finestra e aspettare che venga in primo piano | La finestra di ricerca non sparisce a metà; sparisce dopo il rilascio |
| 76 | Iniziare un trascinamento e premere Esc | Il trascinamento si annulla; la finestra di ricerca resta utilizzabile |
| 77 | Trascinare una **cartella** | Non parte alcun trascinamento |
| 78 | Selezionare tre righe (anche cartelle), Ctrl+C, poi Ctrl+V in una cartella di Esplora risorse | Vengono copiate tutte e tre; gli originali restano |
| 79 | Con un archivio Google Drive: trascinare o copiare un file `.gdoc` o `.gsheet` | Avviso: i documenti Google sono solo collegamenti |

---

## 8. Da annotare

- Errori o avvisi di compilazione, per intero.
- I numeri del benchmark.
- Per ogni controllo non riuscito: il numero, cosa è successo, e se possibile una schermata.
- Impressioni d'uso: dimensione della finestra e dei caratteri, velocità percepita, ordine dei risultati.

Con un archivio vero (Google Drive, NAS) conviene rifare almeno i controlli 13, 27, 28 e 29, e della sezione 6 bis i controlli 100-105, 111 e 126, e le verifiche V1 e V2 della sezione 3 di `spec.md`. **Non annotare nel repository nomi o percorsi reali.**
