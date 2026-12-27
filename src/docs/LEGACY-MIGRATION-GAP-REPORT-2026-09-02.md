# Legacy -> NuGet migration gap report (2026-09-02)

What in the old `Emulated.*` tree has NO counterpart under `Nuget\` yet.

**How this was made.** I listed every `.cs` file under `Emulated.Machines`, `Emulated.HW`,
`Emulated.Utilities`, `Emulated.Drives`, `Emulated.Romulus`, `Emulated.Assembler*`,
`Emulated.Debugger`, `Emulated.DAP`, `Emulated.Lib` and `Emulated.UI.Avalon`, took the legacy
`RetroMachine` enum (43 ids) from `Emulated.Machines\MachineFactory.cs`, and searched the
whole `Nuget\` tree for each class, folder and machine name. "Not migrated" below means
zero hits in any `Nuget\**\*.cs` outside `bin\`/`obj\`. I did NOT compare behaviour or
feature depth inside packages that do exist; that is a separate job.

Hosts checked: `RetroCore.Desktop` (Avalonia) and `RetroCore.Cli` reference
the same 23 machine packages (Accp, AppleI, AppleII, AtariST, BBCMicro, C128, C64, CPM80,
Coco, CommodoreLCD, CpmZ80, Dragon, Generic8080, Generic8086, M68000 [UI only], MacClassic,
MacIIci, PCAT, Sun2, Sun3, Sun4c, Sun4m, Tiki100, ZXSpectrum).

---

## 1. Machines with no NuGet code at all

| Legacy machine (file) | CPU it uses | NuGet folder state | Notes |
|---|---|---|---|
| ND-100 (`ND\ND100\ND100Machine*.cs`, `ND100Memory.cs`) | CpuND100 | `Machines.ND100\` = TODO.md only. `CPU.ND100\` = TODO.md only | Known. Legacy body: 36 CPU files + 14 SINTRAN files + 40 NDBUS files + SharedMemory (3). |
| ND-500 (`ND\ND500\ND500Machine.cs` + `Shell\` 12 files) | CpuND500 | `Machines.ND500\` = TODO.md only. There is NO `CPU.ND500` folder; only `CPU.ND500.Common` (MMU, 3 files), `CPU.Microcode.ND500UC` and `CPU.Microcode.ND5000UC` | Known. Legacy body: 42 CPU files + ~254 instruction files + 242 SINTRAN files + 10 Servicer files. Also `Emulated.Tests.ND500` (201 files) and `Emulated.Tests.ND100` (48 files). |
| ND Ethernet II test machine (`ND\ETHII\NDEthernetMachine.cs`) | Cpu68KM (legacy only) | nothing | Part of the ND ETH work. `Cpu68KM` (8 files, `Motorola\CPU\MC68KM`) is used only here and by `NDBusEthernetII.cs`. |
| ND-3201 SCSI DIOC machine (`ND\NDSCSI\ND3201Machine.cs`) | CpuZ80 | nothing | ND. |
| PDP-11 (`Digital\PDP11\PDP11Machine.cs`) | CPUPDP11 | `Machines.PDP11\` and `CPU.PDP11\` = TODO.md only | Known. Legacy body: 24 CPU files + 17 UniBus devices (DEUNA, DL11, DUP11, DZ11, KW11L/P, LP11, PC11, RK11, RL11, RP11, TM11, TU58, VG11, VT11, CpuMem). Zero UniBus hits in NuGet. |
| VT100 (`Digital\VT100\VT100Machine.cs`) | Cpu8080 | nothing (no folder, no TODO) | Not in PORT-STATUS.md at all. |
| TDV-2200 (`ND\TDV2000\TDV2200Machine.cs` + keyboard, display memory, 2 ROMs) | Cpu8080 in 8085 mode + TI9927 + 2x MC6850 + Z80SIO2 + I8253 | `Machines.TDV2000\` = TODO.md only | TODO fence says "CPU TBD (Z80 or 8086?)". That is wrong: the legacy machine is an 8085. `CPU.Intel8080` mentions 8085 in 3 files (depth not checked). TI9927 has no NuGet twin (see section 4). `Chips.Terminal` already has `FontTDV2200.cs`. |
| Terminal emulator machine (`Terminals\TerminalEmuMachine.cs`) | Cpu6809 + terminal display + telnet | nothing | Not in the legacy factory enum either; not in PORT-STATUS.md. |
| VIC-20 (`Commodore\VIC20\Vic20Machine.cs` + 3 ROM chips) | 6502 | `Machines.Vic20\` = TODO.md only | TODO fence says blocked because "MOS6561 is a stub in legacy". That blocker looks stale: `Chips.MOS\src\Video\VICI\` has MOS6560 + MOS6561 (888 lines, no NotImplementedException). |
| RISC-V reference machine (`RiscV\RV32I\MachineRiscV.cs`) | RV32I | `Machines.RV32I\` = TODO.md only | TODO fence says "BLOCKED on CPU.RV32I landing first". That is stale: `CPU.RV32I` has 31 source files, 16 test files and a perf history (last run 2026-06-24). |

## 2. Machines that exist in NuGet but are missing a legacy variant

| Legacy variant | NuGet state |
|---|---|
| Macintosh SE/30 (`RetroMachine.MacSE30`) | `Machines.MacClassic` has mac128, mac512, macplus, macse. No SE/30 class or id. The only "SE30" hits are comments in the Z8530 console adapter and `MacScsiController`. |
| Sun-3x: 3/80 and 3/460 (`RetroMachine.Sun3x_80`, `Sun3x_460`; legacy `MachineSun3Memory.Sun3x.cs`) | `Machines.Sun3` covers 50/60/75/110/140/160/260 only. Its config file says Sun-3x is out of scope and belongs in a future `Machines.Sun3x` package. That package does not exist. Passing "3x80" throws on purpose. |
| C64 cartridges: Ocean type 1, Zaxxon, Atomic Power (`Commodore\C64\C64Cartridge\CartridgeType\`) | `Machines.C64\src\C64CrtImage.cs` maps bank 0 only (Normal / Ultimax). Its own comment says bank-switched types are ignored for now. |
| C128 cartridge (`Commodore\C128\C128Cartridge\`) | No "Cartridge" mention in `C128Machine.cs`. Not verified further. |
| Commodore 1541 as a ROM-driven drive (`Emulated.Drives\Commodore\C1541\Commodore1541.cs` + `ROM1541.cs`) | `Devices.IEC` has a high-level `IECDiskDrive` for the 1541/1571/1581 models and a low-level `Lle1571Drive`. There is no low-level 1541. (The 1571 ROM-driven path from `Emulated.Drives\C1571` IS there.) |
| Tiki-100 8088 expansion card (`TikiData\Expansion\Tiki8088Expansion.cs`) | zero hits in `Machines.Tiki100`. |
| Tiki-100 hard disk (`TikiData\Disk\TikiHD.cs`), serial (`TikiSerial.cs`), sound (`TikiSound.cs`) | Only `Tiki100Machine.cs` and the csproj mention these names; there are no separate files for them under `Machines.Tiki100\src`. Whether the machine class carries them inline I did not check. |

## 3. CPUs

| Legacy CPU | NuGet |
|---|---|
| ND-100 (`ND\CPU\ND100`, 36 files + SINTRAN 14) | not ported (`CPU.ND100` empty) |
| ND-500 (`ND\CPU\ND500`, ~300 files) | not ported as the functional CPU. The NuGet `CPU.Microcode.ND5000UC` (microword) and `CPU.Microcode.ND500UC` are new designs, not ports of this. |
| PDP-11 (`DEC\CPU\PDP11`, 24 files) | not ported (`CPU.PDP11` empty) |
| MC68KM (`Motorola\CPU\MC68KM`, 8 files) | not ported. Only the ND Ethernet II code uses it. |
| ARM1 (`Acorn\CPU\Arm1`, 13 files) | not ported, and NOTHING in the legacy tree uses it either (zero references outside its own folder). Dead code. |
| MC68851 MMU (`Motorola\MMU\MC68851\MMU68851.cs`) | no file of that name. `CPU.MC68K` has its own MMU and mentions 68851 in `CpuLevel.cs`; I did not compare them. |
| 8080, Z80, 6502, 6809, 68K, x86, RISC-V | ported (own packages) |

## 4. Chips / hardware with no NuGet twin (zero hits)

| Legacy | Files | Who needs it |
|---|---|---|
| `TI\Video\TMS9927\TI9927.cs` (video timing controller) | 1 | TDV-2200 |
| `SMC\COM\COM5025` (HDLC controller) | 6 | ND HDLC (`NDBusHDLC`) |
| `ND\CPU\NDBUS\*` (Hawk/SMD/Winchester/SCSI disc controllers, floppy DMA + PIO, HDLC, line printer, mag tape, paper tape, RTC, terminal, ND500IF, Nord-50, Octobus, Ethernet II, Xmsg) | 40 + 16 | ND-100 |
| `ND\CPU\SharedMemory` (Mailbox, DMA interface) | 3 | ND-100 / ND-500 |
| `DEC\UniBus\*` | 17 | PDP-11 |
| `Motorola\Video\MC6847VDG_SL` (scanline VDG) | 3 | Dragon/CoCo. NuGet has one `MC6847VDG`; the Dragon boots with it, so the SL variant may be superseded. Not verified. |
| `MOS\Sound\ReSid`, `MOS\Sound\CadaverSID` | 2 | C64. NuGet has ONE SID engine (`SidEngine.cs`, comments cite reSID measurements). The other two implementations were not carried over. |
| `MOS\CIA`, `MOS\CIAv2`, `MOS\CIAv3` | 25 | NuGet has one `MOS6526`. Two of the three legacy versions were dropped by design; I did not check which one was ported. |
| `Sun\Display\SunVideoBoard.cs` + `Keyboardimages\` | 1 + images | NuGet has BwTwo / CgTwo / CgThree / CgFour / CgSix but no `SunVideoBoard` base class. |
| `Sun\Ethernet\SUNETH\EthernetSUN.cs` | 1 | Only a comment hit in `SunIdpromBlob.cs`. NuGet has `SunLance`, `SunOBIE`, `EthernetE3C400`. Possibly superseded; not verified. |
| `Emulated.HW\Common\CPU` analysis engine: `CodeAnalyzer`, `BasicBlock`, `ControlledExecutionAnalyzer`, `MemoryStreamAnalyzer`, `MarkdownReportGenerator`, `AdvancedBreakpoint`, `BreakpointConditions` | 10+ | The legacy CFG / call-graph / code-analysis windows. Only a comment mention of `CodeAnalyzer` in `Cpu8080.Fetch.cs`. |

Ported and found (so NOT gaps): Am7990 LANCE, Am9513, ADB, IWM/SWIM, MacRTC, Apple sound,
RBV, Apple II keyboard/soft switches/speaker/video (inside `Machines.AppleII`), Sheila (inside
`Machines.BBCMicro`), i82586, I8237/8253/8255/8259/8042, PC speaker, POST port, MOS6522/6526/
6551/6510/8722/8563/6560/6561/VIC-II/SID, MC6850/6854/6821/6845/6847/6883/68901/146818,
SCN2681, NCR5380/53C90, Sun-2 SCSI (as `Sun2SCSIController` in `Chips.Sun`), Sun-3 SI, ESP,
uPD765, WD17xx/WD1010, Z80 CTC/PIO/SIO/8530, AY-3-8910/YM2149, SN76489, SAA5050, Intersil 7170,
MM58167B, Mostek 48T02/T08, all Sun MMUs, Sun4c/4m glue, E3C400, OBCON, Dragon sound + DragonDOS
+ cassette, ZX snapshots (.sna and .z80).

## 5. Non-emulation legacy projects

| Legacy project | NuGet state |
|---|---|
| `Emulated.Utilities\FileFormat\AoutLoader.cs`, `SRecordLoader.cs` | not ported (zero hits) |
| `Emulated.Utilities\ND\FileLoader` (AOUT500, BPUN, PROG) and `ND\FileSystem` (NDFS, 12 files), `FileSystems\Dir\DirNDFS` | not ported (ND) |
| `Emulated.Utilities\FileSystems\Dir\*`, `FileInfo\*` (native + ND directory listing) | not ported |
| `Emulated.Utilities\CPM\Disk\Filesystem.cs` | `Machines.CpmZ80` has `CpmBootDisk` + `CpmDiskController`; whether the CP/M directory reader came along I did not check |
| `Emulated.Utilities\Commodore\Cartridge\CartridgeManager.cs` | partial, see C64 cartridges above |
| `Emulated.Romulus` (XML machine config: ConfigManager, MachineConfigurator, 10 element classes) | not ported. The NuGet side has its own config (`MachineConfigWindow`, `src\cfg\`, `[Machine]` metadata). Nothing reads the old format. |
| `Emulated.Assembler` (ANTLR MOS6502 assembler; ANTLR ND100 assembler + `ND100ASM` CLI), `Emulated.Assembler.ND500` (+ CLI), `Emulation.Assembler\Planning` | not ported. NuGet has disassemblers only; "Assembler" hits are just Vice label readers and the x86 disassembler. |
| `Emulated.Debugger\GDBServer.cs` | not ported (zero hits for gdb) |
| `Emulated.Debugger\GRPC\ND110` (ND-110 gRPC client) | not ported (ND) |
| `Emulated.Debugger\DebugCommands.*` (25 command files) | NuGet `Cli.BuiltInCommands` has 15 modules (Background, ChipBrowser, Core, Debug, Diagnostics, Display, Input, Keyboard, Machine, Mmu, Mouse, Network, Script, Sound, Video). Legacy command groups with no module of a matching name: Charset, CodeAnalysis, SimhSync, Mon, ND, Nd500Classic, PDP, History, RegisterInfo, DebugStepperND100. Name match only; I did not diff command lists. |
| `Emulated.DAP` | replaced by `Debugger.Dap.Protocol/Server/Client` (new design) |
| `Emulated.Lib`: `Logger`, `Numeric` | in `Emulation.Common` |
| `Emulated.Lib`: `FPP` (ND float conversion), `CrcCalculation`, `Parity`, `CircularBuffer`, `DoubleParser`, `DateHelper`, `Parsing`, `NatsLogger` | no files of these names in NuGet (`NatsLogger` is only mentioned in a Logger comment). Mostly ND helpers. |
| `Emulated.UI.Blazor` | `UI.RetroCore.Wasm` exists, blocked on browser ROM loading |
| `Emulated.UI.SDL2`, `Emulated.UI.Console` | replaced by `Cli.Hosts.Sdl2` / `RetroCore.Cli` / `Apps\ConsoleCliDemo` |
| `RetroCore\` (old console front end: `Debugger\AsmView`, `RegsView`, `SourceView`, `SDLDisplayManager`) and `RetroCommander\` (file manager GUI) at repo root | not ported; still in `RetroCore.sln` |

## 6. Avalonia windows: legacy `Emulated.UI.Avalon\Views` vs `RetroCore.Desktop`

Legacy has 44 windows. NuGet has 17 top-level windows + a 14-view debugger dock.
Matched by NAME (function not checked):

Have a NuGet twin: About, CallStack (StackToolView), CartridgeInfo (CartridgeWindow),
DapHistory (DapLogToolView), Logs (LogWindow), ROMSelection (RomConfigWindow),
TraceLogger (CpuTraceToolView), Watch (WatchToolView), Breakpoint (BreakpointsToolView),
Console (ConsoleToolView), Memory (MemoryFullToolView), Debugger (DebuggerWindow),
SoundMixer -> AudioWindow (guess), RegisterBreakpoint -> RegisterWatchDialog (guess).

No NuGet window with a matching name (30):
AddDeviceDialog, AnalysisResults, CFGGraphCanvas, CFGInspectorPanel, CFGWindow, CallGraph,
ChipInspector (the CLI `chip.*` commands cover the data, but there is no window),
CodeAnalysis, ConditionalBreakpointDialog, ConnectionManager, DapMonitor, DeviceManager,
DisplayInsight, Immediate, LoadFromFile, MemoryActivity, MemoryMap, MemorySearch, MMUViewer,
PageTables, PerformanceProfiler, RegisterBitEditDialog, RegisterEditDialog, RegisterHistory,
ScriptEditor, ScriptMenuDialog, SegmentTable, SimpleMemoryView, Waveform (+ WaveformRenderer).

Most of the analysis windows (CFG, CallGraph, CodeAnalysis, AnalysisResults, MemoryActivity)
sit on the `Emulated.HW\Common\CPU` analysis engine from section 4, which is also not ported.

Legacy `Services\` with no NuGet file of the same name: BreakpointService, CodeAnalysisService,
ExecutionStreamService, FavouritesService, GraphAnalysisService, GraphLayoutService,
MemoryStreamUIService, UserPreferencesService (NuGet has a PreferencesWindow; not compared).

## 7. PORT-STATUS.md / TODO.md lines that are stale (found while doing this)

1. `Machines.RV32I\TODO.md`: "BLOCKED on CPU.RV32I landing first" - CPU.RV32I is there (31 src, 16 tests, perf history).
2. `Machines.Vic20\TODO.md`: "MOS6561 VIC chip is a NotImplementedException stub in legacy" - `Chips.MOS` has a full VIC-I (MOS6560 + MOS6561).
3. `Machines.TDV2000\TODO.md`: "CPU TBD (Z80 or 8086?)" - the legacy TDV2200 runs an 8085 (`Cpu8080` in CPU8085 mode) with a TI9927.
4. `PORT-STATUS.md`: the `Machines.Sun2` block says "Boot blocked" while the working tree has Sun-2 reaching the PROM monitor (uncommitted, see git status). Run `pwsh src\eng\scripts\sync-port-status.ps1` after the Sun-2 TODO fence is updated.
5. VT100 and the Terminal emulator machine are not listed anywhere in PORT-STATUS.md.

## 8. Not verified in this report

- Feature depth inside any package that exists (e.g. is every legacy NDBus device needed, does
  `Sun2SCSIController` cover all of NCR5386, does `IECDiskDrive` HLE match `Commodore1541`).
- Whether `CPU.Intel8080` really runs in 8085 mode well enough for the TDV-2200.
- Which of the three legacy CIA versions and three SID versions the NuGet chip is based on.
- Command-by-command diff of legacy `DebugCommands.*` against the Cli modules.
