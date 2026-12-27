# Bus tracing across many buses - design

Status: partly built. The ISA bus (2026-11-15), the memory bus, the IDE channels, the SCSI buses,
the IEC bus (2026-11-21) and the Econet bus (2026-11-22) record through the shared recorder; section 0 says what exists. The rest is design. The owner's decisions are at the
end.

Options rule (Ronny, 2026-11-12): every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.
Where this page says "flag, ini key and help line", read it that way.

Next: section 3's
`bus.mark` and merging buses by order number. Phase 0 was done on 2026-11-15; rows below that it fixed are marked
"fixed in phase 0".

This extends section 6 of `isa-plugin-cards-design.md` (same folder) from the ISA bus to every bus
a machine has. Where the two disagree, this one is newer.

What the markers mean:
- **[code]**: read in the code for this document, with a `file:line` reference. Paths without a
  leading `Emulated.` are under `Nuget/` (package prefix `RetroCore.` left out).
- **[assumed]**: not checked. It must be checked before anything is built on it.
- **[manual, not checked]**: comes from a manufacturer handbook named in the text, but the
  handbook was not opened for this document.

---

## 0. What is built [code]

The shared parts, all in `Abstractions/src/Diagnostics/` unless named otherwise:
- **The recorder** (`BusTraceRecorder.cs`): a fixed number of 32-byte records (number, time,
  address, value, kind, member), keep-first by default or keep-newest, with a lost count. One per
  bus, owned by that bus's trace; the CLI, the MCP and the window share it. This is simpler than
  section 3.2 (no width, no payload ring) and section 3.5 (one recorder per bus, not one per
  user). The store is made on the first record, so a trace that never records costs no memory.
- **One order number per machine** (2026-11-23, section 3.7): `BusTraceOrder` in
  `BusTraceRecorder.cs` hands out record numbers, and `BusDebugRegistry` owns one per machine
  (`DebugBuses.Order`) and sets it on the recorder of every trace it registers, the way it hands
  out the clock. That covers every trace whichever way it is built: the shared base, the memory
  trace and the ISA trace. Every record on every bus takes the next number, lost ones too, and a
  clear does not take the counter back. So a gap in one bus's numbers is another bus's record or
  a lost event; `bus.list` and the dump header give the lost count. A recorder outside a machine
  (a unit test) numbers its own records from 1 as before.
- **Markers** (2026-11-23, section 3.6): `bus.mark <text>` takes one number and puts one marker
  record (kind `None`, text kept beside the store) on every bus whose trace is on; a bus that is
  off gets none, and with no bus on the command is refused. A dump shows it as `mark: text`.
- **The trace contract** (`IBusTraceSource.cs`): on/off, the filter (text split by
  `BusTraceFilterText.cs`, compiled by each bus), and `DescribeRecord`, which turns a record into
  words only when the trace is read (decision O4).
- **Finding a bus's trace** (`IBusTraceProvider.cs`): a bus that owns a trace hands it out, and
  `Machines.Base/src/BusDebugRegistry.cs` asks for it when the bus is registered, so
  `DebugBusEntry.Trace` holds it and a machine does nothing more than register the bus. The
  registry stamps records with `MachineBase`'s machine time (`DebugBuses.Clock`, section 3.7).
- **A base for event buses** (`TracedBusActivitySourceBase.cs`): one object that is both the
  window's source and the trace. It joins the bus's events while it records or a window watches,
  and leaves them when neither does, so with both off the bus pays only the null check on its own
  event it always paid. The IDE channels, the SCSI buses, the IEC bus and the Econet bus use it.
- **The commands** (`Cli.BuiltInCommands/src/Modules/BusCommandModule.cs`): `bus.list`,
  `bus.trace on|off <bus> [--ring N] [--mode first|newest]`, `bus.filter <bus> [terms]`,
  `bus.dump <bus>|all [N] [--last]`, `bus.clear [bus]`, `bus.mark <text>`. `bus.dump all`
  merges every bus by record number, one line per record naming its bus, and a marker on
  several buses once ("mark: text (on memory, isa)"). They run in the desktop app and in
  retrocore-cli alike, and are .ini startup-script lines. The MCP tools `bus_list`,
  `bus_trace_on`, `bus_trace_off`, `bus_trace_filter`, `bus_trace_dump` (bus `all` too),
  `bus_trace_clear` and `bus_trace_mark` (`Cli.Mcp/src/CliMcpBridge.cs`) wrap them, so every bus
  with a trace is reachable from both. Tests: `BusCommandModuleTests`
  (`DumpAll_MergesEveryBus_ByTheMachinesOrderNumber` with real writes on the memory bus,
  `Mark_PutsOneMarker_OnEveryBusThatIsOn`), `BusTraceRecorderTests`
  (`SharedOrder_NumbersEventsAcrossRecorders`, `Marker_KeepsItsNumberAndText`),
  `CliMcpBridgeBusTraceTests`. Not built: `--bus-trace` at start-up (a `.ini` line
  `bus.trace on <bus>` does it).
- **The CPU trace on the same numbers** (2026-11-23, section 3.7): `MachineBase` sets
  `Cpu.TraceOrder` to the machine's counter, and each entry the CPU trace keeps in its ring
  (`trace.on`) takes the next number and the same time as the bus records (`ExecutionTrace.Order`, `.Cycles`).
  `bus.dump all` puts those entries between the bus records as bus `cpu`, with the tracer's
  line. The number is taken only for an entry kept in the ring, so a trace file alone takes none.
  Tests: `CpuTracerTests.Tracer_RingEntries_TakeTheMachinesOrderNumber`,
  `BusCommandModuleTests.DumpAll_PutsTheCpuTrace_BetweenTheBusRecords`.
- **`--since ORDER` and `--raw|--decoded`** (2026-11-23, section 3.9) on `bus.dump`, for one bus
  and for `all`; `--raw` prints `kind=IoWrite addr=3F8h value=4h member=2` (an instruction:
  `pc=..h op=..h`). The MCP `bus_trace_dump` takes `since` and `raw`. Test:
  `BusCommandModuleTests.Dump_Since_AndRaw`.
