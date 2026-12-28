# ND-100 commands in the new command structure

Rule from Ronny (2026-12-28, plan decision 60): every command ported, or still to be ported, from
the old ND-100 debugger is structured like the new commands. His guidance for the order of work with
a drive: "device.init", "device.attach", "device.boot" - guidance, not the exact names.

**This is a proposal. No command has been changed yet.** The names in the right column are to be
checked against the code one by one when they are built.

## How the new commands are made

1. `subject.action`, in small letters with dots: `machine.mount`, `break.set`, `bus.trace`.
2. One job has one command for all machines. If a shared command does the job, the ND-100 answers
   to that one and gets none of its own.
3. Fixed arguments first, choices as named options: `--port 9000`, `--count 20`.
4. A command that only makes sense on an ND-100 is called `nd100.subject.action`.
5. The old words (`BOOT BD0`, `device add TERM 8`) go. Old set-up files and tests are brought up to
   date (decision 54: an old layout is an error).

## Cards, drives and boot

| Now | New | Note |
|---|---|---|
| `nd100.device-add` | `device.add <type> <number> [--port, --listen, --connect, --serial, --net ...]` | puts a card in |
| `nd100.device-types` | `device.types` | |
| `nd100.device-list` | `device.list` | |
| `nd100.device-remove` | `device.remove` | only says that it cannot be done, as the old one |
| `nd100.controller-add`, `nd100.controller-remove` | `device.controller.add`, `device.controller.remove` | |
| `nd100.attach` | `device.attach <drive> <file>` | several drives, each with its own file. `machine.mount` should reach the same drives |
| `nd100.boot` | `device.boot <drive>` | refuses when the machine is started, the card is missing or no file is attached; loads as the LOAD button and starts the machine |
| `nd100.dir` | `disk.dir`, `disk.get` | the shared commands know PC disks today; they would learn the ND file system |

## Loading programs and memory

| Now | New | Note |
|---|---|---|
| `nd100.bpun`, `nd100.prog`, `nd100.load-srecord`, `nd100.load` | `machine.load <file> [--address, --length, --offset]` | shared; goes with the shared program loaders (decision 50) |
| `nd100.mem`, `nd100.mem-physical`, `nd100.mem-program` | `mem.dump [--physical] [--words]` | shared; the two options are new |
| `nd100.deposit` | `mem.write [--physical] [--words]` | shared; "the address after the last one" needs a place |
| `nd100.deposit-out` | `mem.dump --as deposit` | |
| `nd100.dump` | `nd100.file.lookat <file>` | writes text for SINTRAN's LOOK-AT MEMORY |

## Stops, symbols and analysis

| Now | New | Note |
|---|---|---|
| `nd100.watch-register`, `nd100.regbp`, `nd100.register-breakpoint`, `nd100.remove-register-breakpoint` | `watch.reg.set`, `watch.reg.list`, `watch.reg.clear` | four old commands for one job become one group |
| `nd100.add-symbol`, `nd100.list-symbols`, `nd100.load-symbols`, `nd100.clear-symbols` | `symbol.add`, `symbol.list`, `symbol.load`, `symbol.clear` | useful for every machine |
| `nd100.analyze`, `nd100.analyze-hybrid` | `analysis.run [--execute]` | |
| `nd100.analysis-...` (ten) | `analysis.blocks`, `.flow`, `.coverage`, `.deadcode`, `.hotspots`, `.indirect`, `.options`, `.strings`, `.symbols`, `.xref` | |
| `nd100.opcodes` | `cpu.opcodes` | |

## Console, lines and settings

| Now | New | Note |
|---|---|---|
| `nd100.console` | goes; `help console` lists them | |
| `nd100.console-send`, `-wait`, `-tail`, `-log`, `-autologin` | `console.send`, `console.wait`, `console.tail`, `console.log`, `nd100.console.autologin` | the login is SINTRAN's own |
| `nd100.connection-list`, `-servers`, `-drop`, `-trace` | `connection.list`, `connection.servers`, `connection.drop`, `connection.trace` | |
| `nd100.tcp-start`, `nd100.tcp-status`, `nd100.tcp-console` | `connection.serve <port>`, `connection.servers`, `console.serve <port>` | status and servers show nearly the same |
| `nd100.config`, `nd100.cpu-config` | `nd100.config.set`, `nd100.config.show` | |
| `nd100.show-config` | `machine.info` plus `nd100.config.show` | every line it shows now must still be shown |
| `nd100.charset` | `nd100.console.charset` | |
| `nd100.rtc-status`, `nd100.rtc-reset` | `nd100.rtc.status`, `nd100.rtc.reset` | |
| `nd100.debug-trace` | `log.level`, `log.dest` | shared |
| `nd100.log-id` | `log.id` | |

## Still to be ported

The old commands left in the plan's list get their row here, in the new structure, before they are
written.
