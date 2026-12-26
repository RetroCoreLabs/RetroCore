# Cpm80Runner — interactive CP/M 2.2 console shell

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for the `make cpm80 ARGS="<dir> <COM-file>"` shortcut.

A small console app that wires `RetroCore.Machines.CPM80` to the host terminal (stdin / stdout) so you can run real CP/M `.COM` programs interactively — text adventures, command-line utilities, compilers, anything that speaks the CP/M 2.2 BDOS.

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\Cpm80Runner\`.

## Prerequisites

- .NET 9 SDK.
- At least one CP/M `.COM` program to run. The runner treats a directory you supply as drive A: and looks for the `.COM` file by name inside it.

## Usage

```powershell
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\Cpm80Runner
dotnet run -c Release -- <directory> <COM-file>
```

- `<directory>` becomes drive A:. Reads and writes the CP/M program does land as real files here.
- `<COM-file>` is loaded at `0x0100` and started.

### Playing Zork

Tested verified working with Zork I / II / III for CP/M (the `zork123_80.zip` bundle). Drop the extracted files (`ZORK1.COM`, `ZORK1.DAT`, etc.) into a folder and point the runner at it:

```powershell
dotnet run -c Release -- .\zork ZORK1.COM
```

You should see:

```
[cpm80run] Drive A: = E:\...\zork
[cpm80run] Running ZORK1.COM (8704 bytes) ...

ZORK I: The Great Underground Empire
Copyright (c) 1981, 1982, 1983 Infocom, Inc. All rights reserved.
...
West of House
You are standing in an open field west of a white house, with
a boarded front door.
There is a small mailbox here.

