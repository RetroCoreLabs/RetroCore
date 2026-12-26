OWNER: this repo's LLM (Ronny decides the open points at the bottom)
STATUS: open — plan only, nothing copied yet

# ND-100 / ND-500 / NDBus: legacy `Emulated.*` -> NuGet port plan

**Next:** BLOCKED behind `RETROCORE-REBRAND-AND-LAYOUT-PLAN.md` (Ronny, 2026-09-09: "before we copy ANY code into the Nuget folders we need to plan the complete rebranding"). Decided 2026-09-09: the rebrand lands in a NEW repo (the empty `RetroCore` folder in the RetroCoreLabs workspace folder) with layout L2b. So this port copies FROM the legacy repo (this repository) INTO the new one. The wave-A manifest is `Migration\tools\retrocore\nd-port\manifest.json` in the RetroCoreLabs workspace folder (already on the new names and paths: `src\CPU\RetroCore.CPU.ND100`, `src\Buses\RetroCore.Buses.NDBus`, `src\Machines\NorskData\RetroCore.Machines.ND100`, `src\Chips\RetroCore.Chips.{Smc,Ncr,Amd}`). `port.py` is written next to it once the rebrand dry run is clean. Then: dry run into the scratch folder, read `port-report.md`, step 0 baseline. Every `RetroCoreLabs.*` name in the tables below reads as its `RetroCore.*` twin after the rebrand.

**Decided 2026-09-09 (Ronny):** COPY, not move. ND-100 first. `Buses.NDBus` is the home for the cards.
The source tree is being worked on right now (ND-5000 octobus), so the job is split in two waves:

