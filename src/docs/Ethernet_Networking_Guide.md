# RetroCore Ethernet Networking Guide

Bridge an emulated machine's Ethernet controller to a **real host network adapter**, so
the guest OS sits on your LAN — pulls/sets an IP, answers ping, serves telnet/FTP/NFS,
exactly like the original hardware on a 1990s network.

> **Worked example:** a Sun‑3/60 booting SunOS 4.1.1, bridged to a physical NIC, reachable
> at `192.168.1.155` from anywhere on the LAN. See [§7](#7-worked-example-sun-3-on-the-lan).

---

> **Legacy RetroCore.exe (ND-100 Ethernet II card):** this guide covers the NuGet hosts. The
> `device add ETH <n> --net=pcap:|udp|tcp:|listen:` ini line and the `net list/attach/status/dump`
> commands are documented in `DOCS/ND_EthernetII_Network_Configuration_2026-09-27.md`.

## 1. What it does

Every emulated NIC (AMD Am7990 LANCE, Intel 82586, 3Com E3C400, …) already moves Ethernet
**frames** in and out of the guest. This feature attaches a host **backend** that carries
those frames off‑box:

- **Transmit:** the guest driver sends a frame → it goes onto the real wire.
- **Receive:** frames arriving on the host adapter are injected into the guest NIC.

The backend is **pluggable**. Today there are two:

| Backend | Package | What it does |
|---|---|---|
| `NullEthernetBackend` | `RetroCore.Network` | Default — drops transmits, never receives (machine runs with no networking). Optional loopback mode for tests. |
| `PcapEthernetBackend` | `RetroCore.Network.Pcap` | Bridges a **real host adapter** via SharpPcap (libpcap / **Npcap**). |

---

## 2. Architecture

Frame routing lives in **one place** — an `EthernetManager` on `MachineBase`, symmetric to
the block `StorageManager` and the byte‑stream `CharacterDeviceManager`:

```
  guest NIC chip                     EthernetManager (MachineBase.Ethernet)        host wire
  ┌───────────────┐  FrameTransmitted ┌─────────────────────────────┐  Send  ┌──────────────┐
  │ Am7990 LANCE  │ ────────────────▶ │  routes TX → backend.Send   │ ─────▶ │ IEthernet    │
  │ (or 82586 /   │                   │  routes backend RX → every  │ ◀───── │   Backend    │
  │  E3C400 …)    │ ◀──────────────── │  controller.DeliverFrame    │ OnFrame│ (Null / Pcap)│
  └───────────────┘   DeliverFrame    └─────────────────────────────┘ Received└──────────────┘
        ▲  IEthernetController adapter (e.g. Am7990EthernetController) normalises the chip seam
```

- **`IEthernetController`** (`Abstractions.Network`) — the uniform NIC contract
  (`Name`, `FrameTransmitted` event, `DeliverFrame`). A thin per‑chip adapter (e.g.
  `Am7990EthernetController` in `Chips.Amd`) wraps the chip's native transmit event +
  receive‑inject method — **the chip is untouched**.
- **`IEthernetBackend`** (`Abstractions.Network`) — the host wire (`Send`, `OnFrameReceived`,
  `Start`/`Stop`/`IsRunning`, `Poll`).
- **`EthernetManager.Poll()`** is the receive **threading boundary**: pcap captures on its own
  thread and buffers frames; the host's run loop (`EmulationEngine` for Avalonia, the
  retrocore-cli frame loop for the SDL2 host) calls `machine.Ethernet.Poll()` once per frame so
  frames are injected into the NIC on the **emulation thread**.

The machine pulls **no pcap dependency** — backends are created through a host‑registered
factory (`EthernetBackends`), so the SharpPcap/native dependency lives only in the host.

---

## 3. Requirements (pcap)

- **Npcap** installed: <https://npcap.com>. This guide has always asked for the installer's
  "WinPcap API-compatible Mode" option; whether SharpPcap needs it has not been verified.
- Running the host **as Administrator** may be needed for raw capture/injection, depending on
  how npcap was installed (its "restrict to administrators" option). The legacy RetroCore.exe
  bridged without elevation on 2026-09-27.
