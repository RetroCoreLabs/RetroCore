# Host networking: pcap, TAP and a built-in NAT

> Design and analysis, 2026-11-12. Built so far: the parts under "What exists today", the pcap
> fixes of phase 0, and the first part of phase 1 (section 7.13). Every fact is marked: **(verified: source)** means it was read in the
> code, in a file, or on the page cited; **(not verified)** means it is a belief that still
> has to be checked; **(assumed)** marks a design assumption.

**Next:** phase 3 (section 10). Phase 2 is done: the forwards are built, the telnet run into
the Sun-3 passes (section 7.14, 2026-11-22) and the settings window has the forward table
(section 7.15, 2026-11-23). Network code is
tested locally; there is no CI job for it (Ronny, 2026-11-22). Phase 1's "done when" run passes on
Windows: the RISC-V Linux guest gets 10.0.2.15 by DHCP, fetches a page from this computer's
127.0.0.1 through 10.0.2.2 and resolves a name through 10.0.2.3 (`RiscVLinuxNatTests`,
2026-11-22, section 7.13). Phase 0's hand checks -
Windows pcap with an ND/Sun guest, Linux pcap once with `setcap` - are still to be run. The
owner's decisions are at the end.

Options rule (Ronny, 2026-11-12): every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.
Where this page says "flag, ini key and help line", read it that way.

## 1. The owner's decisions this design follows (2026-11-12)

- Keep pcap: put the guest directly on a real host network card.
- Add a built-in NAT as an option: the emulator acts as a small router (it hands out an
  address with DHCP, answers name lookups, and turns the guest's outgoing TCP and UDP into
  ordinary host sockets). No admin rights, works inside containers. With port forwarding
  for incoming connections, and many forwarding rules at once (telnet, ftp, http, X11, ...).
- Support as many host systems as possible: Windows, Linux, macOS, BSD.
- Testing: network code is always tested locally, on the developer's own computer; there is
  no CI job for it (Ronny, 2026-11-22). macOS is checked by hand with a written checklist.

## 2. What exists today

All paths are relative to `Nuget/` unless stated.

The pcap and CLI rows were brought up to date on 2026-11-22; the other rows are as read on 2026-11-12.

| Piece | File | What it does (verified by reading the code) |
|---|---|---|
| Backend contract | `RetroCore.Abstractions/src/Network/IEthernetBackend.cs` | `Send` (guest to wire), event `OnFrameReceived` (wire to guest), `Poll` (drain received frames on the emulation thread), `Start`/`Stop`. Frames carry no checksum trailer (FCS). Lines 49-100. |
| NIC contract | `RetroCore.Abstractions/src/Network/IEthernetController.cs` | A chip adapter raises `FrameTransmitted` and accepts `DeliverFrame`. It does **not** expose the card's current MAC address. |
| Backend registry | `RetroCore.Abstractions/src/Network/EthernetBackends.cs` | Turns a text spec into a backend by asking each registered factory in turn; `"none"`/empty gives no backend (lines 178-201). |
| Router | `RetroCore.Machines.Base/src/Network/EthernetConnection.cs`, `EthernetManager.cs` | Since 2026-12-29 every network card has its own connection, with its own backend and counters (`EthernetConnection`); `EthernetManager` lists a machine's cards. Before that, one backend per machine and every received frame to every card. |
| Drop / loopback | `RetroCore.Network/src/NullEthernetBackend.cs` | Drops, or echoes back at once inside `Send`. |
| pcap | `RetroCore.Network.Pcap/src/PcapEthernetBackend.cs`, `PcapAdapterChoice.cs`, `GuestMacFilter.cs`, `PcapSetupAdvice.cs` | SharpPcap 6.3.0. Opens the adapter promiscuous; on Windows with Npcap's minimum-bytes-to-copy set to 0 on its own capture handle (measured 2026-11-22 on ND-Loopback: an ARP reply from this computer took 50.11 ms with the driver's own value and 0.22 ms with 0, average of 20, `PcapMinToCopyMeasurementTests`). Sets a kernel capture filter built from the guest's MAC addresses (broadcast, multicast and frames for the guest) and applies the same rule in software; drops the guest's own echoed frames; copies frames into a bounded queue of 512 buffers made once and repairs IPv4/TCP/UDP checksums left unfinished by checksum offload; `Poll` hands at most 64 frames per call. Every drop is counted in `net.status`. The adapter is chosen by `PcapAdapterChoice`: by the system's connection name (read from the system adapter list; on Windows matched to Npcap's `NPF_{GUID}` device name by the GUID), pcap name, part of the description, an IPv4 address or `select:` and an address prefix; with no name, the adapter called ND-Loopback when it exists, else the first. `net.status` says which adapter was taken and why. |
| Poll call | `RetroCore.Hosting/src/EmulationEngine.cs:1518`, `RetroCore.Cli/Program.cs:1489` | Once per host video frame, before the CPU slice. A received frame waits up to one host frame (about 16 ms at 60 Hz) before the guest sees it. |
| Machine options | `RetroCore.Machines.Sun3/src/Sun3Machine.cs:132-139, 1995-2012`; `RetroCore.Machines.RiscV/src/RiscVVirt.cs:79-86, 1213-1230` | `net` = `none|pcap`, `net-device` = adapter. The two machines differ: Sun-3 quietly gets no backend for a spec no factory knows; RISC-V throws for anything but `none`/`pcap`. |
| CLI commands | `RetroCore.Commands.BuiltIn/src/Modules/NetworkCommandModule.cs` | `net.devices` (each adapter as connection name, description and addresses), `net.pcap`, `net.off`, `net.status`. A failed open prints the backend's own text, which says what this host system needs (`PcapSetupAdvice`: Npcap, setcap, ChmodBPF or a devfs rule), what pcap cannot do, and which adapter is the default. |
| Host registration | `RetroCore.Cli/Program.cs:54`, `RetroCore.Desktop/Program.cs:121` | Both hosts register the pcap factory and the adapter list at start. |
| Test gateway | `RetroCore.Machines.RiscV/tests/GatewayResponder.cs` | Test equipment: answers ARP and ping for 10.0.2.2. Its comments name the emulator whose addresses it copies, which breaks the house rule on naming other emulators. |
| Legacy backends | `Emulated.HW/Common/Network/` (repository root, legacy code) | Deleted 2026-11-22 (pcap, TCP, TCP relay, UDP multicast, null, the factory, `IpChecksumRepair.cs`); the legacy ND-100 and Sun-3 use the shared path through `LanceHostLink.cs`. Only `InProcessEthernetBridge.cs` stays, moved onto RetroIO's interface, as test equipment for the two-node harnesses. Their lessons are in section 4. |

There is no test CI today: the repository lives on Azure DevOps and the only workflow file
is `.github/workflows/nuget-publish.yml` (verified: listed the folder, 2026-11-12).

## 3. What the nd500x emulator does (and what to copy)

Read only, in the default WSL distribution "Ubuntu", repository `~/repos/nd500x`, branch
`main`, head `cd7105f` (verified: `wsl -l -v`, `git branch --show-current`, `git log`).
`REPOS.md` in this repository names that WSL clone as the canonical one (line 14; its branch
column says "not verified", and `main` is what is checked out).

### 3.1 It does not use pcap at all

No pcap code and no pcap library in its build files (verified: searched source, CMake files
and docs for `pcap`, `pcap_open_live`, `pcap_inject`; the only hit was an unrelated variable
named `guest_pcap` in `src/cpu/cpu.c:509`). Its host link is a Linux TAP device, plus two
emulator-to-emulator links over TCP that use a private framing nothing else speaks
(`docs/NDIX-NETWORKING.md:55-69`).

### 3.2 How the TAP link works (`src/frontend/nd500x/uplink_tap.c`)

- `open("/dev/net/tun", O_RDWR)` (line 160), `ioctl(fd, TUNSETIFF, &ifr)` with
  `IFF_TAP | IFF_NO_PI` (Ethernet frames, no 4-byte prefix; lines 171-178), then
  `fcntl(... O_NONBLOCK)` (lines 190-196). Each `read` is exactly one frame, each `write`
  sends exactly one frame; there is no framing code (file header, lines 12-16).
- **It never creates or configures the device.** It only opens one that already exists
  (`uplink_tap.h:33-44`). The admin runs once:
  `sudo ip tuntap add dev nd0 mode tap user "$USER"`, `ip addr add ...`, `ip link set nd0 up`
  (`tools/ndix-tap.sh:56-92`, which uses `SUDO_USER` so the device is owned by the human,
  not by root, lines 42-45). After that the emulator needs no privilege. The reason, in its
  own words: "an emulator silently reconfiguring host networking is the kind of thing that
  is very hard to undo and very easy to not notice" (`uplink_tap.h:41-44`).
- **Receive is polled, non-blocking and bounded**: at most 64 frames per 50 Hz tick
  (`uplink_tap.c:81-91`, `TAP_DRAIN_PER_TICK`), so a busy host link cannot starve the guest
  CPU. A full host queue on send (`ENOBUFS`/`EAGAIN`) drops the frame and counts it
  (lines 59-75).
- **A failed attach is not fatal**: the guest boots with a network that goes nowhere
  (`uplink_tap.h:66-69`).
- Default device name `nd0`, not `tap0`, so it never collides with another tool's device
  (`uplink_tap.c:41-44`).
- On non-Linux builds it says plainly that TAP is Linux-only and returns an error
  (lines 209-221).
- `ip link` shows `NO-CARRIER` when no process has the TAP open, which `ndix-tap.sh status`
  uses as the first diagnostic (`tools/ndix-tap.sh:108-115`).

### 3.3 Lessons learned the hard way (all from its docs and comments)

