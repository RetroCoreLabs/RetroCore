# Running RetroCore in containers, and seeing a machine's screen from far away - design

Status: DESIGN ONLY (2026-11-12). Nothing here is built. No code was changed, and nothing was built

Options rule (Ronny, 2026-11-12): every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.
Where this page says "flag, ini key and help line", read it that way.
or run while writing this. Every "verified" fact below was read in the source, not measured.

Next: Phase 1 below (a host with no window that runs on Linux), because nothing else in this
document can happen until the program runs without a screen.

Related designs in this folder: `serial-port-shared-server-design.md` (one telnet/SSH server per
machine, port menu) and `isa-plugin-cards-design.md` (serial ports reported by the cards).

## What Ronny asked for

- Run `retrocore-cli` in Docker containers and in a Kubernetes cluster, mainly for machines that
  are used through serial terminals and need no graphics: SINTRAN on the ND-100, Unix on a Sun, and
  similar.
- Be able to look at, and type into, a remote machine's screen from another computer, using a
  standard protocol (VNC or another popular free one), or perhaps a client of our own made for
  RetroCore machines.
- An analysis of the choices and a recommendation.

## Short answer

1. **`retrocore-cli` cannot run in a container today.** It is an SDL window program: it opens a
   window, needs a TrueType font, and its run loop is paced by the screen refresh. It ships the
   SDL libraries for Windows only. A new host with no window is needed. Most of what it needs is
   already in the shared packages (the hosting engine, the CLI bootstrap with a "no display"
   surface, the telnet port menu).
2. **The ND-100 is not in the NuGet packages yet**, so the first example Ronny named (SINTRAN)
   cannot run in `retrocore-cli` at all until that port happens. Sun-3 SunOS, the RISC-V machines
   and the PC/AT machines can be the first container guests.
3. **The MCP and DAP servers only listen on the machine's own loopback address**, which nobody
   outside a container can reach. Both must change before a container is useful. (The SSH port
   menu's Windows-only host key, the third item here before, was fixed 2026-11-18: FxSsh 1.4.0
   and a PEM key kept in a file.)
4. **For remote screens: build a VNC (RFB) server into a shared hosting package**, with the
   scan-code key extension and the relative-mouse extension of the RFB specification, and put the
   free browser client (noVNC) or a gateway (Apache Guacamole) in front of it when people need a
   browser or a login. Keep "our own protocol and client" as a later step, only for what VNC
   cannot carry (sound, several screens at once).

## What exists today (read 2026-11-12)

### The `retrocore-cli` program

| Fact | Where |
|---|---|
| Targets .NET 10 (`net10.0`); no runtime identifier, no trimming, no self-contained setting. | `src/Apps/RetroCore.Cli/RetroCore.Cli.csproj:17` |
| References the SDL host package and the SDL binding package. | `src/Apps/RetroCore.Cli/RetroCore.Cli.csproj:37`, `:42` |
| The SDL binding ships only the Windows x64 `SDL2.dll` and `SDL2_ttf.dll`. On Linux the system's SDL2 and SDL2_ttf libraries would have to be in the image. | `src/UI/RetroCore.Sdl2/src/RetroCore.Sdl2.csproj:45`, `:50` |
| Refuses to start without a TrueType font (looks in `fonts/`, then two Windows fonts, then `/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf`). | `src/Apps/RetroCore.Cli/Program.cs:237`, `ResolveFont` near `:1700` |
| Starts SDL with video, audio, events and joystick, opens a window and a hardware renderer that waits for the screen refresh; any failure ends the program. | `src/Apps/RetroCore.Cli/Program.cs:243`, `:259`, `:275` |
| The machine runs inside the SDL event loop: one sixtieth of the rated clock per pass, then draw, then `SDL_RenderPresent`. The only wall-clock pacing is that wait for the screen refresh (plus a wait on the sound buffer when sound is open). | `src/Apps/RetroCore.Cli/Program.cs:1476-1624` |
| It does NOT use the shared `EmulationEngine`. | no hit for `EmulationEngine` in `Program.cs` |
| The command line the user types is drawn inside the SDL window (F12). There is no stdin prompt. The program's own messages go to that window, not to stdout; only a few start-up lines and the logger (`--log-to console`) reach stdout. | `src/Apps/RetroCore.Cli/Program.cs:312`, `:756` |
| On SDL's quit event the loop ends and battery-backed memory (NVRAM, PRAM, CMOS) is saved. | `src/Apps/RetroCore.Cli/Program.cs:994`, `:1634` |
| Flags: `--machine`, `--machine-args`, `--script`, `--speed`, `--full-speed`, `--memory-limit`, `--log-to`, `--log-file`, `--console-log`, `--nats-server`, `--nats-subject`, `--dap[=PORT]`, `--dap-cpu`, `--mcp[=PORT]`, `--font`, three Mac IIci flags, `--help`. There is **no ini file** for `retrocore-cli`, and no flag for the media root. | `src/Apps/RetroCore.Cli/Program.cs:1655-1680` (`WriteUsage`) |
| The MCP port can also come from the environment variable `RETROCORE_MCP_PORT`. | `src/Apps/RetroCore.Cli/Program.cs:71` |