- **Wave A — now:** ND-100 CPU, the bus cards that do NOT talk to the ND-500/ND-5000, the ND-100 machine without its ND-500/ND-5000 attach partials. Nothing in wave A touches a dirty file.
- **Wave B — later, when the octobus work lands:** the 500/5000 interfaces (`NDBusND500IF`, `NDBusOctobus`, `OctobusND5000Station*`, `AccpOctobusStation`, `Nd5000*`, `MpmBackedMicroMemory`, `MpmWindow`, `ND500ControlII`, `ND500InterfaceLink`, `Bdio*`, `Nucleus*`, `OctobusFabric`, `OctobusMultibyteCollector`, `OctobusScsiDiocStation`), the machine partials `ND100Machine.ND500.cs` / `.ND5000.cs` / `.ScsiDioc.cs`, the `ND500\Servicer\`, and everything ND-500.

Measured: the ND-100 CPU folder has ZERO code references to ND-500/5000 types (only a comment path and MON-table strings in `SintranLayer.cs`). `ND100Machine.cs` has ~10 lines (config keys, `Nd500Cpu`/`Nd5000Cpus` accessors) and `ND100Memory.cs` 2 — both are hand-seam files anyway. Wave A is cleanly separable.

Wave-A tests: 82 of the 121 legacy ND-100 test files have no ND-500/5000 reference; the 39 that do (all of `Emulated.Tests.ND100\ControllerOctobus\`, the ND-500/ND-5000 boot harnesses, the octobus bring-up fixtures) wait for wave B.

Written 2026-09-09. Every number below was measured on the tree that day
(`git log -1` = `5096cd98c`, branch `ethernet-ii-controller-fixes`). Nothing here is from memory.

The rule for this job, in Ronny's words: **as mechanical as possible, no LLM port of the code.**
A script moves the files and fixes the namespaces. Hands touch ONLY the seams where the old
framework (`Emulated.HW.Common.*`) and the new one (`RetroCore.*`) differ:
the CPU shell, the bus, the machine class, the host wiring. Instruction files, controller
files, MON-call files, ROM arrays: copied byte-for-byte, namespace line and `using` lines
changed, nothing else.

---

## 1. What is there today (measured)

### 1.1 Legacy source to port

| Folder | .cs files | lines | What it is |
|---|---:|---:|---|
| `Emulated.HW\ND\CPU\ND100\` | 50 | 24 658 | ND-100/110 CPU: instructions (17 files), MMS paging, PIC, registers, disassembler, OpCom (2570), ControlPanel, float math, 14 SINTRAN MON hook files |
| `Emulated.HW\ND\CPU\ND500\` (top) | 42 | 51 167 | Functional ND-500 CPU: fetch/execute, MMU, traps, loader, domains, `Instructionset.Init.cs` alone 26 635 |
| `Emulated.HW\ND\CPU\ND500\Servicer\` | 11 | 9 650 | ND-100 side servicer for ND-500 and ND-5000 (`Nd500MicrocodeServicer` 5183) |
| `Emulated.HW\ND\CPU\ND500\Sintran\` | 242 | 20 169 | SINTRAN MON-call emulation (one file per MON), file system, terminal state |
| `Emulated.HW\ND\CPU\ND500\Helpers\` + `Instructions\` | 17 + 1 | 2 316 | DOM/SEG file headers, one instruction-table file |
| `Emulated.HW\ND\CPU\NDBUS\` | 56 | 41 420 | 21 bus controllers (`NDBusDeviceBase` children), HDLC DMA, Ethernet II, Octobus, 3022 ND-500 interface, Xmsg |
| `Emulated.HW\ND\CPU\SharedMemory\` | 3 | 709 | Mailbox, ND100DMAInterface, NDSharedMemory |
| `Emulated.Machines\ND\ND100\` | 8 + 11 ROM | 5 195 + 35 xxx | `ND100Machine` (4 partials, 4 291), `ND100Memory` (913), ROMChips byte arrays (PROG_ped 16 439, SintranIIIBootDisk1 9 890, ...) |
| `Emulated.Machines\ND\ND500\` | 13 | 2 964 | `ND500Machine` + the shell/telnet front (Shell\) |
| `Emulated.Machines\ND\ETHII\` | 2 | 253 | 68000 test rig for the ENCOS firmware |
| `Emulated.Machines\ND\NDSCSI\` | 3 | 485 | Z80 rig for the 3201 SCSI controller ROM |
| `Emulated.Machines\ND\TDV2215\` | 6 | 5 780 | **already ported** -> `Machines.TDV2215` (boots, 89 tests). SKIP. |

Non-code that must travel with the code: `ND500\spec\` (67 files), `ND500\docs\`, `ND500\Instructions\*.md` (26), `NDBUS\docs\`, `ND100\Documentation\`. The `.claude\` folders and `.VSCodeCounter\` do not travel.

### 1.2 Legacy tests that are the regression net

| Project / folder | files | lines | Covers |
|---|---:|---:|---|
| `Emulated.Tests\ND100\` | 48 | 40 370 | CPU, boot harnesses (`Nd110CxSintranBootHarnessTests`, `Nd100SintranNd500BootHarnessTests`, `Nd100SintranNd5000OctobusBootHarnessTests`, `Nd100PagingTpeBootHarnessTests`, EthernetII harnesses, TPE) |
| `Emulated.Tests\ND110\` | 5 | 8 746 | instruction verify harness, microcode generator |
| `Emulated.Tests\NDBusDevices\` | 13 | 8 033 | controller tests |
| `Emulated.Tests.ND100\` (own project) | 48 | 16 266 | one folder per controller, HDLC, Octobus, mocks |
| `Emulated.Tests.ND500\` (own project) | 201 | 94 546 | ND-500 instruction corpus, JSON conformance, generators |
| `Emulated.Tests\Ethernet\`, `NDFS\` | 7 | 2 092 | |
| `Emulated.Assembler.ND500\` | 15 | 5 020 | assembler the ND-500 tests need (depends only on `Emulated.Lib`) |

Baseline pass counts are NOT known yet. Step 0 measures them.

### 1.3 What already exists on the NuGet side (do not re-create)

| Package | State |
|---|---|
| `CPU.ND100` | folder with `TODO.md` only, 0 code |
| `Machines.ND100`, `Machines.ND500` | folder with `TODO.md` only, 0 code |
| `CPU.ND500` | does not exist (PORT-STATUS links to it) |
| `CPU.ND5000` | 169 files, 52 380 lines, microword CPU, done and live. Its **tests** reference `Emulated.HW.csproj` (28 test files use `Emulated.HW.ND.*`). Its `src` does not (comments only). |
| `CPU.ND500UC` | 92 files, 41 652 lines, ND-500 microword CPU |
| `CPU.ND500.Common` | 3 files, `Nd500Mmu`, `IPhysicalMemory` |
| `Machines.Accp` | 37 files, ACCP 68000 firmware machine; depends on `Chips.NorskData` |
| `Chips.NorskData` | OBCON only (4 files) |
| `Machines.TDV2215` | ported, boots |
| `Abstractions` | already has `IIODevice16` (IOX-style: `ReadPort16/WritePort16/Clock/InterruptBits/IdentCode/Identify`), `ISystemBus.AttachIODevice16`, `IAddressTranslator` with the `TranslateAtContext(..., contextOverride)` verb written for ND-100 PIL, `InterruptInfo`, `DataSize`, `Endian`, `ReadFlags`, `MemoryAccessType` |
| `SystemBus` | `IOPortMapper16` + `AttachIODevice16` (the ND-100 IOX path exists), `MemoryBuilder.Space(id, name)`, `RAM`, `ROM`, `MemoryBase` |
| `Machines.Base` | `DeviceControllerBase` with the same callback names the legacy one has (minus `BlockReadIntoCallback`) |
| `Chips.Amd` | its own `Am7990Lance` (different code from the legacy `Am2990Lance.cs`) |
| `Chips.Ncr` | NCR5380 only. Legacy ND SCSI controller uses **NCR5386**. |
| no `Chips.Smc` | legacy HDLC uses **COM5025** (6 files, 3 439 lines) |
| `Transports.Tcp`, `Transports.Modem`, `Network`, `Network.Pcap` | replacements for legacy `Common.Telnet` / `Common.Network` |

### 1.4 Who uses the legacy ND code today (must not break, or must be repointed)

Outside the ND folders and the ND test projects:

| Consumer | files | uses |
|---|---:|---|
| `Nuget\...CPU.ND5000\tests` | 28 | `CpuND500`, `Nd500MicrocodeServicer`, octobus harness (references `Emulated.HW.csproj`) |
| `Emulated.UI.Avalon` (legacy UI) | 11 | `CpuND100` (48 refs), `CpuND500` (59), `ND100Machine`, `ND500Machine`, `NDBusND500IF`, `NDBusEthernetII` |
| `Emulated.Debugger` | 12 | `CpuND100`, DAP, GRPC ND110 |
| `Emulated.Tests.UI.Avalon` | 10 | |
| `Nuget\...CPU.ND500UC\tests` | 2 | |
| `Emulated.HW\Common\Telnet`, `Common\SCSI`, `Memory`, `MOS\CPU\MOS6502`, `Emulated.Machines\Sun\Sun2`, `DebuggerVisualTest` | 1 each | stray references |

Nine stale agent worktrees under `.claude\worktrees\` hold full copies of the ND tree. `scripts\clean-session-leftovers.ps1` prunes them. Run it in step 0 so greps stop lying.

### 1.5 Uncommitted work in the source tree right now

```
 M Emulated.HW/ND/CPU/ND500/Servicer/Nd500CpuProcessBridge.cs     (+34)
 M Emulated.HW/ND/CPU/ND500/Servicer/Nd500MicrocodeServicer.cs    (+27 -2)
 M Emulated.Tests/ND100/Nd100SintranNd5000OctobusBootHarnessTests.cs (+26 -2)
