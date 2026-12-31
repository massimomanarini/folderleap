# FolderLeap: tabella di compatibilità

Dove funziona che cosa, programma per programma. **Al 30/12/2026 sono compilate solo la prova automatica e il Blocco note**: il resto è da compilare seguendo `docs/testing.md` (sezione 7 per finestre e trascinamento, sezione 3 di `spec.md` per gli archivi). Una casella vuota significa "non provato", non "funziona".

Come compilare:
- **Esito**: `ok`, `no`, `in parte` (con una nota), oppure vuoto se non provato.
- **Riconosciuta come**: ciò che diceva la riga in basso della finestra di ricerca (Apri, Salva / finestra dei file, scelta cartella, oppure niente: Invio apriva Esplora risorse).
- Indicare sempre versione di Windows e del programma, e la data.
- **Mai nomi di file, cartelle o clienti reali.**
- Per un programma la cui finestra non viene riconosciuta, allegare l'output di `dotnet run -c Release --project tools/FolderLeap.DialogCheck -- --watch`.

Sistema su cui il programma è stato avviato finora: Windows 11. **Windows 10 non è stato provato.**

## 1. Prova automatica (`tools/FolderLeap.DialogCheck`)

| Dove | Data | Esito | Note |
|---|---|---|---|
| GitHub Actions, `windows-latest` (Windows Server 2025) | 31/12/2026 | ok, `0 failed` | Stessi casi della prova sul PC del titolare: finestre Apri, sei casi di finestra Salva, Salva di vecchio tipo. Su Windows Server, non su Windows 11 |
| PC del titolare, Windows 11 | 30/12/2026 | ok, `0 failed` | Tre esecuzioni: la prima versione della prova, quella con le 18 combinazioni e il controllo regolare con la via definitiva (percorso fino a 230 caratteri, accenti, nome modificato, cartella inesistente) |

Dettaglio della prova del 30/12/2026 (finestre aperte dalla prova stessa, non da programmi reali):

| Finestra | Via | Esito | Note |
|---|---|---|---|
| Apri, di nuovo tipo | Casella del nome + conferma | ok | Riconosciuta come Apri; cartella cambiata e verificata sulla barra dell'indirizzo; casella com'era; file scelto, e il programma ha ricevuto esattamente quel file |
| Apri, di vecchio tipo | Casella del nome + conferma | ok | Riconosciuta come incerta; cartella cambiata; finestra aperta; casella com'era |
| Salva, di vecchio tipo | Casella del nome + conferma | ok | Riconosciuta come incerta; cartella cambiata; finestra aperta; nome com'era; chiusa con Annulla |
| **Salva, di nuovo tipo, da spostare** | Casella del nome + conferma | **no: salvataggio confermato** | La finestra si è chiusa con OK in tutti e tre i casi provati, anche con un nome già esistente nella cartella di arrivo e senza domanda di sovrascrittura. Via abbandonata |
| Salva, di nuovo tipo, già nella cartella voluta | Nessuna azione | ok | Nulla toccato, finestra aperta, nessun messaggio |
| Scelta cartella | – | ok | Riconosciuta come scelta cartella |
| **Salva, di nuovo tipo, da spostare** | Casella del nome + conferma (seconda prova, con stampa del file) | **no: salvataggio confermato** | Il programma ha ricevuto OK e il file `Start\existing.txt`: il nome proposto, nella cartella di partenza. La finestra non considera il testo scritto nella casella |
| Salva, di nuovo tipo | **Barra dell'indirizzo: F4 come messaggio + Invio consegnato alla casella dell'indirizzo** | **ok** | Nome già esistente nella cartella di arrivo, nome nuovo, già nella cartella: finestra spostata, ancora aperta, nome identico, nessun messaggio, il programma ha ricevuto Annulla. È la via usata dal programma |
| Apri, di nuovo tipo | Barra dell'indirizzo, stessa combinazione | ok | Spostata, aperta, casella com'era |
| Salva, di vecchio tipo | Barra dell'indirizzo, stessa combinazione | non si sposta | Non ha la casella dell'indirizzo: resta intatta. Il programma su queste finestre copia il percorso |
| Salva, di nuovo tipo | Barra dell'indirizzo, altre 17 combinazioni | vedi nota | Funzionano anche: F4 come messaggio al controllo con il fuoco; tasti simulati Ctrl+L e F4; Invio accodato o simulato. Non funzionano: Alt+D simulato, messaggi del mouse sulla barra. Nessuna combinazione ha chiuso la finestra o cambiato il nome |

Nota di lettura: nella prima versione alcuni controlli sul nome risultavano falliti solo perché Windows nascondeva le estensioni ("Proposed name" invece di "Proposed name.txt"). Erano falsi allarmi; la prova ora confronta con il testo letto all'inizio.

In seguito a queste prove: **nelle finestre Salva di nuovo tipo il programma si sposta attraverso la barra dell'indirizzo**, senza mai scrivere nella casella del nome né premere pulsanti; nelle finestre incerte (vecchio tipo) e in quelle di scelta cartella copia il percorso. Il titolare ha poi provato la stessa via nel programma con il Blocco note. Le altre righe della sezione 3 restano vuote finché qualcuno non le prova.

