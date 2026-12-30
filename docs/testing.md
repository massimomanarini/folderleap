# FolderLeap: compilare, provare, controllare

Guida pratica per chi ha un PC Windows 11 con l'SDK di .NET 10 e vuole verificare il lavoro delle tappe 1, 2 e 3. Tutti i comandi sono per PowerShell.

**Cosa è già stato provato e cosa no**

| Parte | Stato |
|---|---|
| `FolderLeap.Core` (ricerca, scansione, indice salvato, aggiornamento, testi) | Compilato ed eseguito su Linux: tutti i test passati, 1 saltato |
| Benchmark | Eseguito su Linux |
| `FolderLeap.App` (finestra, tray, scorciatoia, impostazioni, icona) | Scritto su Linux, dove non si può compilare. **Compilato e avviato su Windows il 30/12/2026**: funziona. I controlli della sezione 6 non sono ancora stati riportati uno per uno |

Se un comando dà errore, copiare l'intero messaggio: serve così com'è per correggere.

---

## 1. Preparazione

```powershell
dotnet --list-sdks          # deve comparire una riga 10.0.xxx
git --version
```

Scaricare il ramo di lavoro in una cartella nuova:

```powershell
cd $HOME\source             # o un'altra cartella a scelta
git clone -b stage-1-core https://github.com/massimomanarini/folderleap.git
cd folderleap
```

Se il repository è già stato scaricato:

```powershell
cd folderleap
git fetch origin
git switch stage-1-core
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
128 passed, 0 failed, 1 skipped, 6.5 s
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
| 11a | Aprire la scheda | Icona di FolderLeap, nome, "Versione 0.1.0" (la stessa di `Directory.Build.props`), "Sviluppato da Massimo Manarini", email, LinkedIn, codice sorgente e licenza. I pulsanti OK e Annulla restano visibili sotto |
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
| 27 | Creare in Esplora risorse `Clienti\Neri\Contratti`, attendere qualche secondo, cercare `neri` | La cartella si trova senza fare nulla (entro 15 secondi circa, con questa cartella di prova; su un archivio grande l'attesa è 20 volte la durata di una scansione, vedi `spec.md`, sezione 5). Se non compare, premere F5 nella finestra di ricerca e riprovare: annotare quale dei due casi |
| 28 | Uscire dal programma (menu → Esci) e riavviarlo; cercare subito `rossi` | I risultati ci sono subito: arrivano dall'indice salvato |
| 29 | Rinominare `FolderLeapProva\Progetti` in `ProgettiX`, premere F5, cercare `rossi contratti` | Progetti › Rossi › Contratti c'è ancora. In basso: "Progetti: non raggiungibile, indice di … fa". Invio su quella riga: messaggio "Impossibile aprire" |
| 30 | Nel frattempo creare `Clienti\Verdi`, F5, cercare `verdi` | Si trova: l'altro archivio continua ad aggiornarsi |
| 31 | Rinominare di nuovo in `Progetti`, F5 | L'avviso in basso sparisce |
| 32 | Cancellare `Clienti\Rossi` (più del 30% dell'archivio), F5, cercare `rossi` | I risultati sotto Clienti › Rossi restano finché due scansioni di seguito non trovano lo stesso calo; nel frattempo in basso c'è l'avviso "sembrano mancare molti elementi". Spariscono al primo o al secondo F5: la prima delle due scansioni può essere già partita da sola, per la notifica della cancellazione |
| 33 | Aprire `%LOCALAPPDATA%\FolderLeap\log.txt` | Contiene righe con conteggi e tempi. **Nessun nome di file o cartella** |
| 34 | Gestione attività, con il programma fermo da un minuto | CPU a 0% o quasi; annotare la memoria usata |

### Da annotare

- Errori o avvisi di compilazione, per intero.
- I numeri del benchmark.
- Per ogni controllo non riuscito: il numero, cosa è successo, e se possibile una schermata.
- Impressioni d'uso: dimensione della finestra e dei caratteri, velocità percepita, ordine dei risultati.

Con un archivio vero (Google Drive, NAS) conviene rifare almeno i controlli 13, 27, 28 e 29 e le verifiche V1 e V2 della sezione 3 di `spec.md`. **Non annotare nel repository nomi o percorsi reali.**