- **Following a running bus** (2026-12-27; `Commands.BuiltIn/src/Modules/BusCommandModule.Events.cs`),
  each with an MCP tool of the same name with underscores (`bus_wait`):
  - `bus.read <bus>|all --after N [--count C]`: what came after a record.
  - `bus.wait [--timeout ms] <bus> <event>`: waits while the machine runs. The search is started
    under the machine's lock and waited for outside it. Only a caller with a thread of its own may be
    held up (`IWaitingCommandContext`, the MCP server's); typed in the window the command returns at
    once and writes its answer when the event comes. `--run <command>`, for the MCP tool, runs a
    command once the waiting has begun, so the event it makes cannot be missed.
  - `bus.stop <bus> <event>`, `bus.stop.list`, `bus.stop.clear [n]`: stop the machine at an event. The
    CPU gets the debugger's pause and the run ends after the present instruction; `EmulationEngine`
    then leaves the machine standing, with or without a debugger, until it is run again. The list is
    `DebugBuses.Stops`.
  - `bus.lines <bus>`: the lines now and who holds each. `bus.transfers <bus> [n] [--errors]` and
    `bus.transfer <bus> [n] [--bytes]`: section 3.5b.
  - `bus.save <bus>|all <file> [--format text|csv|json] [--transfers] [--replace]`.
  - An event is words that must all fit. A bus gives its own through `IBusEventSource`; the IEC bus
    knows `transfer-end`, `error`, `device:`, `channel:`, `dir:`, `command:`, `byte:`, `text:`, `line:`.
    Any other bus knows `text:"words in a record"`. `BusTraceWatch` looks at each record as it is made
    (`BusTraceRecorder.Recorded`, null when nobody looks), so the trace must be on and its filter must
    let the event through.
  Tests: `BusEventCommandTests`, `CliMcpBridgeBusTraceTests`, `EngineBusStopTests`,
  `C64IecTraceTests.ABusEvent_StopsTheMachine_AndItGoesOnFromThere`.
- **The tree of buses** (2026-11-23, sections 3.1 and 3.3): `DebugBusEntry.ParentId` is the bus a
  bus hangs off, given as `DebugBuses.Register(name, kind, bus, parent)` (a name or id, which may
  be registered later). Without a parent a bus hangs off the first bus registered, the memory
  bus. `BusDebugRegistry.GetTree` lists them depth first, and `bus.list` prints them in that order
  with the name moved in two spaces a step. The PC/AT IDE channels and the PC/XT IDE adapter
  hang off `isa` (they are ISA cards); every other bus hangs off `memory`. Test:
  `BusCommandModuleTests.List_ShowsTheBuses_AsATree`.
- **One merge, two readers** (2026-11-23): `Machines.Base/src/BusTraceTimeline.cs` merges the
  traces of a list of buses and the CPU trace by record number (markers once, with the buses
  they are on; `since`; raw fields). `bus.dump` (one bus or `all`) and the window's Timeline tab
  both read through it, so the two never disagree.
- **The Timeline tab** (2026-11-23, section 3.8): the bus activity window
  (`UI.RetroCore/BusActivityWindow.cs`) has two tabs, "Selected bus" (the heat map and list as
  before) and "Timeline": the newest 500 merged records of every bus that records and of the CPU
  trace, one line each as `bus.dump all` prints it, refreshed on the window's timer while the tab
  is shown (not while Pause is ticked), read under the engine's lock. Each bus is drawn in its own
  theme colour in the order first seen, the CPU in the secondary text colour and markers in the
  warning colour. Test: `BusActivityWindowTests.TheTimelineMergesEveryBus_ByRecordNumber`.
- **The left-hand bus tree** (2026-11-23, section 3.8): `Machines.Base/src/BusTraceTree.cs` reads the buses as a tree
  with each trace's switch, filter and counts, and sets a switch or a filter; `bus.list` and the
  window both use it. The window shows it beside the tabs: per bus an on/off box (the bus's own
  trace, as `bus.trace`), a filter field (Enter or leaving the field sets it, as `bus.filter`; a
  refused filter is shown under the tree and changes nothing) and the records kept and lost,
  brought up to date on every tick, so a switch made by the CLI or the MCP shows. Test:
  `BusActivityWindowTests.TheBusTree_SwitchesFiltersAndCounts_EveryBus`.

Per bus:

| Bus id | Trace | Records | Filter terms | Real-traffic test |
|---|---|---|---|---|
| `isa` | `Buses.Isa/src/IsaBusActivitySource.cs` | card port reads and writes, card IRQ and DMA request changes, by slot | `card:` `port:` `kind:io,in,out,irq,dma` | `Machines.PCAT/tests/PcAtIsaTraceTests.cs` (the BIOS power-on test touching COM1) |
| `memory` | `SystemBus/src/MemoryBusTrace.cs` | every read, write, fetch, port access and DMA access the bus reports: address, value, space number | `addr:<hex or range>` `kind:read,write,fetch,in,out,io,dma` `space:<name or number>` | `Machines.PCAT/tests/PcAtMemoryTraceTests.cs` (the Award 286 BIOS writing COM1's port into 0400h); `Cli.BuiltInCommands/tests/BusCommandModuleTests.cs` (through the commands) |

| `ide`, `ide2` (PC/AT), `ide` (PC/XT, CoCo 3) | `Buses.ATA/src/AtaBusActivitySource.cs` (handed out by `AtaBus`) | every task-file register read and write, every data-port word, each command by name, by the drive selected | `reg:<name or 0-7>` `kind:read,write,data,command` `drive:0,1` | `Machines.PCAT/tests/PcAtIdeTraceTests.cs` (the Award 286 BIOS reading the boot sector: READ SECTORS and its 256 words); `Buses.ATA/tests/AtaBusTraceTests.cs` (a sector read on a drive) |
| `scsi` (Sun-2, Sun-3, Sun-4c, Sun-4m, Mac Classic, Mac IIci) | `Buses.SCSI/src/ScsiBusActivitySource.cs` (handed out by `SCSIBus`) | every control-line edge (with the data lines, so a selection shows both ids) and every byte handed over on REQ/ACK, with the phase; at the end of each COMMAND phase one record of the whole command block | `kind:control,data,command` `phase:<name or 0-7>` `target:0-7` | `Chips.Ncr/tests/NCR5380ScsiTraceTests.cs` (an NCR 5380 driven by programmed I/O reads block 1 of a SCSI disk: 6 command bytes, 512 data bytes, status, message) |
| `iec` (C64, C128, Commodore LCD) | `Buses.IEC/src/IecBusActivitySource.cs` (handed out by `IECBus`) | each time the computer or a device pulls a line (ATN, CLK, DATA, SRQ, RESET) or lets it go: who did it, whether the line itself changed or somebody else holds it too, and all lines after it; every command and data byte the lines carried; fast serial bytes, marked as handed over whole; where the traffic is not the standard byte protocol; a call nobody answered; and one record when a LOAD or SAVE moved a file without the bus, or failed to | `kind:lines,bytes,fastload` `line:atn,clk,data,srq,reset` | `Machines.C64/tests/C64IecTraceTests.cs` (a bit-level LOAD with the real KERNAL: 557 line changes, read back as its 18 bytes from LISTEN 8 / OPEN 0 / "TEST" to the CLOSE; the same LOAD fast: one record saying it skipped the bus); `Buses.IEC/tests/IecBusTraceTests.cs` and `IecTransferTests.cs` |
| `econet` (BBC Micro) | `Buses.Econet/src/EconetBusActivitySource.cs` (handed out by `EconetBus`) | every frame the bus routes: sender, receiver (or broadcast), length, and what it is in the four-way handshake (scout with control and port, acknowledge, data with its first two bytes) | `station:<0-255>` `port:<hex>` | `Machines.BBCMicro/tests/BbcEconetTests.cs` (two BBCs: a scout sent through one ADLC is one record, "station 1 to station 2: scout, 6 bytes, control 80h, port 99h"); `Buses.Econet/tests/EconetBusTraceTests.cs` (a four-way handshake and a broadcast, a six-byte data frame read as data, an answer sent from inside the frame event recorded after the frame) |

Memory bus notes:
- It sits in the bus's one streamer slot only while it records. Off, the slot is empty: no cost,
  and the CPU keeps its direct path to RAM. On, the direct path closes (decision O3).
- It shares the slot with the window: whichever comes second hands the other every access, so a
  window does not pause a running trace. The window still has its own streamer and no Record box
  for the memory bus.
- The streamer does not say how wide an access was. A 16- or 32-bit access is one record with
  the whole value, as the streamer's contract says (fixed 2026-11-22: on the slow path it used to
  be reported once whole and again as its bytes; `MemoryStreamerTests.AWideAccess_IsOneRecord_WithTheWholeValue`).

IDE notes:
- The control block register (2026-11-23) is traced as position 8, `reg:control`: a Device Control
  write reads as its bits ("write Device Control = 04h (SRST, software reset held; interrupt
  enabled)") and an Alternate Status read as that register (ATA-3, X3T13/2008D revision 7b, 5.2.7 and
  5.2.1; copy in the PC/AT Manuals folder). The CoCo IDE cartridge and the PC/XT adapter answer a
  debugger look at Status with `PeekRegister`, so a look is not traced as a read. Test:
  `AtaBusTraceTests.TheDeviceControlRegister_AndAlternateStatus_AreTraced`.
- The IDE entries in the window are the same object as the trace, so the window shows its Record
  box for them.

IEC notes:
- The fast load (the KERNAL LOAD shortcut of the C64 and C128) calls `IECBus.NoteBusSkipped`, and
  the trace records, in words: `LOAD "TEST" from device 8 did NOT use the bus: the fast load put
  3 bytes straight into memory (set the drive to bit-level to see the transfer on the bus)`.
  Since 2026-12-27 `IECBus.NoteShortcut` also takes a SAVE and what went wrong; `NoteBusSkipped` is
  its short form for a LOAD that went well.
- The bytes (2026-11-22): while it records, the trace feeds every edge to its own `IecBusSniffer` and keeps each byte it completes; the byte is put into words when read ("under ATN: LISTEN device 8 ($28)", "data: $54 'T' controller -> device"). The command values are the ones Commodore's C64 KERNAL source sends (serial4.0, open, save; copy and SOURCE.txt in the media Downloads folder `commodore-iec`).
- This differs from section 3.2, where decoders run over the stored records when the trace is read: the
  bits are put together into bytes while recording (only the trace's own sniffer, only while it records
  bytes), because the line records may be filtered and a byte needs every edge. Only the words wait for
  the read.
- EOI (2026-11-23): the last byte of a transfer reads "..., last byte (EOI)". It is read from the order
  of the line changes, not the 200 us gap: after ready-for-data the listener of a last byte pulls DATA
  low and lets it go before the talker pulls CLK for bit 0 (Commodore's C64 KERNAL source serial4.0:
  ISOUR ISR02/ISR03 as talker, ACPTR ACP00C as listener; copy in the media Downloads folder
  `commodore-iec`). Tests: `C64IecTraceTests` (EOI on the last file-name byte and the last file byte of
  a real KERNAL LOAD), `IecSerialProtocolTests.Sniffer_DecodesCommandsAndData_OverWire`.
- Fixed on the way: the sniffer took "CLK and DATA both released" at the start of a command for the listener's ready-for-data, so a command sent right after an UNLISTEN (which releases CLK) was read one bit early (TALK 8, 48h, came out as 90h). It now waits for the talker to hold CLK first, as the KERNAL's ISOURA/ISOUR does (`IecBusSnifferTests`).
- What is no byte (2026-12-27): a byte is recorded only when the whole handshake is there, the listener's
  answer after bit 7 included. Fast serial and a program's own transfer code are not read as bytes: the
  trace says "not the standard byte protocol from here" and, at the end, how many CLK and SRQ pulses it
  was. Before, a 1571 LOAD of 6,000 bytes gave 335 false bytes $FF and `$40` for the last letter of the
  file name (`$45`), and GEOS starting from a 1571 gave about 12,600 false bytes. Tests:
  `IecBusSnifferRecordingTests` and `IecBusTraceTests`, on line changes recorded from those machines.

