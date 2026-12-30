# Testing Guide — Apple II (model family, peripherals, Disk II, DOS 3.3 boot) + MOS6502 validation

How to run and interpret every test that covers this body of work: the Apple II
6-model family, the peripheral bus (Game I/O, cassette, slots, Disk II), the GCR
codec, the real **DOS 3.3 Disk II boot**, and the **MOS6502** correctness/bus-cycle
validation that underpins the boot.

> Platform note: commands are PowerShell (Windows). Run them from the repo's
> `Nuget` folder: `Nuget`. `.NET 9 SDK` required.

---

## 0. The two test projects

| Area | Test project |
|---|---|
| Apple II machine, peripherals, Disk II, DOS boot | `RetroCore.Machines.AppleII\tests\RetroCore.Machines.AppleII.Tests.csproj` |
| MOS6502 / 65C02 CPU (incl. the indexed-read fix + bus-trace harness) | `RetroCore.CPU.MOS6502\tests\RetroCore.CPU.MOS6502.Tests.csproj` |

`-c Debug` is fine for everything except the **DOS-boot regression** (runs tens of
millions of instructions — use `-c Release`).

---

## 1. Quick "is everything green?" run

```powershell
# Apple II — fast unit tests + the DOS-boot regression (Release for the boot run)
dotnet test RetroCore.Machines.AppleII\tests\RetroCore.Machines.AppleII.Tests.csproj -c Release

# MOS6502 — full state-correctness suite (downloads the Tom Harte corpus on first run; see §4)
dotnet test RetroCore.CPU.MOS6502\tests\RetroCore.CPU.MOS6502.Tests.csproj -c Debug
```

**Expected:** Apple II = **93 passed** (or 92 + 1 skipped if the DOS ROM/disk are
absent — see §3). MOS6502 = **all passed**, including 256 `TomHarte_Opcode` cases.

---

## 2. Apple II unit tests (no ROM/disk needed)

These are pure, self-contained, and run in milliseconds. They cover everything
except the real-ROM boot.

```powershell
$proj = "RetroCore.Machines.AppleII\tests\RetroCore.Machines.AppleII.Tests.csproj"

# Everything except the heavy boot test:
dotnet test $proj -c Debug --filter "FullyQualifiedName!~AppleIIDiskBootTests"
```

What each file proves:

| Test class | Covers |
|---|---|
| `AppleIIModelTests` | The 6-variant config table (CPU / video model / IIe memory mgmt / keyboard / ROM slots). |
| `AppleIIGameIoTests` | Paddles (558 one-shot timing) + pushbuttons PB0–2 / Open-Solid-Apple. |
| `AppleIICassetteTests` | `$C020` TAPEOUT toggle + `$C060` TAPEIN cycle-timed playback. |
| `AppleIISlotTests` | 7-slot bus: device I/O `$C0n0`, slot ROM `$Cn00`, `$C800` expansion + `$CFFF` arbitration. |
| `DiskIIGcrTests` | 5.25" 6-and-2 GCR **round-trip** (encode→decode = original), 4-and-4 address fields, interleave. |
| `DiskIICardTests` | Disk II controller hardware: phase stepper, motor/drive gating, nibble read stream, address-field track read. |
| `AppleIISoftSwitchesTests` | `$C000–$C0FF` switches: video, IIe memory mgmt, Language-Card state machine. |
| `AppleIIMemoryMapTests` | Main/aux/LC routing + ROM windows. |
| `AppleIIMonitorTests` | The `monitor` option: on a monochrome monitor every dot is lit or dark, in all modes. |
| `AppleIIDisplayRenderTests` | Screen-code → glyph remap (block cursor, inverse/flash, MouseText, lowercase). |
| `AppleIIGraphicsTests` | The drawn dots in every mode: low and high resolution, mixed, page 2, 80-column text, double high resolution. |
| `AppleIIText80Tests` | `PR#3` and double high resolution from BASIC on the IIe models and the clone (needs the ROM files). |
| `AppleIIBasicGraphicsTests` | GR, HGR and HGR2 typed into the BASIC in ROM, on every model (needs the ROM files). |
| `AppleIIBeamTests` | The picture made as the beam goes: switches and bytes changed in the middle of it, the byte an address that nothing answers gives, coloured edges of text, board revision 0. |
| `AppleIIDiskWriteTests` | A 6502 program writes a sector with the times of DOS 3.3; what is in the file afterwards. Write protection, writing between tracks, the second drive. Needs the ROMs. |
| `AppleIIKeyboardTests` | The keys of every model, Control and Shift, `$C000` and `$C010`. |
| `AppleIIResetTests` | Memory after a reset and after power off, the RESET key on every model and on the on-screen keyboard. |
| `AppleIIMachineTests` | Machine construction, CPU level per model, cursor fix, etc. |

Run one class, e.g.:

```powershell
dotnet test $proj -c Debug --filter "FullyQualifiedName~DiskIIGcrTests"
```

---

## 3. The real DOS 3.3 Disk II boot regression

`AppleIIDiskBootTests.RealDisk_BootsDos33_ToGreetingBanner` boots the **real** Apple
DOS 3.3 master floppy through the slot-6 Disk II (with the **real** `341-0027` boot
ROM) and asserts the screen reaches the `DOS VERSION 3.3 SYSTEM MASTER` greeting and
the Applesoft `]` prompt.

```powershell
dotnet test RetroCore.Machines.AppleII\tests\RetroCore.Machines.AppleII.Tests.csproj `
  -c Release --filter "FullyQualifiedName~RealDisk_BootsDos33_ToGreetingBanner"
