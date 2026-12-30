# FolderLeap: specifica di progetto

Ricerca istantanea di cartelle e file per Windows 11: scorciatoia, due parole, Invio, e sei nella cartella giusta da qualsiasi programma.

- **Repository:** `folderleap`
- **Namespace:** `FolderLeap`
- **Licenza:** Apache License 2.0, repository pubblico
- **Descrizione breve (GitHub):** *Instant folder and file search for Windows. Type two words, land in the right folder, from any app.*

Stato: 30/12/2026, versione 2 (strumento generico, non legato a un settore o a un gestionale).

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

**Stack:** C#, .NET 10, WinForms, **nessuna dipendenza esterna** oltre ai pacchetti di test. WinForms e non WPF perché la finestra è una sola e conta partire in fretta e consumare poco.

```
folderleap/
  FolderLeap.sln
  README.md            in inglese
  LICENSE              Apache License 2.0
  NOTICE               attribuzione all'autore, da mantenere in ogni redistribuzione
  src/
    FolderLeap.Core/   net10.0          indice, ricerca, scansione, snapshot. Nessuna API Windows
    FolderLeap.App/    net10.0-windows  finestra, tray, scorciatoia, finestre Apri/Salva, appunti
  tests/
    FolderLeap.Core.Tests/
  bench/
    FolderLeap.Bench/  archivio sintetico
  docs/
    spec.md            questo file
    compatibility.md
```

- Un eseguibile, istanza singola, icona vicino all'orologio, avvio con Windows (`HKCU\...\Run`, disattivabile).
- Gira come utente normale (`asInvoker`), mai come amministratore.
- L'indice in memoria è **immutabile**: chi aggiorna ne costruisce uno nuovo e scambia il riferimento in modo atomico. La ricerca non usa mai lock.
- Codice, commenti e commit in inglese. Interfaccia in **italiano e inglese** tramite file di risorse, secondo la lingua di Windows.