1. **Do not flood an old guest with traffic it did not ask for.** Bridging the TAP onto the
   Docker network was built first and failed: after about eight unsolicited broadcast or
   multicast frames (IPv6 router solicitations, other containers' ARP) the guest's Ethernet
   stopped receiving for good (`docker/entrypoint.sh:63-85`, "WHY ROUTED AND NOT BRIDGED -
   THIS WAS MEASURED, NOT ASSUMED"). The fix was to **route** instead of bridge, so "the only
   frames that ever reach the guest are the ones this container deliberately sends it". It
   also keeps the device closed with firewall DROP rules until the guest is configured,
   because even the kernel's own IPv6 router solicitation at link-up was enough
   (`docker/entrypoint.sh:265-290`). **For RetroCore:** a NAT backend has this property by
   design. The pcap backend today has the opposite (promiscuous, no filter).
2. **Proxy ARP removes the need to type a route into a 1988 console.** The container answers
   the guest's ARP for other addresses with its own MAC and routes the packet on
   (`docker/entrypoint.sh:312-330`). **For RetroCore:** the NAT gateway can answer ARP for
   any address off the guest's network, so a guest with a wide netmask and no default route
   still works.
3. **Incoming forwarded connections are rewritten to come from the gateway's own address**
   (DNAT plus SNAT, `docker/entrypoint.sh:415-440`), "so the guest only ever answers
   something on-link and needs no route off its segment". **For RetroCore:** our NAT gets
   this for free, because it opens the guest-side connection itself from the gateway address.
4. **Bridging limits:** macvlan was rejected because it needs a parent interface with a real
   segment behind it and does not work on Docker Desktop (`docker/entrypoint.sh:96-99`).
   Bridging in Kubernetes is impossible because pods are a layer-3 network
   (`k8s/ndix-statefulset.yaml:60-66`).
5. **Containers:** TAP needs `NET_ADMIN` plus the `/dev/net/tun` device
   (`docker/docker-compose.yml:66-73`). Kubernetes `baseline`/`restricted` pod policies refuse
   both (`k8s/ndix-statefulset.yaml:21-35`), and the manifest says "There is no privilege-free
   way to give this guest a network" (line 36). **A built-in NAT is exactly that missing
   privilege-free way.**
6. **Guest quirks that look like network faults:** NDIX advertises ARP "trailer"
   encapsulation its own driver will not send, so every IP packet dies unless `-trailers` is
   set (`docs/NDIX-NETWORKING.md:90-124`); its MTU is fixed at 1498 and "needs MSS clamping
   over anything smaller" (`docs/NDIX-NETWORKING.md`, trap 7). **For RetroCore:** the NAT
   must honour the MSS the guest announces and never send a frame bigger than the guest
   can take.
7. **MAC addresses must be unique per guest** and are derived from the ND system number
   (`docs/NDIX-NETWORKING.md:161-170`). With several guests on one NAT network each needs its
   own MAC; the NAT should warn when two guests use the same one.

(Line numbers inside `uplink_tap.c` are from the file itself; the entrypoint and manifest
line numbers are from `grep -n` on 2026-11-12 and may be off by a line or two.)

### 3.4 What to copy

- The TAP code shape: open, one ioctl, non-blocking, bounded drain, counters, never create
  the device, print the exact admin commands on failure.
- The helper-script idea: a small `up | down | status` script for Linux that the user runs
  once with sudo.
- "Only send the guest what it asked for", proxy ARP, and gateway-sourced incoming
  connections - all three as NAT behaviour.

## 4. Lessons the old RetroCore code already paid for

The legacy pcap backend and the ND Ethernet notes contain fixes that the new
`PcapEthernetBackend` does not have (verified by reading both files):

| Lesson | Where it was learned | New pcap backend |
|---|---|---|
| pcap captures the frames we send ourselves; drop frames whose source MAC is the guest's. | `Emulated.HW/Common/Network/PcapEthernetBackend.cs:164-166`; libpcap captures both directions by default (verified: [pcap(3PCAP)](https://www.tcpdump.org/manpages/pcap.3pcap.html)) | Missing: the guest sees its own transmits. |
| Accept only frames for our MAC, broadcast and multicast. | legacy file lines 151-186 | Missing: every frame on the LAN goes to the guest (and, per nd500x lesson 1, can kill an old driver). |
| Host-sent frames are captured before the network card fills in the checksums (checksum offload); repair them. | `Emulated.HW/Common/Network/IpChecksumRepair.cs` header, measured 2026-08-19 on an ND-100 | Missing. |
| Software adapters deliver frames shorter than 60 bytes; some guest firmware ignores them. Pad to 60. | ND-100 Ethernet notes, measured 2026-09-27 (the ND card pads; the Sun-3 LANCE path does not) | Missing. |
| A frame injected with pcap never reaches the host's own IP stack, so the host that runs the emulator cannot talk to the guest over the same card. | [Npcap issue 544](https://github.com/nmap/npcap/issues/544): injected packets are "not supposed to produce inbound packets seen by the network stack" (verified). The Microsoft KM-TEST loopback adapter works around it on Windows (ND-100 notes, 2026-09-27). | Not handled; should be explained in the error and help text. |
| The receive thread must never call the guest directly, and the queue must be bounded. | `Emulated.HW/Common/Network/UdpEthernetBackend.cs:40-45` | Thread split is right; queue is unbounded and `Poll` drains everything. |

## 5. Per host system: the facts

### 5.1 Linux

- **pcap:** capture needs root or the `CAP_NET_RAW` capability (verified:
  [pcap(3PCAP)](https://www.tcpdump.org/manpages/pcap.3pcap.html): "you must have
  CAP_NET_RAW in order to capture"). Giving the capability to a program is
  `setcap cap_net_raw+ep <exe>`, done once by an admin. It must go on a **published RetroCore
  executable**, never on the shared `dotnet` program, or every .NET program on the box gets
  raw network access (assumed; that the capability takes effect for a single-file .NET
  executable is **not verified** - check in the Linux job). Replacing the file drops the
  capability. SharpPcap needs `libpcap` installed from the package manager and loads the
  versioned library name itself (search summary of the SharpPcap project; **not verified**
  on a Linux box here).
- **Wi-Fi:** an access point only accepts frames from a client under that client's own MAC.
  Frames with the guest's MAC are dropped unless both ends are set up for "4-address" mode,
  which ordinary home access points are not
  ([systemd-devel thread](https://lists.freedesktop.org/archives/systemd-devel/2025-April/051363.html),
  [NetBSD tech-net](https://mail-index.netbsd.org/tech-net/2021/06/04/msg008085.html);
  verified as what those posts say). RetroCore's own ND-100 note says Wi-Fi did not work with
  pcap on Windows either. **Bridging (pcap, or TAP in a bridge) means a wired card.**
- **TAP:** open `/dev/net/tun`, `ioctl(TUNSETIFF)` with `IFF_TAP | IFF_NO_PI`; creating a
  device needs `CAP_NET_ADMIN`, opening is controlled by the file permissions (verified:
  [kernel tuntap documentation](https://docs.kernel.org/networking/tuntap.html)). A
  persistent device owned by the user (`ip tuntap add dev rc0 mode tap user $USER`) lets the
  emulator run with no privilege - nd500x does exactly that. The host reaches the guest
  directly over the TAP. Reaching the LAN needs the admin to bridge the TAP with a wired card
  or to route and NAT it with the firewall.
- **macvtap:** a TAP-like device tied to a real card, created with `ip link add ... type
  macvtap` (admin). It is commonly reported that the host cannot reach its own macvtap guest
  (**not verified** here). It brings nothing over "TAP plus bridge" for us; not planned.
- **Unprivileged ping:** a datagram ICMP socket is allowed only for groups inside
  `net.ipv4.ping_group_range`; the kernel default `1 0` allows nobody (verified:
  [icmp(7)](https://man7.org/linux/man-pages/man7/icmp.7.html)). systemd since version 243
  widens it to all groups, but some distributions and container setups do not
  ([Red Hat bug 2037807](https://bugzilla.redhat.com/show_bug.cgi?id=2037807),
  [Arch FS#63710](https://bugs.archlinux.org/task/63710); search summaries).
- **Containers:** Docker grants `NET_RAW` by default but not `NET_ADMIN` (verified:
  [Docker run reference](https://docs.docker.com/engine/containers/run/)). So pcap works in a
  default container but only sees the container's own virtual link, not the LAN, unless the
  container uses host networking. TAP needs `--cap-add NET_ADMIN --device /dev/net/tun`.
  NAT needs nothing.

**TAP built, 2026-11-22.** `net=tap:IFNAME` (`.ini`: `net.link tap:IFNAME`), in
`RetroCore.Network/src/Links/TapEthernetBackend.cs`: opens `/dev/net/tun` with
TUNSETIFF, IFF_TAP and IFF_NO_PI, one read or write per frame, a poll() thread into a bounded
queue; an interface another program holds open is refused by name. RetroCore never creates the
interface. Run in WSL (Ubuntu, .NET 10): `rc0` made for the test (`ip tuntap add ... user`,
192.168.211.1/24, up), the RISC-V Linux guest at 192.168.211.2 on `tap:rc0`, and the WSL host's
own `ping -c 4` got 4 of 4 replies (1.3 to 4.5 ms); the backend read 17 frames and wrote 14, no
errors. `rc0` was deleted afterwards. Test: `RiscVLinuxTapTests` ([Explicit], Linux only).
Not built: the helper script that makes the interface, and FreeBSD.

### 5.2 macOS

- **pcap/BPF:** capturing needs read access to `/dev/bpf*` (verified:
  [pcap(3PCAP)](https://www.tcpdump.org/manpages/pcap.3pcap.html)). The usual way is the
  "ChmodBPF" launch daemon shipped with Wireshark (also a Homebrew cask): it creates the
  `access_bpf` group, adds the installing user and sets the devices' group at every boot; a
  reboot or re-login is needed
  ([Homebrew cask](https://formulae.brew.sh/cask/wireshark-chmodbpf),
  [Wireshark Q&A](https://ask.wireshark.org/question/16508/chmodbpf-permission-denied-on-macos-10154-catalina);
  search summaries). The SharpPcap page says "OSX (at least as of 11.1) lacks libpcap with
  pcap_open" (verified: [SharpPcap](https://github.com/dotpcap/sharppcap)). Whether
  SharpPcap's normal open path works on current macOS is **not verified** - it is the first
  pcap item on the macOS checklist.
- **TAP:** none. The old third-party TAP kernel extension is unmaintained and not notarized
  ([Tunnelblick](https://tunnelblick.net/cTunTapConnections.html), search summary), and on
  Apple Silicon loading any third-party kernel extension needs reduced boot security
  ([Eclectic Light](https://eclecticlight.co/2024/07/24/how-macos-is-moving-away-from-kernel-extensions/)).
  The built-in `utun` carries IP packets only, not Ethernet frames, so it cannot carry a
  guest's ARP.
- **vmnet.framework:** Apple's API for virtual machines to read and write frames; "host
  mode" and "shared mode" are documented, from macOS 10.10 (verified:
  [Apple vmnet](https://developer.apple.com/documentation/vmnet)). Using it needs either root
  or the `com.apple.vm.networking` entitlement, which "is restricted to developers of
  virtualization software. To request this entitlement, contact your Apple representative"
  (verified: [entitlement page](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.vm.networking)).
  A bridged mode exists in newer SDKs (macOS 10.15 or 11; **not verified** against Apple's
  header). The API is C with Objective-C blocks, XPC dictionaries and dispatch queues,
  awkward to call from .NET (assumed: needs a block-calling shim). Large effort for a feature
  that needs root anyway.
- **Unprivileged ping:** a datagram ICMP socket works without root; .NET's own `Ping` uses
  it when raw sockets are not allowed, with the comment "macOS/iOS has ability to send ICMP
  echo without RAW" (verified:
  [Ping.RawSocket.cs](https://source.dot.net/System.Net.Ping/System/Net/NetworkInformation/Ping.RawSocket.cs.html)).
- **Wi-Fi:** same access-point rule as Linux: no bridging over Wi-Fi (assumed for BPF
  injection; not measured on a Mac).

### 5.3 FreeBSD, OpenBSD, NetBSD

- **.NET on BSD:** FreeBSD has a community-supported .NET port, not a Microsoft-supported
  one ([FreeBSD wiki](https://wiki.FreeBSD.org/.NET),
  [dotnet/runtime discussion](https://github.com/dotnet/runtime/discussions/102377);
  search summaries). I found no .NET runtime for OpenBSD or NetBSD (**not verified**
  exhaustively). So "BSD" for RetroCore realistically means **FreeBSD**, and only the
  pure-C# NAT is sure to work there without extra native testing.
- **BPF:** `/dev/bpf` with devfs; permissions set by the admin (devfs rules) (verified for
  the general rule: [pcap(3PCAP)](https://www.tcpdump.org/manpages/pcap.3pcap.html)).
- **TAP:** FreeBSD `tap(4)` is "restricted to the super-user" unless the sysctl
  `net.link.tap.user_open` is non-zero; opening `/dev/tap` clones the next free device;
  `net.link.tap.up_on_open` marks it up on open; each read returns one frame (verified:
  [FreeBSD tap(4)](https://man.freebsd.org/cgi/man.cgi?query=tap&sektion=4)). OpenBSD:
  `/dev/tapN`, created by `ifconfig tapN create` or by opening it, one frame per read and
  write, writes never block and drop with `ENOBUFS` when full (verified:
  [OpenBSD tap(4)](https://man.openbsd.org/tap.4)). No ioctl is needed to start passing
  frames on FreeBSD (assumed from the man page; check). Bridging with `if_bridge` is admin.

### 5.4 Windows

- **Npcap** is what pcap uses today. Installer options include "WinPcap API-compatible
  mode" (default yes) and "Restrict Npcap driver's access to Administrators only"; with
  the default install a normal user can capture (verified:
  [Npcap guide](https://npcap.com/guide/npcap-users-guide.html)). So the CLI's "running as
  Administrator?" hint is only right for the admin-only install.
- **Silent install is OEM-only** ("available only for Npcap OEM"), and "the free/demo Npcap
  does not normally allow redistribution" (verified:
  [Npcap guide](https://npcap.com/guide/npcap-users-guide.html),
  [Npcap OEM redistribution](http://npcap.com/oem/redist)). We cannot ship Npcap inside
  RetroCore, and a build machine cannot install it unattended without an OEM licence.
- **Host-to-guest over the same card does not work** (Npcap issue 544, section 4). The
  KM-TEST loopback adapter plus pcap gives a private host-only network (measured on the
  ND-100, 2026-09-27).
- **Wi-Fi:** pcap with the guest's MAC does not work over Wi-Fi (RetroCore's ND-100 note;
  the access-point rule in 5.1).
- **TAP on Windows:** the TAP-Windows6 driver is an "NDIS 6" TAP used by VPN software; it is
  a signed kernel driver an admin installs (verified:
  [tap-windows6](https://github.com/OpenVPN/tap-windows6)). It would only give a host-only
  segment, which the loopback adapter plus pcap already gives. Wintun is "akin to Linux's
  /dev/net/tun" for "layer 3 networking protocols": IP packets, no Ethernet frames, so a
  guest's ARP cannot cross it (verified: [wintun.net](https://www.wintun.net/)).
  **Recommendation: no TAP backend on Windows.**
- **Unprivileged ping:** `IcmpSendEcho` / `IcmpSendEcho2` in `Iphlpapi.dll` send an echo and
  return the replies, available since Windows 2000 (verified:
  [IcmpSendEcho](https://learn.microsoft.com/en-us/windows/win32/api/icmpapi/nf-icmpapi-icmpsendecho));
  the page does not mention admin rights. That it works without admin is **not verified** by
  a run; that .NET's `Ping` uses it on Windows is assumed.

### 5.5 SharpPcap itself

MIT licence (verified: [REUSE.toml](https://raw.githubusercontent.com/dotpcap/sharppcap/master/REUSE.toml)).
The project page names Windows, Mac and Linux; BSD and ARM64 are not mentioned (verified:
[SharpPcap](https://github.com/dotpcap/sharppcap)). It is a managed wrapper over the system
libpcap, so ARM64 should work wherever an ARM64 libpcap is installed (assumed; **not
verified**).

### 5.6 TAP from .NET: no library needed

P/Invoke into the C library. Constants below are assumed and must be checked against the
system headers in the Linux job:

| OS | Calls | Notes |
|---|---|---|
| Linux | `open`, `ioctl(fd, TUNSETIFF, ref ifreq)`, `fcntl(F_SETFL, O_NONBLOCK)`, `read`, `write`, `close` from `libc` | `struct ifreq` is a 16-byte name plus a 24-byte union (40 bytes on 64-bit); `ifr_flags = IFF_TAP | IFF_NO_PI` (0x0002, 0x1000); `TUNSETIFF` is `_IOW('T', 202, int)` = 0x400454CA (**not verified** against headers). `errno` through `Marshal.GetLastPInvokeError` with `SetLastError = true`. |
| FreeBSD | `open("/dev/tapN")`, `read`, `write`, `fcntl`, `close` | No ioctl needed for basic use (assumed). |
| macOS | not possible (no TAP) | |

Reading can be done from `Poll` on the emulation thread with a non-blocking descriptor and a
cap per call, exactly as nd500x does - no extra thread.

## 6. Comparison table

"Admin" = admin rights once (install or one-time setup) / on every run. "LAN reach" = other
machines on the local network can reach the guest without forwarding rules.

| Backend | Host | Works? | Admin | Wi-Fi OK? | LAN reach | Host reaches guest | In containers | Effort |
|---|---|---|---|---|---|---|---|---|
| pcap | Windows | Yes, in use | Once (install Npcap) / no | No | Yes (wired) | No, unless the KM-TEST loopback adapter is used | n/a | Small: fix the section 4 gaps |
| pcap | Linux | Expected; never run | Once (`setcap`) / no, or root every run | No | Yes (wired) | No (assumed, as on Windows; not measured) | Only with host networking; otherwise sees only the container's own link | Small: test + gaps |
| pcap | macOS | Not verified (SharpPcap macOS note) | Once (ChmodBPF + reboot) / no | No | Yes (wired) | No (assumed) | n/a | Small to medium |
| pcap | FreeBSD | Not verified (.NET is a community port) | Once (devfs rules) / no | No | Yes (wired) | No (assumed) | n/a | Medium, low priority |
| TAP | Linux | Yes (the nd500x C version works) | Once (create device for the user) / no | n/a (host-only) | Only if the admin bridges (wired) or routes it | Yes | `NET_ADMIN` + `/dev/net/tun` | Small (about 200 lines) |
| TAP | FreeBSD | Expected; not verified | Once (`user_open` sysctl, permissions) / no | n/a | Only if the admin bridges | Yes | n/a | Small to medium |
| TAP | macOS | No (no TAP device) | - | - | - | - | - | - |
| TAP | Windows | Possible with a driver | Once (install signed driver) | n/a | Only via Windows bridging (admin) | Yes | n/a | Medium; adds nothing over loopback + pcap. Not recommended. |
| vmnet | macOS only | Yes (Apple API) | Root every run, or Apple's restricted entitlement | Shared mode yes; bridged not verified | Bridged mode only | Yes | n/a | Large (C blocks and XPC from .NET) |
| NAT | Windows | To build | None | Yes | Only through port forwards | Yes, through port forwards | n/a | Large, one code base for all hosts |
| NAT | Linux | To build | None (outgoing ping needs `ping_group_range`) | Yes | Only through port forwards | Yes | Yes, no extra rights | (same code) |
| NAT | macOS | To build | None | Yes | Only through port forwards | Yes | n/a | (same code) |
| NAT | FreeBSD | To build | None (outgoing ping not verified) | Yes | Only through port forwards | Yes | n/a | (same code) |

Bottom line per host:
- **Windows:** NAT for "just works" and Wi-Fi laptops; pcap (Npcap) for a guest that is a
  full member of a wired LAN; KM-TEST loopback + pcap for a host-only segment.
- **Linux:** NAT by default; pcap for LAN presence on a wired card; TAP for a clean
  host-only link and for containers that already allow `NET_ADMIN`.
- **macOS:** NAT is the only option that needs no setup and no root; pcap over BPF for LAN
  presence on a wired card after ChmodBPF. No TAP; vmnet not worth it now.
- **FreeBSD:** NAT; TAP later if anyone asks. OpenBSD/NetBSD: no .NET runtime found.

## 7. The built-in NAT

### 7.1 What it is

A new backend, selected with `net=nat`, that plays the part of a small network with one
router on it. The guest sends ordinary Ethernet frames; the backend answers ARP for the
router, hands out an address with DHCP, relays name lookups to the host's resolver, and for
every TCP connection or UDP exchange the guest starts, it opens an ordinary host socket and
copies the data across. It is **not** packet-rewriting NAT in the RFC 3022 sense - that
needs raw sockets and admin rights. It ends the guest's TCP connection inside the emulator
and starts a separate host connection: a relay. RFC 3022, RFC 4787 (UDP) and RFC 5382 (TCP)
are still the model for how long mappings live and how they behave.

### 7.2 Address plan (defaults, all configurable)

| What | Default | Why |
|---|---|---|
| Guest network | 10.0.2.0/24 | Private range; the RISC-V tests already use these numbers. |
| Gateway (router) | 10.0.2.2 | Also reaches the host itself (7.9). |
| Name server | 10.0.2.3 | Relays to the host's resolver. |
| First DHCP address | 10.0.2.15 | Then .16, .17 ... for further guests on the same network. |
| Gateway MAC | a locally administered address of our own, e.g. `02:52:43:00:02:02` | Bit 1 of the first byte set means "locally administered". Not copied from any other program. |

A user whose guest has a hard-coded address (old Unix, SINTRAN) sets the network to match
the guest instead of reconfiguring the guest.

### 7.3 Pieces, each from its RFC

| Piece | RFC | Behaviour |
|---|---|---|
| Ethernet | - | Pad frames to 60 bytes toward the guest; never send more than the guest's MTU. |
| ARP | [RFC 826](https://www.rfc-editor.org/rfc/rfc826) | Answer requests for the gateway and DNS addresses. Learn each guest's MAC and IP from its frames. Optional proxy ARP: answer for any off-network address with the gateway MAC (nd500x lesson 2). Ask the guest with ARP before sending to it if its MAC is not known. |
| IPv4 | [RFC 791](https://www.rfc-editor.org/rfc/rfc791), [RFC 1122](https://www.rfc-editor.org/rfc/rfc1122) | Check and fill header checksums; reassemble fragments from the guest (with a time limit and a memory limit); fragment toward the guest when a UDP reply is bigger than its MTU. This matters: a Sun-3 doing NFS over UDP uses large datagrams (8 KB assumed from SunOS defaults; check). |
| ICMP | [RFC 792](https://www.rfc-editor.org/rfc/rfc792) | Echo to the gateway or DNS address: answered locally. Echo to the outside: per OS (7.6). "Port unreachable" back to the guest when a host UDP socket reports "connection refused". |
| UDP | [RFC 768](https://www.rfc-editor.org/rfc/rfc768), [RFC 4787](https://www.rfc-editor.org/rfc/rfc4787) | One host UDP socket per (guest address, guest port); an idle mapping is kept at least 2 minutes (RFC 4787's requirement; check the exact wording when implementing). |
| TCP | [RFC 9293](https://www.rfc-editor.org/rfc/rfc9293) (replaces RFC 793), [RFC 5382](https://www.rfc-editor.org/rfc/rfc5382), [RFC 6298](https://www.rfc-editor.org/rfc/rfc6298) | See 7.4. |
| DHCP / BOOTP | [RFC 2131](https://www.rfc-editor.org/rfc/rfc2131), [RFC 2132](https://www.rfc-editor.org/rfc/rfc2132), [RFC 951](https://www.rfc-editor.org/rfc/rfc951) | DISCOVER/OFFER/REQUEST/ACK; options: subnet mask, router, DNS server, lease time, MTU. Answer plain BOOTP too - many 1980s/90s stacks only speak BOOTP. Fixed lease per MAC, so a guest keeps its address across reboots. |
| DNS | [RFC 1035](https://www.rfc-editor.org/rfc/rfc1035) | Relay each query unchanged over UDP to the host's DNS servers (.NET lists them through the network-interface properties on every OS - assumed) and return the answer. Fallback when the host has no usable server address: answer A queries from the host's resolver call, and say in `net.status` that only name-to-address lookups work. Over-size answers: set the truncated bit, then relay over TCP when the guest retries. |
| NAT behaviour | [RFC 3022](https://www.rfc-editor.org/rfc/rfc3022) | The model for mappings, timeouts and the application-helper problem (FTP, 7.8). |
| Later: RARP + TFTP | [RFC 903](https://www.rfc-editor.org/rfc/rfc903), [RFC 1350](https://www.rfc-editor.org/rfc/rfc1350) | A Sun PROM boots over the network with RARP and then TFTP (assumed from Sun boot behaviour; check against the PROM). Lets a diskless Sun-3 boot from a host folder. Phase 5. |

### 7.4 TCP: the guest side

The guest-side TCP is the largest piece. It is written for the guest's benefit, not for speed
on the internet - the host socket does the hard work toward the internet.

- **Opening (guest connects out):** on the guest's SYN, start the host connect first and send
  SYN-ACK only when it succeeds; if the host connect is refused, send RST; if it times out,
  send an ICMP "unreachable" or nothing (the guest gives up by itself). The guest gets the
  true answer.
- **Options:** offer only MSS in our SYN-ACK. No window scaling, no SACK, no timestamps.
  Old stacks do not know them, and RetroCore measured (2026-09-27) an ND TCP firmware whose
  option parser misreads anything after MSS. Use the guest's MSS; if it sends none, use 536
  (the RFC 1122 / RFC 9293 default).
- **Sending to the guest:** never more unacknowledged data than the guest's advertised window.
  Old stacks advertise small windows (a few KB) - that is fine, the relay just sends less at a
  time. Probe a zero window with one byte now and then (RFC 9293 "persist").
- **Retransmitting to the guest:** frames can only be lost inside the guest (its receive ring
  full). Timers count **emulated time** - `Poll` calls or machine cycles, not host time -
  otherwise a paused or slowed-down machine is flooded with retransmissions it cannot take.
  Start at 1 second of guest time, double on each retry (RFC 6298).
- **Receiving from the guest:** accept in-order data, ACK every segment at once (old stacks
  with small windows stall on delayed ACKs), drop out-of-order segments and re-ACK the last
  in-order byte (the guest resends). Our advertised window = free space in the buffer toward
  the host socket, so a slow host connection slows the guest down by itself.
- **Closing:** guest FIN -> `Shutdown(Send)` on the host socket (half-close; rsh and some ftp
  clients need it); host end of stream -> FIN to the guest; host reset -> RST to the guest;
  guest RST -> close the host socket at once. Keep a short TIME-WAIT per connection so a late
  retransmitted FIN still gets its ACK.
- **Back-pressure:** when the guest is slow or paused, stop reading the host socket once that
  connection's buffer is full. The host TCP stack then slows the remote end down. Buffers
  come from `ArrayPool<byte>`.
- **Limits:** a cap on connections per guest and on total buffer memory; when it is hit,
  refuse new connections with RST and count it.

### 7.5 Threading

- **Emulation thread** (as today): `Send` copies the guest's frame into a bounded ring and
  returns; `Poll` hands at most N frames (64, like nd500x) from the to-guest ring to the NIC.
  Frames that do not fit are dropped and counted, as on real Ethernet.
- **One NAT thread per NAT network:** reads guest frames from the ring, runs
  ARP/DHCP/DNS/IP/TCP/UDP, and does all socket work with non-blocking sockets and
  `Socket.Select` (short timeout, e.g. 10 ms, so it also services timers). No `async`, no
  thread per connection, no LINQ, no `foreach`. Whether `Socket.Select` has a socket-count
  limit on any OS needs checking (**not verified**); if it does, use several select groups.
- Guest-side TCP timers advance from `Poll` (emulated time); host-side timeouts run on the
  NAT thread (host time).
- Nothing ever calls into a chip from the NAT thread (house rule: a machine is one thread).

### 7.6 Ping to the outside, per OS

| OS | How | When not allowed |
|---|---|---|
| Windows | `IcmpSendEcho2` through .NET's `Ping` | - |
| macOS | datagram ICMP socket (what .NET's `Ping` does without raw rights) | - |
| Linux | datagram ICMP socket; works only when the user's group is inside `net.ipv4.ping_group_range` | Drop the echo, count it, and say in `net.status`: "outside ping not allowed on this host: set net.ipv4.ping_group_range". **Never fake a reply.** |
| FreeBSD | not verified | as Linux |

`Ping` waits for its answer, so the NAT thread hands echoes to one helper thread with a queue;
the helper only queues the reply back for the NAT thread.

### 7.7 Port forwarding

A rule names the protocol, where the host listens, which guest and which port:

    tcp:2323:23                     host port 2323 (every host address) -> guest port 23
    tcp:127.0.0.1:2323:23           the same, this computer only
    tcp:0.0.0.0:2121:21             all host addresses, port 2121 -> guest port 21
    tcp:8080:10.0.2.16:80           to a specific guest on a shared network
    udp:5353:53                     UDP
    tcp:6000-6009:6000              a range: host 6000..6009 -> guest 6000..6009 (X11 displays)

- **Many rules**, any mix of TCP and UDP, added and removed while the machine runs
  (`net.forward add|remove|list`; `del` works as `remove`, and a bare rule is an add, so the
  .ini line `net.forward tcp 2323 23` works).
- **Listen address:** default **every host address** (`0.0.0.0`), the owner's decision of
  2026-11-12 (see "Decisions" at the end), so other computers on the network reach the guest
  at once. `127.0.0.1` in the rule keeps it to this computer; one LAN address limits it to that
  network. IPv6 listen (`[::1]`): not built.
- **Guest address:** default = the address the NAT gave the guest by DHCP, or the address it
  learned from the guest's own frames; a fixed address can be named. Naming a MAC: not built.
- **How it runs:** a `Socket` listens on the host; on accept, the NAT opens a TCP connection
  to the guest **from the gateway address** (nd500x lesson 3), so the guest needs no route.
  If the guest refuses (RST), the host socket is closed.
- **Source port toward the guest:** the relay may pick a port below 1024 on the guest side,
  because it builds those packets itself. rlogind/rshd on old Unix check for such a
  "reserved" client port (assumed from BSD behaviour; check per guest). A per-rule flag can
  ask for it: not built; the relay uses gateway ports from 49152 up.
- **Host ports below 1024:** Linux needs a capability to listen there; defaults use 2323
  instead of 23 and so on (macOS behaviour **not verified**).
- **Conflicts:** a host port already in use is reported by name; the other rules still start.

### 7.8 Known application problems

- **FTP:** the control connection forwards fine. Data connections are the problem: in passive
  mode the guest server answers with its own address (10.0.2.15) and a port the host client
  cannot reach. Either tell users to use active mode from the host client (the guest then
  connects out through the NAT, which works), or later add an FTP helper that rewrites the
  PASV/PORT replies and opens a forward on the fly (what RFC 3022 calls an application-level
  gateway). Open decision 9.
- **X11 from the guest to a host X server:** the guest connects to 10.0.2.2:6000+n, which the
  gateway sends to the host's own 127.0.0.1:6000+n (7.9). The host X server must listen on
  TCP.
- **Anything that sends its own address inside the data** (active FTP from the guest,
  talk/ntalk): works only when the other end does not need to connect back in.

### 7.9 The gateway address reaches the host itself

Connections from the guest to the gateway address (10.0.2.2) go to the host's own loopback
(127.0.0.1). That is how a guest reaches a host X server, a host FTP/HTTP server, or a
host-side test server. It also lets a guest reach things on the host that are not otherwise
exposed, so it can be switched off (open decision 5).

### 7.10 Several machines on one NAT network

`net=nat:labnet`: every machine in the same RetroCore process that names the same network
shares one virtual switch and one gateway. The switch learns which MAC sits on which port,
floods broadcast, and gives each guest its own DHCP address. Two guests can then talk to each
other directly (ping, telnet between them) and both reach the outside. Forward rules name the
target guest by address or MAC. `net.status` warns when two guests use the same MAC (nd500x
lesson 7). Across processes or computers: later, by joining the network to a segment in the
style of the legacy `UdpEthernetBackend` - out of scope here.

### 7.11 Library or our own code?

| Choice | Licence | Notes |
|---|---|---|
| Write it in C# ourselves | MIT, ours | No native parts, same code on every OS .NET runs on (including the FreeBSD port), follows the house rules (no LINQ, no `foreach`, pooled buffers), one thread model we control, easy to test in-process. Large but well defined: everything is in the RFCs above. **Recommended.** |
| libslirp (C) through P/Invoke | BSD-3-Clause, some MIT files ([Debian copyright file](https://sources.debian.org/src/libslirp/4.9.1-1/debian/copyright); search summary) | Mature, but a native library to build and ship for four OSes and two CPU types; packagers list GLib as a dependency (search summary, **not verified**); its own event loop and threading would have to be wrapped. |
| gVisor network stack (Go), smoltcp (Rust), lwIP (C) | Apache-2.0 / 0BSD / BSD (smoltcp's 0BSD seen on its crate page in search results; the others **not verified**) | The same native-library cost as libslirp, plus a second language toolchain. |
| Existing C# code | various | No maintained C# user-mode TCP/IP stack with NAT was found. "VEthernet" is a C# tunnel-to-proxy program, "SharpNet" in the ZeroHub repository is IP/TCP/UDP packet code, Mono.Nat asks home routers to open ports (UPnP), not a stack (search summaries; licences **not verified**). PacketDotNet only parses packets. None is worth depending on. |

Recommendation: write it ourselves. Reading and building headers takes `Span<byte>` and
`BinaryPrimitives` (network byte order is big-endian); no packet library is needed.

### 7.12 Configuration (house rule: command-line flag + ini key + help line)

RetroCore machines already take options as machine options (`--machine-args "net=pcap"` in
`retrocore-cli`, the config window in the app, saved with the machine), and startup scripts
(`.ini` files, run by both hosts) take `net.*` commands. Every new setting must exist in all
three places in the same commit: the machine option (command line), the matching `net.*`
command usable in an `.ini` startup script, and a help line in the option description and in
`--help`. Whether "ini key" means exactly the `.ini` startup script for this project needs
the owner's yes (open decision 11).

| Machine option | Values | Command | Meaning |
|---|---|---|---|
| `net` | `none` / `nat` / `nat:<network>` / `pcap` / `tap` | `net.nat [network]`, `net.pcap`, `net.tap`, `net.off` | Which backend. |
| `net-device` | adapter (pcap) or device name (tap, default `rc0`) | (argument of the commands) | Existing option, extended to TAP. |
| `net-card` | a card's number or name; empty = the only card | `--card=` on every `net.*` command below | Which network card the options are for, on a machine that can have several (the PCs). Built 2026-12-29, see "Each card has its own connection". |
| `net-forward` | one rule, or several separated by `;` | `net.forward add <rule>`, `net.forward del <rule>`, `net.forward list` | Port forwarding. On the command line the owner's suggested form is repeatable: `--net-forward tcp:2323:23 --net-forward tcp:2121:21`. The config window shows a table with one field per part (protocol, listen address, host port, guest, guest port), never a free text box (house rule). |
| `net-nat-network` | `10.0.2.0/24` | `net.nat.network` | Address plan. |
| `net-nat-host-loopback` | `on` / `off` | `net.nat.hostloopback` | 7.9. |
| `net-nat-dns` | `host` / an address | `net.nat.dns` | Where name lookups go. |
| `net-nat-proxy-arp` | `off` / `on` | `net.nat.proxyarp` | 7.3, for guests without a default route. |

**Each card has its own connection** (the owner's decision, 2026-12-29: the network always belongs
to the card, on every machine). With one card nothing changes and no card is named. With several:

- `net.nat`, `net.pcap`, `net.link`, `net.forward` and `net.off` take `--card=<number or name>`, before
  the rule in `net.forward`. Without it they stop and list the cards. `net.status` shows each card.
- The options `net`, `net-device` and `net-forward` are for the card `net-card` names. With none
  named, `nat`, `pcap`, `tcp:` and `udp` give every card a connection of its own; `listen`, `hub`,
  `tap:` and port forwards can only be for one card, so they stop with the list of cards.
- What is chosen before there is a card waits for the first card put in.
- On a machine with a card list (the PC/XT and PC/AT) each network card has settings of its own, in
  the lines of its slot: `--isa3.net=nat`, `--isa3.net-device=NAME`, `--isa3.net-forward=tcp:2323:23`
  (again for more rules). They win over `net`, `net-device` and `net-forward`, which are for the
  cards that have none. The settings window asks each network card on the Ports page, and no other
  card; a card moved to another slot takes them along. Settings saved before 2026-12-29 are given to
  the cards when they are read: to the card `net-card` names, else as described above, a network that
  only one card can have and the port forwards to the first card.
- A machine that is put away closes its connections, so the port or adapter is free for the next.

`net.status` shows: the backend, guest MACs and addresses seen, DHCP leases, open connections
and mappings, forward rules and whether each is listening, and a counter for every kind of
drop (ring full, unsupported protocol, outside ping not allowed, ...).

`Sun3Machine` and `RiscVVirt` both need their `net` value lists and `ApplyNetworking`
updated the same way; better, one shared helper in `Machines.Base`, so the next machine (the
PC NE2000) does not copy it a third time.

### 7.13 What is built (2026-11-22)

In `RetroCore.Network/src/Nat/`: `NatEthernetBackend` (the backend, spec `nat`,
its NAT thread and the two bounded queues of 7.5), `NatRouter` (ARP, IPv4 checks, ping to the
gateway and name server, DHCP and plain BOOTP with a fixed address per MAC, UDP mappings with the
two-minute idle time, the name server relay, TCP out as in 7.4 with timers in polls), and
`NatPacket` (checksums and header builders). The gateway reaches the host's 127.0.0.1 (7.9),
switchable off. Options: the `net` value `nat` in every machine (`HostNetworkOptions.NetValues`,
help in `HostNetworkOptions.PcapHelp`), and the startup-script command `net.nat`, which takes
`hostloopback=off` as its argument instead of a separate `net.nat.hostloopback` command. Both
hosts register the factory. Unit tests (9.1): `NatEthernetBackendTests` - ARP, ping, DHCP,
BOOTP, TCP to a host listener and back with the close both ways, refused connect, host loopback
off, retransmit counted in polls and not in host time, UDP to a host socket and back.

The name lookup fallback (`NatNameResolver`) is in: with no name server address on the host,
A queries are answered from the host's resolver on a helper thread of their own, other
questions get RCODE 4 "Not Implemented", and `net.status` says that only name-to-address
lookups work (`NatNameResolverTests`). The real-guest run is `RiscVLinuxNatTests` (Explicit,
about 25 seconds from a Release build): `udhcpc` gets the lease of 10.0.2.15, `wget` fetches
a page from a test web server on 127.0.0.1 through 10.0.2.2, `nslookup localhost 10.0.2.3`
answers 127.0.0.1. With host loopback off the same test fails at the page, as it must. Network code is
tested locally, with no CI job (Ronny, 2026-11-22); whether the NAT tests pass on Linux is not
verified.

Not built yet, each dropped and counted in `net.status` rather than answered with something
made up: IP fragments both ways and outside ping (phase 3), traffic between guests (phase 4), and the
`net-nat-network`, `net-nat-dns` and `net-nat-proxy-arp` options. A name lookup the guest
retries over TCP (after a truncated answer) goes to the host's name server on TCP port 53 like
any other TCP connection; no test covers that yet.

## 8. Fixes to the pcap backend (phase 0)

All six are in the code (2026-11-15), with unit tests that need no adapter: guest address
learned from its transmits plus a kernel filter (`GuestMacFilter`), `IpChecksumRepair` and
`EthernetFrameRing` in `RetroCore.Network`, padding in `EthernetManager`, the
per-system text in `PcapSetupAdvice`, and one `EthernetManager.ApplyHostNetworking` for every
machine. Still open: the hand checks in phase 0's "done when" (section 10).

1. Learn the guest MAC from the first frame it sends, then drop captured frames whose source
   is that MAC (self-echo) and set a kernel capture filter
   `ether dst <guest MAC> or broadcast or multicast`. Or add a "current MAC" to
   `IEthernetController` so the backend knows it up front. Either way the guest stops seeing
   the whole LAN.
   Learning alone was not enough (measured 2026-11-23: a host with the card's address still in
   its ARP cache sent unicast, and nothing reached the card until its first frame). Since then
   both: RetroIO's pcap backend takes the addresses up front (`IEthernetGuestAddresses`), and
   `EthernetManager.Poll` gives it each card's current address, read through
   `IEthernetStationAddress` (Abstractions, `Network/`) from the LANCE adapter (init block
   PADR), the DP8390 adapter (PAR0-PAR5) and VirtIO net (its fixed config MAC). The manager
   reads the addresses on every poll, so a guest that loads a new one is followed (old removed,
   new added); a new backend is told every card again; a removed card is taken off. All of it
   on the emulation thread. Tests: `EthernetManagerGuestAddressTests` (Machines.Base) and one
   per card package. The legacy ND-100/Sun-3 path does the same in `LanceHostLink`.
2. Repair checksums on frames the host itself sent (port of `IpChecksumRepair`, no allocation).
3. Pad frames shorter than 60 bytes on the way to the guest (in the backend or the manager,
   so the Sun-3 and the coming NE2000 get it too).
4. A bounded queue with pooled buffers; at most N frames per `Poll`; count drops.
5. Error and help text per OS: Npcap on Windows, `setcap cap_net_raw` or root on Linux,
   ChmodBPF on macOS, devfs rules on FreeBSD. Say that the host running the emulator cannot
   reach the guest through the same card, and that Wi-Fi does not work.
6. The same handling of unknown `net` values in every machine (today Sun-3 quietly ignores
   them, RISC-V throws).

## 9. Testing plan

### 9.1 Tests that need no admin and no network (any OS, every build)

Fast unit tests, in-process: a test "wire" sends hand-built frames into the NAT backend and
checks the frames that come back, the same shape as `GatewayResponder`. The far end is real
host sockets on 127.0.0.1 (a `TcpListener`, a UDP echo socket, a tiny DNS answerer on a
loopback port). Each RFC behaviour gets its own test: ARP reply, DHCP four-step and BOOTP,
DNS relay and truncation, TCP open / refused / half-close / reset, zero window, retransmit
counted in emulated time, out-of-order drop, fragment reassembly and fragmentation, many
forward rules at once, a port already in use, two guests on one network with the same MAC.

These prove the NAT does what the RFCs say and catch regressions. They do **not** prove an
old guest stack works with it - that is what 9.2 is for.

### 9.2 Real guests (long tests, run by name only)

Following the house rule that long tests are `[Explicit]`:
- RISC-V Linux guest with `net=nat`: DHCP gives 10.0.2.15; `wget` from a test HTTP server on
  the host's 127.0.0.1 through 10.0.2.2; a name lookup through 10.0.2.3; and a forward rule
  from a host port to a listener inside the guest, checked from the test with a `TcpClient`.
- Sun-3 SunOS with `net=nat`: ping the gateway, telnet out to a host test server, telnet in
  through a forward. Later: an NFS mount from a host test server (fragments).
- Later the PC with the NE2000 and DOS/Xenix stacks - the oldest, smallest-window stacks are
  the real test of 7.4.

### 9.3 Tested locally, no CI job

Network code is always tested locally: the tests of 9.1 and the guest tests of 9.2 are run by
hand on the developer's own computer. There is no CI job for them (Ronny, 2026-11-22).

### 9.4 macOS hand checklist

Run on an Apple Silicon Mac and, if one is available, an Intel Mac. Write down the macOS
version, the CPU and the result of each line.

1. Start `retrocore-cli` with the RISC-V Linux machine and `net=nat`. The guest gets
   10.0.2.15 by DHCP.
2. In the guest: `ping 10.0.2.2` answers. `ping` to an outside address answers (the datagram
   ICMP path).
3. In the guest: a name lookup of a public host name works.
4. In the guest: fetch a web page from the internet; fetch one from a server on the Mac's own
   127.0.0.1 through 10.0.2.2.
5. Forward `tcp:2323:23` (or to the guest's ssh/telnet) and connect from the Mac's terminal.
   Forward with listen `0.0.0.0` and connect from another computer on the LAN; note whether
   the macOS firewall asks and what it says.
6. Repeat 1-4 on Wi-Fi only.
7. Install ChmodBPF (Wireshark's or the Homebrew cask) and reboot. `net.devices` lists the
   adapters. `net=pcap` on a **wired** adapter: the guest gets an address from the LAN's
   router; another LAN computer can ping it. Note whether SharpPcap opened the device at all
   (the "pcap_open" note in 5.2).
8. `net=pcap` on Wi-Fi: record what happens (expected: no DHCP answer).
9. Without ChmodBPF: `net=pcap` gives the macOS-specific error text from section 8.
10. Stop the machine: no listening ports left (`lsof -iTCP -sTCP:LISTEN`), no RetroCore
    process left.

### 9.5 Later: GitHub's hosted build machines

Verified on [GitHub-hosted runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners):
"The Linux and macOS virtual machines both run using passwordless sudo"; "Windows virtual
machines are configured to run as administrators with User Account Control (UAC) disabled";
macOS runners exist for Apple Silicon (`macos-latest`, `macos-15`) and Intel
(`macos-15-intel`).
- **All three:** the no-admin NAT tests (9.1) and the RISC-V NAT guest test.
- **Linux:** TAP and veth+pcap tests with sudo.
- **macOS:** pcap with sudo (root can open `/dev/bpf*`); whether macOS offers a pair of
  connected virtual Ethernet devices for a send-and-capture test is **not verified**. Outside
  ping through datagram ICMP.
- **Windows:** NAT only. Npcap's unattended install is OEM-only and the free edition may not
  be redistributed (5.4), so pcap on Windows stays a hand test unless an OEM licence is bought.
- Tests use servers on 127.0.0.1 so they never depend on the internet.

## One host network path for every controller

Owner's rule (2026-11-19): every network controller of every machine reaches the host the
same way. Anything on the host side (opening a pcap adapter by name, padding short received
frames, the error text when the adapter is missing, the `net` / `net-device` options with
their .ini and help lines, the `net.status` counters) lives in the shared path and never in a
card or a machine. The shared path is `IEthernetBackend` / `EthernetBackends`
(`RetroCore.Abstractions/src/Network`) plus `EthernetManager` /
`HostNetworkOptions` (`RetroCore.Machines.Base/src/Network`).

Inventory, read from the code 2026-11-19:

| Machine | Controller | How it reaches the host today |
|---|---|---|
| PC/AT (all boards) | NE2000 / NE1000, DP8390 (`RetroCore.Chips.NationalSemi`, cards in `RetroCore.Devices.Isa`) | Shared path: `Dp8390EthernetController`, `Ethernet.ApplyHostNetworking` in `PcAtMachineBase` |
| PC/XT | NE1000, DP8390 | Shared path: `Ethernet.ApplyHostNetworking` in `PcXtMachine` |
| Sun-3 | SunLance (Am7990) | Shared path: `Am7990EthernetController`, `Sun3Machine` |
| Sun-4c | SunLance (Am7990) | Shared path: `Sun4cMachine` |
| Sun-4m (SS10/20, LX, SS5) | SunLance (Am7990) behind DMA2 | Shared path: `Sun4mMachine`, `Sun4mLxMachine`, `Sun4mSs5Machine` |
| RISC-V virt | VirtIO net (`VirtioNet`) | Shared path: `RiscVVirt` |
| Sun-2 | none modelled | - |
| Mac (Classic, IIci) | none modelled | - |
| ND-100 (legacy `Emulated.*`) | Ethernet II card, `NDBusEthernetII` / `NDBusEthernetIIHle` (legacy `Am7990Lance`) | Shared path since 2026-11-22: `Emulated.HW/Common/Network/LanceHostLink.cs` (RetroIO backends + `EthernetManager`), see "The legacy machines" below |
| Sun-3 (legacy `Emulated.Machines/Sun/Sun3`) | `SunLance` (legacy `Am7990Lance`) | Shared path since 2026-11-22: the same `LanceHostLink`, from `MachineSun3Memory.AttachEthernet` |

What the legacy ND path has that the shared path does not have yet:

- Padding of received frames shorter than 60 bytes: **already in the shared path**
  (`EthernetManager.MinEthernetFrameBytes`, counter `RuntFramesPadded`), so every card above
  gets it.
- Adapter by name (`pcap:KM-TEST`): the shared pcap backend matches the adapter's name or
  description too (`PcapEthernetBackend.ResolveDevice`), set with `net-device`.
- Dropping the card's own transmitted frames when the adapter echoes them back (legacy
  `AttachNetwork` drops source MAC = own MAC). Done in the backends that can echo, not in the
  shared manager: pcap drops captured copies of the guest's own frames
  (`FramesDroppedSelfEcho`), UDP multicast drops frames from an address it sent from
  (`OwnEchoesDropped`); the NAT, TCP link, hub and TAP never hand a frame back to its sender.
- TCP, TCP-listen and UDP-multicast segments between emulators: built 2026-11-22, see
  section 12.
- The checksum repair for offloaded host frames: in the shared package
  (`RetroCore.Network/src/IpChecksumRepair.cs`), used by the pcap backend.

Target: one shared host-network package that every controller, new and legacy, uses. Steps
(1) to (3) of the old move order (self-echo drop, segment backends, checksum repair) are done as
described above, and the legacy machines moved on 2026-11-22 (below). Owner's request of
2026-11-22 ("the Emulated namespace ND-100 emulator also needs to be analysed and use the
network for the Ethernet controller, hooked to the RetroIO libs, and tested") overrides the
older rule that legacy packages stay pinned, for this one change.

### The legacy machines (analysed and moved 2026-11-22)

**Who used the old legacy network code** (read from the code, every `.cs` outside `Nuget/`):

| User | What it used |
|---|---|
| `NDBusEthernetII` (68000 card, `Emulated.HW/ND/CPU/NDBUS/NDBusEthernetII.cs`) | `IEthernetBackend`, `AttachNetwork` with its own self-echo drop, checksum repair and runt padding |
| `NDBusEthernetIIHle` (via `EthernetII/NDBusEthernetIIShared.cs`) | `IEthernetBackend`, `AttachNetwork` with self-echo drop only: no checksum repair, no padding |
| `ND100Machine.CreateAndRegisterDevice` (`ETH`, `ETHHLE`) | `EthernetBackendFactory.FromSpec(--net=)` |
| Debugger `device add ... --net=`, `NET list/attach/detach/status`, `--net=select[:prefix]` (`Emulated.Debugger/DebugCommands.Devices.cs`) | `PcapEthernetBackend.ListInterfaces/ListInterfaceDetails`, `EthernetBackendFactory`, `PcapEthernetBackend` for the Sun-3 |
| Sun-3 (`Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs`, `SetEthernetBackend`), `SUN3 ... --net=<id>` and the `%NET%` script variable | `IEthernetBackend`, `NullEthernetBackend`, `PcapEthernetBackend`. Defect found: every `SetEthernetBackend` added another transmit handler and never removed one, so a second attach sent each frame twice |
| Tests | ND-100: runt padding, link peer, HLE hub join, HLE DRAM dump, SINTRAN boot harness, the two two-node harnesses, HLE wire tests; backend tests (TCP, UDP, relay, null, checksum repair); Sun LANCE pcap tests (`Emulated.Tests.Chips`, [Explicit]) |

**How frames flowed, and the threads.** Old: the pcap backend's capture thread (and each TCP /
UDP backend's receive thread) raised `OnPacketReceived` and the card's handler ran there, on
that thread: echo check, checksum repair, padding, then `Am7990Lance.EnqueueReceivedPacket`,
which takes a lock and copies into the chip's 16-entry queue; the chip's `Clock` drains the
queue on the emulation thread. RetroIO's backends never call out from their threads: they queue
and hand frames over in `Poll`, which must run on the emulation thread. The legacy ND-100 has no
host-frame loop like the NuGet hosts (`EmulationEngine` polls once per video frame); its
emulation loop clocks every bus device once per ND-100 bus clock (`NDBusDeviceBase.Clock`), so
the poll goes in the card's `Clock`: `LanceHostLink.Clock` counts down and polls every 4096
clocks (`PollIntervalClocks`), the Sun-3 from its memory clock next to the LANCE. A frame then
waits well under a millisecond of guest time, not 16 ms.

**Options and INI lines, all kept:** `device add ETH|ETHHLE <n> --net=<spec>` with `pcap:<number>`
(the number `net list` prints), `pcap:<name>`, `select` / `select:<prefix>` (debugger menu, becomes
`pcap:<number>`), `tcp:HOST:PORT`, bare `HOST:PORT`, `listen[:PORT]`, `tcp-listen:PORT`, `udp`,
`udp:...`, `udp-mcast:...`; `NET list | attach <id> | <id> | detach | status | dump`; `SUN3 ...
--net=<id>`. The INI file in use is `RetroCore/scripts/ND100/ND100-configs.ini` (`ND100-ETHHLE-HUB`
uses `--net=tcp:127.0.0.1:5010`); a new `ND100-ETH-NAT` section shows `--net=nat`.

**What RetroIO already covered:** every backend (pcap with the adapter choice by connection name,
pcap name, description, address and `select:` prefix, ND-Loopback by default; the NAT; TCP link,
listen, hub, UDP multicast, TAP), the old spellings `tcp-listen`, `udp-mcast`, `udp:mcast`, the
self-echo drop (pcap learns the guest's address from what it sends; UDP drops its own; the others
never echo), the checksum repair (pcap), the registry. RetroCore's `EthernetManager` pads runts.

**What it lacked, and where that went:** an adapter chosen by NUMBER (`pcap:3`, `NET 3`, the
select menu) and the bare `HOST:PORT` form. Both are read by `LanceHostLink.TranslateSpec` (the
number indexes `PcapEthernetBackend.ListDeviceLabels`, the list `NET list` prints, and becomes
that adapter's label, which the adapter choice accepts). Nothing needed changing in RetroIO.

**The one path:** `LanceHostLink` is an `IEthernetController` for the legacy `Am7990Lance`,
registered with its own `EthernetManager`; `Attach(spec)` registers RetroIO's factories once,
makes the backend with `EthernetBackends.Create` and starts it. The cards keep their chip
behaviour and do none of the host-side work any more, so nothing is done twice: no echo drop by
source address in the card (a frame a backend hands over is from the wire), no checksum repair
(pcap does it), no padding (the manager does it). `ETHHLE` and the Sun-3 get repair and padding
for the first time. `NDBusEthernetII.RepairOffloadedChecksums` is gone (the pcap backend always
repairs; it had no switch in any INI or command).

**Packages.** `Emulated.HW.csproj` references `RetroIO.Network.Ethernet`, `.Nat` and `.Pcap`
(`0.1.0-local.*`) and `RetroCore.Machines.Base` (for `EthernetManager`; it was
already reached through `Machines.Accp`). The legacy projects target net10.0 like the packages,
so they consume them as they are. What had to change: the legacy projects at the repository root
had no `nuget.config`, so after 4da10527c `Emulated.HW` did not restore at all (`NU1101: Unable
to find package RetroIO.Network.Ethernet`, measured); a `nuget.config` at the repository root now
names nuget.org and `src/eng/localfeed`. Every project under `Nuget/` keeps its own.

**Deleted, because nothing uses them any more:** `EthernetBackendFactory.cs`, `IEthernetBackend.cs`,
`NullEthernetBackend.cs`, `PcapEthernetBackend.cs`, `TcpEthernetBackend.cs`, `TcpEthernetRelay.cs`,
`UdpEthernetBackend.cs`, `IpChecksumRepair.cs` in `Emulated.HW/Common/Network`, and their tests
(`Emulated.Tests/NDBusDevices/TcpEthernetBackendTests.cs`, `UdpAndRelayNetworkTests.cs`,
`UdpEthernetBackendResilienceTests.cs`, `Emulated.Tests.Chips/NullEthernetBackendTests.cs`,
`IpChecksumRepairTests.cs`); RetroIO has its own tests for each. `InProcessEthernetBridge.cs`
stays (test equipment for the two-node harnesses), now on RetroIO's interface and queued like
every backend, because the two machines in those harnesses run on two threads.

**Tests.** `Emulated.Tests/ND100/LanceHostLinkTests.cs`: a bare legacy LANCE set up through its
registers; a received frame waits until the poll and is handed over on the polling thread, not
the thread it came from; `Clock` polls every 4096 clocks and not sooner; a frame the LANCE
transmits reaches the backend; a 42-byte frame lands in the ring as 60 bytes once; every old and
new spelling makes the backend it names; two LANCEs on a TCP link (`listen:0` and the bare
`127.0.0.1:PORT`) exchange frames both ways. Shown to fail by putting the old behaviour back:
polling on every clock turned the interval test red; delivering straight from the backend event
(no manager, no queue) turned 11 tests red. The runt-padding, hub-join, HLE wire and harness
tests moved to the new interface.

**Measured on the new path, 2026-11-22.** `Nd100EthernetIILinkPeerTests` with a copy of nd100x's
`WD0-SINTRAN-M.IMG` and `link=listen:3197`, against `RiscVLinuxNd100xLinkTests` with
`ndpeer=tcp:localhost:3197`: SINTRAN started TCP/IP at 192.168.210.40 after 92 s, Linux pinged it
4 of 4 and learnt the card at `08:00:26:d2:00:00`; the card sent 5 and received 11 frames, our link
sent 11 and received 5, the same as before the move. `Emulated.Tests` filtered to
`Emulated.Tests.ND100`: 479 passed, 0 failed, 10 not run ([Explicit]); the class
`ND100_FileSystemTests` was left out of that run because `TestAddFiles` hangs (no CPU used for
minutes; the NDFS code, which this change does not reach). `Emulated.Tests.Chips` filtered to
Lance, Pcap and Sun3: 54 passed.

**SINTRAN on the built-in NAT, 2026-11-23.** `Nd100EthernetIILinkPeerTests.Sintran_OnTheBuiltInNat_PingsTheGateway`
([Explicit], run parameter `natimage`) on a copy of the same pack with `(SYSTEM)AIP-CONFIG:SYMB`
set to 10.0.2.15, gateway 10.0.2.2, and the same address in `AIP-HOSTS:SYMB` (written with the
pack's even parity): SINTRAN started TCP/IP at 10.0.2.15 on `--net=nat`; the test logs in as
SYSTEM at the console, starts `(TCP-IP)TCPIP-MONITOR` and types `PING` / `10.0.2.2` four times:
4 of 4 `OK`. The boot batch job starts the TCP gateway more than once; a monitor started at the
first "TCP/IP ... started" answered "Could NOT Connect to TCP", so the test waits for the FTP
server's banner, the last line of the boot.

### 7.14 Port forwarding: what is built (2026-11-22)

- **The rule** (`RetroCore.Network/src/Nat/NatPortForward.cs`): the forms of
  7.7, spaces allowed for `:`, ranges of up to 256 ports, written back in a full form
  (`tcp:0.0.0.0:2323:23`) that reads back to the same rule.
- **The interface** `IEthernetPortForwarding` (Abstractions, `Network/`): add, remove, list
  and describe, any thread. The NAT backend implements it; `net.forward` and a settings window
  use only the interface.
- **Opening the ports** (`NatForwardBinding.cs`): on the thread that adds the rule, so a port
  in use, or one below 1024 the user may not open, is refused at once by name; on Windows the
  sockets are exclusive, or a second program could take the same port and no conflict would
  show. A rule added while the NAT is stopped opens its ports when it starts; one that fails
  then is kept and `net.forward list` says why. Removing a rule closes its ports on the NAT
  thread (connections already open stay open).
- **TCP** (`NatRouter`): on accept, the NAT sends its own SYN to the guest from the gateway
  address and a gateway port from 49152 up (states `SynSent`, and `GuestResolving` while an
  ARP request for an unknown guest MAC is out). The guest's SYN-ACK makes it an ordinary relayed
  connection (7.4). A guest RST resets the host client. No answer after 6 SYNs (or 5 ARP
  requests) lets the host client go.
- **UDP**: each host sender gets a gateway port of its own, so the guest's answer to that port
  goes back to that sender from the forward's port. Senders forget after the UDP idle time (two
  minutes, as mappings do).
- **Which guest:** the rule's address, else the first guest address seen in the guest's frames,
  else the first DHCP lease. The NAT learns addresses and MACs from the guest's IP frames and
  from ARP requests and replies.
- **Counters** in `net.status`: connections in, refused by the guest, not answered, UDP
  datagrams each way, drops with no guest known yet.
- **Tests:** `NatPortForwardTests` (unit, 7 tests: the rule forms, TCP both ways, the ARP step,
  the guest's refusal, UDP both ways, add/remove/conflicts and a port held by another
  program, 20 rules at once and a rule added while stopped); `NetworkForwardCommandTests`
  (the command through the dispatcher, the .ini spelling); and the [Explicit]
  `RiscVLinuxNatForwardTests`: the RISC-V Linux guest runs BusyBox `inetd` with `cat` on TCP
  7000 and `dnsd` on UDP 5300; a host TCP client's line came back through
  `tcp:127.0.0.1:PORT:7000`, and a host name lookup for `retro.example` through
  `udp:127.0.0.1:PORT:5300` got `10.0.2.99` back. Every test rule listens on 127.0.0.1, so no
  firewall prompt comes up. Each test failed with the router's listening switched off.
- **Telnet into the Sun-3** (phase 2's "done when"): the [Explicit]
  `Sun3_60_SunosTelnetThroughForwardTests` starts a Sun-3/60 with `--net=nat`, adds
  `tcp:127.0.0.1:PORT:10.0.2.15:23`, boots SunOS 4.1.1 multi-user, logs in on the serial
  console and moves `le0` to 10.0.2.15 with the default route 10.0.2.2 (the disk's own address
  is not on the NAT's network). A TCP client on this computer then got `SunOS UNIX (italy)` and
  `login:`, logged in as root (SunOS logged "ROOT LOGIN ttyp0 FROM 10.0.2.2", the gateway, as
  7.7 says) and the shell answered `echo telnet-`expr 40 + 2`-ok` with `telnet-42-ok`; 34
  seconds from a Release build. With the rule pointed at guest port 24 instead, the same test
  fails ("no login: over telnet").
- **Not built:** naming a guest by MAC, IPv6 listen and the reserved-port flag.

### 7.15 The forward table and the net-forward option (2026-11-23)

- **The option** `net-forward` (`HostNetworkOptions.NetForward`, help text
  `NetForwardHelp`), declared on the Ports page of every machine with a `net` option (Sun-3,
  Sun-4c, the Sun-4m models, the RISC-V boards, the PC/AT boards and the PC/XT). It is repeatable with the kind
  `MachineOptionKind.PortForwards`: the saved value holds one rule per line, and each becomes one
  `--net-forward=RULE` argument, so the command line takes `--net-forward=tcp:2323:23`
  repeated (7.12). Saved with the machine's setup like every option.
- **Applied** by `PortForwardOptions.Apply` (Machines.Base), which every machine calls right
  after `net`: through `IEthernetPortForwarding`, the path `net.forward` uses. The saved list
  is the truth (a rule not in it is removed, a missing one added, one on both left open); a rule
  the NAT refuses, or rules on a network that cannot forward, stop the start with the rule and
  the reason.
- **One rule reader:** the NAT's own `NatPortForward.TryParse`. `PortForwardOptions`
  (Machines.Base, which references RetroIO.Network.Nat) uses it for the table, the apply and the
  option check `PortForwardRuleCheck`, which every machine names in its option's `ValueCheck`
  so the settings window refuses a bad rule with the NAT's words. Abstractions holds only what
  reads nothing: the hook `IMachineOptionValueCheck` and `PortForwardChoices` (protocols and
  the listen addresses to offer: all addresses first, then this computer only, then this
  computer's adapter addresses). Open: the NAT's reader takes a short guest address such as
  `10.0.2` as `10.0.0.2` (Nuget/BUGS.md; the fix belongs in RetroIO).
- **The table** (`PortForwardTableEditor`, the Avalonia app): one row per rule - protocol
  dropdown, listen address dropdown, host port, last port of a range, guest address (empty = the
  first guest seen), guest port, Remove - and Add. A row that is not valid says why under it and
  saving refuses it by name. retrocore-cli has no settings window; it starts a machine with the
  same saved setup through the same shared start code, so the rules listen there too.
- **Tests:** `MachineOptionValueCheckTests` (the hook, one argument per rule),
  `PortForwardOptionsTests` (the forms through the NAT's reader, the check, add, keep, follow a
  new list, refusals), `PortForwardTableTests`
  (rows read back, add/remove, a bad row refused, and a forward added in the window and saved with
  Save + reboot is listening after the restart and after power off/on, and the PC/XT's Ports
  page has the table) and
  `NetForwardSetupTests` (retrocore-cli: a forward saved in the setup listens on each
  `machine.start`; `net.forward list` names it). Each failed with the apply call removed.

## 10. Phases

| Phase | Work | Done when |
|---|---|---|
| 0 | pcap fixes (section 8). One shared "apply networking" helper for all machines. | Windows pcap still works with an ND/Sun guest; the guest no longer sees its own frames or the whole LAN; Linux pcap run once by hand with `setcap`. |
| 1 | NAT core: switch, ARP, DHCP/BOOTP, DNS relay, UDP, TCP out, ICMP to the gateway; options, `net.*` commands, help text; unit tests 9.1. | The RISC-V Linux guest fetches a page and resolves a name with `net=nat`, in a local test run. |
| 2 | Port forwarding: many rules, ranges, listen address, add/remove while running, the config-window table. | Telnet into the Sun-3 and the RISC-V guest through forwards; 20 rules at once in a test. |
| 3 | Outside ping per OS, IP fragments both ways, MTU/MSS handling for small-MTU guests, optional FTP helper. | NFS-size UDP works; ping works on Windows/macOS and on Linux with the sysctl. |
| 4 | Several machines on one NAT network. | Two guests ping each other and both reach the host. |
| 5 | RARP + TFTP for diskless network boot (Sun). | A Sun-3 PROM boots from a host folder. |
| 6 | TAP backend: Linux, then FreeBSD; a helper script like `ndix-tap.sh`. | The host pings and telnets the guest over `rc0`. |
| 7 | macOS: run the checklist; fix what fails. | The checklist all green, recorded with date and versions. |
| 8 | GitHub runners (9.5). | NAT tests green on all three; TAP/pcap tests green on Linux. |

vmnet (macOS) and a Windows TAP are not in the plan (5.2, 5.4).

## 11. Open decisions for the owner

Each option says what happens and what it costs; the recommendation is first.

1. **What a machine gets when nobody chooses a network.**
   (a) *Recommended:* no network, as today; NAT is one option away. Nothing changes for
   existing setups, and no machine opens sockets unasked.
   (b) NAT on by default: every machine reaches the internet at once; costs surprise outgoing
   traffic from old guests and a firewall prompt on Windows/macOS the first time a forward
   listens.
2. **Who writes the router.**
   (a) *Recommended:* we write it in C#: one code base for every OS, no native library to
   build or ship, follows the house coding rules; costs the largest single piece of work here
   (phases 1-3).
   (b) Wrap an existing C library (libslirp): quicker to a first ping; costs building and
   shipping a native library for Windows, Linux, macOS and FreeBSD on two CPU types, and its
   own threading inside ours.
3. **Where port forwards listen by default.** **Decided 2026-11-12: (b), all addresses**
   (see "Decisions" at the end); built that way.
   (a) This computer only (127.0.0.1); opening to the LAN is chosen per rule.
   (b) All addresses: other LAN computers reach the guest at once; costs exposing old,
   password-less guest services (telnet as root on a 1988 Unix) to the whole network.
4. **Ping to the outside on a Linux host that does not allow it without admin.**
   (a) *Recommended:* drop it, count it, and say in `net.status` which system setting would
   allow it.
   (b) Ask the user to give RetroCore raw-socket rights; costs admin setup for one small
   feature. (Faking a reply is not an option: house rule.)
5. **Can the guest reach services on the host computer itself, through the gateway address?**
   (a) *Recommended:* yes by default, switchable off: needed for X11 to a host X server and
   for host-side test servers; costs that a guest can reach anything listening on the host's
   127.0.0.1.
   (b) Off by default: safer; costs X11 and host-side tests needing an extra setting.
6. **TAP.**
   (a) *Recommended:* Linux and FreeBSD only, and RetroCore only opens a device the admin
   created once (the nd500x rule), with a helper script.
   (b) No TAP at all: less to maintain; costs the cleanest host-only link on Linux and the
   container setups that already allow TAP.
   (c) RetroCore creates the device itself: no script; costs running as admin and changing
   host network settings without the user noticing - nd500x refuses this for good reasons.
7. **Mac: a guest as a full member of the LAN.**
   (a) *Recommended:* pcap over a wired card after installing ChmodBPF; no vmnet.
   (b) Build Apple's vmnet support: works on Wi-Fi in shared mode; costs running RetroCore as
   root (Apple's no-root route is an entitlement it only gives to virtualization vendors) and
   a hard bridge from .NET to Apple's C/Objective-C API.
8. **Default address plan.**
   (a) *Recommended:* 10.0.2.0/24, gateway .2, DNS .3, first guest .15 - the numbers the
   RISC-V tests already use.
   (b) Something else (for example a 192.168.x network): avoids a clash with a host that is
   already on 10.0.2.x; costs updating the tests.
9. **FTP into a guest from the host.**
   (a) *Recommended:* document "use active mode" now; build the FTP helper only if it hurts.
   (b) Build the helper in phase 3: passive FTP works too; costs a protocol helper that
   rewrites addresses inside FTP replies.
10. **pcap on Windows build machines.**
    (a) *Recommended:* stays a hand test; the NAT tests run locally on Windows.
    (b) Buy an Npcap OEM licence: allows unattended install on build machines and shipping
    Npcap with RetroCore; costs money and licence terms.
11. **What "ini key" means for this rule in RetroCore.**
    (a) *Recommended:* the `.ini` startup script takes a `net.*` command for every option
    (scripts are what RetroCore calls ini files today).
    (b) A real key=value settings file per machine: costs a new file format and loader.

## Decisions (Ronny, 2026-11-12)

- Default network for a new machine: **none**, as today.
- The NAT is **our own C#**, written from the RFCs. libslirp and other implementations may be read
  as reference only (clean room; no copied code, no names in code or comments).
- Port forwards listen on **all addresses** by default.
- The guest **can reach services on the host** through the gateway address, with a setting to
  turn it off.
- Ping to the outside on a Linux host that forbids unprivileged ping: **dropped**, and the log says
  once which setting (`ping_group_range`) would allow it; pings to the gateway still answer.
- **TAP on Linux and FreeBSD**: an admin creates the device once with a shipped helper script, as
  nd500x does; RetroCore only opens it.
- **Mac guest on the LAN: pcap on a wired card**, with ChmodBPF installed once. No vmnet.
- Options: the network settings are lines in the machine's **.ini startup script** (the same
  `net.*` commands) plus help lines; a command-line flag is not required (see the options rule
  at the top).
- Taken as recommended: address plan 10.0.2.0/24; FTP from the host in active mode for now;
  pcap on Windows build machines stays a hand test (no Npcap OEM licence).

## 12. Links between emulators: the bytes on the wire (built 2026-11-22)

Read from the old code (`Emulated.HW/Common/Network/TcpEthernetBackend.cs`,
`TcpEthernetRelay.cs`, `UdpEthernetBackend.cs`) and from nd100x
(`src/devices/ethernet/net/eth_net.c` and `eth_net.h`, read only). The two agree byte for byte;
the NuGet code (`RetroCore.Network/src/Links/`) follows them, so a NuGet machine,
the old ND-100 and nd100x share one segment.

### 12.1 TCP link and TCP hub

1. After the TCP connection is made, each side sends five bytes, then reads five:
   `52 45 54 48 VV` ("RETH" and a version byte). Both sides write first, then read.
2. The link is refused (closed) when the first four bytes differ or the version byte is 0.
   Version 1 is an ordinary member. The old code also defines version 2 for a hub-to-hub link
   with an extra header; it is not built there either (the class it names does not exist), so
   it is not built here.
3. Then, in both directions, each frame is: two length bytes, high byte first, then the frame.
   The frame is the Ethernet frame from the destination address on, with no frame check
   sequence. Example: a 60-byte frame is `00 3C` and 60 bytes; 300 bytes is `01 2C` and 300.
4. A length of 0 or over 2048 ends the link (nd100x checks both; the old code checks the top).
5. No keep-alive, no other messages. TCP_NODELAY is set on both sides.
6. Default port 3094 (the number of the ND Ethernet II card's PCB, chosen by the old code).

The connecting side retries after a refused or dropped connection, 250 ms doubling to 4 s.
A listening side (`listen:PORT`) takes one peer at a time. The hub (`hub:PORT`) takes any
number: a frame from one member goes to every other member and to the machine running the hub,
never back to the sender; a frame from that machine goes to every member. That is what the old
relay does (no address learning), and a member cannot tell a hub from a link.

### 12.2 UDP multicast

- One Ethernet frame is one UDP datagram, nothing before or after it (no FCS).
- Sent to the group and port (default 239.3.9.4, port 3094); every member joins the group and
  binds the same port with address reuse, so several emulators on one computer work.
- Multicast loopback is on, so emulators on the same computer hear each other, and each hears
  its own frames. The old code leaves that echo to the card's own-address filter; the shared
  `EthernetManager` has none, so `UdpMulticastBackend` drops a received frame whose source
  address is one it has sent from (counted in `OwnEchoesDropped`).
- Datagrams over 1600 bytes are not taken (as both old programs).
- The outgoing interface is chosen on purpose: a wired or wireless adapter first, then any
  other one that is up and can multicast (the old code's defect 2, 2026-08-03).
- Time to live stays at the system's default for multicast (1): local network only.

### 12.3 Settings

| Setting | `net=` value | .ini startup script line |
|---|---|---|
| Connect to one emulator, or to a hub | `tcp:HOST` or `tcp:HOST:PORT` | `net.link tcp:HOST:PORT` |
| Wait for one emulator | `listen` or `listen:PORT` | `net.link listen:PORT` |
| Be the hub | `hub` or `hub:PORT` | `net.link hub:PORT` |
| UDP multicast | `udp`, `udp:GROUP`, `udp:PORT` or `udp:GROUP:PORT` | `net.link udp:GROUP:PORT` |

The old spellings `tcp-listen:PORT`, `udp-mcast:...` and `udp:mcast:...` are read too. The help
line is in `HostNetworkOptions.PcapHelp`, which every machine's `net` option shows. Both hosts
register the links with `EthernetLinks.RegisterFactories()`.

### 12.4 Tests

`RetroCore.Network/tests/EthernetLinkTests.cs`: a plain socket against a
listening link checks the greeting bytes, `00 3C` plus 60 bytes in, `01 2C` plus 300 bytes out,
and that a wrong greeting closes the link; a listen and a connect link exchange frames both
ways; a hub with two members (no echo to the sender); a plain multicast socket checks that a
datagram is the bare frame both ways and that the backend drops its own echo; two multicast
backends exchange frames both ways. Each test was shown to fail: length bytes swapped, the echo
drop off, the hub sending back to the sender.

### 12.5 Run against nd100x (2026-11-22)

nd100x (built from its repository, not changed) with its `config/nd100-eth.ini` and a copy of
`WD0-SINTRAN-M.IMG`, the card's `net` changed to `listen:3195`; SINTRAN III VSX/500 M printed
"TELNET and TCP/IP in Ethernet II with Internet address 192.168.210.40 started". The RISC-V
Linux guest on `tcp:localhost:3195` (Windows reaching nd100x in WSL), address
192.168.210.50/24: `ping -c 4 192.168.210.40` got 4 of 4 replies (1.3 to 213 ms), and
`ip neigh` showed the ND card at `08:00:26:d2:00:00`, so SINTRAN answered the guest's ARP and
its pings. The link counted 11 frames sent and 5 received; nd100x logged "link up" once.
The test is `RetroCore.Machines.RiscV/tests/RiscVLinuxNd100xLinkTests.cs`
([Explicit]; nd100x must be started first, the link is the `ndpeer` run parameter).

**UDP multicast, same day.** nd100x with `net = udp` joined 239.3.9.4:3094 on WSL's own
address (172.24.50.23, its log says so). The Linux guest with `udp` and the run parameter
`udpinterface=172.24.48.1` (the Windows side of the WSL adapter): 4 of 4 pings (0.3 to 5 ms),
the ND card at `08:00:26:d2:00:00`; the backend counted 11 sent, 5 received, 11 own echoes
dropped, 0 send failures. So multicast does cross between WSL and Windows, on the WSL adapter.
Not tried: letting the backend pick the adapter by itself on a computer with WSL (its first
choice is a wired or wireless adapter, which WSL is not on).

**Hub with three machines, same day.** Test `TwoLinuxGuestsAndNd100x_OnOneHub_PingEachOther`
(same file, [Explicit]): Linux A runs `hub:3196`, Linux B (a second machine in the same test
process) connects with `tcp:127.0.0.1:3196`, nd100x connects with `tcp:172.24.48.1:3196`
(from WSL to Windows; the Windows firewall did not stop it here). The two Linux guests start
with the same card address, so each sets its own first (`ip link set eth0 address ...`).
A to ND, A to B, B to ND and B to A: 4 of 4 replies each. The hub counted 2 members and 32
frames from them.

**Ping started from the ND side, same day.** SINTRAN has ping: the `Ping` command of
`(TCP-IP)TCPIP-MONITOR:PROG` (TCPIP-MONIT-100 version D00 of October 22, 1991; there is no
TCP program under user UTILITY on this pack). It asks "Name of remote machine.", sends one echo
request and prints `OK` or `No contact`. Over the TCP link `listen:3198` on nd100x to the Linux
guest at 192.168.210.50: four `Ping` commands, four `OK`, and Linux counted 4 echo requests
answered (Icmp InEchos in /proc/net/snmp; the test asserts it with the run parameters
`readyfile` and `ndpings`). An earlier `No contact` came from a ping typed after the guest had
already stopped. (An earlier version of this section said SINTRAN has no ping program; that
was wrong: only the `(TCP-IP)` file names were searched, not the monitor's commands.)

**TELNET started from the ND side, same day.** SINTRAN's `(TCP-IP)TELNET-CLIEN-D01` command
`OPEN 192.168.210.50 2323` reached Linux A over the hub; this BusyBox
has no TCP server (no nc, telnetd or httpd), so Linux A's kernel refused it, the TELNET client
printed `telnet: SLconnect : 047432B: Connection refused`, and Linux A's `Tcp OutRsts` in
/proc/net/snmp went from 0 to 1 (the test asserts it). That proves the ND's own TCP connect
went across and was answered, not a full session.

**The old ND-100 (legacy `Emulated.*` code), same day.** No legacy code changed; one new
[Explicit] test, `Emulated.Tests/ND100/Nd100EthernetIILinkPeerTests.cs`, builds the legacy
ND100Machine (ND-100/CX, 4 MB, FX, SMD, WD and the ETH card), boots a copy of nd100x's
`WD0-SINTRAN-M.IMG` from the Winchester, and attaches the card with the legacy
`EthernetBackendFactory.FromSpec("listen:3197")`, the same path as `device add ETH 0
--net=listen:3197`. SINTRAN printed "TELNET and TCP/IP in Ethernet II with Internet address
192.168.210.40 started" after 68 s. The RISC-V Linux test on `tcp:localhost:3197`: 4 of 4
pings (15 to 33 ms), the card at `08:00:26:d2:00:00`. The two sides agree: our link sent 11
and received 5 frames, the legacy card received 11 and sent 5.

Not done: a TELNET session the ND side keeps open (needs a TCP server in the Linux image).

**The old ND-100 card after the move onto `LanceHostLink` (2026-11-23).** Each run below is
`Emulated.Tests/ND100/Nd100EthernetIILinkPeerTests.cs` (the legacy ND100Machine with the ETH
card, booting a copy of nd100x's `WD0-SINTRAN-M.IMG`, [Explicit]) and was run on its own.

- *pcap on the KM-TEST loopback adapter* (`net=pcap:ND-Loopback`, SINTRAN set to
  192.168.199.40, host 192.168.199.1; no host setting changed). Test
  `Sintran_OnANetwork_AnswersThisComputerAndPings`. SINTRAN answers the host's broadcast ARP.
  Windows pinging SINTRAN: 4 of 4 (17 to 33 ms) once the card has sent a frame; before that,
  0 of 4, because RetroIO's pcap filter dropped unicast for the card until the card had
  spoken and Windows still had the card's MAC cached. Fixed the same day (RetroIO takes the
  card address up front, `LanceHostLink` gives it the LANCE's init-block address): with
  `hostpingfirst=true` the first frame for the card was a unicast ping from Windows, the
  card had sent 0 frames, and 4 of 4 were answered (12 to 27 ms). The
  card counted 6 sent, 168 received, LANCE 8 accepted, 58 filtered (other addresses), 0
  missed. SINTRAN's `Ping` to 192.168.199.1: `No contact`. The capture shows the echo
  requests leave on the adapter and Windows does not answer: the adapter is in the Public
  profile with no inbound ICMPv4 echo rule. That is a host firewall setting, left as it is;
  the run parameter `pingexpect=0` records it.
- *TCP hub, three machines.* `RiscVLinuxNd100xLinkTests.TwoLinuxGuestsAndNd100x_OnOneHub_PingEachOther`
  (hub on 3196) with the legacy card on `tcp:127.0.0.1:3196`
  (`Sintran_TcpIpOnALinkToAnotherEmulator_FramesCrossBothWays`, at 192.168.210.40). A to ND,
  A to B, B to ND and B to A: 4 of 4 each (round trips 1.2 to 20 ms); hub 2 members, 32
  frames from them; the card sent 10 and received 44. The RISC-V test's last step (a TELNET
  `OPEN` typed on the ND side) does not apply to the legacy test, which types nothing on the
  ND, so that test ends red there ("no TCP connect from the ND side reached Linux A"); the
  legacy test passed. A first attempt used the copy of the pack in nd100x's `pcaptest`
  folder, which is set to 192.168.199.40: the card sent 0 frames because every ARP asked for
  192.168.210.40, correct behaviour for a wrongly prepared pack.
- *UDP multicast.* Legacy card on `udp`, RISC-V `Linux_OnATcpLinkToNd100x_PingsSintranAndLearnsTheNdCardAddress`
  with `ndpeer=udp`, both on Windows, each picking its own adapter: both passed (the RISC-V
  test asserts 4 of 4 pings and the card at `08:00:26:d2:00:00`); TCP/IP up after 63 s, the
  card sent 5 and received 11.
- *TELNET from this computer through the NAT.* `net=nat`, SINTRAN at 10.0.2.15, then
  `ForwardNetwork("tcp 127.0.0.1:2323 10.0.2.15:23")` (the same code as the debugger's
  `NET forward`), and a TELNET client in the test on 127.0.0.1:2323: "Telnet Server D02 on c3
  (010.000.002.015) available.", the SINTRAN banner, `ENTER`, `SYSTEM` with a blank
  password, `@`, `LOGOUT`. NAT counters: 1 forward, 1 TCP connection in, 0 refused. Then
  SINTRAN's `Ping` to 10.0.2.2: 2 of 2 OK. With the rule `tcp 127.0.0.1:2323 23` (no guest
  address) the connection was dropped ("dropped with no guest known yet 1"): the NAT learns
  the guest from the guest's own frames, and SINTRAN has sent none by then. So a forward to
  a guest with a fixed address must name it; the help text, the command reference and the
  `ND100-ETH-NAT` INI section say so.
- *The [Explicit] Ethernet tests in `Emulated.Tests/ND100`*, one class at a time (classes
  without [Explicit] there, such as `Nd100MultiEthernetConfigTests` and
  `Nd100TcpIpFirmwareTests`, run in the normal suite):
  `Nd100EthernetIIHleHubJoinTests` 1 passed (the test that needs the hub on 5010 did not run with a class
  filter, cause not checked); `Nd100EthernetIIOracleDramDumpTests` (real 68000 firmware card) 5 passed, 2
  skipped by their own checks, ENNS0 started on the LAN path; `Nd100TwoNodeEthernetIIHleHarnessTests`
  1 passed (8 min); `Nd100TwoNodeEthernetHarnessTests` skipped itself (its second pack is not
  on this computer); `Nd100EthernetIIHleDramDumpTests` 3 failed;
  `Nd100SintranEthernetIIBootHarnessTests` 1 passed, 9 failed. Of the 12 failures, 11 stop
  before any network work: one ESC after the boot gets no `ENTER`. That was the test classes,
  not the emulator (fixed 2026-11-23): NUnit ran every test of a class on one instance, so the
  next boot found the first boot's console text and its started flag, sent ESC before booting, and
  failed; each class now gets one instance per test, and a class rerun passed 12 of 14 (left:
  `conn-to d102` sends no frame, and the missing file below; both rows in `Nuget/BUGS.md`). And one needs a `TCP-BOOT:MODE` file the pack
  does not have. The twelfth, the native card model's `START-NETWORK-SERVER,ENNS0,,,N`, never
  reports "started" although its frames go out and in. The RetroCore build of 2026-11-11, from before the move, hangs the same way on `,,,N` and on `,,,Y`, so the move did not cause it. Fixed
  2026-11-23: when `RT ENNS0` was not typed first, X-C starts ENNS0 itself and sends its start letter
  with header `0x0141` instead of `0x0154`; the card answered only the literal `0x0154`, dropped the
  letter, and X-C waited for ever. The real firmware card answers `0x0141`. The card now takes any XROUT
  request letter and answers by its op parameter (`NDBusEthernetIIHle.ClassifyPortLetter`), keeping the
  letter's serial number in the answer; test `Boot_StartNetServer_WithoutRtEnns0_Starts`. The console
  row stays in `Nuget/BUGS.md`.