```

83 lines, ND-5000 octobus work. Not this session's. Ronny says whether it is committed as-is,
or who owns it (decision 2 in section 12). The copy script refuses to run while the source
folders have uncommitted changes — the copied tree must be traceable to one commit hash.

---

## 2. Target package map

Naming: package ids stay `RetroCore.*` because that is what every other
package in `Nuget\` uses today; the `RetroCore.*` rename is a separate, planned migration
(NAMING.md) and this job must not mix the two.

| New / extended package | Gets | Depends on |
|---|---|---|
| `Common` (extend) | `FPP.cs`, `FPPType`, `Parity.cs`, `DateHelper.cs`, `Parsing.cs` from `Emulated.Lib` (the ND code uses them 25 + 46 + 4 + 3 times; `Logger`/`Numeric` already exist there) | — |
| `Chips.Smc` (new) | `Emulated.HW\SMC\COM\COM5025\*` (6 files) verbatim | Chips.Base |
| `Chips.Ncr` (extend) | `Emulated.HW\NCR\SCSI\NCR5386\*` (5 files) verbatim | Buses.SCSI |
| `Chips.Amd` (extend) | legacy `Am2990Lance.cs` + `Enums.cs` verbatim, **class renamed** `Am7990LanceNd` because `Chips.Amd.Am7990Lance` already exists and is different code (see 12.4 assumption) | Chips.Base |
| `CPU.ND100` (fill) | `ND100\*.cs` except OpCom, ControlPanel, `Sintran\` | CPU.Base, Abstractions, Common, SystemBus (translator page walks) |
| `CPU.ND500` (new) | `ND500\` top level, `Helpers\`, `Instructions\*.cs`, `Servicer\` | CPU.Base, CPU.ND500.Common, CPU.ND5000, CPU.ND500UC (the two adapters), Common |
| `Buses.NDBus` (new) | `NDBUS\**` (56 files) + `SharedMemory\` (3) | Chips.Smc, Chips.Ncr, Chips.Amd, Buses.SCSI, Devices.SCSI, Machines.Base (`DeviceControllerBase`), Machines.Accp (`AccpOctobusStation`), CPU.ND5000, CPU.ND500 (servicer), Network, Network.Pcap, Transports.Tcp |
| `Machines.ND100` (fill) | `ND100Machine*.cs`, `ND100Memory.cs` (rewritten as builder code), `ROMChips\*`, `OpCom.cs`, `ControlPanel.cs`, `ND100\Sintran\*` (MON hooks) | CPU.ND100, Buses.NDBus, Machines.Base, SystemBus, Debugger.Abstractions |
| `Machines.ND500` (fill) | `ND500\Sintran\**` (242 files), `ND500Machine.cs`, `Shell\*` | CPU.ND500, Machines.Base, Transports.Tcp |
| `Tools\Nd500Assembler` (new, not packed) | `Emulated.Assembler.ND500\*` | Common |

Why `Buses.NDBus` and not `Chips.NorskData`: `NDBusOctobus` needs `Machines.Accp`, and `Machines.Accp` already depends on `Chips.NorskData`. Putting the cards in `Chips.NorskData` makes a cycle. `Buses.*` is an existing category (ATA, Econet, IEC, SCSI) and the ND bus cards are bus devices, not silicon. (Decision 3.)

Not ported, decision needed (12.4): `ETHII\NDEthernetMachine` (68000 ENCOS rig) and `NDSCSI\ND3201Machine` (Z80 rig). Both are development jigs, both pull legacy CPU classes (`Emulated.HW.Motorola.CPU.MC68K`, `Emulated.HW.Zilog.CPU.Z80`). Recommendation: leave them in legacy for now.

---

## 3. What the script does, and what hands do

### 3.1 Mechanical (script, byte-for-byte except the lines named)

For every file in the manifest:

1. copy source -> destination path;
2. rewrite the `namespace` line from the per-folder map (e.g. `Emulated.HW.ND.CPU.NDBUS.HDLC` -> `RetroCore.Buses.NDBus.HDLC`);
3. rewrite `using` lines from the map below (unknown `Emulated.*` usings are left in place AND reported, never guessed);
4. delete `using` lines that are on the junk list (verified unused imports in the legacy files: `Emulated.HW.MOS.CIAv2`, `Emulated.HW.DEC.CPU.PDP11`, `Emulated.HW.IEC`, `Emulated.HW.Intel.PIT` in ND100 instruction files, `NATS.Client.JetStream`, `Microsoft.VisualBasic`, `System.ComponentModel.Design`, `static System.Net.Mime.MediaTypeNames`) — the compiler proves they were unused: if a build breaks on a removed one, the list is wrong, not the file;
5. leave every comment, every blank line, every `#region`, every line ending as it was.

