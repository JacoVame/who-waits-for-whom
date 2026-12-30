# Who waits for whom

Un tamburo diviso in pezzi, ognuno affidato a un processore. Per calcolare il proprio domani, chi deve aspettare chi?

È l'equazione dell'onda in due dimensioni. La storia comincia nel 2005, con una tesina di tirocinio in Fortran e MPI su un cluster di sedici processori. Qui il metodo di allora è riscritto in **F#**, con gli stessi errori e la possibilità di correggerli uno alla volta. Accanto c'è come lo farei oggi, in **C# 15**, con SIMD, TPL e TPL Dataflow. Le due versioni si controllano a vicenda, bit per bit.

.NET 11, nessun pacchetto esterno. Accompagna il saggio *Chi aspetta chi*.

## Provarlo

```bash
dotnet run -c Release --project tests/WhoWaits.Checks                    # le verifiche
dotnet run -c Release --project src/WhoWaits.Cli -- ablation 1000        # il metodo del 2005, un errore corretto alla volta
dotnet run -c Release --project src/WhoWaits.Cli -- bench 1000 2000 4000 # le versioni di oggi, da 1 a tutti i processori
dotnet run -c Release --project src/WhoWaits.Cli -- residual             # errore rispetto alla soluzione esatta
```

## Il metodo del 2005, in F#

Ogni processo ha la propria memoria e parla con i quattro vicini soltanto per messaggi, come con MPI. Tre scelte si possono cambiare:

| scelta | nel 2005 | alternativa |
|---|---|---|
| come si percorre la memoria | contro il verso delle righe | nel verso delle righe |
| come si passa da oggi a domani | ogni processo copia la griglia intera | copia solo la sua parte, oppure nessuna copia |
| chi si chiama per primo | tutti il vicino di sinistra | metà a sinistra, metà a destra |

Griglia 2000 × 2000, 500 livelli, macchina cloud con 2 processori virtuali. Mediana di 5 prove (`results/ablation-2vcpu.csv`).

| versione | 1 processo | 2 processi | guadagno del secondo |
|---|---:|---:|---:|
| come nel 2005 | 32,64 s | 17,08 s | 1,91 |
| righe nel verso giusto | 4,62 s | 3,39 s | 1,36 |
| e copia solo la propria parte | 4,64 s | 2,47 s | 1,88 |
| e nessuna copia | 3,77 s | 2,12 s | 1,78 |
| e chiamate alternate | 3,67 s | 2,11 s | 1,74 |

La prima riga ha l'efficienza migliore e il tempo peggiore: un programma lento si divide bene, perché c'è tanto lavoro inutile da spartire. Guarda poi la seconda: tolto quello spreco si vede la copia della griglia intera, che con due processi si fa due volte. Un'efficienza alta, da sola, non dice niente.

L'ordine delle chiamate qui non conta, perché i processi sono solo due. Con sedici in fila servirebbero 15 turni partendo tutti da sinistra, e 2 alternando: lo calcola `Exchange.turns`.

## Come lo farei oggi, in C#

Stessa griglia e stessa macchina, mediana di 7 prove (`results/bench-2vcpu.txt`).

| versione | secondi | milioni di punti al secondo |
|---|---:|---:|
| contro il verso delle righe | 21,13 | 94 |
| righe nel verso giusto | 2,57 | 774 |
| SIMD | 0,576 | 3456 |
| blocchi nel tempo, 1 processore | 0,457 | 4351 |
| `Parallel.For`, 2 processori | 0,317 | 6285 |
| Dataflow, 2 processori | 0,296 | 6721 |
| blocchi nel tempo, 2 processori | 0,229 | 8684 |

- **Prima di aggiungere processori, guarda come lavora il primo.** Dalla prima all'ultima riga ci sono circa 92 volte. Il secondo processore ne porta due.
- **Un processore può valerne due.** Sulla griglia 4000, uno con i blocchi nel tempo (2,10 s) pareggia due con `Parallel.For` (2,20 s).
- **Un messaggio può non portare dati.** Nella versione Dataflow le righe non si spostano. Il messaggio dice «ho finito il livello n», e una fascia riparte quando entrambi i vicini l'hanno raggiunta. Conviene solo a grana grossa.
- **Il limite in due dimensioni è 1/√2.** A 0,7071 l'onda resta un'onda; a 0,72 l'ampiezza arriva a 5·10⁷ (`results/numerics.txt`). `WaveProblem` rifiuta i passi instabili.

## Limiti

- **Due processori sono pochi.** La classifica può cambiare con molti core. È la fase 1 di [`docs/SPEC.md`](docs/SPEC.md).
- **Il Fortran originale non è qui.** La versione in F# segue il metodo, non trascrive il codice. Con il programma originale, fuori da questo repository, il risultato in C# differisce al massimo di 5·10⁻⁷ sulle griglie da 100, 1000 e 2000.
- **Niente FMA, apposta.** Così tutte le versioni danno gli stessi bit.
- **I tempi del 2005 sono letti a occhio** da grafici logaritmici, con un margine del 10%. Il conto su dove finissero (`results/estimates.txt`) è una stima.

## Dove guardare nel codice

| file | contenuto |
|---|---|
| `WhoWaits.Messages/Choices.fs` | le tre scelte, e la disposizione dei processi |
| `WhoWaits.Messages/Network.fs` | i messaggi, e quanti turni servono per parlarsi |
| `WhoWaits.Messages/Simulation.fs` | il metodo del 2005 |
| `WhoWaits.Core/WaveProblem.cs` | parametri e limite di stabilità |
| `WhoWaits.Core/WaveField.cs` | due livelli in memoria nativa allineata |
| `WhoWaits.Core/Kernel.cs` | i cinque punti, scalari e a 128, 256 o 512 bit |
| `WhoWaits.Core/Strategies.cs` | le strategie, come union di C# 15 |
| `WhoWaits.Core/Solver.cs` | seriale, fasce, blocchi nel tempo, attori Dataflow |
| `WhoWaits.Core/SnapshotPipeline.cs` | Dataflow come pipeline: confronto con la soluzione esatta |

## Licenza

[MIT](LICENSE).