## 2. Finestre Apri

| Programma e versione | Punto di partenza | Riconosciuta come | Invio su cartella | Invio su file | Data | Note |
|---|---|---|---|---|---|---|
| Blocco note | File → Apri | | | | | |
| Outlook classico | Allega file → Sfoglia questo PC | | | | | |
| Nuovo Outlook | Allega → Sfoglia questo computer | | | | | |
| Word | File → Apri → Sfoglia | | | | | |
| Excel | File → Apri → Sfoglia | | | | | |
| Edge | Pulsante "Scegli file" di una pagina | | | | | |
| Chrome | Pulsante "Scegli file" di una pagina | | | | | |
| Gmail in Chrome | Graffetta nel nuovo messaggio | | | | | |
| Gmail in Edge | Graffetta nel nuovo messaggio | | | | | |
| Gmail in Firefox | Graffetta nel nuovo messaggio | | | | | |
| Browser, finestra che accetta più file | Graffetta di Gmail o simile | | | | | Invio allega un file solo; per più file serve il trascinamento |
| Lettore PDF (indicare quale) | File → Apri | | | | | |
| Programma avviato come amministratore | File → Apri | | | | | Atteso: non raggiungibile, percorso copiato |
| Applicazione in desktop remoto | | | | | | |

Non raggiungibile per natura: in Gmail, "Inserisci file utilizzando Drive" è una pagina dentro il browser, non una finestra di Windows. Lo stesso vale per ogni selettore di file disegnato da una pagina web.

## 3. Finestre Salva

In ogni riga la domanda è una sola: **dopo Invio, il nome proposto è identico a prima, e nessun file è stato salvato?**

| Programma e versione | Punto di partenza | Riconosciuta come | Cartella cambiata | Nome proposto identico | Nome modificato dall'utente identico | Data | Note |
|---|---|---|---|---|---|---|---|
| Blocco note, Windows 11 | File → Salva con nome | Salva | ok | ok | ok | 30/12/2026 | Esito riferito dal titolare |
| Word | File → Salva con nome → Sfoglia | | | | | | |
| Excel | File → Salva con nome → Sfoglia | | | | | | |
| Outlook classico | Salva allegato | | | | | | |
| Edge | Ctrl+S, o download con "Salva con nome" | | | | | | |
| Chrome | Ctrl+S, o download con "Chiedi dove salvare" | | | | | | |
| Firefox | Ctrl+S | | | | | | |
| Lettore PDF (indicare quale) | Salva con nome | | | | | | |
| Stampa su PDF di Windows | Stampa → Microsoft Print to PDF | | | | | | |

## 4. Finestre di scelta cartella

FolderLeap non le pilota: copia il percorso e avvisa. Qui si annota solo se vengono riconosciute.

| Programma e versione | Punto di partenza | Riconosciuta come | Percorso copiato e incollabile | Data | Note |
|---|---|---|---|---|---|
| Browser | Impostazioni → cartella dei download | | | | |
| Altro (indicare) | | | | | |

## 5. Trascinamento

Il 30/12/2026 il titolare ha provato allegati in Gmail e trascinamento su Windows 11 e ha riferito che funzionano, senza indicare browser, versioni e singoli casi. Per questo le righe qui sotto e quelle di Gmail nella sezione 2 restano vuote: vanno rifatte annotando i dettagli.

| Destinazione | Un file | Più file | Originale rimasto al suo posto | Data | Note |
|---|---|---|---|---|---|
| Esplora risorse | | | | | |
| Esplora risorse, con Maiusc premuto | | | | | Atteso: nessuno spostamento |
| Outlook classico, nuovo messaggio | | | | | |
| Nuovo Outlook, nuovo messaggio | | | | | |
| Gmail in Chrome, composizione | | | | | |
| Gmail in Edge, composizione | | | | | |
| Gmail in Firefox, composizione | | | | | |
| Word (inserimento nel documento) | | | | | |
| Applicazione in desktop remoto | | | | | |

## 6. Copia e incolla di file (Ctrl+C in FolderLeap, Ctrl+V nel programma)

| Destinazione | Esito | Data | Note |
|---|---|---|---|
| Esplora risorse | | | |
| Outlook classico | | | |
| Nuovo Outlook | | | Le testimonianze in rete sono contrastanti (fonti 4 e 5 di `spec.md`) |
| Gmail (in quale browser) | | | |

## 7. Tipi di archivio (verifiche V1 e V2 di `spec.md`, sezione 3)

| Tipo di archivio | Elementi | Durata della scansione | Notifiche di modifica ricevute | Cartelle mancanti rispetto a Esplora risorse | Data | Note |
|---|---|---|---|---|---|---|
| Disco locale (intero disco di sistema) | circa 680.000 | 32 s (64 s la prima) | | | 30/12/2026 | Dal log del titolare; 479 cartelle con accesso negato. Unica misura reale finora |
| NAS / cartella di rete | | | | | | |
| Google Drive in streaming | | | | | | Controllare che le cartelle non vengano saltate |
| Google Drive in mirroring | | | | | | |
| OneDrive | | | | | | Controllare che le cartelle "solo online" non vengano saltate |
| Dropbox | | | | | | |