`using` map (old -> new):

| old | new |
|---|---|
| `Emulated.Lib` | `RetroCore.Common` |
| `Emulated.HW.Common.CPU` | `RetroCore.CPU.Base` + `RetroCore.Abstractions` + `...Abstractions.Cpu` (same type names on the new side: `RegistersBase`, `InstructionBase`, `FetchedInstructionBase`, `DisassemblerBase`, `IrqType`, `StopMode`, `BlockingState`, `BreakPoint`, `BreakpointType`, `ExecutionTrace`, `RegisterAttribute`, `RegisterGroup`) |
| `Emulated.HW.Common.Chips` | `RetroCore.Abstractions.Chips` (`IChip`, `IIODevice16`, `IMemoryDevice`) + `RetroCore.SystemBus` |
| `Emulated.HW.Common.Memory` | `RetroCore.Abstractions.Memory` (`Endian`, `DataSize`, `ReadFlags`, `MemoryAccessType`) |
| `Emulated.HW.Memory` | `RetroCore.SystemBus.Memory` (`RAM`, `ROM`, `MemoryBase`) + `RetroCore.Abstractions.Chips` (`InterruptInfo`) |
| `Emulated.HW.Common.Machine` | `RetroCore.Machines.Base` + `.Storage` (`DeviceControllerBase`) |
| `Emulated.HW.Common.SCSI` | `RetroCore.Buses.SCSI` + `Devices.SCSI` (same class names) |
| `Emulated.HW.SMC.COM.COM5025` | `RetroCore.Chips.Smc` |
| `Emulated.HW.NCR.SCSI.NCR5386` | `RetroCore.Chips.Ncr` |
| `Emulated.HW.AMD.LANCE.Am7990` | `RetroCore.Chips.Amd` |
| `Emulated.HW.Motorola.MFP.MC68901` / `.ACIA.MC6850` | `RetroCore.Chips.Motorola` |
| `Emulated.HW.Common.Network` | `RetroCore.Network` + `Abstractions.Network` (`IEthernetBackend`) — `NetworkServer`, `HDLCFrame` have no new-side twin: copied into `Buses.NDBus\Network\` verbatim |
| `Emulated.HW.Common.Telnet` | `RetroCore.Transports.Tcp` / `.Modem` — `ConnectionManager` (30 refs, ND100Machine terminals) has no twin: **hand seam** (section 3.2, machine) |
| `Emulated.HW.Common.Configuration` | copied verbatim into `Machines.ND100\Configuration\` (`IDeviceConfigurable`, `LegacyEnvFallback`, 235 lines) — then the machine exposes them as `[MachineOption]`s |
| `Emulated.HW.Common.Display.Terminals` | none — `TerminalType`, `SerialDataOutput` are the legacy terminal renderer: hand seam, replaced by `IConsoleHost` |
| `Emulated.DAP` | none — hand seam, `AttachDebugger` |
| `Emulated.HW.ND.CPU.*`, `Emulated.Machines.ND.*` | the new namespaces from the manifest |

Everything the script could not map ends up in `port-report.md`: file, line, the `using` or the type. That report IS the hand-work list; nothing else is hand work.

### 3.2 Hand seams (the only places code changes)

**CPU shell (`CPU.ND100`, later `CPU.ND500`)** — legacy `CpuND100 : Emulated.HW.Common.CPU.CpuBase` with `base(new Registers(...), systemBus)`, `ExecuteOneClockCycleImpl`, `SetIrqFlag`, `OnClockOut`, `Disassemble`, `DumpOpCodes`. New `CpuBase(bus)` has `Reset()`, `AccountInstruction`, `RaiseInterrupt(IrqType)`, `DebuggerDisassembler`, non-virtual `ExecuteOne` on the concrete class. Files touched: `CpuND100.cs` (constructor, run entry, interrupt entry), `Registers.cs` (already `RegistersBase` with `[Register]`; check attribute names), `DisAssembler.cs` (base type same name), `CpuND100.Trace.cs`. The 17 instruction files: untouched.

**MMS -> `IAddressTranslator`** — `CpuND100.MMS.cs` (1 198 lines, PT/APT per PIL) becomes `Nd100Mmu : IAddressTranslator` in `CPU.ND100`, with `TranslateAtContext(va, kind, 0, pil, ...)` as the real body and `Translate` calling it with the current PIL (the `retrocore-cpu-mmu` skill already sketches exactly this). Page walks read `PhysicalBus.ReadPhysical16`. Memory spaces declared `Space((int)Nd100Space.Inst,"INST")` / `Data,"DATA"` so `chip.list` and DAP show them. The paging code itself moves verbatim; what changes is the method signatures it sits behind.

**Bus** — `ND100Memory : MachineMemory, ISystemBus` (Pattern B, 913 lines) is deleted, not ported. Its content becomes `MachineBuilder` calls in the machine: RAM (`.Ram`), the IOX device attach (`bus.AttachIODevice16` for each `NDBusDeviceBase`), MPM window, the endian setting (`ND-100 is big endian`). Whatever routing logic in `ND100Memory` is not expressible by the builder goes into an `IMemoryDevice` chip in `Machines.ND100`, never into a bus subclass.

**Controller base** — `NDBusDeviceBase : DeviceControllerBase, IIODevice16` re-bases on the NuGet `DeviceControllerBase` + NuGet `IIODevice16`. Callback names match (`BlockReadCallback`, `BlockWriteCallback`, `DeviceInfoCallback`, `IsMountedCallback`, `CharacterRead/WriteCallback`); `BlockReadIntoCallback` is missing on the new side — add it to `Machines.Base` (extend the base, do not fork). The 21 controllers: untouched.

**Machine (`Machines.ND100`)** — `ND100Machine : MachineWithConfig` (legacy `MachineBase`, 2 500 lines) -> `MachineBase(bus, cpu)`. Measured usage of legacy base members in `ND100Machine*.cs`: `cpu` 51, `ConnectionManager` 22, `systemBus` 16, `StorageManager` 11, `HasController` 11, `AddController` 10, `SerialDataOutput` 10, `Environment` 8, `ApplyCpuConfig`/`SetCpuConfigValue` 6, `MachineHardwareDevice`/`LastAttachError`/`WindowTitle`/`IdentCode` 4 each, the rest 1–3. Mapping:
 - run loop: `Run(maxInstructions)` + per-instruction `Clock()` over a cached `IIODevice16[]` + one `ExternalInterruptUpdate` (the pattern the machine-integration skill §5.1/5.2 lifted FROM this machine); `ClockSpeed = 0` because the RTC paces real time;
 - terminals: `ConnectionManager`/telnet -> `IConsoleHost` with one `IMachineConsole` per `NDBusTerminal` (`HistoryBufferedConsole` wrapper); TCP/telnet reach via `Transports.Tcp` the same way TDV2215 does it;
 - storage: `AddController`/`AttachDeviceFile` -> `Storage.RegisterSlot` per controller (`floppy0`, `smd0`, `hawk0`, `winch0`, `scsi0`, `tape0`, `ptr`, `ptp`, `lp`);
 - ROMs: `ROMChips\*` embedded arrays stay embedded; `[MachineRom(..., Required = false)]` slots via `RomManager` so a real dump can override (pattern from Tiki100/Dragon);
 - config: `CpuType`/`MMSType`/`FPPType`/memory size/`configID` -> `[MachineOption]` + `IConfigurableMachine.ConfigureFromArgs`. **Every option = CLI flag + ini key + `--help` line, same commit** (project rule);
 - DAP: `ND100Machine.Dap.cs` (438 lines, `Emulated.DAP`) -> `AttachDebugger` override + `Nd100WatchpointManager` (PIL filter) + `ResolveDapSpace`/`SupportsPil` (the `retrocore-debugger-spaces` skill has the code shape);
 - ACCP/ND-5000/ND-500 attach partials (`.ND5000.cs`, `.ND500.cs`, `.ScsiDioc.cs`) move verbatim; they already talk to NuGet `AccpMachine`;
 - `[Machine(Id="nd100", ...)]`, parameterless ctor, `Reset()` last line of the ctor.

**Hosts** — `<ProjectReference>` to `Machines.ND100` (and `Machines.ND500`) in `src\Apps\RetroCore.Cli\RetroCore.Cli.csproj` and `src\Apps\RetroCore.Desktop\RetroCore.Desktop.csproj`. Both hosts discover by reflection; no other registration. The Avalonia host shows a console-only machine through the fallback console renderer (`IConsoleHost`, no `IGraphicsMachine`) — same as ACCP and CP/M today.

**ND-500 functional CPU (`CPU.ND500`)** — same shell seam as ND-100 (`CpuND500 : CpuBase` legacy). Its MMU (`CpuND500.MMU.cs` 2 616) has a NuGet twin already in `CPU.ND500.Common.Nd500Mmu` — the port keeps the legacy one verbatim first (mechanical rule), and a later, separate task reconciles the two. `SimulatedND500`, the two adapters (`CpuND5000Adapter`, `CpuND500UCAdapter`) copy as-is.

### 3.3 Tests

Test files copy with the same script into each package's `tests\` folder, namespace-rewritten, `[TestFixture]` untouched. Legacy tests that construct `ND100Machine(MachineEnvironment, configId)` break at the machine seam; those get a `TestMachine` helper per package (the TDV2215 package has one: `tests\TestMachine.cs`) — the assertions are not changed (rule: a failing test means the code is wrong).

`Emulated.Tests.ND500` (94 546 lines) + `Emulated.Assembler.ND500` move as `CPU.ND500\tests` + `Tools\Nd500Assembler`. The JSON corpus files they read: locate in step 5, copy with the tests.

---

## 4. The scripts

All under `src\eng\scripts\nd-port\`. Python 3.11.2 is on the box (verified `python --version`); PowerShell 7.6.5 for the build/test wrappers.

| Script | Does |
|---|---|
| `manifest.json` | the whole plan as data: `[{ "src": "Emulated.HW/ND/CPU/NDBUS/HDLC", "dst": "Nuget/RetroCore.Buses.NDBus/src/HDLC", "ns": "RetroCore.Buses.NDBus.HDLC", "include": ["*.cs"], "exclude": [] }, ...]`, plus `using_map`, `junk_usings`, `class_renames` (only `Am7990Lance` -> `Am7990LanceNd`) |
| `port.py copy [--dry-run] [--only <package>]` | refuses if `git status --porcelain` on any `src` folder is non-empty; copies per manifest; rewrites namespace/using lines; records source commit hash + per-file sha256 of the ORIGINAL into `port-manifest.lock.json`; writes `port-report.md` (files, lines, unmapped usings per file, junk usings removed per file) |
| `port.py verify` | for every copied file: strip the rewritten lines from both sides and byte-compare the rest -> proves "mechanical". Fails on any other difference. This is the gate that keeps hands honest. |
| `port.py scan` | greps the destination for leftover `Emulated\.` and `EmulatedMachines\.` and lists them — the hand-seam worklist |
| `scaffold.py <package>` | copies `src\eng\_template`, renames TEMPLATE, writes the `<ProjectReference>` list from the manifest's `deps`, adds `<AllowUnsafeBlocks>` where the manifest says so |
| `build-and-count.ps1 <package>` | `dotnet build -nodeReuse:false`, prints error count grouped by error code and file; then `dotnet test -nodeReuse:false` with pass/fail/skip numbers; lists leftover `dotnet.exe`/`testhost.exe`/`MSBuild.exe`/`VBCSCompiler.exe` PIDs it started and kills THOSE by PID |

Test run of the scripts (before any real copy): `port.py copy --dry-run --only CPU.ND100` into the scratch folder, `verify`, `scan`, then `scaffold.py` + `build-and-count.ps1` on the scratch copy. Only when the dry run compiles as far as expected (errors only at the named seams) does the real copy run.

---

## 5. Order of work, with the gate for each step

Each step ends with: `pwsh src\eng\scripts\sync-port-status.ps1` (check, then `-Sync`), the package `TODO.md` status fence updated, one commit. Next step does not start before the gate is green and read.

| # | Step | Gate (what must be true, measured) |
|---|---|---|
| 0 | Decisions answered. Commit or hand off the 3 dirty files. `scripts\clean-session-leftovers.ps1`. Build legacy solution; run `Emulated.Tests` ND100/ND110/NDBusDevices, `Emulated.Tests.ND100`, `Emulated.Tests.ND500` and WRITE DOWN pass/fail/skip counts in this doc. Those are the oracle. | numbers in section 6 |
| 1 | Scripts written; dry run on `CPU.ND100`; `verify` passes on the dry run. | `verify` exit 0; `scan` list matches the seam list in 3.2 and nothing else |
| 2 | `Common` extension (FPP/Parity/DateHelper/Parsing), `Chips.Smc`, `Chips.Ncr` NCR5386, `Chips.Amd` LANCE copy. | each builds 0 warnings; legacy chip tests (NDBusDevices HDLC, SCSI) copied and green |
| 3 | `CPU.ND100`: copy + CPU shell + `Nd100Mmu`. Tests: `Emulated.Tests\ND100` CPU-only fixtures + `ND110\Nd110InstructionVerifyHarnessTests`. | same pass count as baseline for those fixtures; perf gate `> 1M instr/s` (`PerfHarness.RunAndRecord`, `perf-history.jsonl` committed) |
| 4 | `Buses.NDBus`: copy + `NDBusDeviceBase` re-base + `BlockReadIntoCallback` added to `Machines.Base`. Tests: `Emulated.Tests.ND100` + `NDBusDevices`. | baseline pass count |
| 5 | `Machines.ND100`: machine seam, hosts, options (CLI+ini+help), DAP, storage slots, ROM slots. Tests: boot harnesses. | `Nd110CxSintranBootHarnessTests` reaches the SINTRAN `@` prompt on the NuGet machine; `machine.start nd100` in retrocore-cli shows the OPCOM/console; same in the Avalonia host; `chip.list` shows INST/DATA spaces |
| 6 | `CPU.ND500` + `Tools\Nd500Assembler` + `Emulated.Tests.ND500`. | corpus/JSON conformance tests: baseline pass count |
| 7 | `Machines.ND500` (Sintran emulation + shell) + the ND-100 side attach (`NDBusND500IF`, octobus, ACCP). Tests: `Nd100SintranNd500BootHarnessTests`, `Nd100SintranNd5000OctobusBootHarnessTests`. | those harnesses green on NuGet machines |
| 8 | Repoint `CPU.ND5000\tests` and `CPU.ND500UC\tests` from `Emulated.HW.csproj` to the new packages. | their suites at baseline |
| 9 | Legacy retirement — ONLY if decision 1 says "move": delete `Emulated.HW\ND`, `Emulated.Machines\ND` (minus nothing), repoint `Emulated.UI.Avalon` / `Emulated.Debugger` or accept they lose ND. | separate commit, separate approval |

Steps 2, 3 and 6 are independent of each other and can run in parallel sessions IF each session announces its build (several sessions share this tree; build collisions look like random crashes — `retrocore-csharp` §33).

---

## 6. Baseline numbers (filled in at step 0)

| Suite | pass | fail | skip | wall time | measured |
|---|---:|---:|---:|---|---|
| `Emulated.Tests` filter ND100 | | | | | |
| `Emulated.Tests` filter ND110 | | | | | |
| `Emulated.Tests` filter NDBusDevices | | | | | |
| `Emulated.Tests.ND100` | | | | | |
| `Emulated.Tests.ND500` | | | | | |
| `CPU.ND5000.Tests` | | | | | |

---

## 7. Rules that bind this job (from CLAUDE.md, memory and the skills)

- Copy verbatim. No improvements, no renames, no "while I'm here". Comments stay. (`feedback_port_verbatim_no_improvements`)
- Never subclass `ISystemBus`; always `MachineBuilder`; MMU is an `IAddressTranslator`, never a bus.
- Never hand-tick a chip the scheduler owns. The ND-100 per-instruction `Clock()` over `IIODevice16[]` is the documented exception for IOX devices; RTC/timer devices may move to the scheduler later, not now.
- **Leave ACCP alone** — `Machines.Accp` is not migrated to the scheduler and not touched.
- `CPU.ND5000` src is not touched. Its tests are repointed in step 8, nothing else.
- No `<NoWarn>`, no `#pragma warning disable`. `TreatWarningsAsErrors` stays on; missing XML docs on public members are written (the `csharp-xml-comments` rules), not silenced — expect this to be the biggest line-count of hand work in step 4/5 because the legacy public surface is large. Where a member can be `internal`, make it internal instead of documenting it.
- Every runtime option: CLI flag + ini key + `--help` line, same commit.
- `-nodeReuse:false` on every build/test. Kill only PIDs the script recorded.
- Never mark a package "Done" in PORT-STATUS without a boot anchor a test locks in.
- Never write `RetroCoreLabs` into NEW prose/docs/URLs — but package ids in `Nuget\` are the existing `RetroCore.*` and stay that way until NAMING.md's migration runs.
- Tests are never edited to pass. A test that cannot be built on the new machine class gets a `TestMachine` helper; its asserts stay.

---

## 8. Risks seen while surveying

| Risk | Where | Handling |
|---|---|---|
| Public-surface XML docs. The legacy tree compiled without `GenerateDocumentationFile`; the NuGet tree fails the build on every undocumented public member. 220k lines of ND code have thousands. | every package | `scan` will count `public` members without `///`. Reduce accessibility to `internal` where nothing outside the package uses it (measured by `InternalsVisibleTo` to the test project), document the rest. Budget this as real work, not cleanup. |
| `Am7990Lance` name clash (NuGet has its own, different). | Chips.Amd | copy legacy as `Am7990LanceNd` (script `class_renames`). Reconcile later, separately. |
| `NDBusEthernetII.cs` uses legacy `Emulated.HW.Motorola.CPU.MC68K` (runs the ENCOS firmware on a legacy 68k). | Buses.NDBus | hand seam: NuGet `CPU.MC68K` `MC68KCpu`. Not mechanical; sized in step 4 from the `scan` output. |
| `CpuND500.MMU.cs` (legacy) and `CPU.ND500.Common.Nd500Mmu` (NuGet) are two page walkers. The memory `retrocore-cpu-mmu` warns the L1/L2 split bit cost months. | CPU.ND500 | copy legacy verbatim; do not touch either until the corpus is green on the copy. |
| Stale worktrees make every grep 10x noisier and could be built by mistake. | repo | clean-session script at step 0. |
| Legacy `ConnectionManager` telnet terminals (30 refs) have no NuGet twin. | Machines.ND100 | `IConsoleHost` + `Transports.Tcp` (TDV2215 already did this for its host line). |
| `SintranIIIBootDisk1.cs` is a 9 890-line embedded disk image, `PROG_ped.cs` 16 439. Fine for git, but `dotnet format` on the package must be run file-by-file (it has stripped banner comments before — memory `dotnet_format_strips_banner_comments`). | Machines.ND100 | format only touched files, diff before staging. |
| Another session is mid-work on `Nd500MicrocodeServicer` (dirty file). Copying under it = two truths. | step 0 | script refuses on dirty source; decision 2. |

