# retrocore-cli in Docker

Run an emulated machine in a container: no window, the machine's console on a TCP port
(telnet), and everything it keeps (disks, ROMs, settings) in a folder on the host.

> **Status, 2026-12-22.** The image builds (Docker Desktop 29.10 on Windows, base image
> `mcr.microsoft.com/dotnet/runtime-deps:10.0`). In it, the Sun-3 example below booted SunOS
> 4.1.1 to `login:` in a telnet client on the Windows side, from a Windows folder and from a
> Docker volume; with `PUID=1000 PGID=1000` the program ran as user 1000. A second container on
> the same disk image is refused and says why, and so is `disk.put` from another container while
> a machine has the image.

The files: `src/Apps/RetroCore.Cli/docker/Dockerfile` and `src/Apps/RetroCore.Cli/docker/retrocore-start.sh`.

## What the container is

- **One machine per container.** Several machines are several containers.
- **`/data` is RetroCore's data folder**, the same layout as on a PC (`Machines/<machine>/ROMs`,
  `Machines/<machine>/Media/HardDisks`, `Machines/<machine>/Setups`, settings). It is mounted
  from the host with `-v`. retrocore-cli is started with `--home /data`: it uses that folder for
  this run only and refuses to start when it is not there, so a forgotten `-v` cannot lose what
  the machine writes.
- **The console is telnet on port 2323** (`--console-tcp`), listening on every address, so
  `docker run -p 2323:2323` reaches it.
- **retrocore-cli reads no environment variables.** The image's start script turns the container
  settings into ordinary options.

## Settings

| Setting | What it does | Becomes |
|---|---|---|
| `MACHINE` (required) | The machine to start, as `machine.list` names it, such as `sun3` | `--machine` |
| `SETUP` | A saved setup of that machine: its disks and settings | `--setup=` |
| `CONSOLE_PORT` | TCP port of the primary console, default 2323 | `--console-tcp` |
| `SERIAL_PORT` | Another console port on TCP, as `name:port`, such as `ttyb:2324` | `console.attach ttyb tcp:server:2324` |
| `SPEED` | Speed in percent of the real machine, 10-1000 | `--speed` |
| `MCP_PORT` | Turn the command server (MCP) on, on this port and every address; off when not set. Anyone who reaches it controls the emulator and its files, there is no password | `--mcp=<port> --mcp-all-addresses` |
| `START_SCRIPT` | A `.cli` script inside `/data` to run at start | `script.run` |
| `PUID`, `PGID` | Run as this user and group number, so files in `/data` belong to the folder's owner; that user must be able to write in `/data` | (start script) |
| `TZ` | Time zone, such as `Europe/Oslo` | (read by the system) |

Anything written after the image name on `docker run` is passed to retrocore-cli unchanged.

## Setups supported

1. **One machine, its own folder.** `-v ~/retro/sun3:/data`. The simplest case.
2. **Several machines, one shared folder.** Every container mounts the same folder at `/data`
   and starts a different `MACHINE`; each machine uses its own `Machines/<machine>` folder.
   Not checked: the settings files at the top of the folder (`config.json`, `preferences.txt`)
   are then shared by several programs, and whether two of them writing at once is safe has not
   been tested. Until it is, setup 1 (a folder per container) is the safe choice.
3. **The same machine twice, on one disk image: refused.** A disk image has one writer. The
   second container starts with an empty drive and prints:
   `Setup 'X': disk.img was not mounted in scsi unit 0. ... is already open for writing ... The drive is empty.`
   Give each container its own copy of the disk image (its own setup), or mount it read-only.
   On Linux this rule is the system's file lock, so it holds between containers on one host
   folder. It is not checked over a network file system (NFS, SMB).

## Example: Sun-3 with SunOS

Folder on the host (from an existing RetroCore data folder, or made by hand):

```
retro/
  Machines/Sun3/ROMs/                             the Sun-3 PROM files
  Machines/Sun3/Media/HardDisks/sunos.img          the disk image
  Machines/Sun3/Setups/sun3/SunOS/setup.json       the setup that names the disk
```

`setup.json`:

```json
{
  "Name": "SunOS",
  "Model": "sun3",
  "Storage": { "Disks": [ { "SlotId": "scsi", "Unit": 0, "Path": "HardDisks/sunos.img", "ReadOnly": false, "DeviceType": "disk" } ] },
  "Options": { "display": "cgfour", "net": "none" }
}
```

Run it and connect:

```
docker run -d --name sun3 -v ~/retro:/data -p 2323:2323 -e MACHINE=sun3 -e SETUP=SunOS retrocore-cli
telnet localhost 2323
```

The Sun's console line is 7 data bits with even parity; retrocore-cli removes the parity bit
before the text reaches telnet and adds it to what is typed.

## Building the image

From `src/Apps/RetroCore.Cli`, the one-file Linux build into `docker/out`:

```
dotnet publish -c Release -r linux-x64 -o docker/out
```

The project file makes a publish for a system one file: the program is the one file
`retrocore-cli` (45 MB, measured 2026-12-10 and 2026-12-22); the debug symbol files (`.pdb`) the
publish puts beside it are not copied into the image. Then from `src/Apps/RetroCore.Cli/docker`:
`docker build -t retrocore-cli .`

## Docker Desktop on Windows

A Windows folder given with `-v C:\...:/data` reaches the container through Docker Desktop's
file share (a `9p` mount inside the container). On that share the lock .NET takes on every file
it opens clashed with RetroCore's one-writer lock in the same program, and every writable disk
was refused as "already open for writing" (measured 2026-12-22). retrocore-cli therefore turns
.NET's own file lock off (`System.IO.DisableFileLocking` in `RetroCore.Cli.csproj`); the
one-writer rule is RetroCore's own lock, which stays. A Windows folder and a Docker volume both
work. Not checked: a folder on a Linux host (Docker without Docker Desktop).
## Not offered yet

- **The shared console server** (`console.mux ... local`) from outside a container: its "local"
  rule has not been checked against the address a Docker client arrives from. Use
  `CONSOLE_PORT` / `SERIAL_PORT` instead.
- **Native macOS** (outside Docker) has no one-writer lock; Docker on a Mac runs Linux and is covered.