>
```

Type `open mailbox`, `take leaflet`, `read leaflet`, `go north`, etc.

**Ctrl-C** exits the runner cleanly (CancelKeyPress stops the machine, then the runner prints a summary).

## How the keyboard/console wiring works

The runner uses the port-based `IConsoleHost` contract (one contract for every "machine has a serial console" case — Sun, Mac, CP/M, M68K). No callback events on the machine; one byte path each direction:

- **Output** (CP/M → host stdout): subscribe to `machine.PrimaryConsole.OnByteOutput`, write each byte to `Console.Out`. Drop `0x1A` (CP/M end-of-text pad).
- **Input** (host stdin → CP/M): a background thread reads `Console.ReadKey` and pushes each byte via `machine.PrimaryConsole.TryWriteByte`. The runner calls `machine.EnableBlockingConsoleInput()` once at startup so the machine's own BDOS handlers spin-yield on empty reads.
- **Shutdown**: `Console.CancelKeyPress` calls `machine.Stop()` + `machine.ShutdownConsole()`, then cancels the stdin thread. The shutdown signal makes any in-flight BDOS blocking read return `0x04` (EOT) so the CP/M program sees end-of-input and unwinds.

Interactive CP/M programs use one of two BDOS input patterns; both are handled inside `CPM80Machine` itself, no host wiring needed:

1. **Blocking line read** — `BDOS 1` (`C_READ`) / `BDOS 10` (`C_READSTR`). The machine's `ReadConsoleByteBlocking` helper spin-yields with `Thread.Sleep(1)` on an empty port ring until a byte arrives (or shutdown is requested). Matches real CP/M silicon's "block on the keyboard" semantic.

2. **Polled character read** — `BDOS 11` (`C_STAT`) is called in a tight loop checking "is a key ready?", and only then does the program call `BDOS 1` (`C_READ`). This is what Zork uses. The machine implements C_STAT as `_consolePort.PendingInputCount > 0` and yields `Thread.Sleep(1)` per empty poll so the loop doesn't peg a CPU core at 100%.

The machine has a `_blockOnEmptyConsoleRead` flag (default OFF, test-safe — empty reads return 0 so unit tests don't deadlock). The interactive runner flips it ON via `EnableBlockingConsoleInput()` at startup.

## Where files live

| Path | Purpose |
|------|---------|
| `Cpm80Runner.csproj` | Opt-out of the NuGet package standard (`IsPackable=false`, `TreatWarningsAsErrors=false`). References all five packages in the CP/M stack. |
| `Program.cs` | Top-level statements. Parses args, creates `CPM80Machine`, calls `EnableBlockingConsoleInput()`, subscribes to `PrimaryConsole.OnByteOutput` for stdout, starts a background stdin thread pushing into `PrimaryConsole.TryWriteByte`, runs in 500K-instruction chunks until the program exits or Ctrl-C (`ShutdownConsole()` breaks any in-flight BDOS blocking read). |
| `.gitignore` | Excludes `zork/`, `*.COM`, `*.DAT` — keeps third-party CP/M binaries out of the repo. |

## BDOS coverage

### Implemented (23 functions)

| # | Name | What it does |
|---|---|---|
| 0 | `P_TERMCPM` | Terminate program → halts the runner. |
| 1 | `C_READ` | Blocking single-char read with echo (spin-yields on the port ring when `EnableBlockingConsoleInput` is set). |
| 2 | `C_WRITE` | Write one char in `E` to console. |
| 6 | `C_RAWIO` | Raw console I/O. `E=0xFF` → non-blocking read (returns 0 on empty); else write `E`. |
| 9 | `C_WRITESTR` | Write `$`-terminated string at `DE`. |
| 10 | `C_READSTR` | Read edited line into buffer at `DE` (max in `DE[0]`, count into `DE[1]`). Backspace / Enter handled. |
| 11 | `C_STAT` | Console-input status — `A=0xFF` when a key is ready, `A=0x00` otherwise (with `Thread.Sleep(1)` yield on empty). |
| 12 | `S_BDOSVER` | Reports CP/M 2.2 = `0x0022` in `HL` / `A`. |
| 14 | `DRV_SET` | Select default drive (`E`). |
| 15 | `F_OPEN` | Open FCB. `A=0` ok, `0xFF` fail. |
| 16 | `F_CLOSE` | Close FCB. |
| 17 | `F_SFIRST` | Search first matching file. |
| 18 | `F_SNEXT` | Continue previous search. |
| 19 | `F_DELETE` | Delete file(s) matching FCB. |
| 20 | `F_READ` | Sequential read into DMA buffer. `A=0` ok, `1` EOF, `0xFF` error. |
| 21 | `F_WRITE` | Sequential write from DMA buffer. |
| 22 | `F_MAKE` | Create file named in FCB. |
| 23 | `F_RENAME` | Rename file (old name in FCB[0..11], new in FCB[16..27]). |
| 25 | `DRV_GET` | Return default drive in `A`. |
| 26 | `F_DMAOFF` | Set DMA buffer address to `DE`. |
| 32 | `F_USERNUM` | Get / set user area (0..15). |
| 33 | `F_READRAND` | Random-access read. |
| 34 | `F_WRITERAND` | Random-access write. |

### Unimplemented — what happens

Any other BDOS function (3, 4, 5, 7, 8, 13, 24, 27, 28, 29, 30, 31, 35–40, or anything above 40) hits the `default` case:

```csharp
default:
    // Unsupported BDOS function — silently return A=0 to match CP/M's behaviour for
    // unsupported functions. Programs that probe capabilities don't crash.
    _cpu.Registers.A = 0x00;
    break;