### File locali, in `%LOCALAPPDATA%\FolderLeap\`
| File | Contenuto |
|---|---|
| `config.json` | archivi, scorciatoia, intervalli, esclusioni |
| `index-<id>.bin` | ultimo indice valido di ciascun archivio |
| `usage.json` | quante volte e quando ogni percorso è stato scelto |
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
  "excludeNames": ["desktop.ini", "Thumbs.db", "~$*", "*.tmp", ".git", "node_modules"],
  "prefetchMaxMB": 20,
  "dropFolder": { "enabled": false, "path": "%USERPROFILE%\\FolderLeap Drop", "cleanupHours": 24 }
}
```
- `kind`: `local`, `network` o `cloud`. Proposto in automatico, modificabile. Il precaricamento (6.5) vale solo per `cloud`.
- `label`: il nome mostrato, e anche **cercabile**. "progetti rossi contratti" distingue due archivi che contengono entrambi "Rossi".
- Gli archivi si aggiungono da una finestra di impostazioni; il file resta modificabile a mano.
- Due archivi non possono essere uno dentro l'altro: avvisare e rifiutare.
- Scorciatoia: evitare `Ctrl+Alt+...`, che sulla tastiera italiana equivale ad AltGr. Se è occupata, avvisare e farne scegliere un'altra.

---

## 5. Indicizzazione

### Regole inderogabili
1. **Solo nomi, mai contenuti.** Non aprire i file durante la scansione: su un archivio cloud significherebbe scaricarli.
2. **Niente icone o anteprime lette dal file.** Usare `SHGetFileInfo` con `SHGFI_USEFILEATTRIBUTES`, che ricava l'icona dall'estensione, e tenerle in cache.
3. **Mai sostituire un indice buono con uno rotto.** Vale per ogni archivio separatamente: se la radice non è raggiungibile, o la scansione trova oltre il 30% di elementi in meno, tenere il precedente, riprovare e segnalarlo. Dopo due scansioni concordanti il calo è reale e si accetta.
4. **Sola lettura.** Il programma non crea, sposta, rinomina o cancella nulla dentro gli archivi.

### Scansione
- `FileSystemEnumerable<T>`, in profondità, un thread a bassa priorità per archivio.
- Un errore su una cartella non ferma la scansione: si logga e si conservano i dati precedenti di quel ramo.
- Percorsi oltre 260 caratteri: `longPathAware` nel manifest.
- Non seguire giunzioni e collegamenti simbolici, per evitare cicli.
- L'ordine deve garantire **ogni padre prima dei suoi figli**: l'algoritmo di ricerca si basa su questo.

### Più archivi, un solo indice
Ogni archivio si scansiona e si salva per conto suo. In memoria gli elenchi si accodano in un unico indice: la radice di ciascuno è un nodo con `Parent = -1` e nome uguale a `label`. Il percorso reale si ottiene sostituendo quel nodo con `path`.

### Come resta aggiornato
1. **All'avvio** carica gli `index-<id>.bin` e si può cercare subito; poi parte una scansione completa.
2. **Scansione periodica** con intervallo adattivo per archivio: `max(5 minuti, 20 × durata dell'ultima scansione)`, così non occupa mai più del 5% circa del tempo.
3. **Aggiornamento mirato:** quando l'utente apre una cartella nei risultati, il programma la rilegge al momento. Ciò che si vede dentro una cartella è quindi sempre attuale.
4. **`FileSystemWatcher`** come accelerazione: una notifica fa riscansionare il ramo interessato, raggruppando gli eventi per 2 secondi. In caso di overflow del buffer, scansione completa.
5. **"Aggiorna ora"** nel menu e con F5.

Non servono strutture incrementali: costruire l'indice in memoria da 100.000 nomi già letti richiede meno di 100 ms (sezione 7). Si ricostruisce per intero e si scambia.

### `index-<id>.bin`
Formato binario semplice: intestazione con versione e percorso, conteggio, poi `parent`, `isDir`, nome in UTF-8, e un hash finale. Si scrive su file temporaneo e si sostituisce. Se versione, percorso o hash non tornano, si ignora e si riscansiona.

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
- Casella vuota: ultime 10 voci usate.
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
| Ctrl+C | Copia la cartella | Copia il file |
| Ctrl+Maiusc+C | Copia il percorso come testo | Copia il percorso come testo |
| Ctrl+D | – | Metti nella cartella di appoggio, se attiva (6.4) |
| Trascinamento | – | Trascina nel programma, anche più file |
| Esc | Chiudi | Chiudi |

**Il trascinamento deve offrire solo l'effetto Copia, mai Sposta**: altrimenti il programma di destinazione potrebbe far sparire l'originale.

### 6.3 Cosa fa Invio
Prima di mostrarsi, il programma memorizza la finestra attiva.

| Finestra di partenza | Cartella | File |
|---|---|---|
| Finestra **Apri** | Ci si posiziona | Scrive il percorso completo e conferma: file scelto |
| Finestra **Salva** | Ci si posiziona, **mantenendo il nome proposto** | Si posiziona nella sua cartella. **Non scrive mai il nome di un file esistente** |
| Tipo incerto | Come Salva | Come Salva |
| Qualsiasi altra | Apre in Esplora risorse | Apre il file |

**Aggancio.** Le finestre standard hanno classe `#32770`; il campo "Nome file" è in genere il controllo 1148 (Apri) o 1001 (Salva): da confermare con Spy++ o Accessibility Insights. Si scrive il percorso nel campo e si conferma. Se il campo non si trova o la finestra non reagisce entro 500 ms: copiare il percorso negli appunti e avvisare.

Nessuna regola dedicata a singoli programmi. Nessuna simulazione di clic a coordinate, nessun hook globale della tastiera (basta `RegisterHotKey`): meno fragile e meno sospetto per gli antivirus.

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

Codice di riferimento completo nell'**Appendice A**: compilato e provato, è la base da cui partire.

### Idea
Non si confronta mai il percorso intero. Per ogni elemento si tiene la qualità con cui ogni parola è stata trovata **nel suo nome o in quello di una cartella superiore**. Poiché il padre precede i figli, basta una sola passata: il figlio eredita dal padre e aggiunge ciò che trova nel proprio nome.

Due effetti utili:
- **Velocità:** ogni nome si esamina una volta sola, e una firma a 64 bit scarta subito quelli a cui manca una lettera.
- **Risultati puliti:** un elemento compare solo se il *suo* nome contiene almeno una delle parole. "rossi contratti" mostra la cartella Contratti, non i 200 file che contiene.

### Normalizzazione
Minuscole, senza accenti, punteggiatura trasformata in spazio: "Caffè Brusà" → `caffe brusa`.
**Non attivare `InvariantGlobalization`**: nella prova ha disattivato la rimozione degli accenti senza dare errori.

### Punteggio
| Parola trovata come | Punti |
|---|---|
| nome intero | 100 |
| parola intera | 90 |
| inizio di parola | 70 |
| dentro una parola | 40 |

Media dei punti × 10, più 150 se è una cartella, meno 20 per ogni livello di profondità, più 15 per ogni uso recente fino a 150. I pesi vanno raccolti in un solo punto del codice, per tararli con ricerche vere.

A parità di punti vince l'archivio elencato per primo in `config.json`; dopo qualche uso decide l'abitudine dell'utente.

### Errori di battitura
Solo se la ricerca non trova nulla: ogni parola sconosciuta si sostituisce con la più vicina tra quelle presenti negli archivi (1 errore fino a 7 lettere, 2 da 8 in su; sotto le 4 lettere o se inizia con una cifra non si corregge).

### Misure
Archivio sintetico, macchina Linux con 2 core, un solo thread. Indicative: vanno ripetute su PC Windows reali.

| Elementi | Costruzione indice | 2 parole | 3 parole | 1 lettera (caso peggiore) |
|---|---|---|---|---|
| 103.000 | 85 ms | 2,0 ms | 3,3 ms | 5,1 ms |
| 501.000 | 225 ms | 12 ms | 18 ms | 26 ms |
| 1.302.000 | 562 ms | 34 ms | 49 ms | 71 ms |

(Mediane su 200 ricerche. La costruzione esclude la lettura dal disco.)

Da qui la scelta: **niente SQLite, niente indice a trigrammi, niente multi-thread**. Aggiungerebbero complessità senza un vantaggio percepibile. Solo oltre il milione di elementi conviene dividere il lavoro per rami su più core.

### Collegamento con la casella
Ricerca fuori dal thread dell'interfaccia; ogni tasto annulla la ricerca precedente (`CancellationToken`). Nessun ritardo artificiale tra tasto e ricerca.

---

## 8. Obiettivi di prestazione

Obiettivi da verificare, non misure.

| Cosa | Obiettivo |
|---|---|
| Scorciatoia → finestra pronta | < 100 ms |
| Tasto → risultati, 100.000 elementi | < 30 ms |
| Avvio → ricerca possibile, da indice salvato | < 1 s |
| CPU a riposo | circa 0% |
| Memoria con 100.000 elementi | < 150 MB |
| File cloud scaricati durante la scansione | 0 |

---

## 9. Sicurezza e privacy
- Nessuna connessione di rete propria, nessuna telemetria. L'indice contiene nomi di file e cartelle e resta nel profilo dell'utente.
- Sola lettura sugli archivi; si scrive solo in `%LOCALAPPDATA%\FolderLeap`, nella cartella di appoggio e nella chiave di avvio.
- Valgono i permessi di Windows e del servizio cloud: ciò che l'utente non può vedere non entra nel suo indice.
- L'eseguibile non firmato può far scattare SmartScreen. Per pochi PC basta sbloccarlo; per distribuirlo serve un certificato di firma.
- Nel repository non devono mai finire percorsi, nomi o indici reali: solo dati di prova inventati. Mettere `*.bin` e `config.json` in `.gitignore`.

---

## 10. Tappe

| # | Contenuto | È finita quando |
|---|---|---|
| 1 | Core: indice, ricerca, test, benchmark | Tutti i test dell'Appendice B passano |
| 2 | Scansione, più archivi, indice salvato, aggiornamento | Scollegando un archivio il suo indice resta e gli altri continuano ad aggiornarsi |
| 3 | Finestra, tray, scorciatoia, impostazioni, apertura in Esplora risorse, copia | **Prima versione usabile: farla provare qui** |
| 4 | Trascinamento e aggancio Apri/Salva | Tabella di compatibilità compilata; il nome proposto in Salva non cambia mai |
| 5 | Uso recente, precaricamento, cartella di appoggio | Obiettivi della sezione 8 misurati su un PC reale |
| 6 | Distribuzione: installer, firma, aggiornamenti, README | Installazione pulita su un PC senza strumenti di sviluppo |

---

## 11. Compilazione

```powershell
winget install Microsoft.DotNet.SDK.10
dotnet test
dotnet publish src/FolderLeap.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishReadyToRun=true `
  -p:IncludeNativeLibrariesForSelfExtract=true
```
Non usare `PublishTrimmed` né `PublishAot`: con WinForms non sono una strada supportata. Del progetto è stato compilato e provato solo il motore (Appendice A); la parte Windows è da verificare.

---

## 12. Decisioni aperte
1. **Modello di distribuzione.** Il codice è aperto; resta da decidere se offrire a pagamento installazione, assistenza o versioni pronte. Incide solo sulla tappa 6.
2. **Configurazione condivisa** tra i PC di uno stesso ufficio: per ora ogni PC ha la sua, copiabile a mano.

---

## 13. Istruzioni per chi sviluppa (anche Claude Code)
- Seguire le tappe in ordine.
- Partire dal codice dell'Appendice A e non riscriverlo senza un benchmark che lo giustifichi.
- Non negoziabili: le quattro regole della sezione 5, il trascinamento in sola copia, la regola sulle finestre Salva.
- Una richiesta specifica di un cliente si risolve con un'opzione generica, o non entra nel progetto.
- Il repository è pubblico: nessun dato, nome o percorso reale in codice, test, issue o commit.
- Ogni difetto di ricerca segnalato diventa prima un test, poi una correzione.

---

## Fonti
1. Forum Directory Opus, Drive e notifiche: https://resource.dopus.com/t/no-automatic-update-of-folder-contents-with-google-drive-file-stream/27575
2. Forum voidtools (Everything), Drive in streaming: https://ns1.voidtools.com/forum/viewtopic.php?p=64655
3. Microsoft Q&A, indicizzazione di Google Drive: https://learn.microsoft.com/en-us/answers/a/6668022
4. Microsoft Q&A, incolla file nel nuovo Outlook (funziona): https://learn.microsoft.com/en-us/answers/a/9374458
5. Microsoft Q&A, incolla PDF nel nuovo Outlook (non funziona): https://learn.microsoft.com/en-us/answers/questions/5765212/cannot-copy-pdf-and-paste-into-new-outlook

---

## Appendice A: motore di ricerca

`src/FolderLeap.Core/NameIndex.cs`. Prima di `Build()` va rispettato l'ordine padre → figli.

```csharp
using System.Globalization;
using System.Text;

namespace FolderLeap.Core;

public readonly record struct Hit(int Id, int Score);

/// Immutable index. Invariant: a parent always precedes its children (Parent[i] < i).
public sealed class NameIndex
{
    public required string[] Names;    // original name, for display
    public required int[] Parent;      // -1 = configured root
    public required bool[] IsDir;
    public required byte[] Depth;      // 0 = root
    char[] _text = [];                 // all normalized names, back to back
    int[] _start = [];                 // name i is _start[i].._start[i+1]
    ulong[] _sig = [];                 // signature: which characters occur in the name

    public int Count => Names.Length;

    /// Lowercase, no diacritics, every separator becomes a space.
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return sb.ToString();
    }

    static ulong Sig(ReadOnlySpan<char> s)
    {
        ulong m = 0;
        foreach (var c in s) if (c != ' ') m |= 1UL << (c & 63);
        return m;
    }

    public void Build()
    {
        var sb = new StringBuilder();
        _start = new int[Count + 1];
        _sig = new ulong[Count];
        for (int i = 0; i < Count; i++)
        {
            _start[i] = sb.Length;
            var n = Normalize(Names[i]);
            _sig[i] = Sig(n);
            sb.Append(n);
        }
        _start[Count] = sb.Length;
        _text = sb.ToString().ToCharArray();
        BuildVocab();
    }

    /// 0 = absent, 40 = inside a word, 70 = word prefix, 90 = whole word, 100 = whole name
    static int Quality(ReadOnlySpan<char> name, ReadOnlySpan<char> tok)
    {
        int best = 0, from = 0;
        while (true)
        {
            int p = name[from..].IndexOf(tok);
            if (p < 0) return best;
            p += from;
            bool begin = p == 0 || name[p - 1] == ' ';
            bool end = p + tok.Length == name.Length || name[p + tok.Length] == ' ';
            if (begin && end) return tok.Length == name.Length ? 100 : 90;
            best = Math.Max(best, begin ? 70 : 40);
            from = p + 1;
        }
    }

    public List<Hit> Search(string query, int max, ReadOnlySpan<int> usage = default, CancellationToken ct = default)
    {
        var toks = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int k = Math.Min(toks.Length, 8);
        if (k == 0) return [];
        var sigs = new ulong[k];
        for (int t = 0; t < k; t++) sigs[t] = Sig(toks[t]);
        // one byte per token: best quality found along the path
        var acc = System.Buffers.ArrayPool<ulong>.Shared.Rent(Count);
        var top = new PriorityQueue<Hit, (int, int)>(max + 1);
        try
        {
            for (int i = 0; i < Count; i++)
            {
                if ((i & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
                int par = Parent[i];
                ulong inherited = par < 0 ? 0 : acc[par], q = inherited;
                ulong sig = _sig[i];
                var name = _text.AsSpan(_start[i], _start[i + 1] - _start[i]);
                bool own = false;
                for (int t = 0; t < k; t++)
                {
                    if ((sigs[t] & ~sig) != 0) continue;       // a character is missing: reject at once
                    int v = Quality(name, toks[t]);
                    if (v == 0) continue;
                    own = true;
                    int sh = t * 8;
                    if (v > (int)((q >> sh) & 0xFF)) q = (q & ~(0xFFUL << sh)) | ((ulong)v << sh);
                }
                acc[i] = q;
                if (!own) continue;                             // nothing new here: an ancestor already covers it
                int score = 0; bool all = true;
                for (int t = 0; t < k; t++)
                {
                    int v = (int)((q >> (t * 8)) & 0xFF);
                    if (v == 0) { all = false; break; }
                    score += v;
                }
                if (!all) continue;
                score = score * 10 / k + (IsDir[i] ? 150 : 0) - Depth[i] * 20;
                if (!usage.IsEmpty) score += Math.Min(usage[i], 10) * 15;
                top.Enqueue(new Hit(i, score), (score, -i));
                if (top.Count > max) top.Dequeue();
            }
        }
        finally { System.Buffers.ArrayPool<ulong>.Shared.Return(acc); }
        var res = new List<Hit>(top.Count);
        while (top.TryDequeue(out var h, out _)) res.Add(h);
        res.Reverse();
        return res;
    }

    // --- typo correction: only used when Search finds nothing ---
    Dictionary<string, int> _vocab = [];   // word -> number of occurrences

    void BuildVocab()
    {
        var v = new Dictionary<string, int>();
        var look = v.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < Count; i++)
        {
            var n = _text.AsSpan(_start[i], _start[i + 1] - _start[i]);
            foreach (var r in n.Split(' '))
            {
                var w = n[r];
                if (w.Length < 4 || char.IsDigit(w[0])) continue;
                look.TryGetValue(w, out int c);
                look[w] = c + 1;
            }
        }
        _vocab = v;
    }

    /// Replaces unknown words with the closest known one; null if there is nothing to correct.
    public string? Correct(string query)
    {
        var toks = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool changed = false;
        for (int t = 0; t < toks.Length; t++)
        {
            var tok = toks[t];
            if (tok.Length < 4 || char.IsDigit(tok[0]) || _vocab.ContainsKey(tok)) continue;
            int limit = tok.Length >= 8 ? 2 : 1, bestD = limit + 1, bestC = 0;
            string? best = null; bool known = false;
            foreach (var (w, c) in _vocab)
            {
                if (w.Contains(tok, StringComparison.Ordinal)) { known = true; break; }
                if (Math.Abs(w.Length - tok.Length) > limit) continue;
                int d = Distance(tok, w);
                if (d < bestD || (d == bestD && c > bestC)) { bestD = d; bestC = c; best = w; }
            }
            if (known || best is null || bestD > limit) continue;
            toks[t] = best; changed = true;
        }
        return changed ? string.Join(' ', toks) : null;
    }

    /// Damerau-Levenshtein: insertion, deletion, substitution, transposition
    static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        Span<int> pp = stackalloc int[b.Length + 1], p = stackalloc int[b.Length + 1], c = stackalloc int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) p[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            c[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                c[j] = Math.Min(Math.Min(c[j - 1] + 1, p[j] + 1), p[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) c[j] = Math.Min(c[j], pp[j - 2] + 1);
            }
            var tmp = pp; pp = p; p = c; c = tmp;
        }
        return p[b.Length];
    }

    public string PathOf(int i)
    {
        var parts = new Stack<string>();
        for (; i >= 0; i = Parent[i]) parts.Push(Names[i]);
        return string.Join('\\', parts);
    }
}
```

Uso, con la correzione solo in assenza di risultati:
```csharp
var hits = index.Search(text, 50, usage, ct);
string? corrected = null;
if (hits.Count == 0 && (corrected = index.Correct(text)) is not null)
    hits = index.Search(corrected, 50, usage, ct);
```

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

Il codice dell'Appendice A li supera tutti e 17.
