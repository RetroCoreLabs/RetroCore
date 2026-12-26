# Ethernet host-backend — alignment analysis (PORT-PRI Task 2 remnant)

> Analysis 2026-06-25. How to deliver the one genuinely-missing piece of
> PORT-PRI Task 2 — a host Ethernet backend — by **aligning with the Ethernet
> chips that already exist**, instead of porting the legacy
> `IEthernetBackend`/`PcapEthernetBackend`/`NetworkServer` design that predates them.

## 1. Current state (verified)

The NuGet ecosystem **already has the Ethernet controller chips**, each with a
consistent frame-I/O seam — a TX event (chip → wire) and an RX inject (wire → chip):

| Chip | File | TX seam | RX seam |
|---|---|---|---|
| `Am7990Lance` (AMD LANCE) | `Chips.Amd/src/Am7990Lance.cs` | `event PacketTransmitDelegate OnPacketTransmit(byte[] data, int length)` (:261/:266) | `EnqueueReceivedPacket(byte[] data, int length)` (:1411), `ReceivePacket(buffer,length)` (:1054) |
| `Intel82586` | `Chips.Intel/src/Intel82586.cs` | `event PacketTransmitDelegate OnPacketTransmit(byte[] packet, int length)` (:97) | `ReceivePacket(...)` |
| `E3C400` (3Com Multibus) | `Chips.ThreeCom/src/E3C400.cs` | `event PacketTransmitDelegate OnPacketTransmit(byte[] packet, int offset, int length)` (:161) | `bool ReceivePacket(byte[] packet, int offset, int length)` (:349) |
| `SunLance` (Sun wrapper of Am7990) | `Chips.Sun/src/SunLance.cs` | inner `Chip.OnPacketTransmit` | inner `Chip.EnqueueReceivedPacket` |
| `SunOBIE` / `EthernetE3C400` (Sun wrappers) | `Chips.Sun/src/` | inner chip's `OnPacketTransmit` | inner chip RX |

**Who wires a NIC today:**
- **Sun-3** (`Sun3Machine.cs:497`): `_lance = new SunLance(0x0012_0000, …)` — the OBIO
  LANCE "le", IPL 3, the PROM's `le` boot device. Ticked at `cpuHz/64` (:644).
- **Sun-4m** (`Sun4mMachine.cs:971`): `new SunLance(Sun4mLanceBase, …)`.

**The gap:** nothing subscribes `Am7990Lance.OnPacketTransmit`, and nothing calls
`EnqueueReceivedPacket`. So the chip's register/DMA emulation is complete, but every
transmitted frame is **dropped on the floor** and **no frame is ever received** —
there is no host-side "wire". That is the only missing piece.

The legacy `ConnectionManager` / `ICharacterDevice` / `NetworkServer` / TCP / modem
parts of Task 2 are already **superseded** (`CharacterDeviceManager` +
`ICharacterDeviceRegistry` + `Transports.Tcp`/`Transports.Modem`) — see the STATUS
banner in `PORT-PRI.MD`. `HDLCFrame` is unrelated (serial framing for ND-100/X.25;
BBC Econet has its own MC6854 ADLC + `Buses.Econet`).

## 2. Aligned design (manager-based — the STANDARD way)

Frame routing lives in one place — an **`EthernetManager` on `MachineBase`**, symmetric
to the block `StorageManager` and the byte-stream `CharacterDeviceManager`. A NIC
implements (directly or via a thin adapter) a uniform **`IEthernetController`** contract
and registers with the manager; the manager routes its traffic to/from the host backend.
**The chips do not change** — adapters wrap their existing seam.

```
// Abstractions.Network
delegate void EthernetFrameHandler(byte[] frame, int offset, int length)   // direction-neutral

interface IEthernetController                 (the STANDARD NIC contract)
  string Name { get; }
  event EthernetFrameHandler FrameTransmitted          // guest TX -> manager
  void DeliverFrame(byte[] frame, int offset, int length)   // manager -> guest RX

interface IEthernetBackend                    (the host "wire")
  void Send(byte[] frame, int offset, int length)      // manager -> wire
  event EthernetFrameHandler OnFrameReceived           // wire -> manager
  void Start(); void Stop();  bool IsRunning { get; }

// Machines.Base
class EthernetManager                         (on MachineBase.Ethernet)
  void Register(IEthernetController)          // wires controller.FrameTransmitted -> backend.Send
  void SetBackend(IEthernetBackend?)          // wires backend.OnFrameReceived -> every controller.DeliverFrame
  void Start(); void Stop();  Backend; Controllers

// Network package (native-dep-free)
class NullEthernetBackend : IEthernetBackend  // default (none) — drop TX / no RX; opt-in loopback for tests
// Network.Pcap package (opt-in, SharpPcap)
class PcapEthernetBackend : IEthernetBackend  // bridges a real host adapter
```

