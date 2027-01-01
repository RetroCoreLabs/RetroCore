# BBC Micro — Econet

**Econet** was Acorn's cheap local-area network. Each BBC had a small expansion with a
**Motorola 68B54 ADLC** chip and a Network Filing System ROM, letting machines talk to
each other and to a **file server** (shared discs, `*I AM` login, shared printers) over
a two-wire bus.

This page is for someone running the BBC Micro in RetroCore. It covers what works today,
how to set it up, and how to try it.

---

## What works today

| Piece | State |
|---|---|
| 68B54 ADLC hardware at `$FEA0-$FEBF` | ✅ |
| Econet interrupt (raises **NMI**, masked by INTON `$FE20` / INTOFF `$FE18`) | ✅ |
| Network client ROM (**DNFS**) registers + answers `*NET` / `*HELP` | ✅ |
| Frame-routed Econet bus (two emulated BBCs can exchange frames) | ✅ (code/API) |
| Econet-over-IP (AUN / UDP) transport | ✅ (code/API) |
| **File server** (so `*I AM` / `*CAT` / `*LOAD` reach a disc) | ⏳ not built yet |
| Host UI to connect two running machines / configure AUN peers | ⏳ not wired yet |

In short: **the BBC's Econet hardware and client ROM are fully alive** — you can prove the
network stack is running from BASIC. The *application* layer (a file server to log in to,
and a host-level way to plug two machines together) is the next piece of work, so you
can't yet do useful file-server operations from the desktop.

---

## Setup — the ROM

Econet needs the **Network Filing System** ROM in the machine's `ROMs/` folder
(`<MyDocuments>/RetroCore/Machines/BBCMicro/ROMs/`). RetroCore picks the right one for the
machine type automatically:

- **Model A / Model B → DNFS** (`dnfs.rom`, also matched as `DNFS.rom` /
  `DNFS_8271_reference.rom`). This is the correct Model B Econet client — it provides
  `*NET`, `*I AM`, etc. **Use this one.**
- **Master 128 → ANFS** (`anfs421.rom`). ANFS is a *Master-era* ROM; it **de-registers
  itself on a Model B** (this is real hardware behaviour, confirmed against BeebEm), so it
  is only loaded for the Master variant.

You do not need both — drop in the ROM for your machine and it loads automatically (DNFS
into sideways slot 11). DNFS also contains a DFS, but it's harmless: your normal 1770
`dfs.rom` keeps priority, so `*DISC` / `*CAT` still read real discs.

> Where to get it: see the machine-home `README.md` (BBC ROM download links). DNFS is part
> of the flaxcottage `ROMS02.zip` collection and ships with BeebEm as `BBC/DNFS.rom`.

---

## How to try it (from the BBC)

Boot the Model B with DNFS present, then at the BASIC `>` prompt:

```
*HELP            ← lists the ROMs; you should see an "NFS" / "NET" entry (DNFS is alive)
*NET             ← select the Network Filing System
*STATIONS        ← (NFS command) list stations seen on the net
*I AM <user>     ← log in to a file server
```

`*HELP` listing **NFS** is the proof the Econet client ROM loaded and registered. `*NET`
selects it as the active filing system.

