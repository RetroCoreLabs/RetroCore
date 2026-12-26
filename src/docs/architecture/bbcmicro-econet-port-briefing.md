# BBC Micro — Econet port briefing

Status: **planning + Phase 1 in progress** (2026-06-24). Authoritative plan for adding
Acorn Econet networking to `Machines.BBCMicro`. Read this before touching Econet code.

Econet = Acorn's cheap LAN. Each station has a **Motorola 6854 ADLC** (HDLC frame
controller) wired to a two-wire (CLK + DATA) open-collector bus. Stations exchange
frames via a **four-way handshake**; a file server (station 254) provides disc over
the net via the **ANFS** ROM on each client. Modern emulators bridge the bus over IP
using **AUN** (Acorn Universal Networking, UDP).

## Reference sources (clean-room — cite, never copy)

- **MC6854 ADLC:** MAME `src/devices/machine/mc6854.cpp` + `.h`. Full register/behaviour
  spec extracted into this briefing (below) and the chip's code comments.
- **Econet bus:** MAME `src/devices/bus/econet/econet.cpp` (wired-AND CLK/DATA),
  `bus/acorn/system/econet.cpp` (ADLC↔bus wiring; registers at the machine's SHEILA).
- **AUN / protocol:** `E:\Dev\RetroDocs\Internal\RetroFS-planning\BBC-Econet-AUN-Technical-Specification.md`
  (AUN packet format, station↔IP map, four-way handshake, a C# skeleton) +
  `BBC-Echonet.md`.
- **In-repo template:** `src\Buses\RetroCore.Buses.IEC\` — the Econet bus
  package MIRRORS this exactly (wired bus + device base + host adapter + controller +
  passive sniffer + named-delegate two-tier debug hooks). See
  [[reference_bus_debug_hooks]].

## MC6854 ADLC — register map (clean-room from MAME mc6854.cpp)

Two address lines → 4 CPU locations. `CR1.AC` (bit 0) multiplexes offset 1 and offset 3.

| Offset | AC | Read | Write |
|---|---|---|---|
| 0 | – | Status Register 1 (SR1) | Control Register 1 (CR1) |
| 1 | 0 | SR2 (when `SR1.S2RQ`) | Control Register 2 (CR2) |
| 1 | 1 | — | Control Register 3 (CR3) |
| 2 | – | Rx FIFO (pop)         | Tx FIFO (push, "continue") |
| 3 | 0 | — | Tx FIFO (push, "last" → terminate frame) |
| 3 | 1 | — | Control Register 4 (CR4) |

- **CR1:** b0 AC, b1 RIE, b2 TIE, b3 RDSR(rx-dma), b4 TDSR(tx-dma), b5 DISC(discontinue rx),
  b6 RxRESET, b7 TxRESET. Reset value `0xC0` (both resets set).
- **CR2:** b0 PSE, b1 TWOBYTES, b2 FMIDLE, b3 FCTDRA, b4 TxLAST, b5 clear-rx-status,
  b6 clear-tx-status, b7 RTS.
- **CR3:** b0 LCF, b1 CEX(16-bit control), b2 AEX(extended addr), b3 IDL0, b4 FDSE(flag-detect),
  b5 LOOP, b6 TST, b7 DTR.
- **CR4:** b0 TWOINTER, b1-2 TxWL(word len 5-8), b3-5 RxWL, b5 ABT(abort), b6 ABTEX, b7 NRZ.
- **SR1:** b0 RDA(rx data avail), b1 S2RQ(SR2 has bits), b2 FD(flag detected), b4 CTS,
  b5 TxU(tx underrun), b6 TDRA(tx data reg avail), b7 IRQ.
- **SR2:** b0 AP(address present), b1 FV(frame valid/end), b2 RxIdle, b3 RxABT(abort),
  b4 ERR(crc), b5 DCD, b6 OVRN(rx overrun), b7 RDA2(copy of RDA).
- **IRQ** (SR1.b7) = `TIE & (TxU | (TDRA & !TDSR))` `| RIE & (S2RQ | CTS | (RDA & !RDSR) | <any SR2 bit>)`.
- **FIFOs:** 3 bytes each. Tx entry carries a "last" marker (write via offset 3) that closes
  the frame (CRC + closing flag). Rx entries carry "last"(FV) + "address"(AP) markers.

**HLE shortcut we use first:** the ADLC's **frame-level interface** — accumulate CPU Tx
bytes into a frame, fire `OnFrameTransmitted(frame)` when "last" is written; deliver an
inbound frame via `InjectFrame(frame)` which pre-fills the Rx FIFO and refills as the CPU
reads. This is exactly MAME's `out_frame_cb` / `send_frame()`. Bit-level (`txd`/`rxc`,
zero-insertion, CRC-CCITT) is deferred to an LLE pass — the BBC NFS/ANFS ROM only needs
the byte/frame + status/IRQ behaviour to run the four-way handshake itself.

## Econet wire + protocol

- **Bus:** two open-collector lines (CLK, DATA); a line is high only if ALL stations release it
  (wired-AND). For HLE we route **whole frames** by destination address; the wired-AND
  bit bus is the later LLE path.
- **Addressing:** dest-stn, dest-net, src-stn, src-net (station 1-254, 255 = broadcast; net 0-127).
  Port byte selects the service: `0x90` file server, `0x9C` bridge, `0x9E` print server, `0xD0-DF` others.
- **Four-way handshake** (the ROM drives this through the ADLC): **Scout** (header+port+control)
  → **Scout-Ack** → **Data** (header+payload) → **Final-Ack**.
- **AUN over UDP** (Phase 4): UDP/32768; packet = `type(1)` (01 bcast / 02 unicast / 03 immediate /
  04 ack) `port(1) control(1) pad(2) seq(4 LE) payload`. Station↔IP map (last octet convention).

## Phased plan

- **Phase 1 — MC6854 ADLC chip** (`Chips.Motorola`, new). Clean-room register + FIFO + IRQ +
  frame-level interface; named-delegate `Mos…`-style callbacks; NUnit tests (register R/W via
  AC, SR1/SR2/S2RQ, FIFO + markers, IRQ gating, frame round-trip). **In progress.**
- **Phase 2 — `Buses.Econet` package.** Mirror `Buses.IEC`: `EconetBus` (frame routing by
  station + broadcast), `EconetDevice`, `IEconetHostAdapter`, `EconetController`,
  `EconetBusSniffer` + `IEconetBusMonitor`, `EconetEnums` (named delegates, no EventArgs).
- **Phase 3 — Wire into `BBCMicroMachine`.** Replace the `$FEA0-$FEBF` stub with the ADLC
  (+ `$FEA4` status), IRQ into the merger, configurable station number, ADLC frame ↔
  `EconetBus`. Two-BBC loopback regression test. Sync PORT-STATUS.
- **Phase 4 — AUN/UDP transport.** Bridge `EconetBus` to UDP so emulator instances / real
  hardware interoperate.
- **Phase 5 — HLE file server + ANFS.** A station answering port `0x90` (`*I AM`, `*CAT`,
  `*LOAD`, `*SAVE`); ANFS 4.21 ROM (staged in `ROMs/`) as a `[MachineRom]` sideways slot.

## Constraints (RetroCore rules)

NO LINQ / `foreach`; explicit `for`. Named delegates only (no `Action`/`Func`/`EventArgs`).
`ChipBase` + `IMemoryDevice` for the ADLC; `MachineBuilder`/SHEILA for wiring (never subclass
the bus). Zero-alloc hot paths. Comment generously, cite MAME file:line for non-obvious
behaviour. Tests must pass before "done"; never mention Claude in commits.