```

### Prerequisites (copyrighted — NOT in the repo)

The machine's ROM/disk root is `<MyDocuments>\RetroCore\Machines\AppleII\`
(on this machine, OneDrive-redirected to
`$RETROCORE_HOME\Machines\AppleII\`):

| File | Location | Purpose |
|---|---|---|
| `apple.rom` (12 KB) | `…\AppleII\ROMs\` | Applesoft + Monitor (the system ROM — **required** for boot) |
| `3410027A.bin` (256 B) | `…\AppleII\ROMs\` | Disk II `341-0027` P5 boot PROM |
| `Apple_DOS_v3.3_1980_Apple.do` (143,360 B) | `…\AppleII\Media\Disks\` | DOS 3.3 master, DOS sector order |

> The test path to the `.do` is currently hard-coded in `AppleIIDiskBootTests.cs`
> (`DiskPath`). If your files live elsewhere, edit that constant.

### Behaviour when files are missing

The test calls `Assert.Ignore(...)` (it does **not** fail) when the disk image or the
system ROM can't be resolved — so CI / a fresh checkout stays green. A **skipped**
result there means "ROM/disk not present", not "boot broke".

### Why it needs `-c Release` and runs long

A cold DOS boot to the prompt is tens of millions of 6502 instructions (boot ROM →
boot0 → boot1 → RWTS → DOS → HELLO greeting). The test runs in 1M-instruction
batches up to a 60M cap, stopping as soon as the banner **and** the `]` prompt are on
screen. Debug is too slow to be pleasant; Release finishes in seconds.

---

## 4. MOS6502 state correctness (Tom Harte SingleStepTests)

`TomHarte_Opcode` runs the *SingleStepTests/65x02* corpus — one NUnit case per opcode
(256), ~10,000 random cases each (~2.56M total), comparing **final registers + RAM**.
This is the committed gate that proves the indexed-read fix (and everything else)
didn't break logical correctness.

```powershell
dotnet test RetroCore.CPU.MOS6502\tests\RetroCore.CPU.MOS6502.Tests.csproj `
  -c Debug --filter "FullyQualifiedName~TomHarte_Opcode"
```

### Test data (~1.1 GB, not committed)

`TestDataDownloader` fetches each opcode's JSON from
`https://github.com/SingleStepTests/65x02` on first use and keeps it. The files are
read from, in this order:

1. the folder `%RETROCORE_6502_TESTDATA%` (env var) names, if it is set,
2. `<data folder>\TestData\SingleStep6502` in the RetroCore data folder (the 65C02
   set is in `TestData\SingleStep65C02`). The data folder is the one the environment
   variable `RETROCORE_HOME` names, else your own RetroCore data folder.

The tests that read this data are marked `[Explicit]`: a plain `dotnet test` does not
run them and fetches nothing; ask for them by name, as above. A file that is not there
and cannot be fetched makes its case **fail** with a message that names the folder and
the file; it is not skipped. To point at an existing download:

```powershell
$env:RETROCORE_6502_TESTDATA = "D:\path\to\65x02\v1"
```

---

## 5. MOS6502 bus-cycle accuracy survey (informational)

`Survey_CycleAccuracy` is `[Explicit]` — it validates the **per-cycle bus trace**
(the Tom Harte `cycles` array: every `[address, value, read/write]`) and prints a
per-opcode map. It does **not** gate the build (the CPU is a logical model; 96/256
opcodes are fully bus-cycle-exact, 160 diverge by internal dummy cycles).

```powershell
dotnet test RetroCore.CPU.MOS6502\tests\RetroCore.CPU.MOS6502.Tests.csproj `
  -c Debug --filter "FullyQualifiedName~Survey_CycleAccuracy"
```

Read the output.

To validate cycles for a specific opcode programmatically, the runner exposes:
`SingleStepTestRunner.RunTestFile(path, maxTests, validateCycles: true)` — the
`TestResults6502.Cycle*` counters report cycle pass/fail separately from state.

---

## 6. Boot diagnostics (manual triage, `[Explicit]`)

`BootTraceTest` holds the instrumentation used to find the boot derail. These are
`[Explicit]` (skipped by default) and dump traces to the test output — run them
manually when a boot regresses:

| Test | What it shows |
|---|---|
| `Diag_BootDos33_DiskII` | Boots DOS, dumps the text screen, GCR self-check, card-delivery decode, PC histogram + card track range. |
| `Diag_BootDos33_Handoff` | Contiguous instruction trace of boot0's done-path; flags the instruction that flips the Language Card; slot-detection trace. |
| `Trace_AppleIIPlus_AppleRom` / `Trace_AppleIIe_*` | ROM boot traces for the bare machine (no disk). |

```powershell
dotnet test RetroCore.Machines.AppleII\tests\RetroCore.Machines.AppleII.Tests.csproj `
  -c Release --filter "FullyQualifiedName~Diag_BootDos33_DiskII" --logger "console;verbosity=detailed"
```

> `[Explicit]` tests only run when named by `--filter`; a normal `dotnet test`
> never executes them, so they don't slow the suite or fail CI.

---

## 7. What gates vs. what's informational

| Test | Gates the build? | Needs external files? |
|---|---|---|
| Apple II unit tests (§2) | **Yes** | No |
| `RealDisk_BootsDos33_ToGreetingBanner` (§3) | **Yes** (skips if files absent) | Yes — ROM + DOS disk |
| `TomHarte_Opcode` state (§4) | **Yes** (skips if corpus absent) | Yes — corpus (auto-download) |
| `Survey_CycleAccuracy` (§5) | No — `[Explicit]`, informational | corpus |
| `BootTraceTest` diagnostics (§6) | No — `[Explicit]` | DOS disk for the boot ones |

**Bottom line:** a plain `dotnet test` on both projects, with the ROM/disk + corpus
present, is the full regression. Without those external files the dependent tests
skip cleanly and the rest still gate.