**Per-chip adapter (one per controller family, chip untouched):**
`Am7990EthernetController : IEthernetController` (in `Chips.Amd`) wraps an `Am7990Lance`
— subscribes `OnPacketTransmit` → re-raises `FrameTransmitted`, routes `DeliverFrame`
→ `EnqueueReceivedPacket`. (82586 / E3C400 get the same one-file adapter when needed.)

**Machine wiring is now one line:**
```csharp
// Sun3Machine (and Sun4mMachine), after creating _lance:
Ethernet.Register(new Am7990EthernetController("le", _lance.Chip));
```
The host attaches the backend centrally — `machine.Ethernet.SetBackend(new PcapEthernetBackend(...))`
— with **no machine or chip change**. The `(offset, length)` shape is the superset
(E3C400 uses offset); adapters pass `offset = 0`. `Machines.Base` references only
`Abstractions.Network` (not `Network`/`Chips`), so layering stays clean.

## 3. Package layout

- **`IEthernetBackend` + `EthernetFrameReceived`** → `RetroCore.Abstractions`
  (`src/Network/`). Pure zero-dep contract, like the other capability interfaces;
  available to chips, machines, and hosts with no new reference.
- **`NullEthernetBackend`** → new small package **`RetroCore.Network`**
  (impls only; no native deps).
- **`PcapEthernetBackend`** → **`RetroCore.Network.Pcap`** (opt-in,
  references SharpPcap). Keeps the core `Network` package native-dependency-free so a
  machine/host that doesn't want pcap never pulls in the native libpcap/npcap.

## 4. Answers to PORT-PRI Task 2 §Ambiguities

1. **SharpPcap dependency** → isolate in `Network.Pcap`. Core `Network` stays clean.
2. **Scheduler tick source** → N/A for the backend. The *chip* already ticks via the
   Device Scheduler (`Sun3Machine` registers `_lance` at `cpuHz/64`). The backend is
   event/DMA-driven: TX on the chip's transmit event; RX delivered on the pcap capture
   thread and marshalled onto the emulation thread (the machine's input path) before
   `EnqueueReceivedPacket`. No per-cycle clock.
3. **TerminalGui** → N/A. That was the legacy ConnectionManager's character-console
   path, already superseded by `CharacterDeviceManager`. Not part of Ethernet.
4. **HDLCFrame** → OUT. Serial framing, unrelated to Ethernet. Leave for a future ND-100
   HDLC task; Econet already has its own ADLC path.

## 5. Worklist (re-scoped — tiny vs the legacy ~2800 lines)

- [x] `Abstractions/src/Network/` — `IEthernetBackend` + `IEthernetController` +
      `EthernetFrameHandler` delegate.
- [x] `Machines.Base/src/Network/EthernetManager.cs` + `MachineBase.Ethernet` property
      (the standard router). **5 routing tests.**
- [x] New `RetroCore.Network` package + `NullEthernetBackend`
      (drop-TX / no-RX default + opt-in loopback for tests). In the sln. **4 tests.**
- [x] `Chips.Amd/src/Am7990EthernetController.cs` — the standard LANCE adapter
      (chip untouched).
- [x] `Sun3Machine` registers its "le" LANCE with the manager (one line). 33 Sun-3
      tests still green. (Sun-4m: same one-liner when revisited.)
- [x] `RetroCore.Network.Pcap` + `PcapEthernetBackend` (SharpPcap 6.3.0,
      isolated here so the core stays native-dep-free). RX captured on SharpPcap's thread
      is buffered and drained on the emulation thread via the new `IEthernetBackend.Poll()`
      (the engine ticks `machine.Ethernet.Poll()` per frame). 4 smoke tests.
- [x] **Configurable via the generic config in BOTH hosts** — not a bespoke window.
      `EthernetBackends` (Abstractions) is a host-registered factory registry; each host
      calls `PcapEthernetBackend.RegisterFactory()` at startup (owning the pcap dep). A NIC
      machine declares `[MachineOption] net=none|pcap` + `net-device`, and `ConfigureFromArgs`
      attaches the resolved backend to its `EthernetManager`. So pcap is selectable as a
      dropdown in the Avalonia config window, as `--args "net=pcap net-device=…"` in the SDL2
      CLI, persisted per machine, applied on boot. Sun-3 is the worked example. 12 tests.
- [ ] (nice-to-have) A live adapter PICKER in the Avalonia config window — the `net-device`
      option is free-form text today; `PcapEthernetBackend.ListDevices()` could populate a
      dropdown if the generic config grows dynamic option value-sets.
- [ ] 82586 / E3C400 adapters (`Intel82586EthernetController`, `E3C400EthernetController`)
      when a machine wires those NICs.

**Status:** Sun-3/60 BOOTS SunOS 4.1.1 to the multi-user `login:` prompt (verified, EEPROM
default-boots from "sd"), so the pcap bridge carries real live traffic there now — mount a
SunOS disk, bridge an adapter (`net.pcap`, or `start-sun3.bat`), and the guest is on the
LAN. Sun-4m is still WIP. The dependency-free core (everything except the Pcap package) is
machine-independent regardless.