- A host adapter on the LAN you want the guest to join (see [§5](#5-picking-the-right-adapter)).

Without these, the pcap backend simply can't open the adapter; the machine still runs with no
networking (the default), and `net.pcap` reports the error.

---

## 4. Configuring it

Networking is a normal **`[MachineOption]`**, so it flows through the *same* generic config
path as every other option — no bespoke UI.

### 4a. Avalonia desktop (`UI.RetroCore`)

**Machine → Configure…** shows the machine's options. A NIC machine exposes:

- **`net`** — `none` (no wire) or `pcap` (bridge a real adapter). Dropdown.
- **`net-device`** — *live dropdown of your real host adapters, each shown with its IP*
  (e.g. `Realtek Gaming 2.5GbE Family Controller`, `Hyper‑V Virtual Ethernet Adapter #4
  [192.168.1.180]`). Pick by IP; empty = first adapter.

Saved per machine in `…\RetroCore\Machines\<machine>\config.json` and re‑applied on boot.

> The adapter list is a **dynamic, typed option** (`[MachineOption(DynamicValues="ethernet-adapters")]`);
> the host fills it from `PcapEthernetBackend.ListDeviceLabels()`, so the dropdown shows the
> box's *actual* adapters. Values are suggestions — you can also type an IP/name.

### 4b. SDL2 CLI host (`retrocore-cli`) — the `net.*` commands

Press **F12** for the overlay (or use a startup script):

| Command | Purpose |
|---|---|
| `net.devices` | List host adapters, **numbered, with their IPs**. |
| `net.pcap <sel>` | Bridge the machine's NIC to an adapter. `<sel>` = an **IP** (`192.168.1.180`), a **number** from `net.devices`, or a **name substring** (`Realtek`). Omit for the first adapter. |
| `net.nat` | Put the card on the built-in router; needs no admin rights. |
| `net.off` | Detach networking (drop transmits). |
| `net.status` | Show controllers, backend state, and **`tx`/`rx` frame counters** + a diagnostic hint. |

On a machine with several network cards each card has its own network. Say which one you mean with
`--card=` and its number or name from `net.status`: `net.nat --card=2`. With one card, leave it out.

Also via `machine.start <id> --args "net=pcap"` (note: `--args` whitespace‑splits, so prefer
`net.pcap` for adapter names with spaces — or select by IP/number).

---

## 5. Picking the right adapter

**Select by IP — it's the only reliable key.** Friendly names collide (multiple "Hyper‑V
Virtual Ethernet Adapter"), and Windows connection names (`vEthernet (External)`) aren't what
pcap exposes. `net.devices` and the config dropdown show each adapter's **IPv4 address**;
`net.pcap <ip>` matches it exactly.

**Bridge the PHYSICAL NIC, not a Hyper‑V vEthernet.** If your LAN adapter is owned by a Hyper‑V
external vSwitch, the host's IP lives on a `vEthernet` adapter while the physical NIC shows no
IP. **Use the physical NIC** (e.g. `net.pcap Realtek`):

- The Hyper‑V external **vSwitch filters foreign MACs** (anti‑spoofing), so frames the guest
  sends with *its* MAC get **dropped** → no traffic. (Symptom in `net.status`: `tx>0 rx=0`.)
- Npcap on the **physical** adapter injects/captures **raw frames on the wire, below the
  vSwitch** — an unmanaged/home switch forwards them fine.

If you *must* use the Hyper‑V adapter, enable MAC spoofing
(`Set‑VMNetworkAdapter … -MacAddressSpoofing On`).

---

## 6. Guest IP configuration

The bridge is **Layer 2** — it carries frames, it does not assign IPs. The guest OS configures
its own address:

- **Old Unixes (SunOS 4.x, etc.) have no DHCP** — set a **static IP on your LAN subnet**.
- Pick a **free** address on the same subnet as your host (avoid the router `.1`, your host's
  IP, and the DHCP pool). Verify it's free first: `ping <ip>` from another machine → no reply.

For SunOS the runtime command is `ifconfig le0 <ip> netmask 255.255.255.0 up`; make it permanent
by putting the address/hostname in the image's `/etc/hostname.le0` + `/etc/hosts`.

---

## 7. Worked example: Sun-3 on the LAN

`src\UI\RetroCore.UI.Sdl2\start-sun3.bat` does the whole dance — mounts a SunOS
SCSI disk, lists adapters, bridges the chosen one, and boots:

```bat
REM bridge the adapter at this IP (RECOMMENDED — the physical LAN NIC):
set SUN3NET=192.168.1.180 & start-sun3.bat
```

Variables: `SUN3NET` (adapter IP/name), `SUN3DISK` (disk image path; default = first `*.img`
under `…\Machines\Sun3\Media\Disks`), `NETIDX` + `NETIDX_FORCE=1` (select by index). With no
`SUN3NET` it boots **without** networking and prints the adapter list so you choose deliberately.

Then, once SunOS reaches `login:` (in the SDL window, log in as `root`):

```
ifconfig le0 192.168.1.155 netmask 255.255.255.0 up
```

…and from any LAN machine: `ping 192.168.1.155`, `telnet 192.168.1.155`. Done — a 1991 Sun on
the modern LAN.

---

## 8. Diagnostics (`net.status`)

`net.status` prints `tx=<sent> rx=<received>` and a hint:

| Reading | Meaning | Action |
|---|---|---|
| `tx=0` | The guest NIC hasn't transmitted | Boot further — the OS hasn't brought its interface up yet. Adapter choice is irrelevant until `tx>0`. |
| `tx>0 rx=0` | Frames leave but none return | Almost always **Hyper‑V vSwitch MAC filtering** — bridge the physical NIC, or enable MAC spoofing. |
| `tx>0 rx>0` | Bridge is carrying traffic both ways ✅ | If you still can't connect, it's an **L3/IP** issue (wrong subnet) or the switch‑hairpin limit below. |

`net.pcap` reports adapter‑open failures (Npcap missing, or npcap installed admin-only) instead of silently
half‑attaching.

---

## 9. Known limitation: the host can't reach a guest bridged on the host's own NIC

If you bridge to the **same physical adapter your host uses**, **LAN machines can reach the
guest but the host (and its VMs) cannot.** This is Ethernet switching, not a bug:

- Npcap injects the guest's frames out the host's physical port. The switch learns "guest MAC =
  host's port."
- A switch **never sends a frame back out the port it arrived on**. The host and the guest share
  that one port, so they can't deliver to each other. Other LAN machines (different ports) work.

The switch is only half of it: npcap itself never hands an injected frame to the host's own
IP stack (npcap issue 544), so the host cannot see the guest on any shared adapter, virtual
switches included.

**Fix (only if you need host access):** either a **second physical NIC** (a ~$15
USB‑Ethernet dongle; host IP on adapter A, bridge the guest to adapter B → different switch
ports → host↔guest works), or a **private segment on the Microsoft KM-TEST Loopback Adapter**
that ships with Windows: give it a static address, bridge the guest to it, put the guest on
the same subnet. Verified 2026-09-27 with the legacy RetroCore.exe host (ping, telnet, FTP);
see `DOCS/ND_EthernetII_Network_Configuration_2026-09-27.md` section 7. Not yet tried with the
NuGet hosts. Note for any software adapter: it delivers frames shorter than the 60-byte
Ethernet minimum (42-byte ARP). The legacy `NDBusEthernetII` pads them; the NuGet LANCE path
does not yet, so the guest may ignore the host's ARP replies until that is added.

---

## 10. Adding networking to another machine (developers)

A machine with a NIC chip needs three small pieces — no host/pcap dependency:

1. **Register the controller** in the machine ctor, via a per‑chip adapter:
   ```csharp
   Ethernet.Register(new Am7990EthernetController("le", _lance.Chip));
   ```
2. **Declare the options** so the generic config + `net.*` work:
   ```csharp
   [MachineOption(Name = "net", Default = "none", Values = "none|pcap", RequiresReset = false, …)]
   [MachineOption(Name = "net-device", DynamicValues = "ethernet-adapters", RequiresReset = false, …)]
   ```
3. **Apply in `ConfigureFromArgs`** — build the backend via `EthernetBackends.Create(spec)` and
   `Ethernet.SetBackend(backend); Ethernet.Start();` (`none` → `SetBackend(null)`).

For a different NIC chip (82586 / E3C400), write a one‑file `IEthernetController` adapter that
wraps that chip's transmit event + receive‑inject method — the same pattern as
`Am7990EthernetController`.

The host enables pcap once at startup:
```csharp
PcapEthernetBackend.RegisterFactory();   // net=pcap → a real adapter
MachineOptionValueProviders.Register("ethernet-adapters", PcapEthernetBackend.ListDeviceLabels);
```

---

## 11. Reference

**Packages / files**

- `Abstractions/src/Network/` — `IEthernetBackend`, `IEthernetController`, `EthernetFrameHandler`,
  `EthernetBackends`.
- `Abstractions/src/Machines/` — `MachineOptionValueProviders` (dynamic option values).
- `Machines.Base/src/Network/EthernetManager.cs` + `MachineBase.Ethernet`.
- `RetroCore.Network` — `NullEthernetBackend`.
- `RetroCore.Network.Pcap` — `PcapEthernetBackend` (SharpPcap).
- `Chips.Amd/src/Am7990EthernetController.cs` — the LANCE adapter.
- `Cli.BuiltInCommands/src/Modules/NetworkCommandModule.cs` — the `net.*` commands.
- `Cli.Hosts.Sdl2/start-sun3.bat` — the Sun‑3 launcher.

**Design / rationale:** `architecture/ethernet-backend-alignment.md` (in this folder).