### Servers and the addresses they listen on

| Server | Listens on | Where |
|---|---|---|
| MCP (lets a language model drive the CLI) | loopback only (127.0.0.1), fixed in code | `src/Commands/RetroCore.Commands.Mcp/src/McpServer.cs:83` |
| DAP (debugger) | loopback by default; the helper takes an address but `retrocore-cli` does not pass one | `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapAutoStartHelper.cs:35`, `src/Apps/RetroCore.Cli/Program.cs:450` |
| Telnet server on one serial port (`tcp:server:PORT`) | all addresses | `src/Hosting/RetroCore.Transports.Tcp/src/TcpListenTransport.cs:98` |
| Telnet port menu, the shared serial server (`console.mux <port> [local\|all]`) | listens on all addresses, but by default serves only this computer and the local network (private addresses); `all` serves any address (2026-11-18) | `src/Hosting/RetroCore.Transports.Tcp/src/TelnetPortSelectorServer.cs` (`Start`, `AcceptLoop`) |
| SSH port menu, the shared serial server (`console.mux <port> ssh`, FxSsh 1.4.0) | all addresses (FxSsh does not give the server a client's address, so it cannot be limited); login required: the configured user name with its password or a key from the key file, and it does not start without one; host key made once, ECDSA P-256 PEM, kept in `ssh-host-key.pem` in the machine's folder, works on Linux (2026-11-18) | `src/Hosting/RetroCore.Transports.Tcp/src/SshPortSelectorServer.cs`, `SshLogin.cs`, `SshHostKeyFile.cs` |

Note for `serial-port-shared-server-design.md` (updated 2026-11-18): the telnet side was built
from the existing `console.mux` menu: only ports set to `shared`, busy ports shown, local network
only by default, a back-to-menu key. The SSH side followed the same day on FxSsh 1.4.0: the
same menu and list, a real login, a kept host key, Linux.

### The shared hosting layer (no window toolkit in it)

- `EmulationEngine` runs a machine on its own thread, paces it by a stopwatch (wall clock), and
  hands out the screen through `Frames` (a three-buffer hand-off), keys and mouse through `Input`,
  and sound through `Audio` (a pump the sound back end pulls from). Extra screens and terminal
  screens have their own hand-offs.
  `src/Hosting/RetroCore.Hosting/src/EmulationEngine.cs:19-41`, `:439`, `:464`, `:515`,
  `:532`, `:543`, `:1076`.
- The three-buffer hand-off has **one reader**: the reader takes the newest frame and nobody else
  sees it. A second reader (a remote screen beside a local window) needs its own hand-off.
  `src/Hosting/RetroCore.Hosting/src/FrameBufferExchange.cs:13-39`.
- Some display chips only draw their frame when it is read (the Mac). A reader that waits for
  "new frame" before reading shows black for ever. Any new screen reader must honour this.
  `src/Core/RetroCore.Abstractions/src/Chips/IDisplayChip.cs:170-193`.
- Input events already carry physical keys (`HostKey`: a 105-key PC keyboard by key position, not
  by character), typed characters, relative mouse movement, absolute mouse position, joystick, and
  raw key codes. `src/Hosting/RetroCore.Hosting/src/HostInputEvent.cs:12-68`,
  `src/Core/RetroCore.Abstractions/src/Input/HostKey.cs`.
- Sound reaches a front end through `IAudioOutput`: the back end pulls stereo float samples from
  its own thread. `src/Hosting/RetroCore.Hosting/src/IAudioOutput.cs:10-40`.
- The CLI bootstrap uses a "no display" surface when a host has none.
  `src/Hosting/RetroCore.Hosting.Machines/src/Bootstrap/CliIntegrationBootstrap.cs:130`,
  `src/Hosting/RetroCore.Hosting.Machines/src/Display/NullDisplaySurface.cs:15`.
- Windowless runners already exist as tools: `src/Apps/DapMachineHost` (no window, stdin
  prompt, Ctrl+C shuts down cleanly) and `src/Apps/MachineRunner`. They show the shape of a
  windowless host but are test tools, not the product.

### ROMs, media and where files are written

- The media root is, in order: the folder `--home` names; the folder the environment variable
  `RETROCORE_HOME` names (since 2026-12-26); the data root named by the pointer file
  `<user folder>/RetroCore/data-root.json` (`{"dataRoot": "..."}`; it replaced the environment
  variable `RETROCORE_ROOT` on 2026-12-04, house UI guide section 17); with no pointer file the
  folder `<user folder>/RetroCore` itself (`RetroCore` with capitals on every operating system;
  the lower-case `$XDG_DATA_HOME/retrocore` and `~/.local/share/retrocore` are not looked in).
  A container gives its data root with `--home` or `RETROCORE_HOME`, by placing that pointer file, or by
  mounting its data at the user folder's `RetroCore`, which is the data root when there is no pointer. Below it: `Machines/<Folder>/ROMs`, `Machines/<Folder>/Nvram`,
  `Machines/<Folder>/Media/{Disks,Tapes,HardDisks,...}`.
  `src/Core/RetroCore.Abstractions/src/Paths/RetroCorePaths.cs:24-50`, `:110-136`.
  There is **no command-line flag and no ini key** for it, only the environment variable, which the
  house rule does not allow on its own.
- ROM files are found by exact file name (`Path.Combine(dir, name)`, then `File.Exists`), so on
  Linux the upper/lower case of every ROM file name must match what the machine asks for.
  `src/Core/RetroCore.Machines.Base/src/Roms/RomManager.cs:168`.
- Written while running: NVRAM images
  (`src/Core/RetroCore.Machines.Base/src/MachineBase.cs:1391`), disk images through an
  open file stream (`src/Core/RetroCore.Machines.Base/src/StorageSlotRegistry.cs:693`),
  the online media catalogue cache under the root
  (`src/Media/RetroCore.Media.Catalogue/src/MediaCatalogueRegistry.cs:320`), the trace
  log under the user's local application data folder
  (`src/Core/RetroCore.Common/src/Logger.cs:570`), and `startup-<id>.cli` scripts.
  I have not checked when the disk image file stream's buffer reaches the file.
- `config-<id>.json` (a machine's saved settings) belongs to the desktop app only
  (`src/Apps/RetroCore.Desktop/Hosting/Config/MachineConfigKey.cs:95`). `retrocore-cli`
  does not read it; it takes `--machine-args` and the `startup-<id>.cli` script instead.

### Other things that matter on Linux

- Other Windows-only calls are guarded: the 1 ms timer request (in `EmulationEngine.cs` near
  `:1480`, only on Windows) and the processor name from the registry
  (`src/Core/RetroCore.CPU.Base/src/Perf/ProcessorInfo.cs:75`).
- The CPU translator (JIT) runs generated code only on x86-64 Windows or Linux
  (`src/CPU/RetroCore.CPU.Jit/src/ExecutableMemory.cs:135`). On an ARM64 Kubernetes node it is off.
  On Linux it maps an anonymous memory file twice; I have not checked that the default container
  security profile allows that.
- The Ethernet capture back end (SharpPcap) is registered at start but only touches libpcap when
  a machine asks for it (`Nuget/RetroCore.Network.Pcap/src/PcapEthernetBackend.cs:83-86`).
  Inside a container it would need libpcap and the raw-network permission; normally it would not
  be used there.
- The machine catalogue finds machines by reading attributes from loaded assemblies and can load
  machine DLLs from a folder (`src/Hosting/RetroCore.Hosting.Machines/src/Catalogue/MachineCatalogue.cs:125`,
  `:209`), so trimming the published program would break it unless every machine is kept.
- The only Linux job in CI packs NuGet packages (`.github/workflows/nuget-publish.yml`). No test
  suite and no machine boot has been run on Linux as far as the repository shows. **I have not
  verified that anything in RetroCore runs on Linux.**
- A Dockerfile exists only for the legacy console app (`Emulated.UI.Console/Dockerfile`, .NET 8).
  There is no container, Kubernetes, VNC or RFB code in the NuGet tree. There is a WebSocket
  terminal gateway for the browser build (`src/Apps/WebSocketGateway/README.md`) and a browser
  (WebAssembly) build that runs the emulator inside the browser
  (`src/Apps/RetroCore.Desktop.Wasm/HANDOFF.md`). Neither is a remote screen.

## Part 1 - Running in a container

### 1.1 A host with no window

Getting the SDL program to run in a container is possible on paper (install SDL2 and SDL2_ttf,
tell SDL to use its dummy or off-screen video driver, ship a font), but:

- with no real screen there is no refresh to wait for, so the machine would run as fast as the
  host can and use a whole core (the loop's only pacing is that wait, `Program.cs:1624`). I have
  not run it to see what SDL does with the requested hardware renderer under a dummy driver;
- the command line would live in a window nobody can see;
- the image would carry SDL, a font and X11/Wayland libraries for nothing.

**Design:** a separate small program (working name `retrocore-server`, name to be decided), or a
"no window" switch in `retrocore-cli` that skips SDL entirely (Decision 1). Either way the
windowless path:

- runs the machine through `EmulationEngine` (wall-clock pacing, own thread, already used by the
  desktop app);
- uses the CLI bootstrap with the "no display" surface, so every `machine.*`, `console.*` and
  `media.*` command works through MCP, `--script`, and a stdin prompt when one is attached;
- writes every message to stdout/stderr (the container log), one line per message;
- starts the serial servers, MCP, DAP, the health endpoint and the remote screen from flags;
- shuts down cleanly on SIGTERM and SIGINT (section 1.6).

### 1.2 The image

| Choice | What it means | Size (NOT measured - general knowledge, to be measured in Phase 3) |
|---|---|---|
| Framework-dependent program on the Microsoft .NET 10 runtime image | Simplest. For .NET 10 the default image tags are Ubuntu 24.04. Microsoft's own notes disagree on whether Debian images are still made, so check the image list before choosing. | runtime image roughly 80-100 MB, plus our DLLs |
| Self-contained program on the "runtime-deps" chiseled Ubuntu image | Smaller; no shell and no package manager inside (harder to look around in when something goes wrong, less to attack). | roughly 40-60 MB, plus our DLLs and the runtime |
| Native ahead-of-time compile | Not possible without work: the machine catalogue uses reflection and loads DLLs at run time. | - |

Recommendation: framework-dependent on the Ubuntu .NET 10 runtime image for the first images;
move to self-contained chiseled once the program has run on Linux for a while. Build in two
stages (the SDK image builds, the runtime image runs), run as a non-root user, x86-64 first (the
CPU translator is x86-64 only; ARM64 images later). Per the house layout rule the Dockerfile lives
under `src/` of whichever repository ships it, not in the repository root.

Nothing in the image may be a ROM or an operating system disk image. See 1.9.

### 1.3 One machine per container

Ronny already decided "one machine per process, one server per machine"
(`serial-port-shared-server-design.md`). In a container this becomes one machine per container
(one pod in Kubernetes), which also gives each machine its own CPU and memory limits and its own
restart.

### 1.4 Volumes

| Mount | Read/write | Holds |
|---|---|---|
| `/data` (the media root, given with a new `--root` flag) | read-write | `Machines/<Folder>/Nvram`, `Media/...` disk images, `startup-<id>.cli`, the catalogue cache |
| `/data/Machines/<Folder>/ROMs` | read-only | the ROMs, supplied by whoever runs the container |
| `/config` | read-only | the ini file for the host (new, see 1.7) |
| the user's home or `/tmp` | read-write, may be thrown away | the trace log (`Logger.cs:570` writes under local application data) |

The program must not write anywhere else. The disk image volume is the machine's state: losing it
loses the guest's file system.

### 1.5 Ports

| Port (example) | Protocol | Reached from |
|---|---|---|
| 23 or 2323 | telnet port menu | local network; open to the internet only on purpose (decided in the serial design) |
| 2222 | SSH port menu | anywhere (login required; the Linux host-key fix and the login are built) |
| 5900 | VNC (remote screen, Part 2) | through a gateway, or with a password; plain VNC should not face the internet |
| 46000 | MCP | inside the cluster only |
| 4711 | DAP | inside the cluster only, or through a port forward |
| 8080 (new) | health and status over HTTP | the cluster (probes) |

MCP and DAP need a "listen address" setting (flag + ini key + help line). Inside a container
"loopback only" means nobody can reach it, so the windowless host binds them to all addresses
there, and loopback stays the default on a desktop.

### 1.6 Health checks and shutting down

- **Health**: there is no health endpoint today. Add a small HTTP endpoint on its own port:
  - "alive" = the emulation thread's cycle count went up in the last few seconds, or the machine
    is paused on purpose (debugger, `machine.pause`);
  - "ready" = a machine is created, its required ROMs were found, and the serial servers are
    listening.
  A plain TCP check on the telnet port only proves the listener exists, not that the machine runs.
- **Shut down** on SIGTERM (Docker sends it on `docker stop` and waits 10 seconds by default;
  Kubernetes waits `terminationGracePeriodSeconds`, 30 seconds by default): stop the machine at a
  frame boundary, save NVRAM (`SaveNonVolatileMemory(force: true)`, as `Program.cs:1634` does),
  flush and close every disk image file, close the servers, exit with code 0.
- **The guest's own file system is a separate problem.** Stopping the emulator does not run the
  guest's `sync` or shutdown, so a Unix or SINTRAN disk can need a check on the next boot. One
  answer is an optional "on stop" CLI script (for example type `sync` and a halt command on the
  console, wait for a given text, with a time limit). That is Decision 5.

### 1.7 Choosing the machine and its options

House rule: every runtime option is a command-line flag, an ini key and a help line; an
environment variable alone is never enough. The media root is named by the pointer file
`<user folder>/RetroCore/data-root.json` since 2026-12-04 (and `storage.move` / `storage.home`
change it); the `--home` flag, or since 2026-12-26 the environment variable `RETROCORE_HOME`, names
another one for a run. `retrocore-cli` has no ini file at all. The windowless host needs:

- a `--config <file.ini>` flag and an ini file whose keys mirror every flag (`machine`,
  `machine-args`, `root`, `script`, `speed`, `log-to`, telnet / SSH / VNC / MCP / DAP ports and
  listen addresses, health port, user name, password file);
- a `--root <dir>` flag and `root` ini key (the environment variable kept as an extra way in);
- order: built-in default, then ini file, then environment variable (where one exists), then
  command-line flag; the later one wins.

In Kubernetes the ini file comes from a ConfigMap mounted at `/config`, the password from a Secret
mounted as a file (never in the ini or on the command line), and the container's `args:` carries
`--config /config/retrocore.ini` plus anything that differs per machine.

### 1.8 Speed, CPU and memory limits

- The engine paces by the wall clock, so one machine normally uses part of one core. A container
  CPU limit below one core makes the kernel stop the process in short bursts, which shows as uneven
  guest timing (clock drift, serial timeouts). Recommendation: request one whole core per machine
  and set the limit equal to the request, or set no CPU limit.
- .NET sizes its garbage collector from the container's memory limit; leave room above the
  machine's RAM plus disk buffers.
- `--full-speed` in a shared cluster takes every cycle it is given; leave it off there.

### 1.9 ROMs and licences

ROMs and most of the operating systems these machines run are copyrighted by their makers. Public
images must not contain them. The image ships empty `ROMs` folders; whoever runs it mounts their
own (a read-only volume; in Kubernetes a volume filled from their own storage). The "missing ROM"
message must print the exact folder and file names the machine wants, so the container log tells
the operator what to mount.

### 1.10 Kubernetes

- **StatefulSet with one replica per machine**, not a Deployment: the disk images are state, and
  the pod must keep the same volume across restarts and never run twice against the same images.
- **One PersistentVolumeClaim per machine** (`volumeClaimTemplates`) for `/data`, ReadWriteOnce.
- ROMs from a separate read-only volume or claim, shared by several machines of the same kind.
- **Services:**
  - telnet and SSH: a LoadBalancer or NodePort service. An HTTP Ingress cannot carry raw telnet or
    SSH; the Gateway API's TCP routes can, where the cluster has them;
  - VNC: a ClusterIP service behind the browser gateway (noVNC or Guacamole), which is HTTP and can
    go through the normal Ingress with TLS;
  - MCP, DAP, health: ClusterIP only.
- Probes: liveness and readiness on the health port (1.6), and a startup probe with a long limit,
  because some machines take minutes to boot.
- `terminationGracePeriodSeconds` long enough for the "on stop" script, if Decision 5 adds one.
- Plain manifests first (one file per example machine); a Helm chart only if several people deploy
  it.

## Part 2 - Seeing a machine's screen from far away

### 2.1 What retro machines need from a remote screen

- **Small screens with few colours**: 320x200 to 640x400 in 2 to 256 colours, 1152x900 in 1 bit
  (Sun), 1024x768 in 256 colours (VGA). Large flat areas, few changes per frame.
- **Physical keys, not characters**: retro keyboards are scanned by key position. A protocol that
  only sends "the character A" loses keys that make no character (Break, the Sun's Stop key, Ctrl
  on its own) and goes wrong when the viewer has a non-US keyboard layout. `HostKey` is already by
  position.
- **Relative mouse**: the Mac, the Atari ST, the Sun and the PC serial mouse report movement, not
  position. A protocol that sends only positions leaves the guest's pointer and the viewer's
  pointer apart, unless the host turns positions into movements and accepts some drift
  (`PointerMoveAbsolute` exists for this).
- **Sound** for machines that have it (not needed for the serial-terminal machines that started
  this).

Raw frame sizes, computed (not measured):

| Screen | One frame at the machine's own depth | One frame as 32-bit colour | 60 frames a second, 32-bit, uncompressed |
|---|---|---|---|
| 320x200, 256 colours | 64 KB | 256 KB | 15 MB/s |
| 640x400, 16 colours | 128 KB | 1 MB | 61 MB/s |
| 1024x768, 256 colours (VGA) | 768 KB | 3 MB | 189 MB/s |
| 1152x900, 1 bit (Sun) | 127 KB | 4 MB | 249 MB/s |

Every sensible protocol sends only the changed areas, and these screens compress very well. An
estimate, not measured: a text screen or a mostly still desktop should need tens of KB/s; a game
that changes the whole screen far more. Sending pixels at the machine's own depth (1 or 8 bit)
instead of 32-bit colour divides the raw size by 4 to 32.

### 2.2 The choices compared

Licences marked (checked) were looked up on 2026-11-12; the others are from general knowledge and
are NOT verified.

| Choice | Clients | Speed and bandwidth | Keys | Mouse | Sound | Security | Work in C# without heavy outside parts | Licence |
|---|---|---|---|---|---|---|---|---|
| **VNC / RFB (RFC 6143)**, server inside our program | Very many: TigerVNC, TightVNC, RealVNC, macOS Screen Sharing, Remmina, noVNC in a browser, phone apps | Good on a local network. Sends only changed rectangles; encodings Raw, CopyRect, RRE, Hextile, zlib, ZRLE, Tight. The client picks the pixel format, so 8-bit colour is possible. | The standard key message carries an X11 key symbol (a character), not a key position. The RFB specification's scan-code key extension (pseudo-encoding -258, checked) adds the key position. TigerVNC (off by default) and noVNC support it, TightVNC does not (from mailing lists; not verified for current versions). | The standard pointer message is absolute. The specification's pointer-motion-change extension (-257, checked) lets the client send movement instead; few clients support it (not verified which). | Not in the base protocol. The specification has an audio extension (-259, checked; server message 255 sub-type 1, sample formats U8 to S32); very few clients play it (not verified which). | Base login is a weak DES-based password. TLS through the VeNCrypt security type (19, checked), or behind a TLS gateway or an SSH tunnel. | Medium-small. The server side is a handshake, about six messages and two or three encodings; it can be written from RFC 6143 alone, with zlib from .NET. A .NET library exists: RemoteViewing (BSD licence, checked; client and server; several forks). Decision 3. | RFC is open; our code MIT |
| **noVNC** (browser client), with websockify or a WebSocket listener in our server | Any modern browser, nothing to install | Same as VNC, plus WebSocket framing | Supports the scan-code extension (see above) | Absolute; browser pointer lock would allow movement, not verified for noVNC | No | HTTPS/WSS through the normal Ingress | Small if our VNC server also accepts WebSocket connections (then websockify is not needed) | noVNC MPL-2.0, websockify LGPL-3.0 (not verified); shipped as a separate container, not linked |
| **Apache Guacamole** (gateway: browser to VNC, RDP, SSH, telnet) | Any browser | Turns the screen into images; good for text and desktops, worse for moving pictures | Its own key handling, decent | Absolute | Yes for RDP, not for VNC | User logins, groups, two-step login, session recording, all in the gateway; TLS at the Ingress | None in our code: it talks to our VNC, SSH and telnet servers. Running it needs its own containers and a database. | Apache-2.0 (not verified) |
| **RDP** (FreeRDP server library, or our own) | Windows Remote Desktop, FreeRDP, Remmina, macOS app | Very good | Sends scan codes | Absolute; a relative-mouse extension exists in newer versions (not verified) | Yes | TLS and login built in | Large: RDP is a very big protocol; I know of no maintained pure .NET RDP server. Wrapping FreeRDP brings a native library per platform. | FreeRDP Apache-2.0 (not verified) |
| **SPICE** | virt-viewer / remote-viewer, a browser client | Very good, made for remote virtual machines | Scan codes | Relative and absolute | Yes | TLS, password | Large: several channels, a C server library, no .NET server | LGPL-2.1 (not verified) |
| **WebRTC video to a browser** | Any browser | Low delay, video compression; good for games, blurs 1-bit text and spends CPU encoding still screens | Our own (browser key codes are by position) | Pointer lock gives movement | Yes | Encryption built in; needs a signalling server and often a relay server through firewalls | Large: a .NET WebRTC stack exists (SIPSorcery, licence not verified) plus a video encoder (native) | varies |
| **Game streaming (Sunshine server, Moonlight client)** | Moonlight on PC, phone, TV | Very low delay, hardware video encoding | Good | Movement | Yes | Pairing PIN, TLS | Not usable as a library: the server captures a whole desktop or graphics card, it does not take frames from a program. Would need a virtual desktop inside the container. | GPL-3.0 (not verified) |
| **Our own protocol and our own client** | Only ours (the desktop app, a web page) | As good as we make it: the machine's own pixels and palette, only the changes | `HostKey` positions and raw key codes, exactly as in the local window | Movement and position, as locally | Yes, from the same sound pump | TLS from .NET, our own login | Large on the client side; the server side is small because it sends our own frame and input types. Every feature (several screens, media mounting, debugger, drive lights) is extra work in two places. | ours |

### 2.3 Recommendation

1. **A VNC (RFB) server in a shared hosting package, first.** It is the only choice that is a
   standard, has free clients on every system, is small enough to write ourselves from the RFC,
   and has published extensions for the two things retro machines need: key positions (-258) and
   mouse movement (-257). It also accepts WebSocket connections, so noVNC works in a browser with
   no extra proxy.
2. **Put Guacamole or noVNC in front of it; never VNC alone on the internet.** VNC's own password
   is weak. In Kubernetes the VNC port stays inside the cluster; people come in over HTTPS (noVNC
   files served by a small web container, or Guacamole with real logins). Guacamole also gives
   SSH and telnet to the serial ports from the same web page.
3. **Our own client only later, and only if needed.** What VNC does not carry well is sound,
   several screens at once, media mounting and the debugger. MCP already carries commands
   (mounting is `machine.mount`) and DAP carries the debugger, so the real gap is sound and several
   screens at once. That is worth its own client only if Ronny wants sound remotely.
4. **Not RDP, SPICE, WebRTC or game streaming** now: each is several times the work, needs native
   libraries, or (game streaming) cannot take frames from our program at all.

### 2.4 Where it goes in the code

All new code goes in shared packages, never in the Avalonia app (house rule: UI logic lives in
shared DLLs).

- **A new package** (name per `NAMING.md`, for example `RetroCore.Hosting.Remote`; or a folder in
  the existing hosting package, Decision 4) holding:
  - the RFB server: handshake, security (none, VNC password, later VeNCrypt with TLS), pixel
    format conversion, change detection by comparing tiles with the last frame sent, encodings Raw,
    CopyRect, zlib and ZRLE first, Tight later;
  - a WebSocket listener for browser clients;
  - key tables from X11 key symbols and from XT scan codes (the -258 extension) to `HostKey`;
  - mouse handling: movement when the client sends -257, otherwise positions through
    `PointerMoveAbsolute`;
  - optional sound through the -259 extension, fed from the `Audio` pump;
  - its own thread for socket work; it never touches the machine (the machine has one thread -
    house rule).
- **Frames**: the engine's `Frames` hand-off has one reader. The remote screen gets its own
  hand-off (the engine also publishes into a second exchange while a remote screen is on), or in
  the windowless host it is the only reader. It must read the buffer even when "new frame" is
  false, for chips that draw on read (`IDisplayChip.RendersOnBufferRead`).
- **Input**: decoded events go into the engine's `Input` queue, the same queue the desktop app
  fills, so every machine's keyboard and mouse path is used unchanged.
- **Several screens**: one VNC port per screen (main screen, second head, terminal screens), or one
  port with a key that switches. The engine already keeps one hand-off per screen.
- **Settings**: on/off, port, listen address, password file, TLS certificate file, which screen,
  scan-code keys on/off, mouse movement on/off - each a flag, an ini key and a help line. A
  `display.remote` CLI command shows who is connected and from where.
- The desktop app and the windowless host can both offer it; on the desktop it lets someone else
  watch the same machine.

## Part 3 - Phases

Each phase ends with unit tests; a phase is done only when its tests were run and passed.

1. **Windowless host, on Windows first.** `EmulationEngine` + CLI bootstrap + stdout log + stdin
   prompt + SIGINT/SIGTERM shutdown that saves NVRAM and closes disk images. Flags and the new ini
   file (`--config`, `--root`, listen addresses for MCP and DAP). Tests: a Sun-3 or RISC-V boot to
   a console banner on a `tcp:server` port, read by a test client; a shutdown test that checks
   NVRAM was written.
2. **Runs on Linux.** Build and run the unit tests on Linux (WSL or a Linux CI runner) and fix what
   breaks: file-name case, paths. (The SSH host key, now made with a cross-platform call and kept
   in `ssh-host-key.pem` in the machine's folder, and the SSH login from the startup script, were
   built 2026-11-18; the SSH tests should run in that Linux job too.) Add a Linux test job to CI.
3. **Container image and Docker example.** Two-stage Dockerfile, non-root user, `/data` and
   `/config` volumes, health endpoint, example `docker run` lines for one serial-only machine.
   Measure the image size and the idle CPU use and write the numbers into this document.
4. **Kubernetes example.** StatefulSet, one claim per machine, ConfigMap ini, Secret password,
   services as in 1.10, probes. Tested on a local single-node cluster.
5. **VNC server.** RFB 3.8, no login and VNC password, Raw / CopyRect / zlib / ZRLE, X11 key
   symbols, absolute mouse; then the -258 key extension and -257 mouse movement; WebSocket for
   noVNC. Tests: a loopback RFB client in the test project checks the handshake, a frame update
   against a known framebuffer, and that a key message reaches the machine as the right `HostKey`.
6. **Gateway examples.** A noVNC web container; Guacamole manifests pointing at VNC, SSH and telnet.
7. **Later, only if wanted:** TLS inside the VNC server (VeNCrypt), sound (-259), our own client.

The ND-100 runs in containers only after the ND-100 machine is ported to the NuGet packages
(`src/PORT-STATUS.md`: "ND-100 (not ported)", deferred).

## Open decisions for Ronny

1. **What kind of program runs in the container?**
   - (Recommended) A new small program with no window at all, built from the same parts as the
     desktop app. Cost: one more program to build and ship. Benefit: no SDL, font or graphics
     libraries in the image, timing by the clock, logging to stdout.
   - A "no window" switch inside `retrocore-cli`. Cost: one program keeps two very different run
     loops (the windowed one paced by the screen refresh, the windowless one by the clock), and the
     image still carries SDL unless it is built twice.
2. **Which machine is the first container guest, while the ND-100 is not ported?**
   - (Recommended) Sun-3 running SunOS on a serial console: it already boots to multi-user and it
     is the kind of machine this is for. Cost: SunOS and the Sun ROMs are not free, so a test needs
     Ronny's own copies mounted.
   - A RISC-V machine running a free Unix. Cost: less "retro". Benefit: every file can be public,
     so a public example image is possible.
   - Wait for the ND-100 port. Cost: nothing runs in a container until that port is done.
3. **The VNC server: write it ourselves, or use the RemoteViewing library (BSD licence)?**
   - (Recommended) Write it ourselves from the RFC, reading the library only as a second opinion.
     Cost: some weeks. Benefit: no outside package, follows the house code rules (no LINQ, Span,
     no allocation per frame), and the retro extensions can be added freely.
   - Use the library. Cost: a dependency whose forks differ and whose code does not follow the
     house rules. Benefit: a first picture sooner.
4. **Where does the remote-screen code live?**
   - (Recommended) A new package of its own beside the hosting package. Cost: one more package.
     Benefit: the desktop app and the windowless host both use it; no machine package ever depends
     on it.
   - Inside the existing hosting package. Cost: every program that uses the hosting package carries
     the VNC server.
5. **What happens to the guest's own file system when the container is stopped?**
   - (Recommended) An optional "on stop" script per machine (for example: type `sync` and a halt
     command on the console, wait for a given text, give up after a time limit), then the normal
     emulator shutdown. Cost: one more setting; the time limit must fit inside the container's stop
     timeout.
   - Only the emulator's own shutdown (save NVRAM, close disk images). Cost: the guest disk may need
     a file-system check after every restart, like pulling the plug.
6. **Who can reach the remote screen?**
   - (Recommended) Only through a browser gateway with logins (Guacamole, or noVNC behind HTTPS);
     the VNC port itself stays inside the cluster or on the local network. Cost: an extra container
     to run.
   - The VNC port open with a VNC password, plus TLS (VeNCrypt) inside our server. Cost: TLS work in
     our server, and many VNC clients do not speak that TLS mode.
7. **Is sound over the network wanted?**
   - (Recommended) Not now. The first users are serial terminals and screens. Cost: no sound
     remotely.
   - Yes, through the RFB audio extension. Cost: few clients play it.
   - Yes, through our own client. Cost: the largest piece of work in this document.

## What I did not verify

- That any part of RetroCore builds, runs or passes tests on Linux.
- What SDL does in a container with its dummy video driver.
- Image sizes; the idle CPU use of a paced machine; how well the screens compress.
- When disk image writes reach the file (file stream buffering).
- Which current VNC clients support the scan-code, mouse-movement and audio extensions.
- The licences marked "not verified" in the table.
- Whether the default container security profile allows the CPU translator's double-mapped memory.

## Decisions (Ronny, 2026-11-12)

- **Priority: low.** All of this comes after the ISA cards and bus tracing work.
- **A "no window" switch in `retrocore-cli`**, not a separate program. Checked 2026-11-12:
  `retrocore-cli` holds its speed by waiting for the screen refresh (vsync turned on at
  `RetroCore.Cli/Program.cs:275`, a fixed `instructionsPerFrame` per frame at `:1548`), while the
  RetroCore app uses the shared engine that paces by cycles against the clock
  (`Hosting/src/EmulationEngine.cs:1146`). Console-only machines (ND-100, PDP-11, many RISC
  machines) must not depend on a screen, so `retrocore-cli` moves onto the shared engine's clock
  for both modes, and the switch only decides whether a window opens.
- **Every machine** should run in a container. First proof: a **RISC-V machine with a small OS**
  (easiest to test), then the **Sun-3**, which already sends its console to the serial port when
  no keyboard is fitted.
- **VNC: our own server**, after containers work.
- **Access:** through a browser gateway (noVNC or Apache Guacamole) with logins for anything
  public; a direct VNC port with a password stays available as an option for local testing.
- Still open (asked when this work starts): where the remote-screen code lives, an optional
  "on stop" script for the guest, sound over the network.