Econet notes:
- One record per routed frame; only the first two data bytes are kept. A frame alone cannot say what it is (a data frame with two data bytes is six bytes, like a scout), so the trace follows the handshake in Acorn's Econet Advanced User Guide (October 1983, "The four-way handshake"): the frame the scout's sender sends after the acknowledge is the data. A `port:` filter keeps a scout with that port and the data frame after it; acknowledges carry no port and are left out. The bus tells the trace about a frame before its `OnFrameRouted` event, so an answer sent from inside that event (the AUN gateway's local acknowledge) is recorded after the frame it answers.

SCSI notes:
- Fixed on the way (2026-11-21): the bus reported an edge to its debug event and sniffer only
  after the devices had answered it, so a target that drops REQ the moment ACK rises hid every
  byte of the handshake from the trace, the window and the sniffer. It now reports first.
- `target:0-7` (2026-11-22): the trace works out the selected device from the data lines (the
  arbitrating id, then the selection's two ids; a reselection names the arbitrating device; a
  selection with one id and no arbitration names that id). When it cannot tell, the target is
  "not known" and a `target:` filter leaves the record out; so do edges before the selection.
- When read, the first COMMAND byte is named ("COMMAND byte 08h (READ(6)), target 0"), and so are
  the first STATUS and MESSAGE bytes. The code tables were checked on 2026-11-22 against the SCSI-2 draft X3T9.2/375R revision 10L, the text approved as X3.131-1994 (table D.2 operation codes, table 27 status, tables 10, 11 and 13 messages; copy and SOURCE.txt in the media Downloads folder `scsi-2`); no entry was wrong, the missing one- and two-byte messages were added, and codes whose name differs by device type show both (`ScsiTraceCodeNameTests`). - The command block in words (2026-11-23): when a COMMAND phase ends, one `command` record follows
  its bytes, read as the operation, the logical unit, the block address and the length, with the raw
  bytes after it ("COMMAND block READ(6), target 0: logical unit 0, block 2, 3 blocks [08 00 00 02 03 00]").
  The layouts were read in the same SCSI-2 draft: 7.2.1 (group code gives 6, 10 or 12 bytes; groups
  3, 4, 6 and 7 show bytes only), tables 21-23 and 7.2.2 (logical unit), 7.2.4 (a one-byte length of 0
  is 256 blocks, a longer one of 0 is no data), table 25 (Link and Flag), and per command tables 122
  READ(6), 144 WRITE(6), 123 READ(10), the WRITE(10) table of 9.2.21, 304 READ(12), 316 WRITE(12),
  124 READ CAPACITY, 44 INQUIRY and 64 REQUEST SENSE; other commands show the logical unit and the
  bytes. The record keeps the bytes raw (the last 65536 blocks, the default ring size; an older record
  says its bytes are no longer kept). Tests: `NCR5380ScsiTraceTests`, `ScsiCommandBlockWordsTests`.

---

## 1. What exists today

### 1.1 The shared parts [code]

- **The list of buses.** `Machines.Base/src/BusDebugRegistry.cs:80`. A machine calls
  `DebugBuses.Register(name, kind, bus)`, and the bus is kept as a plain object. The kinds are
  Memory, Iec, Scsi, Ata and Econet (`BusDebugRegistry.cs:16-32`). An entry has no parent, no
  description and no id other than the display name. A duplicate name gets " #1"
  (`:102-108`).
- **Turning an entry into something a viewer can watch.** `Hosting/src/BusActivitySources.cs:56-73`
  switches on the kind and builds one of five sources. Any other kind is skipped.
- **The source contract.** `Abstractions/src/Diagnostics/IBusActivitySource.cs`: Attach, Detach,
  Pump, Dropped, DescribePosition and DescribeSample. `BusActivitySourceBase.cs` owns the ring.
- **The record.** `BusActivityRing.cs:201-222`: `BusActivitySample` is a position (64-bit), a
  kind and a value (32-bit). **It has no time, no order number, no width, no address space and
  no source device.**
- **The ring.** `BusActivityRing.cs:230-325`. One thread writes (the machine) and one reads (the
  viewer). The size is a power of two, and the ring counts how many records were overwritten
  (`:280-283`). A reader that falls behind skips to the newest ring-full (`:303-307`).
- **The kinds of activity.** `BusActivityKind.cs:19-50`: Read, Write, Execute, IoRead, IoWrite,
  Dma, Control, Data and Command, as bit flags.
- **The window.** `UI.RetroCore/BusActivityWindow.cs`. Picking a bus attaches it (`:330`), and a
  100 ms timer calls Pump (`:188`, `:245`). The kind check boxes only change the colour mask of
  the drawing (`:386-391`). There is no on/off control, and only one bus can be shown at a time.
- **CLI and MCP.** No command reads bus traffic. The MCP tools are `cli_run`, `cli_commands`,
  `cli_output` and `cpu_trace_on/off/filter/dump` (`Cli.Mcp/src/CliMcpBridge.cs:91-133`). The
  CPU trace commands are `trace.on/filter/off` (`DebugCommandModule.cs:481-521`).
- **Time.** `CpuBase.TotalCycles` (`CPU.Base/src/CpuBase.cs:206`) and
  `DeviceScheduler.CurrentTick` (`Machines.Base.Scheduler/src/DeviceScheduler.cs:585`). The tick
  moves forward in whole scheduler steps (`DeviceScheduler.cs:433`, `:445`, `:452`). Whether it
  is exact in the middle of a CPU batch was **not checked**.

### 1.2 Inventory

How to read the columns:
- **Registered**: the machine calls `DebugBuses.Register` for this bus.
- **Source**: an `IBusActivitySource` exists for it.
- **Cost when off**: what the emulated machine pays per event when nobody is watching.
- **Filter**: what a user can narrow down today.

| # | Bus or link | Where (package / file) | Machines | Registered | Source | Events | Cost when off | Filter | CLI / MCP |
|---|---|---|---|---|---|---|---|---|---|
| 1 | CPU memory and I/O-port bus (`SystemBus`) | `SystemBus/src/SystemBus.cs` | every `MachineBase` machine | yes, by the base (`Machines.Base/src/MachineBase.cs:588`) | `SystemBus/src/MemoryBusActivitySource.cs` | one call per access through the single "memory streamer" slot: `SystemBus.cs:394-437` (reads), `:485` (writes), `:761-828` (ports), `:1412-1458` (per address space). There is also a `MemoryAccessed` event (`:1136`) | one null check per access (`SystemBus.cs:394` and others). When ON, every direct RAM window the CPU uses is closed (`:1597-1601`), so all RAM traffic takes the slow path | drawing only | none |
| 1a | Address spaces on that bus (Sun OBMEM / OBIO / VME / Multibus, MicroSPARC spaces) | `SystemBus.cs:1412-1458`, `MachineBuilder.cs:673` | Sun-2, Sun-3, Sun-4c, Sun-4m | only as part of row 1 | row 1 | as row 1 | as row 1 | fixed in phase 0: every space access records its space number (`MemoryAccessEvent.Space`, `BusActivitySample.Space`) and the recent-events list names it. The heat map is still drawn by address alone | none |
| 2 | Commodore IEC serial bus | `Buses.IEC/src/IECBus.cs:63`, raised at `:205` | C64, C128, Commodore LCD | yes: `C64Machine.cs:382`, `C128Machine.cs:661`, `CommodoreLcdMachine.Iec.cs:85` | `IecBusActivitySource.cs` (one record per changed line) | `OnBusActivity(previous, current)`, plus one protocol-decoder slot (`:207`) | one null check per line change | drawing only | none |
| 3 | SCSI bus (`SCSIBus`) | `Buses.SCSI/src/SCSIBus.cs:65`, raised at `:251` | Sun-3 is registered. Mac Classic, Mac IIci, Sun-2, Sun-4c and Sun-4m build their own `SCSIBus` objects but **do not register them** | Sun-3; fixed in phase 0 for Mac Classic, Mac IIci, Sun-2, Sun-4c and every Sun-4m model (name "SCSI") | `ScsiBusActivitySource.cs` (a control edge, plus the data byte on each REQ/ACK handshake) | `OnBusActivity(prevCtrl, ctrl, data)`, plus one decoder slot (`:252`) | the bus pays one null check per control edge. **But** the NCR 5380 chip (`Chips.Ncr/src/.../NCR5380SCSI.cs`) builds log text before it checks the log flag: on control changes and on **every DMA byte** (`:838`, `:982`, `:1099`, `:1186-1198`). Its register-access log lines were compiled IN, not out (the file defines `DEBUG_DETAIL` at the top), so every register access built text too. `NCR5380.cs` has the same pattern. Fixed in phase 0: both models build the text only when the category is on and the log takes device lines (`TraceOn`) | drawing only | none |
| 4 | ATA / IDE channel (`AtaBus`) | `Buses.ATA/src/AtaBus.cs:79`, raised at `:95` | PC/AT models, PC/XT, CoCo 3 | yes: `PcAtMachineBase.cs:719`, `:733`; `PcXtMachine.cs:451`; `Coco3Machine.cs:444` | `AtaBusActivitySource.cs` | `OnBusActivity(register, value, isWrite)`, plus one decoder slot (`:85`) | two null checks | drawing only | none |
| 5 | Econet | `Buses.Econet/src/EconetBus.cs:35`, raised at `:88` | BBC Micro | fixed in phase 0: the BBC lists the bus its station is on (`EconetDevice.BusChanged`), whoever built the link; a disposed link takes the station off its bus and the entry goes. The app no longer registers anything | `EconetBusActivitySource.cs` (frame length only, no bytes) | `OnFrameRouted(src, dest, frame)`, plus one decoder slot | one null check per frame | drawing only | none |
| 6 | Apple Desktop Bus | `Chips.Apple/src/ADB/ADBBus.cs:40` | Mac Classic (SE model), Mac IIci | no | no | `OnDataLineChanged` (`:216`, raised at `:1128`) and `OnIrqLineChanged` (`:219`). The transceiver models have their own line events | null checks | none | none |
| 7 | SPI | `Buses.SPI/src/SpiBus.cs:29` | Rictor SPI65, Dragon "Mooh" cartridge | no | no | **none**: the bus only has `Attach`, `SetSelectLines` and `Exchange` | nothing | none | none |
| 8 | Ethernet (`EthernetManager`) | `Machines.Base/src/Network/EthernetManager.cs:29` | Sun-3 (`Sun3Machine.cs:847`) and RISC-V virt (`RiscVVirt.cs:410`) register with it; since phase 0 also the Sun-4c and every Sun-4m model ("le", with the `net` / `net-device` options). The Sun-2 3Com card is commented out (`Sun2Machine.cs:823`) | no | no | frame counters only. Frames pass through `OnControllerTransmit` and `OnBackendReceived` with no hook for an observer | nothing | none | none |
| 9 | PC interrupt lines (the 8259 pair) | `Chips.Intel/src/PIC/I8259.cs:164` | PC/AT, PC/XT | no | no | `OnIRQ(asserted)`, which is only the line to the CPU. Nothing per IRQ input, and nothing for the vector handed out | - | - | none |
| 10 | PC DMA (the 8237) | `Chips.Intel/src/DMA/I8237A.cs:78-81`, used at `:453-456` | PC/AT, PC/XT | no | no | memory goes through delegates the machine supplies. The ISA design notes these appear as plain reads and writes | - | - | none |
| 11 | ISA slots | planned in `isa-plugin-cards-design.md` | PC/AT, later PC/XT | planned ("ISA") | planned | planned | planned near zero | planned, applied when recording | planned `bus.*` |
| 12 | Cartridge / expansion port (`IExpansionHost`) | `Machines.Base/src/Expansion/IExpansionHost.cs:49`, `DefaultExpansionHost.cs:21` | Dragon 32/64 | no | no | none. Card traffic shows only as memory-bus traffic | - | - | none |
| 13 | Apple II slots 1-7 | `Machines.AppleII/src/AppleIISlotManager.cs:26` | Apple II family | no | no | none. Shows only as memory-bus traffic | - | - | none |
| 14 | SBus slots | `Machines.Sun4m/src/Board/Sun4mSbus.cs:115-118`, `Sun4mSbusSlot.cs:24` | Sun-4m models | no | no | none | - | - | none |
| 15 | NuBus | `Machines.MacIIci/src/MacIIciMachine.cs:195-218` | Mac IIci | - | - | **not modelled**. The range reads 0, and the ROM's slot probe finds no card | - | - | - |
| 16 | Device DMA paths and the IOMMU (Sun DVMA) | Sun-3 DMA path `Sun3Machine.cs:1185+`; Sun-4c ESP DMA (`SunESPBoard`); Sun-4m `Sun4mIommu` and `Sun4mDma2` | Sun-3, Sun-4c, Sun-4m | no | no | interrupt and error lines only (`Sun4mIommu` error line; `Dma2EthernetChannel.cs:287`, `:292`) | - | - | none |
| 17 | Octobus (ND-5000 access processor card) | `Chips.NorskData/src/OBCON/NDOBCON.cs:173`, `:185` | ACCP machine (`Machines.Accp/src/AccpMachine.cs:817-842`) | no | no | `OnFrameTransmitted` and `OnFrameDelivered` (whole frames) | null checks | none | none |
| 18 | Atari ST hard-disk bus (ACSI) and its DMA chip | `Chips.Atari/src/ACSI/AtariSTAcsiController.cs`, `Chips.Atari/src/DMA/AtariSTDMA.cs:565-568` | Atari ST, Mega ST | no | no | an interrupt callback only | - | - | none |
| 19 | Serial lines (SCC, 16550, ...) | e.g. `Chips.Zilog/src/SCC/Z8530/Z8530SCC.cs:637`, `:1022` (`OnRegisterAccess`) | Mac, Sun, PC and many others | no | no | each chip has its own register and transmit events | null checks (not checked at every call site) | none | none |
| 20 | Floppy controller link (Mac SWIM) | `Chips.Apple/src/FDD/SWIM/SWIM1Controller.cs:154` | Mac Classic, Mac IIci | no | no | `DiskEjected` only | - | - | none |
| 21 | BBC Tube and 1 MHz bus (FRED / JIM) | `Machines.BBCMicro/src/Sheila.cs:40`, `:269`; `BBCMicroMachine.cs:49` | BBC Micro | - | - | the Tube is a stub; FRED and JIM are not mapped | - | - | - |
| 22 | I2C | - | - | - | - | no I2C bus found in the NuGet code (searched by name) | - | - | - |
| 23 | ND-100 bus (memory, IOX, interrupts, DMA) | legacy only: `Emulated.Machines/ND/ND100/ND100Memory.cs`, `Emulated.HW/ND/CPU/NDBUS/` | ND-100 (legacy) | n/a (legacy) | legacy memory streamer | see section 4 | one null check per memory or IOX access | - | - |
| 24 | PDP-11 Unibus | legacy only: `Emulated.Machines/Digital/PDP11/PDP11Memory.cs`, `Emulated.HW/DEC/UniBus/` | PDP-11/70 (legacy) | n/a | none | see section 5 | nothing (the logging is commented out) | - | - |

Tests that push traffic through a source [code]:
- Only two tests do: the memory source test (`MemoryBusActivitySourceTests.cs`, using writes the
  test makes itself) and the window test at `BusActivityWindowTests.cs:82` (one memory write).
- `BusActivitySourcesTests.cs:38-56` only checks that IEC, ATA and Econet entries turn into
  sources.
- No test drives a real IEC, SCSI, ATA or Econet transfer through a recorder.

Two watchers cannot share a bus today [code]:
- The memory source takes **the** single streamer slot, and puts the old one back when it
  detaches (`MemoryBusActivitySource.cs`, OnAttach and OnDetach). A second watcher replaces the
  first.
- Each bus has exactly one decoder slot (`AttachMonitor`, e.g. `AtaBus.cs:89`).

---

## 2. Gap list

For each bus, what is missing for five things:
- (a) switching tracing on and off;
- (b) filters that limit what is recorded;
- (c) near-zero cost when tracing is off;
- (d) CLI and MCP access;
- (e) a test that drives real traffic into the recorder.

| Bus | (a) on/off | (b) filter limits recording | (c) cost when off | (d) CLI / MCP | (e) real-traffic test |
|---|---|---|---|---|---|
| Memory | only by picking it in the window | missing. Also missing: the access width, and room for a second watcher (the space number was added in phase 0) | fine (one null check). When on, it closes every direct RAM window, even for ranges nobody asked for | missing | partly: synthetic writes only. Needs a real CPU program |
| IEC | as for memory | missing (a line mask; decoded command / data / direction) | fine | missing | missing. Needs a bit-level LOAD with the fast-load shortcut off. The shortcut itself should leave a record ("LOAD bypassed the bus: device 8, file, N bytes") |
| SCSI | as for memory (every machine's SCSI bus is registered since phase 0) | missing (target id, phase, command) | fine (the NCR 5380 log text was made lazy in phase 0) | missing | missing. Needs a Sun-3 or Mac boot that reads block 0 |
| ATA | as for memory | missing (drive, register, command) | fine | missing | missing. Needs the PC/AT BIOS reading sector 0 |
| Econet | as for memory (the machine registers its bus since phase 0) | missing (station) | fine | missing | missing |
| ADB | missing (no source) | missing | fine | missing | missing. Needs a key press seen as Talk register 0 |
| Ethernet | missing (no hook on the frame path; every Sun LANCE is on the manager since phase 0) | missing (MAC address, frame type) | nothing today | missing | missing. Needs one ARP frame out and one in |
| PC IRQ and DMA | missing (no events per line or per channel) | missing | to be designed with ISA | missing | missing |
| ISA | planned | planned | planned | planned | planned |
| SBus, VME, Multibus, NuBus | visible only as memory accesses, with the space lost | missing | fine | missing | missing |
| DVMA / IOMMU paths | missing (no hook) | missing | nothing today | missing | missing |
| Octobus (ACCP) | missing | missing | fine | missing | missing |
| SPI | missing (no event at all) | missing | nothing today | missing | missing |
| ACSI, SWIM, serial | missing | missing | mostly fine | missing | missing |
| ND-100, PDP-11 | not ported yet | - | - | - | - |

Gaps that every bus shares:
- **No time or order number.** A record has neither, so events on two buses cannot be lined up.
- **No marker for lost records.** The stream does not say where records were lost; there is only
  a counter.
- **One watcher per bus.**

---

## 3. The common model for many buses

### 3.1 What counts as a "bus"

A bus is anything a trace can be switched on for:
- a real bus (Unibus, ISA, VME, SCSI, IEC);
- a point-to-point link (ADB, a serial line, an Ethernet port);
- a set of signals (the interrupt lines, the DMA channels).

One rule: **everything a recorder sees passes through one place in the emulator that knows it is
a bus event**. Sometimes the emulator moves data another way, for example a device writing
straight into a RAM array, or a fast-load shortcut. The bus cannot see that. The shortcut must
then write its own summary record (section 3.6), and it must never pretend to be bus traffic.

Each registered bus has:
- **Id**: short, lower case, unique inside the machine, stable across runs, and chosen by the
  machine. Examples: `mem`, `io`, `isa`, `ide0`, `scsi0`, `iec`, `adb`, `eth0`, `econet`, `irq`,
  `dma`, `unibus`, `iox`, `octobus`. The MCP and the CLI use the id.
- **Name**: the label in the window, e.g. "SCSI (on-board 5380)".
- **Kind**: says which decoder applies. Examples: Memory, Ports, Iec, Scsi, Ata, Econet, Adb,
  Ethernet, Irq, Dma, Isa, Unibus, Qbus, NdIox, Octobus, Serial.
- **Parent** (optional): the id of the bus this one hangs off. This builds the tree, e.g.
  `mem` -> `vme` -> `scsi0`, or `isa` -> `isa.slot3` (a card) -> `scsi1` (the card's own SCSI bus).
- **Spaces** (optional): named address spaces carried in each record. Examples: Sun OBMEM / OBIO /
  VME D16 / D32; Mac 24-bit and 32-bit; ND-100 memory vs IOX; PDP-11 memory vs the I/O page.
- **Members** (optional): numbered things on the bus, such as devices, cards, targets, stations
  or Unibus masters. A record names its member by number. The window can then say "SB20 card" or
  "SCSI target 3" without any text work on the hot path.

A **bridge** is a member that also sits on another bus. Examples:
- the Unibus map (a Unibus address becomes a memory address);
- a Sun DVMA path (a device's virtual address becomes a physical address);
- the ISA DMA controller;
- the ND-500 3022 interface (ND-100 IOX on one side, shared memory on the other).

A bridge writes one record on each side with the **same order number**. The window can then show
"this Unibus DMA write became this memory write at address X".

Registration stays in `DebugBuses.Register`, extended with the id, parent, spaces and members.
**The machine registers every bus it builds**, in its constructor, never the host or the app; this
fixes Econet. A bus that comes and goes, such as a network link, uses the existing `Remove`.

### 3.2 One record shape, plus bus-specific payload

Every bus uses the same fixed-size record. That gives one ring type, one dump format and one way
to merge buses:

| Field | Size | Meaning |
|---|---|---|
| Order | 64 bit | a machine-wide counter, +1 for each record on any bus. The machine runs on one thread, so a plain increment is enough. Gives the exact order between buses |
| Time | 64 bit | machine time, in cycles of the clock the machine declares (section 3.7). Shows how far apart two events are |
| Address | 64 bit | whatever the bus addresses: an address, port, register number, line number, station or target id |
| Value | 64 bit | the data value. For a frame: where its bytes sit in the payload ring, and how many (below) |
| Bus | 16 bit | the bus number in the machine (its index in the registry) |
| Kind | 16 bit | read, write, fetch, port read, port write, DMA read, DMA write, interrupt request, interrupt acknowledge (value = vector or ident), line change, phase, command, frame sent, frame received, bridge, marker, lost-records |
| Space | 8 bit | the address space number on this bus |
| Width | 8 bit | bytes moved (1, 2, 4 or 8) |
| Member | 16 bit | which device, card, target or master did it (0 = the CPU) |
| Flags | 16 bit | error (bus error, timeout, parity), byte write within a word, read-modify-write, block transfer, "seen by a shortcut, not the bus" |

That is 48 bytes.

A frame (Ethernet, Econet, octobus, a SCSI command block) puts its bytes into a separate byte
ring owned by the same recorder. When the byte ring is full, the record still goes in, flagged
"payload lost".

**Decoders** turn records into readable lines and higher-level events. Examples:
- IEC: "LISTEN 8, OPEN 'FILE'"
- SCSI: "READ(6) block 0 count 1"
- ATA: "READ SECTORS LBA 0"
- ADB: "Talk device 2 register 0 -> 2 bytes"
- Unibus: "DATOB 177566 = 101 (DL11 transmit)"

The existing protocol decoders (`IecBusSniffer`, `ScsiBusSniffer`, `AtaBusSniffer`,
`EconetBusSniffer`) would run **when the trace is read**, over the recorded records, not on the
machine thread (decision O4). The hot path then only writes one record, and the MCP can ask for
raw or decoded output from the same capture. [assumed: the existing decoders can work from
recorded edges in the same order without losing anything. This must be checked for each decoder
when it moves.]

### 3.3 Naming for the MCP and the CLI

- One machine runs per host, so `bus=scsi0` is enough. A full form such as `sun3.scsi0` is also
  accepted, and the machine part is checked against the running machine.
- Children are written with a dot: `isa.slot3`, or `mem.obio` (an address space used as a bus
  filter).
- `bus.list` prints the tree: id, name, kind, parent, spaces, members, on/off, records and lost
  records.

### 3.4 Filters: written one way, compiled per bus

Filters are written the same way on every bus. Terms are separated by spaces, and all terms must
match. Values inside a term are separated by commas, and any value may match:

```
addr:0x3F8-0x3FF,0x2F8-0x2FF   kind:portwrite,irq   member:sb20   space:obio
target:0-3   phase:command,data-in   line:atn,clk   station:254   ether:0x0806
```

Each bus kind **compiles** the text once, when the filter is set, into the cheapest test for that
bus:
- memory: one bit per 4 KB page (128 KB for a 32-bit space), with an exact range list checked
  only when the page bit is set; plus a kind mask and a space mask;
- ports (PC, ND-100 IOX): a 64K-bit map;
- IEC: a line mask and a decoded-kind mask;
- SCSI: a target mask and a phase mask;
- ATA: a register mask and the drive;
- Ethernet: a small table of MAC addresses and frame types;
- Unibus and Q-bus: a bitmap of the I/O page (8 KB of addresses = 4K words), a master mask and a
  BR-level mask.

Each event then costs one or two array lookups. A filter term the bus does not understand is
refused with a plain message, e.g. "the IEC bus has no addresses; use line: or kind:".

**Filters limit what is recorded, not what is drawn.** The window keeps its colour mask as a
second filter that only affects the drawing.

### 3.5 Recorders, taps and cost

- **A recorder belongs to one user**: the window, the MCP, or a test. Each recorder has its own
  filter, ring and lost-records counter. `bus.on` in the CLI and `bus_trace_on` in the MCP create
  that user's recorder, or reuse it.
- **A bus has one tap**: the single place where it hands out events. The tap exists only while at
  least one recorder on that bus is on. With no recorder, the tap is a null field, so the cost is
  the one null check most buses already pay. On the memory bus, the tap takes the single streamer
  slot and shares it out. That ends the "second watcher replaces the first" problem.
- **The tap holds the union of every recorder's compiled filter.** An event no recorder wants is
  dropped after one lookup. An event that some recorder wants goes to each recorder whose own
  filter matches it.
- **The memory bus is a special case.** Today any watcher closes every direct RAM window, so the
  CPU slows down even when the filter covers a single I/O page. Once the union filter is known,
  a window can stay open when no recorder's filter touches its range (decision O3).
- **Ports and cards** (ISA, IOX, Unibus registers): as in the ISA design, a card or device is
  wrapped only while some filter names it.
- **NCR 5380 log text** must only be built when the log flag is on. This is part of the SCSI
  work: today it costs something even with tracing off.

### 3.5b Transfers

A trace can group its records into what a user calls them: a LOAD, a SAVE, a disk command, a
printed line. Such a trace is an `IBusTransferSource`; the commands, the MCP tools and the window
read the same list. A `BusTransfer` has its name, device, channel, byte counts each way, the data
bytes, start and end, how it went, how it ended, whether that was an error, and its steps.
`BusTraceWriter` (`Machines.Base`) writes records and transfers as text, CSV or JSON.

The IEC bus has it (`Buses.IEC/src/IecTransferReader.cs`). It is fed as the records are made, not
from the store, so a transfer stays whole when the store has dropped its first bytes. It keeps the
newest 1,000 transfers and 4 MB of data bytes; clearing the trace clears both.

**Fast serial.** The C128 hands a fast byte over whole, from the serial register of one chip to
that of the other, so its bits are not on the lines. The machine tells the bus with
`IECBus.NoteFastByte`. Two of these bytes are no data (seen in every recording of 2026-12-27): the
one the C128 sends before ATN, and the one (00h) a fast drive answers with when it is told to
listen.

**A file moved without the bus.** The machine tells the bus with `IECBus.NoteShortcut`: LOAD or
SAVE, device, name, bytes, and what went wrong.

### 3.6 Ring size and lost records

- **Ring size.** Each recorder defaults to 64K records (3 MB) for the window. The CLI and MCP set
  it with `--ring N`. The payload ring defaults to 1 MB.
- **Two modes when the ring is full** (decision O2):
  - *keep newest*: overwrite the oldest record and count what was lost;
  - *stop when full*: keep the first N records and count what was refused.

  The window always uses keep newest.
- **Two stores on the IEC bus** (O2 as changed for that bus, 2026-12-27). A LOAD of 6,000 bytes
  makes about 170,000 line changes and 6,000 bytes. The line changes therefore have a store of
  their own (`IBusTraceSource.LineRecorder`), so they never push out commands and bytes, and each
  of the two stores drops its oldest records when full. Both take their numbers from the one
  counter, so a dump puts them in order again. `--ring` and `--mode` set both. Another bus gets
  the same by one setting: `linesApart: true` in its call of the `TracedBusActivitySourceBase`
  constructor, and `RecordLine` instead of `Record` for its line changes.
- **Lost-records marker.** When records are lost, the next record written is a marker that
  carries the count, so a dump shows exactly where the gap is. `bus.list` still reports the
  counter as well.
- **Shortcut summary.** A shortcut that bypasses a bus (the C64/C128 KERNAL fast load) writes one
  summary record, flagged "seen by a shortcut, not the bus", with the device, the file name (in
  the payload) and the byte count. A trace therefore never silently shows nothing.
- **Markers from the user.** `bus.mark <text>` puts a marker record on every bus that is on, to
  line the trace up with a test step.

### 3.7 Time across buses

- **The order number is exact.** The machine runs on one thread (a house rule), so every record on
  every bus takes the next number. Merging two buses is a merge by order number, and clock
  rounding can never swap two events.
- **The time is the scheduler's**, written in cycles of the clock the machine declares
  (`CpuClockHz`), so dividing by that clock gives seconds. It is not the CPU's own count: until
  2026-12-27 it was, and a C128 in FAST mode, which makes two CPU cycles in one of the bus clock,
  showed every time twice as long. A machine without a scheduler still uses the CPU's count. It is
  not used for ordering. Test: `C128TurboTests.TraceTimes_AreMachineTime_InBothSpeeds`.
  [assumed: the tick is exact enough between scheduler steps. `DeviceScheduler.cs:433` adds whole
  steps. If the tick is coarse inside a CPU batch, the order number still keeps events in the
  right order.]
- **The CPU trace joins in.** The CPU trace (`trace.on`) stamps each traced instruction with the
  same order number. A dump can then show "instruction at 0x1234, then port write 3F8, then
  IRQ 4".

### 3.8 The window with several buses

- **Left side:** the **tree** of buses (built from Parent). Each bus has an on/off box, a filter
  field, and its record and lost-records counts.
- **Right side:** one tab per bus that is on, with today's heat map and list (the heat map only
  for buses that have addresses). There is also a **Timeline** tab that merges every bus that is
  on, by order number: one line per record, coloured by bus, decoded.
- **The window is a recorder like any other.** Closing it switches off only its own recorders. An
  MCP trace on the same bus keeps running.

### 3.8b The IEC Bus window [code]

View menu, "IEC Bus...", when the machine has a serial bus; also the "Transfers..." button of the
Bus Activity window. One copy, its own window (`RetroCore.Desktop/IecBusWindow.cs`).

- **Left:** a card for the computer and for each device: its disk, what it is busy with, the lines it
  pulls, and for a drive with its real ROM the track, the motor and the lights.
- **Middle:** the transfers (section 3.5b), newest last. The chosen one shows its steps; one that went
  wrong is red with a sign. "Show" picks a device, a channel, or only those with errors.
- **Lines:** the chosen transfer drawn line by line, low in the colour of whoever pulls it, with the
  bytes above. Quiet times are folded to a strip that says how long. Where fast serial handed bytes
  over whole the lines are hatched. A picture has at most 3,000 line changes; the arrows show the
  next part.
- **Bytes:** the data, or the commands that went with it.
- The buttons run the `bus.*` commands, so the window and a script do the same thing. An error is
  shown in the red strip at the top, with what the command answered.
- `ui.iec.open|close|transfer|show|bytes|lines` and `ui.bus.open|close|select|view` do what the mouse
  does; `ui.state` tells what is shown.
- Times are machine time (section 3.7).

The parts are made for any bus and know nothing of the IEC bus: `BusTransferList`, `BusLinesPanel` and
`BusBytesPanel` (`RetroCore.Desktop/Controls`) over `BusTransferRow`, `BusLinePicture`, `BusTimeScale`
and `BusTransferBytes` (`Machines.Base`). A bus gets them with `IBusTransferSource` (the list) and
`IBusLineSource` (the lines). Only `IecDeviceCard` is for the IEC bus.

`machine.iec.state [device] [--json]` (MCP: `iec_state`) prints what the cards show of a drive. It
reads `IIecDriveStateSource` (`Abstractions/src/Iec/`) through the bus. The built-in drives answer
with whole files and have no head, motor or light, and the command says so.

Tests: `IecBusWindowTests`, `BusLinePictureTests`, `MainWindowFrameTests`, `IecStateCommandTests`.

### 3.9 CLI commands and MCP tools

These are CLI commands, so the MCP can also reach them through `cli_run`:
- `bus.list`: the tree, as in 3.3.
- `bus.on <id> [filter terms] [--ring N] [--mode newest|first]`
- `bus.filter <id> [filter terms]`: replaces the filter. An empty filter clears it.
- `bus.off <id>|all`
- `bus.dump <id>|all [--last N] [--since ORDER] [--raw|--decoded]`: `all` merges every bus by
  order number.
- `bus.clear <id>|all` and `bus.mark <text>`.

MCP tools, named like the CPU trace tools: `bus_list`, `bus_trace_on`, `bus_trace_filter`,
`bus_trace_off` and `bus_trace_dump`. Example:
`bus_trace_on bus=vme filter="addr:0xFF000000-0xFF01FFFF kind:write"`.

House rule for runtime options: every option is also a command-line flag and an ini key of the
CLI host, with a help line. For example, `--bus-trace=scsi0:target:0` starts a trace at boot.

### 3.10 Tests

Each bus gets a test that runs real traffic through the real machine and reads it back through
the `bus.*` commands, not by poking the ring:
- **IEC**: a C64 bit-level LOAD with the shortcut off.
- **ATA**: the PC/AT BIOS reading sector 0 (this also covers ports and IRQ 14).
- **SCSI**: a Sun-3 boot reading SCSI block 0, with a bridge record for the DMA.
- **Econet**: a BBC Econet frame through a loopback.
- **ADB**: a Mac key press.
- **Ethernet**: a Sun-3 ARP frame out and one in.

Each test also checks the cost rule: with no recorder on, the tap field is null.

---

## 4. ND-100

### 4.1 What the legacy bus carries [code, legacy `Emulated.*`]

Where the code is:
- `Emulated.HW/ND/CPU/ND100/` (the CPU), `Emulated.HW/ND/CPU/NDBUS/` (54 files: the device base
  and the devices) and `Emulated.Machines/ND/ND100/` (the machine and its memory/bus).
- The NuGet side has nothing yet. `src/CPU/RetroCore.CPU.ND100` and `Machines.ND100`
  hold only `TODO.md` (status "deferred"). `Chips.NorskData` holds only the octobus adapter chip
  (OBCON).

There is no live "NDBus" class. The old `NDBusMaster` is marked obsolete
(`Emulated.HW/ND/CPU/NDBUS/NDBusMaster.cs:21`). The bus today is `ND100Memory`, which implements
`ISystemBus` (`Emulated.Machines/ND/ND100/ND100Memory.cs:69`), together with `ND100Machine` for
clocking and interrupt acknowledge.

The devices on that bus (by file name in `NDBUS/`):
- discs: Hawk, SMD, Winchester, a SCSI disc controller;
- Ethernet II, HDLC, terminals;
- floppy (DMA and programmed I/O);
- line printer, mag tape, paper tape reader and punch;
- RTC, rack controller, memory parity, Nord-50;
- the ND-500 interface (3022) and the octobus.

What the bus carries:
- **IOX** (the instruction that reads and writes device registers). `ReadIOWord` and
  `WriteIOWord` (`ND100Memory.cs:731-752`) find the device by register address with
  `IOPortMapper16.FindDevice` (`src/Core/RetroCore.SystemBus/src/IOPortMapper16.cs:27-46`;
  the first match wins), then call it. Each access already goes to the memory streamer as a port
  read or write, at one null check when off.
- **Memory**, in 16-bit words: `ReadMemory16` and `WriteMemory16` (`ND100Memory.cs:679-690`), also
  streamed.
- **DMA.** Every device uses `NDBusDeviceBase.DMARead` / `DMAWrite`
  (`Emulated.HW/ND/CPU/NDBUS/NDBusDeviceBase.cs:592-630`), which call the same memory path. A depth
  counter marks DMA **writes** so a trace can tell them apart. DMA **reads** are not marked
  (`:590`).
- **Interrupts.** Only levels 10 to 13, held as bits on each device
  (`NDBusDeviceBase.cs:259-277`). Raising one means the device sets its own bit, so there is no
  central point. The machine ORs all the devices' bits on every clock (`ND100Machine.cs:640-707`).
- **IDENT** (interrupt acknowledge). `ND100Machine.IdentIODevice(level)`
  (`ND100Machine.cs:776-804`) walks the devices in **registration order**. The first device with
  that level pending answers with its ident code. This is the one central point for
  acknowledges, and it is not streamed.
- **Device addressing.** Each device turns its thumbwheel setting into a register base, an ident
  code and a level, using its own table. Example, the ND-500 interface: thumbwheel 0-4 gives base
  60 / 1060 / 660 / 760 / 560 and idents 16 / 116 / 36 / 114 / 76 on level 12 (all octal;
  `NDBusND500IF.cs:908-938`). About 21 devices work this way. There is no central table.
- **Conflicts.** Two devices on overlapping register addresses are not refused; the one
  registered first answers. (Read from `IOPortMapper16.InstallDevice` and the scan order, not
  tested.) `RegisterIODevice` refuses only a few named cases (`ND100Memory.cs:193-256`).
- **ND-500 interface (3022) and octobus.** For their registers, both are ordinary IOX devices.
  Their shared memory (MPM) is device RAM mapped into ND-100 physical memory
  (`ND100Memory.cs:142-143`, write hooks at `:503-590`). Octobus **frames** never touch the
  ND-100 bus: they travel between station objects on an `OctobusFabric`.
- **Existing traces:**
  - the memory streamer (above);
  - a `TraceMpmWrites` flag;
  - `MpmAccessTrace` / `TracingRam` (`Emulated.HW/Memory/MpmAccessTrace.cs`), a RAM subclass that
    costs only when installed;
  - per-device transfer rings and compile-time logs.
- **Slots.** The code has no slot or crate position, only the thumbwheel. `NDBusRackController`
  exists but was not read.

### 4.2 How it fits the model

| ND-100 part | In the model |
|---|---|
| Memory | bus `mem`, space 0, width 2 (words). DMA records name the device as Member and use the kinds DMA read and DMA write (both, not only writes as today) |
| IOX | bus `iox`. Address = register address, Member = device. A filter `addr:` compiles to a 64K-bit map; `member:` names devices |
| Interrupt levels 10-13 | bus `irq`: one record when a device's level bit goes up or down. Address = level, Member = device (decision O9 decides where this is caught) |
| IDENT | kind "interrupt acknowledge" on `irq`. Address = level, Value = ident code, Member = the device that answered |
| ND-500 interface (3022) | a bridge: its IOX registers on `iox`, and its shared-memory accesses from both CPUs on `mem`. One access seen on both sides carries the same order number |
| Octobus | bus `octobus`, kinds frame sent and frame received. Address = station number, bytes in the payload ring. Parent = the card that carries it |
| SCSI disc controller | its own `scsi` child bus under `iox`, if the controller drives a SCSI bus object [assumed: not read] |

What the port must change so the trace tells the truth (decision O6):
- **One bus object for everything a device does**: IOX dispatch, DMA, interrupt raise and clear,
  and IDENT. Today raise and clear are bit flips inside each device, so a tracer could only guess
  from the ORed bits.
- **Report overlapping register addresses**, instead of letting the first device win silently.

### 4.3 Thumbwheels and crate slots, compared with ISA cards

A thumbwheel is the ND-100 version of an ISA jumper: a small switch whose positions come from the
device's manual. Each position fixes the register base, the ident code and the interrupt level
together. The ISA design's card model fits directly:
- `[IsaJumper]` becomes a "thumbwheel" setting, with the real positions as the choices. The card's
  resource function returns (register range, ident, level) for the chosen position before the
  card is built, so two cards can be checked against each other before boot.
- A **crate slot** number is a separate setting: the card's physical place in the crate.
  [assumed: on a real ND-100, when two devices on one level both want service, the one nearer the
  CPU in the crate answers IDENT first. This must be checked in the ND-100 hardware and I/O system
  manuals before it is built. Today the emulator uses registration order instead.] If that is
  right, the slot order is the IDENT priority, and the model should search for the ident in slot
  order. That would make the slot a real setting, not just a label (decision O8).
- The dropdowns, conflict warnings, shared ROM folder and config section can reuse the ISA code
  with a different bus kind.

---

## 5. PDP-11 (Unibus and Q-bus)

### 5.1 What exists [code, legacy `Emulated.*`]

Search: folders and class names for PDP11, Unibus, Qbus and LSI11 across `Emulated.*`.

- **CPU**: about 11 000 lines in `Emulated.HW/DEC/CPU/PDP11/`. Models 11/03 to 11/44 and later
  are listed. The machine fixes the 11/70 (`Emulated.Machines/Digital/PDP11/PDP11Machine.cs:86`).
- **Unibus devices**: in `Emulated.HW/DEC/UniBus/`: DL11, DZ11, DUP11, KW11-L, KW11-P, RK11, RL11,
  RP11, TM11, TU58, PC11, LP11, VT11, VG11 and DEUNA, plus `UniBusCpuMem` (the CPU register
  addresses in the I/O page).
  - LP11, TU58 and KW11-P are commented out (`PDP11Memory.cs:130-135`, `:230`).
  - DEUNA is never added: its field is declared as a TM11 (`PDP11Memory.cs:55`).
- **No Q-bus code.** There is no Q-bus or LSI-11 class. The only Q-bus mention is a comment in
  `UniBusDUP11.cs`.
- **NuGet**: `src/CPU/RetroCore.CPU.PDP11` and `Machines.PDP11` hold only `TODO.md`
  (status "deferred").
- **Documents**: `TOVERIFY/PDP11/` holds documents, including a migration guide from the Unibus
  to `SystemBus`. It was not read for this document, and should be read before the port is
  briefed.

**There is no bus class.** `PDP11Memory` is the bus:
- **Address decode** is `FindMemoryBank` (`PDP11Memory.cs:351-379`). Below 17000000 (octal) is
  RAM; above that, the device list is walked in order. Devices move their base into the 22-bit
  I/O page (`UniBusDeviceBase.cs:199`).
- **Reads and writes.** Writes go through one call with an "is byte" flag (`PDP11Memory.cs:424`,
  `:444-450`); reads are at `:505-525`. So the word write (DATO) and byte write (DATOB) differ
  only by that flag, and the read-then-write cycle (DATIP) does not exist.
- **Bus timeout.** An access nobody answers raises a trap to 4 (`PDP11Memory.cs:433-436`,
  `:509-510`).
- **Interrupts.** A device calls `GenerateInterrupt(vector, priority, delay)`
  (`UniBusDeviceBase.cs:601-607`), which goes **straight to the CPU**. The CPU keeps a table by
  vector (`CPUPDP11.Interrupts.cs:30-117`). There are no BR request lines, no grant and no chain
  from card to card. The default priority is 3 (`UniBusDeviceBase.cs:213`).
- **DMA.** Devices raise word-read and word-write events after mapping the address
  (`UniBusDeviceBase.cs:429`, `:474-514`). There is no NPR request or grant.
- **The 11/70 Unibus map** lives in the CPU (`CPUPDP11.VMM.cs:513-528`, 31 map registers).
- **No slots or backplane**, and no tracing of bus cycles: the per-access log lines are commented
  out (`PDP11Memory.cs:442`, `:517`).

### 5.2 What a Unibus trace must show [manual, not checked]

Sources: DEC's *PDP-11 Bus Handbook* (1979), *PDP-11 Peripherals Handbook* (1976) and
*PDP-11/70 Processor Handbook*. None were opened for this document.
- **Data cycles**, chosen by the two control lines C1 and C0:
  - DATI: read a word;
  - DATIP: read and keep the bus for the write that follows (read-modify-write);
  - DATO: write a word;
  - DATOB: write a byte.

  The Unibus has 18 address lines.
- **The I/O page** is the top 8 KB of the address space, where device registers live: 160000-177777
  (octal) on a 16-bit machine, 760000-777777 on the 18-bit Unibus, and 17760000 and up with
  22-bit memory.
- **Bus masters and DMA.** A device asks with NPR, gets the grant NPG, takes the bus (SACK, BBSY),
  and then runs DATI / DATO cycles itself.
- **Interrupts.** Four request lines BR4-BR7. The grants BG4-BG7 pass from card to card, and the
  card nearest the CPU wins. The device then puts its **vector** on the data lines (INTR).
- **Timeout.** No reply (SSYN) within about 10-20 microseconds gives a trap to 4.
- **The 11/70 Unibus map** turns a Unibus address in the top part into a 22-bit memory address
  using the map registers. A DMA transfer therefore has both a Unibus address and a memory address.

Q-bus (LSI-11, 11/23 and later). Source: DEC's *Microcomputer Interfaces Handbook* (1981), not
checked.
- Address and data share the same lines (BDAL), with 16, 18 or 22 address bits.
- Cycles: DATI, DATO(B), DATIO(B), plus block-mode DATBI / DATBO on 22-bit systems.
- BBS7 marks the I/O page.
- Interrupt requests are BIRQ4-7, acknowledged through a chain (BIAKI / BIAKO).
- DMA uses BDMR / BDMG.

### 5.3 How it fits the model

| Bus event | Record |
|---|---|
| DATI / DATIP / DATO / DATOB | bus `unibus` (or `qbus`), kind read or write, width 2 or 1, flag "read-modify-write" for DATIP, flag "I/O page". Member = the bus master (0 = CPU, otherwise the DMA device) |
| Block transfer (Q-bus) | one record per word, flag "block" |
| NPR request / grant | kinds "bus request" / "bus grant", Address = NPR, Member = device |
| BR4-BR7 | kind "interrupt request", Address = level 4-7, Member = device. Then "interrupt acknowledge" with Value = vector |
| Timeout | the cycle's record with the "timeout" flag. The trap shows in the CPU trace |
| Unibus map (11/70) | a bridge: one record on `unibus` (18-bit address) and one on `mem` (22-bit address), with the same order number |
| RESET instruction | kind "line change", Address = INIT |

A filter on the I/O page compiles to one bit per word of the 8 KB page. Masters and levels
compile to masks.

What the port must change so the trace tells the truth (decision O6):
- A Unibus object that every device uses for its register window, its DMA and its interrupt
  requests.
- The CPU takes the vector from the bus at acknowledge, rather than a device calling the CPU
  directly.
- Byte writes and word writes stay separate cycles all the way to the device.

Which cycles and models to cover is decision O10.

### 5.4 Slots, compared with ISA cards

Unibus and Q-bus devices are set with jumpers or switches: the register address (CSR), the
vector, and sometimes the BR level. That is the same idea as ISA jumpers and ND-100 thumbwheels,
so the card model's resource function returns (register range, vector, level).

The physical position matters. [manual, not checked] Grants pass from card to card along the
backplane, so the card nearer the CPU wins at the same level, and an empty slot in the chain needs
a grant card. A slot number in the configuration therefore sets interrupt and DMA priority, as on
the ND-100 crate. DEC's backplanes (for example the DD11 series) and their SPC slots (slots for
small peripheral controllers) would be the slot list of a Unibus machine (decision O8).

---

## 6. Mac

What exists [code]:
- **CPU bus**: a flat `SystemBus` on the Mac Classic (`MacClassicMachine.cs:1249`) and on the
  IIci (`MacIIciMachine.cs:1308`), registered as "Memory" by the base. No space calls were seen
  [assumed: one default space].
- **SCSI**: a `SCSIBus` with the NCR 5380 model (`MacClassicMachine.cs:1196-1199`,
  `MacIIciMachine.cs:1210-1218`). Not registered. The SCSI chip model is a port of another
  emulator's code (its header says so).
- **ADB**: an `ADBBus` with either a simple ADB modem model, or a model that runs the real PIC
  firmware on its own private `SystemBus` (`MacIIciMachine.cs:1253-1269`, `:1283`). Line events
  only.
- **Floppy**: `SWIM1Controller` (`MacClassicMachine.cs:1322`, `MacIIciMachine.cs:1225`). No
  traffic events.
- **Serial**: a Z8530 SCC (`MacIIciMachine.cs:1180`) with register-access events. The Classic's
  mouse uses the SCC's DCD lines (`MacClassicMachine.cs:1885`).
- **NuBus**: not modelled (`MacIIciMachine.cs:195-218`).

How it maps:

| Id | Kind | Parent | Notes |
|---|---|---|---|
| `mem` | Memory | - | flat |
| `scsi0` | Scsi | `mem` | register it; build the 5380 log text only when logging is on |
| `adb` | Adb | `mem` (through the VIA) | records: line changes, plus decoded commands (Talk / Listen / Flush / Reset, device address, register, bytes). With the PIC firmware model, its private bus can be a child `adb.pic` |
| `floppy` | Floppy | `mem` | later: head, track, sector found, bytes |
| `scc` | Serial | `mem` | later: bytes per channel, from the existing events |
| `nubus` | Card bus | `mem` | once NuBus cards exist: slots 9-E as members, as on ISA |

## 7. Sun

What exists [code]:
- **Address spaces** on one `SystemBus`:
  - Sun-2: OBMEM, OBIO, MBMEM, MBIO and control (`Sun2Machine.cs:904-958`). Multibus (model 120)
    or VME (model 50) is reached only through the MBMEM and MBIO spaces.
  - Sun-3: OBMEM, OBIO, VME D16, VME D32 and function-code 3 control
    (`Sun3Machine.cs:2351-2390`).
  - Sun-4c: OBMEM and OBIO; the VME spaces are declared as absent (`Sun4cMachine.cs:2317-2369`).
    SBus slot 1 is a fast-memory range in OBIO (`:2501`, `:2513`). There is no SBus class.
  - Sun-4m: one physical space plus the MicroSPARC fetch / data / cached / uncached spaces
    (`Sun4mLxMachine.cs:768`, `:801-809`; `Sun4mSs5Machine.cs:810`).
  - On every model, the trace loses the space number (inventory row 1a).
- **SCSI**:
  - Sun-2: its own board on its own `SCSIBus` (`Sun2SCSIBoard.cs:248`).
  - Sun-3: the 5380 board (`Sun3SIBoard.cs:711-712`), **the only registered SCSI bus**.
  - Sun-4c and Sun-4m: ESP boards on `SCSIBus` (`SunESPBoard.cs:562`), not registered. The ESP
    model is a port of another emulator's code (its header says so).
- **Ethernet**: the Sun-3 LANCE is registered with the Ethernet manager (`Sun3Machine.cs:847`).
  The Sun-4c and Sun-4m LANCE are not. The Sun-2 3Com card is commented out
  (`Sun2Machine.cs:823`).
- **DMA paths**: Sun-3 device DMA through the MMU (`Sun3Machine.cs:1185+`); Sun-4c ESP DMA
  (`Sun4cMachine.cs:62`, `:323-328`); the Sun-4m IOMMU and DMA2 (`Board/Sun4mDma2.cs:105-108`).
  None has hooks.
- **SBus slots** (Sun-4m): `Board/Sun4mSbus.cs:115-118`, no hooks.
- **Interrupts**: an interrupt register on each machine; on Sun-4m, `SlavioIntCtl.OnIplChanged`.
- **Serial**: two SCCs on each machine.

How it maps:

| Id | Kind | Parent | Notes |
|---|---|---|---|
| `mem` | Memory, with spaces | - | fix the space number first; then `space:obio` or `space:vme_d16` filters work |
| `vme` / `multibus` | memory view of the VME or Multibus spaces | `mem` | not a separate object, but a named view that filters on its spaces. `bus_trace_on bus=sun3.vme` means "mem, spaces VME D16 and D32" |
| `sbus` | Card bus | `mem` | Sun-4m: slots as members once cards exist; the slot's address range gives the member |
| `dvma` / `iommu` | Bridge | `mem` | one record for the device address and one for the physical address, with the same order number |
| `scsi0` | Scsi | `sbus` (Sun-4c/4m) or `vme` / `mem` | register it on every model |
| `eth0` | Ethernet | `sbus` or `mem` | needs a frame tap in the Ethernet manager, and every LANCE registered with it |
| `irq` | Irq | - | interrupt level changes from the interrupt register / SLAVIO |

---

## 8. Phased plan

**Phase 0** (small fixes, no new model) was done on 2026-11-15.

**Phase 1: the core.**
- The record (3.2).
- The recorder with its ring, lost-records marker and two modes (3.6).
- The tap, with the union filter and fan-out (3.5).
- The filter text and its compilers for memory, ports and IEC (3.4).
- The registry extended with id, parent, spaces and members.
- The `bus.*` commands and MCP tools (3.9).

Memory and IEC come first. Tests:
- port writes from a CPU program on the memory bus;
- a C64 bit-level LOAD on the IEC bus;
- the fast-load summary record;
- "no recorder means the tap is null".

**Phase 2: the existing buses move over.**
- ATA, SCSI and Econet move onto the recorder, and their decoders run when the trace is read.
- One real-traffic test for each (3.10).
- The window becomes a tree with several buses on and a Timeline tab (3.8).

**Phase 3: ISA.** As phase 4 of `isa-plugin-cards-design.md`, built on this model:
- port accesses per card;
- memory windows;
- IRQ requests and the vector the 8259 hands out;
- DMA with its channel and terminal count.

**Phase 4: more buses.**
- a frame tap in the Ethernet manager;
- ADB with decoded commands;
- DVMA / IOMMU bridge records;
- the Sun named views (VME, Multibus);
- SBus slots as members;
- octobus frames on the ACCP machine;
- SPI exchanges.

**Phase 5: ND-100 and PDP-11**, as part of their ports:
- one bus object per machine that every device uses (sections 4.2 and 5.3);
- thumbwheel and jumper settings, and slot positions, on the card model.

---

## 9. Open decisions for the owner

**O1. How the window shows several buses at once.**
- (a) One window. On the left, a tree of the machine's buses with an on/off box for each. On the
  right, one tab per bus that is on, plus a "Timeline" tab listing every bus's events in the
  order they happened. Cost: more window work than today.
- (b) One window per bus, as today, opened as many times as needed. Cheap, but you cannot see
  events on two buses in their real order.
- Recommended: (a).

**O2. What happens when a trace's buffer is full** (for the CLI and MCP; the window always keeps
the newest).
- (a) Stop recording: keep the first N events and count how many were refused. Good for "what
  happens after I press this key", because the start is never lost.
- (b) Keep the newest N events and throw away the oldest. Good for "what happened just before it
  crashed".
- Recommended: (a) by default, with a switch for (b) on every trace.
- Changed for the IEC bus on 2026-12-27: two stores, one for commands and bytes and one for line
  changes, and each drops its oldest first. See 3.6. The other buses keep (a).

**O3. Tracing memory slows the whole machine.** Today, as soon as anyone watches the memory bus,
the CPU stops using its fast direct path to RAM for all of RAM, even if you only want one I/O
address.
- (a) Keep the fast path open for every RAM range the trace's filter does not touch. The machine
  stays fast when you trace I/O. Cost: more code in the bus.
- (b) Keep today's rule: any memory trace closes the fast path everywhere. Simple, but slow.
- Recommended: (a).

**O4. When the "what does this mean" decoding runs**: turning line changes into "LOAD file from
drive 8", or SCSI phases into "READ block 0".
- (a) When the trace is read (in the window, the dump command or the MCP). The running machine
  only stores raw events, so tracing costs less, and the same capture can be shown raw or
  decoded.
- (b) While the machine runs, as the existing decoders do today. Easier to move over, but the
  machine pays for it, and only one decoder can be attached per bus.
- Recommended: (a).

**O5. Bus names used by the MCP and the CLI.**
- (a) Short names chosen by each machine and unique inside it: `scsi0`, `vme`, `iec`. A prefix
  with the machine name (`sun3.vme`) is also accepted and checked.
- (b) Always the full path, with the machine name.
- Recommended: (a).

**O6. ND-100 and PDP-11 ports: how devices talk to the rest of the machine.**
- (a) Every device does its register accesses, DMA and interrupt requests through one bus object,
  as on the real machines. The trace then sees everything, and interrupt priority can follow the
  card's slot. Cost: the legacy devices must be changed as they are ported. Today ND-100 devices
  set their own interrupt bits, and PDP-11 devices call the CPU directly.
- (b) Keep the legacy calls, and add a trace call inside each device. Less change, but every
  device must remember to make the call, and slot priority cannot be modelled.
- Recommended: (a).

**O7. Which buses come first after the core (phase 1).**
- (a) Memory and IEC first (they already work, and the IEC complaint is open). Then ATA, SCSI
  and Econet, then ISA, then Ethernet, ADB and the Sun views.
- (b) ISA first, because it is the next big piece of PC work, then the rest.
- Recommended: (a). ISA's own phases 1-3 (cards, configuration) come before its trace anyway.

**O8. ND-100 crate slots and PDP-11 backplane slots: real setting or label?** When two cards ask
for attention on the same interrupt level, the real machines are believed to serve the card
nearest the CPU first (still to be checked in the manuals). Today the emulator serves whichever
device was added to its list first.
- (a) Each card gets a slot number in the configuration, and that slot decides who is served
  first, as on the real machine. Traces then show the real priority. Cost: a slot list per
  machine taken from its manual, and the configuration window must show it.
- (b) The slot is only a label. Priority stays "first added wins". Cheaper, but a program that
  depends on priority can behave differently from the real machine, and the trace shows the
  emulator's order rather than the hardware's.
- (c) No slots. Thumbwheel and jumper settings only, as today.
- Recommended: (a), once the manuals confirm the rule. Until then the slot is stored but has no
  effect.

**O9. ND-100: where an interrupt request is caught for the trace.**
- (a) The device raises and clears its interrupt through one bus call, which records it at the
  moment it happens. Exact timing. Cost: the device code changes (this is part of O6 (a)).
- (b) The bus compares all the devices' interrupt bits once per clock and records any change. No
  device changes, but the record arrives up to one clock late, and a request that is raised and
  cleared within one clock is never seen.
- Recommended: (a).

**O10. PDP-11: which bus and which details to model first.**
- (a) The Unibus of the 11/70 (the model the legacy machine runs), with every cycle kind (word
  read, read-then-write, word write, byte write), DMA requests and grants, BR4-BR7 with vectors,
  timeouts and the Unibus map. The Q-bus comes later on the same model. Cost: the CPU's
  read-then-write instructions must issue the read-then-write cycle, which the legacy code does
  not have.
- (b) Both buses at once (11/70 Unibus and an LSI-11 or 11/23 Q-bus). Covers more software
  sooner, but doubles the bus work before anything runs.
- (c) Only the cycles the legacy code has today (read, word write, byte write), with interrupts
  recorded where the device hands them to the CPU. Fastest, but the trace cannot show DMA
  arbitration or interrupt priority, and the missing read-then-write cycle stays missing.
- Recommended: (a).

**O11. ND-500 and octobus traffic in an ND-100 trace.**
- (a) Their own buses as children of the ND-100 bus: the 3022 interface as a bridge (its
  registers on IOX, its shared memory seen from both CPUs), and the octobus as a frame bus with
  station numbers. Both CPUs' views line up by order number. Cost: the octobus fabric needs a
  tap, and the shared memory needs records from the ND-500 side.
- (b) Only what the ND-100 sees: register accesses and shared-memory accesses from the ND-100
  side. Simple, but octobus frames and ND-500 memory accesses stay invisible, and today's
  separate MPM trace stays a separate tool.
- Recommended: (a).

## Decisions (Ronny, 2026-11-12)

- O1: **one window per bus**, as today. No merged timeline window.
- O3: **keep the memory trace as it is** (the CPU's fast path to RAM closes while a memory trace
  runs). Tracing is only switched on for specific debugging, so the slowdown is accepted; do not
  add the more complex "fast outside the filter" path unless it can be done without risk.
- O5: short bus names per machine (`scsi0`, `vme`) - taken as recommended.
- O6: **one bus object** for the ND-100 and PDP-11 ports. Ronny says the ND-100 code already
  routes everything through one bus object. Re-checked against the code 2026-11-12:
  - Right: device registers (IOX/IOXT), CPU memory and DMA all pass through `ND100Memory`
    (`Emulated.Machines/ND/ND100/ND100Memory.cs`), which is the machine's `ISystemBus`.
  - Correction: interrupt requests DO have a central point. `ND100Machine.ClockIODevices`
    (`Emulated.Machines/ND/ND100/ND100Machine.cs`) gathers every device's interrupt bits once per
    tick into one word for the CPU. Limits: after that you cannot tell which device set a bit, and
    a bit set and cleared between two ticks is never seen.
  - Correction: overlapping device addresses ARE refused on the normal path
    (`ND100Machine.FindIoAddressClash`); only direct registration (the constructor's own devices,
    tests) skips the check, and equal ident codes on different addresses are not refused (except
    Ethernet).
  - Right: IDENT answers with the first device in registration order, not by slot position.
  - Right: DMA is not marked as DMA in the trace (the flag exists but is never passed).
  - The earlier "not refused / no central point" text matches the obsolete `NDBusMaster.cs`,
    which nothing uses any more.
- O7: **ISA first**, built with the new tracing from the start; the older buses follow.
- O8: slot position decides interrupt priority once the manuals confirm it - taken as
  recommended.
- O11: ND-500 and octobus traffic as their own buses - taken as recommended.
- O2: a full buffer **keeps the first records** by default; a setting keeps the newest instead.
  The dump always says how many were lost. **Changed for the IEC bus on 2026-12-27:** it has two
  stores, one for commands and bytes and one for line changes, and each drops its **oldest** first.
  The other buses are as decided here.
- O4: raw events are **decoded when the trace is read**, not while the machine runs.
- O9: ND-100 interrupt requests are **recorded when a device raises them**, in the one helper
  every device uses; the three places that set the bits directly change to use the helper.
- O10: PDP-11: the **11/70 Unibus in full first** (cycles, byte writes, DMA, the four request
  levels with vectors, the I/O page, the Unibus map); Q-bus later.
