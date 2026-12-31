<img src="docs/images/folderleap.png" width="96" alt="Icona di FolderLeap">

[English](README.md) | **Italiano**

# FolderLeap

Ricerca istantanea di cartelle e file per Windows. Scrivi due parole e sei nella cartella giusta, da qualsiasi programma.

![Allegare un file in Gmail: si apre la finestra dei file, due parole in FolderLeap, Invio, e la finestra è nella cartella giusta](docs/images/demo.gif)

> **Stato: anteprima pubblica (0.1.1).** Ricerca, icona vicino all'orologio, scorciatoia, impostazioni, finestre Apri e Salva e trascinamento funzionano su Windows 11. Le finestre dei file di vecchio tipo e quelle per scegliere una cartella non vengono comandate: FolderLeap copia il percorso, da incollare. Che cosa è stato provato e con quale programma è nella [tabella di compatibilità](docs/compatibility.md). La versione 0.1.1, non ancora pubblicata, cambia il modo in cui gli archivi vengono indicizzati e tenuti aggiornati: supera i test automatici, ma nessuno l'ha ancora provata a mano. La specifica è in [docs/spec.md](docs/spec.md), le istruzioni per compilare e provare in [docs/testing.md](docs/testing.md).

## Scaricare

**[Scarica FolderLeap per Windows](https://github.com/massimomanarini/folderleap/releases)** dalla pagina delle release. Basta uno dei due file:

- **Installer** (`FolderLeap-<versione>-setup.exe`): installa per l'utente corrente, senza permessi di amministratore.
- **Zip** (`FolderLeap-<versione>-win-x64.zip`): il solo programma, funziona da qualsiasi cartella.

Serve Windows a 64 bit, nient'altro da installare. FolderLeap è stato provato solo su Windows 11: su Windows 10 dovrebbe funzionare, ma non è stato provato. I file non hanno firma digitale, quindi al primo avvio Windows SmartScreen può mostrare un avviso ("Ulteriori informazioni", poi "Esegui comunque"). Ogni release include i codici di controllo SHA-256.

## L'idea

Se i tuoi file sono ordinati per cliente, pratica o progetto, ripeti lo stesso percorso decine di volte al giorno: Esplora risorse, unità, archivio, cliente, sottocartella, file. FolderLeap lo sostituisce con una scorciatoia e un paio di parole:

```
rossi contratti   →   Clienti › Rossi › Contratti
```

## Funzioni

- Cerca insieme cartelle e file, con le parole in qualsiasi ordine
- Uno o più archivi: dischi locali, NAS, Google Drive, OneDrive, Dropbox
- Salta direttamente a una cartella, o sceglie un file, dentro la finestra Apri standard di qualsiasi programma (per esempio per allegare un file in Outlook o Gmail)
- Salta a una cartella dentro la finestra Salva standard: il nome del file che stai salvando non viene mai toccato, e FolderLeap non preme mai Salva
- Trascina i file dai risultati in una mail o in un altro programma: sempre una copia, mai uno spostamento
- Veloce fino a circa un milione di file e cartelle in totale: nel benchmark una ricerca di due parole richiede circa 1 ms su 100.000 elementi e circa 25 ms su 1,3 milioni
- Archivi grandi o lenti: la prima indicizzazione procede a livelli, ciò che ha trovato si può cercare mentre va avanti, e dopo un'interruzione riprende da dove era
- Si tiene aggiornato da solo, rileggendo solo le cartelle cambiate; per ogni archivio si può scegliere ogni quanto controllare tutto, o lasciare Automatico
- Una pagina Diagnostica il cui testo si può copiare e mandare senza alcun nome di archivio, cartella o file
- Ignora gli accenti e tollera gli errori di battitura
- Sola lettura sui tuoi archivi, tutto in locale, nessuna telemetria
- Nessun controllo della tastiera e nessun input finto di tastiera o mouse: FolderLeap invia solo messaggi alla finestra dei file che gli hai chiesto di spostare

## Com'è fatto

C# e .NET 10 (WinForms), senza alcuna dipendenza di terze parti: nessun pacchetto NuGet, nemmeno per i test.

```
dotnet run -c Release --project tests/FolderLeap.Core.Tests    # test (qualsiasi sistema)
dotnet build -c Release                                        # tutto, solo su Windows
```

## Autore

FolderLeap è progettato e curato da **Massimo Manarini**.

- Email: [info@massimomanarini.it](mailto:info@massimomanarini.it)
- LinkedIn: [linkedin.com/in/massimomanarini](https://www.linkedin.com/in/massimomanarini/)

## Licenza

Copyright 2026 Massimo Manarini. Distribuito con [licenza Apache 2.0](LICENSE).

Puoi usare, modificare e ridistribuire FolderLeap, anche a scopo commerciale. Se ridistribuisci il programma o un'opera derivata, devi mantenere le note di copyright e includere l'attribuzione contenuta nel file [NOTICE](NOTICE).
