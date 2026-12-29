# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Fixed
- A breakpoint at the BDOS entry `0x0005` stops the machine in front of the call (2026-12-29). Before, the
  machine did the call without a look at the breakpoints.

### Added — initial (diagnostic-runner) release

- Package scaffolded from `src\eng\_template`.
- `CPM80Machine : MachineBase` with `[MachineDescription(...)]`:
  - Cold-start installs `JMP 0x0100` at reset vector + `RET` sentinel at BDOS entry `0x0005`.
  - `LoadCom(byte[])` drops a `.COM` image into the TPA at `0x0100`.
  - `Reset()` clears RAM, reinstalls stubs, pushes the warm-boot return address, restores PC=0x0100 / SP=0xFEFE.
  - `Run(maxInstructions)` intercepts `PC == 0x0005` and services BDOS syscalls from C#. Also intercepts `PC == 0x0000` (warm boot) and HLT for termination. Cost on the hot path when BDOS isn't hit: one byte compare per instruction.
- Initial BDOS functions (enough for diagnostic ROMs): **0** (P_TERMCPM), **2** (C_WRITE), **9** (C_WRITESTR), **11** (C_STAT returning always-0).
- `OnConsoleWrite` event + `ConsoleOutput` cumulative string + `BdosCallCount` sanity counter.
- 9 NUnit tests — cold-start install, reset, function 2/9 plumbing, alphabet-loop end-to-end test, unknown-function behaviour.

### Added — stage 1 (console input + version check)

- BDOS **1** (C_READ), **6** (C_RAWIO), **10** (C_READSTR), **11** (C_STAT rewired), **12** (S_BDOSVER).
- `QueueConsoleInput(string)` / `QueueConsoleInput(byte)` pre-feeds bytes for test use.
- Line-editing in C_READSTR — backspace / delete echo `\b \b` and remove previous char.
- Nine new tests cover every new function + C_STAT polling both states.

### Added — stage 2 (FCB + file I/O)

- `CpmFcb` — 36-byte File Control Block view over RAM. Drive / 8+3 name / extension / EX / RC / CR / 24-bit random-record accessors. `SetFilename("pip.com")` round-trips to `"PIP.COM"` (uppercase, space-padded).
- `ICpmFileSystem` abstraction + `InMemoryCpmFileSystem` default implementation. Record-oriented (128 B). `SeedFile` / `GetFileContents` for test setup.
- BDOS **14** (DRV_SET), **15** (F_OPEN), **16** (F_CLOSE), **19** (F_DELETE), **20** (F_READ), **21** (F_WRITE), **22** (F_MAKE), **25** (DRV_GET), **26** (F_DMAOFF).
- `FileSystem` / `DmaAddress` (default 0x0080) / `DefaultDrive` properties. Short last-record reads pad with 0x1A (Ctrl-Z) per CP/M convention. CR auto-rolls EX at 128.
- Thirteen new tests cover open/close/read/write/make/delete round-trips, DMA relocation, drive set/get, EOF semantics, Ctrl-Z padding.

### Added — stage 3 (random access + user area + rename)

- BDOS **23** (F_RENAME — old name at FCB+0, new name at FCB+16), **32** (F_USERNUM), **33** (F_READRAND), **34** (F_WRITERAND). Random reads/writes update EX + CR so a subsequent sequential call continues from the same record.
- `ICpmFileSystem.Rename(from, to)` added. `CurrentUser` property (0..15).
- Eight new tests cover jump-to-record reads, past-EOF random reads, file-extending random writes, rename round-trip, rename target-exists refusal, user-area get/set.

### Added — stage 4 (wildcard search + host filesystem + interactive console)

- BDOS **17** (F_SFIRST), **18** (F_SNEXT) — wildcard directory search with `?` single-char wildcards in any 8+3 position. DMA slot 0 receives the matching directory entry; slots 1..3 marked 0xE5 (deleted). Pattern + cursor cached so F_SNEXT continues the F_SFIRST.
- `ICpmFileSystem.EnumerateFiles()` added.
- `HostDirectoryCpmFileSystem : ICpmFileSystem` — maps a host OS directory to drive A:. Each CP/M file is one real file on disk. Host names that don't fit 8+3 silently skipped.
- Interactive console callbacks:
  - `ConsoleInputProvider` (`Func<byte>?`, blocking) — BDOS 1 / 10 call this when the queue is empty.
  - `ConsoleInputAvailable` (`Func<bool>?`, non-blocking peek) — BDOS 11 (C_STAT) and BDOS 6 direct-read call this to avoid spin-loops in programs that poll for input.
  - `OnConsoleIdle` (`Action?`) — BDOS 11 / 6-direct invoke this when no input is ready so the host can yield (typically `Thread.Sleep(1)`).

### Added — Cpm80Runner console app (`src\Apps\Cpm80Runner`)

- Interactive shell that wires `Console.ReadKey` / `Console.Write` / `Console.KeyAvailable` / `Thread.Sleep(1)` onto the CPM80 callbacks and runs `Run` in 500K-instruction chunks.
- Ctrl-C stops cleanly via `CancelKeyPress` → `machine.Stop()`.
- **Verified running Zork I / II / III** end-to-end — boots the Z-machine interpreter, loads the 85 KB story file, renders rooms, accepts typed commands through the interactive input path.

### BDOS coverage — 23 functions

`0, 1, 2, 6, 9, 10, 11, 12, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 32, 33, 34`.

### Tests — 41 green

11 original + 9 stage 1 + 13 stage 2 + 8 stage 3. Diagnostic ROM tests (8080PRE, TST8080) still pass throughout.

### Not yet in this release

- CP/M BIOS jump-table emulation (programs that call BIOS vectors directly won't work).
- BDOS functions 13 (reset disk), 24 (login vector), 27 (alloc vector), 28/29 (write-protect), 30/31 (file attrs), 35/36 (random record compute). All rare — no common user program uses them.
- CCP (command interpreter) — you'd need to run `CCP.COM` itself, which requires a simulated cold-boot sequence.