> **Note:** `*I AM` and file access won't succeed yet — there is no file server for the
> BBC to talk to (that's the next feature). The commands exist and the ROM responds; they
> just have nothing to log in to.

---

## Loading a file from one machine to another

On Econet you don't normally copy a file *directly* from one BBC to another — file
sharing goes through a **file server**: a station (often a dedicated BBC running file-server
software, conventionally station **254**) that holds the discs. To move a program from
machine **A** to machine **B**:

1. Both machines join the same Econet and log in: `*I AM <user>`.
2. On **A**, save the file to the server — from BASIC `SAVE "MYPROG"`, or `*SAVE MYPROG 1900 +2000`.
3. On **B**, load it back: `*LOAD MYPROG`, or `CHAIN "MYPROG"` to load + run a BASIC program.

That's the end-user flow once everything is wired. There are also peer-to-peer bits that
need no server — `*NOTIFY <stn> <text>` (pop text onto another station's screen) and the
low-level "immediate" peek/poke that read/write another station's memory — but ordinary
file transfer is via the server.

**Status in RetroCore today:** the *wire* that carries all of this already works — a frame
sent by one emulated BBC's ADLC arrives at another's, proven end-to-end by `BbcEconetTests`.
What's missing for the desktop user is (a) a **file server** station to log in to and (b) a
**host control** to connect two *running* machines to one Econet (or to AUN peers over UDP).
So you can confirm the network is alive (`*HELP` lists NFS, `*NET` selects it), but the
`*I AM` → `*SAVE` → `*LOAD` round-trip is not available from the desktop yet — it's the next
feature (see *What's next*).

**Doing it in code today.** A developer/test can already move data between two machines by
putting both on one bus and letting their ROMs run the transfer:

```csharp
var a = new BBCMicroMachine("b"); a.EconetStation.StationNumber = 1;
var b = new BBCMicroMachine("b"); b.EconetStation.StationNumber = 2;
var bus = new EconetBus();
bus.AddDevice(a.EconetStation);     // station 1
bus.AddDevice(b.EconetStation);     // station 2
// Now drive A from BASIC/ROM (or its ADLC directly): a frame A transmits to
// station 2 is delivered into B's ADLC — B's NFS handler reads it out.
```

Across two *separate* emulator processes (or two PCs), the same frames ride over **UDP** via
**`EconetUdpLink`** (which wraps `EconetAunGateway` + `UdpAunChannel`): each side maps the
other's station number to its `host:port` and calls `Poll()` once per frame, and
`bus → gateway → UDP → gateway → bus` carries the frame. This already works over real UDP
(`TwoMachines_ExchangeFrame_OverRealUdp_BeebEmRawMode`); a desktop UI to set up peers is the
remaining nicety.

## Sharing a disc, hard disc, or printer

On Econet a shared resource always lives on a **server station** that the other machines
talk to — you don't attach a disc "to the network" directly, you run a server that offers it:

- **Shared disc / hard disc → a file server.** One station runs file-server software and owns
  the storage; everyone else sees it as the **Net filing system** (`*NET`, `*I AM`, `*CAT`,
  `*LOAD`, `*SAVE`, directories, access rights). On real Econet this was a dedicated BBC (or an
  SJ/Acorn file server) with the discs attached. In RetroCore the plan is an **HLE file server**
  — a virtual station, conventionally **254**, backed by a folder or disc image — so a client
  BBC can `*I AM` and load/save against it. *Not built yet (next feature).*
- **Shared printer → a print server.** A station running print-server software listens on the
  print-server port; clients do `*FX 5,4` (printer → network), `*FX 6` etc., and their printer
  output is sent over the net to that station, which spools it to its real/host printer.
  *Not built yet.*

So "sharing a floppy/HDD/printer to another Econet machine" = **stand up the matching server
station and put the resource behind it**, then point clients at it (station map + `*I AM` /
the net-printer `*FX`). Today the transport to carry all that works; the server stations are
the missing application layer.

## Talking to BeebEm, or to another emulator

**The wire format is built to be compatible, and is selectable to match the peer.** Frames on
the `EconetBus` use the standard Econet header (`dest-stn, dest-net, src-stn, src-net, control,
port`), and the Econet-over-IP gateway (`EconetAunGateway`) can frame them **either way** BeebEm
speaks, via `EconetWireFormat`:

- **`Aun`** (default) — the **standard AUN** encapsulation: an 8-byte header (`type, port,
  control, pad, 4-byte sequence`), packet types **1 = broadcast, 2 = data, 3 = ack, 4 = nak,
  5 = immediate, 6 = immediate-reply** (verified against PiEconetBridge `econet-gpio-consumer.h`).
  The control byte's high bit is stripped on the AUN wire and restored on decode. This is what
  BeebEm (`AUNMODE` on), RISC OS, and **PiEconetBridge** all speak.
- **`BeebEmRaw`** — BeebEm's simpler **native** mode (`AUNMODE` off): the whole Econet frame is
  put on the wire **verbatim**, no AUN header. Talks to a BeebEm in native mode only (not
  PiEconetBridge / RISC OS).

The default UDP port is **25232** (`AunEndpoint.DefaultPort`); RISC OS / BeebEm-AUN /
PiEconetBridge peers use the AUN standard **32768** (`AunEndpoint.AunStandardPort`), so map those
hosts to `:32768` explicitly.

**The four-way handshake is now bridged in AUN mode.** AUN collapses the Econet four-way
(scout → scout-ack → data → data-ack) into one DATA + one ACK; `EconetAunGateway` synthesises the
missing halves locally — auto-acking the ROM's scout, sending the data as one AUN DATA, and
releasing the ROM's final ack when the remote AUN ACK returns (and the mirror image inbound).
Sources: Acorn's *Econet Advanced User Guide* (the four frames) and *AUN Manager's Guide* (the one
message), and J. G. Harston's *Econet over IP* (the layout of the message). **Proven over real UDP** between two
instances (`EconetUdpLinkTests.AunFourWay_OverRealUdp_BetweenTwoInstances`), plus unit tests of
each direction.

**Host wiring** — `EconetUdpLink` joins a machine to a UDP Econet with a peer map:

```csharp
machine.EconetStation.StationNumber = 1;                                       // this station
var link = new EconetUdpLink(machine.EconetStation, format: EconetWireFormat.Aun);  // binds 25232
link.MapStation(254, new AunEndpoint("192.168.0.254", AunEndpoint.AunStandardPort)); // a 32768 peer
// then call link.Poll() once per host frame.
```

**What still stands between this and a real file server:**

1. **Live verification** — the four-way is proven between two RetroCore instances over UDP, but a
   complete NFS session against a real **BeebEm** / **PiEconetBridge** hasn't been run from here
   yet (no CI access to one). The formats are now PiEconetBridge-verified, so this is a
   bring-up/test step, not new protocol work.
2. **The file server itself** — there is still no station answering the file-server port (`&99`),
   so `*I AM` has nothing to log in to. The plan is to **bridge to an external AUN file server**
   (aund / PiEconetBridge): map its station to its `host:port` and let it serve.

Both the data four-way and **immediate** ops (peek / machine-type / `*STATIONS`, AUN `IMM`/`IMMREP`)
are bridged in AUN mode now.

### UDP / TCP — can we be both client and server?

**UDP: yes, and it's symmetric.** AUN runs over **UDP**, and a UDP socket is inherently
both — `UdpAunChannel` **binds and listens** on a port (it accepts datagrams from any peer,
the "server" half) *and* **sends** to any endpoint (the "client" half) on the **same socket**.
That is exactly how Econet/AUN works: every station is a **peer** on UDP 32768, both listening
and sending at once. "Client vs server" on Econet is the station's **role** (a workstation
running NFS vs a station running file-server software), **not** a socket distinction — so one
RetroCore instance can be the file-*server* station and another the *client* with identical
networking underneath. (Caveat: as above, `UdpAunChannel` is not yet hooked into the desktop,
so you can't configure peers from the UI today.)

**TCP: not for Econet.** AUN — and BeebEm — are UDP-only, so there is no TCP Econet path and
none is needed for emulator interop. (The repo's separate `Transports.Tcp` package is for
serial / telnet / Hayes-modem links — a different subsystem, not Econet.) A TCP bridge could
be bolted on later for, e.g., firewall traversal, but it would be non-standard and wouldn't
talk to BeebEm.

## How to verify it (tests)

The Econet stack is covered by unit tests in the BBC package
(`RetroCore.Machines.BBCMicro/tests`):

- **`BbcNfsRomTests`** — boots a Model B, confirms DNFS loads, stays registered, and
  responds to `*HELP` with its NFS banner (auto-skips if the DNFS ROM is absent).
- **`BbcEconetTests`** — puts **two emulated BBCs on one `EconetBus`** and shows a frame
  written to one machine's ADLC arriving at the other (unicast, broadcast, and the
  receive interrupt), end to end, with no ROM needed.

Run them with:

```
dotnet test src/Machines/Acorn/RetroCore.Machines.BBCMicro/tests
```

The AUN (Econet-over-UDP) codec + gateway have their own tests in the
`RetroCore.Buses.Econet` package (`AunPacketTests`,
`EconetAunGatewayTests`).

---

## For developers — the building blocks

Econet is split into reusable pieces (mirroring the IEC bus design):

- **`Chips.Motorola` `MC6854ADLC`** — the frame-level ADLC the BBC's ROM drives via SHEILA
  `$FEA0`. Frame in/out: `OnFrameTransmitted` / `InjectFrame`.
- **`Buses.Econet`** — `EconetBus` routes whole frames between stations by destination
  (1-254, 255 = broadcast). A machine joins via its `EconetStation` seat
  (`machine.EconetStation`), and `EconetBusSniffer` passively decodes traffic.
- **`Buses.Econet/Aun`** — `AunPacket` (the Econet-over-UDP wire format), `EconetAunGateway`
  (bridges the bus to remote stations via a station↔endpoint map), and `UdpAunChannel`
  (the real socket, polled on the emulation thread).

Connecting two machines in code is as simple as:

```csharp
var a = new BBCMicroMachine("b"); a.EconetStation.StationNumber = 1;
var b = new BBCMicroMachine("b"); b.EconetStation.StationNumber = 2;
var bus = new EconetBus();
bus.AddDevice(a.EconetStation);
bus.AddDevice(b.EconetStation);
// a frame the ROM on machine A transmits now reaches machine B's ADLC
```

A host-level UI/config to wire this up (and to point `UdpAunChannel` at real AUN peers)
is the bridge still to build, alongside the HLE file server.

---

## What's next

1. **HLE file server** — a virtual station answering the file-server port so `*I AM`,
   `*CAT`, `*LOAD`, `*SAVE` work against a folder of files.
2. **Host wiring** — a way to connect two running RetroCore machines to one bus, or to
   AUN peers over the network, from the desktop rather than in code.