---

## 9. Docs that move / are written

- This plan: `src\docs\ND-LEGACY-TO-NUGET-PORT-PLAN.md` (keeps outstanding work only; finished steps are deleted from section 5 as they land).
- `src\CPU\RetroCore.CPU.ND100\TODO.md`, `Machines.ND100\TODO.md`, `Machines.ND500\TODO.md` status fences: rewritten from "deferred — briefing not yet written" to the real phase at each step.
- `src\PORT-STATUS.md`: rows 76/77 via `sync-port-status.ps1`; the ND-500 row's link `CPU.ND500/` becomes real.
- Legacy `ND500\spec\`, `ND500\docs\`, `NDBUS\docs\`, `ND100\Documentation\` -> `<package>\docs\` (copied by the script, listed in the manifest).

---

## 10. What "done" means for this job

`machine.start nd100` in retrocore-cli and in the Avalonia host boots SINTRAN III from the embedded boot disk to the `@` prompt, OPCOM works on the console, the same harness tests that are green on the legacy machine are green on the NuGet machine with the same counts, `PORT-STATUS.md` says so with the test that proves it, and `port.py verify` still passes (every copied file is provably the legacy file plus namespace lines).

---

## 11. Not in this job

- Renaming `RetroCoreLabs.*` to `RetroCore.*` (NAMING.md migration).
- Moving IOX devices onto the `DeviceScheduler`.
- Reconciling the two LANCE and the two ND-500 MMU implementations.
- ND-5000 microword work of any kind.
- The ENCOS 68000 rig and the 3201 Z80 rig (decision 4).

---

## 12. Open decisions (asked in the session, recorded here when answered)

1. **Copy or move?** Copy = legacy keeps compiling (`Emulated.UI.Avalon`, `Emulated.Debugger`, `CPU.ND5000` tests keep working), delete later in its own commit. Move = one big cut, those consumers break the same day. Recommended: copy.
2. **The 3 dirty files** (`Nd500CpuProcessBridge.cs`, `Nd500MicrocodeServicer.cs`, octobus harness test): commit as-is before the copy, or wait for whoever is editing them?
3. **Home for the 56 NDBUS files:** new `Buses.NDBus` (recommended, no dependency cycle) or `Chips.NorskData` (cycle with `Machines.Accp`, would need the Octobus/ACCP files split out).
4. **ND-500 in scope now?** Steps 6–7 (functional ND-500 CPU + 242 MON files + shell + attach) or ND-100 only first (steps 0–5, 8). Recommended: ND-100 first, ND-500 as the very next job with the same scripts.

Assumption stated, not asked: legacy `COM5025`, `NCR5386`, `Am2990Lance` are copied verbatim (renamed only where a name clashes) rather than replaced by the NuGet chips of the same family — mechanical rule wins, alignment is a later job.