```

- **No crash** — the CPU `RET`s from the trap with `A=0`.
- **No error code** — looks like "operation succeeded but found nothing" to the program.
- The downstream behaviour depends entirely on the caller:
  - A program that calls `F_SIZE` (35) gets a zero file size — it might then loop forever reading "nothing".
  - A program that writes to the printer via `L_WRITE` (5) sees the call "succeed" but no bytes go anywhere.
  - A program that calls `DRV_LOGINVEC` (24) gets `0x0000` (no drives logged in) — might refuse to run.

To detect what's missing, set a breakpoint in `CPM80Machine.HandleBdosCall` at the `default:` line, or temporarily replace `_cpu.Registers.A = 0x00;` with a `Logger.Log` so you can see which function the hanging program asked for.

### Top 10 functions to implement next

Ranked by "what real-world CP/M software actually calls":

| # | Name | Why it matters |
|---|---|---|
| 5 | `L_WRITE` | List-device (printer) write. Many editors / word processors print via this; today it silently swallows. Easy: add a `lst` console port or just forward to stdout. |
| 35 | `F_SIZE` | Compute file size. Needed by WordStar, dBASE, every random-access database. Easy: filesystem already knows the size, just write FCB random-record fields. |
| 36 | `F_RANDREC` | Get random record number from sequential position. The other half of `F_SIZE` — used by editors that mix seq/random access. |
| 31 | `DRV_DPB` | Return Disk Parameter Block pointer. `STAT.COM` needs this to print drive geometry. Requires defining a synthetic DPB in low RAM. |
| 27 | `DRV_ALLOCVEC` | Allocation vector pointer. `STAT.COM` walks this to compute free space. |
| 24 | `DRV_LOGINVEC` | 16-bit bitmap of logged-in drives. Many utilities check `A:` is mounted before opening files; today they refuse to run. Easy: return 1-bit per drive present. |
| 40 | `F_WRITEZF` | Random write with zero-fill of any unwritten records up to the target. dBASE / databases use this. |
| 30 | `F_ATTRIB` | Set file attributes (lock, R/O, hidden). Some programs lock files during write. |
| 13 | `DRV_ALLRESET` | Reset all drive state — close open files, deselect drives, prepare for COM exec. The CCP issues this between programs; without it, sequential running of multiple `.COM` files can leak state. |
| 7 / 8 | `GET_IOBYTE` / `SET_IOBYTE` | Device redirection byte at address `0x0003`. Printer-redirect tools (`PIP LST:=CON:`) and some installers depend on it. Trivial: read/write the byte at memory `0x0003`. |

## Bring your own software

Programs likely to run today:

- Text adventures — Zork I / II / III, Deadline, The Hitchhiker's Guide to the Galaxy, anything from Infocom's 1980–83 catalogue. **Verified: Zork I.**
- Simple command-line utilities — `DUMP.COM`, `SUBMIT.COM`-style scripts that read sequential records.
- Assemblers / compilers — `ASM.COM`, `LOAD.COM`. MBASIC and Turbo Pascal partially (they use `F_SIZE` for `OPEN "R"` — limited until #35 lands).

Programs unlikely to work without more BDOS:

- `STAT.COM` — needs `DRV_DPB` (31) + `DRV_ALLOCVEC` (27).
- `PIP.COM` redirecting to printers — needs `L_WRITE` (5).
- `dBASE II` — needs `F_SIZE` (35) + `F_WRITEZF` (40).
- Anything talking directly to hardware ports — generic `IN` / `OUT` have no meaning on this machine (no devices wired below the BDOS trap).
- Programs that walk the BIOS jump table at the top of memory — only `$0005` BDOS entry is honoured; the BIOS warm-boot vector and console-IO entries are not implemented.

## Troubleshooting

**"Directory not found"** / **"Binary not found"** — both `<directory>` and `<COM-file>` must exist. The binary name must match exactly (case-insensitive on Windows but case-matters on Linux).

**Program starts then hangs** — if a program uses a BDOS function the machine doesn't implement, it silently returns `A=0` and may loop expecting real data. Enable the CPU trace (or attach a debugger — `CPM80Machine` exposes `Intel8080` for direct inspection) to see what BDOS function is being called.

**Garbled output** — the runner drops `0x1A` (Ctrl-Z, CP/M's short-record pad) but emits every other byte as-is. Programs that do their own cursor positioning (e.g., `CLS` escape sequences) need a terminal that understands them — Windows Terminal, ConEmu, or modern `conhost` work fine; `cmd.exe` may not.

**Ctrl-C doesn't exit immediately** — the runner stops after the current 500K-instruction chunk, which completes in under 30 ms on a modern CPU. Feels instant in practice.
