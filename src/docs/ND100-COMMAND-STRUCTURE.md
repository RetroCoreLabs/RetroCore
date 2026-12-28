# ND-100 commands in the new command structure

Rule from Ronny (2026-12-28, plan decision 60): every command ported, or still to be ported, from
the old ND-100 debugger is structured like the new commands. His guidance for the order of work with
a drive: "device.init", "device.attach", "device.boot" - guidance, not the exact names.

**This is a proposal for what is still to be built.** The cards, drives and boot commands are built;
the names in the right column of the tables are to be checked against the code one by one when they
are built.

## How the new commands are made

1. `subject.action`, in small letters with dots: `machine.mount`, `break.set`, `bus.trace`.
2. One job has one command for all machines. If a shared command does the job, the ND-100 answers
   to that one and gets none of its own.
3. Fixed arguments first, choices as named options: `--port 9000`, `--count 20`.
4. A command that only makes sense on an ND-100 is called `nd100.subject.action`.
5. The old words (`BOOT BD0`, `device add TERM 8`) go. Old set-up files and tests are brought up to
   date (decision 54: an old layout is an error).

## Cards, drives and boot

Built: `device.types`, `device.add`, `device.list`, `device.remove`, `device.controller.add`,
`device.controller.remove`, `device.attach`, `device.boot`. The order in a set-up file:

```
device.add SMD 0
device.attach BD0 disk.img
device.boot BD0
```

`device.boot` refuses when the ND-100 is running, the card is missing or no file is in the drive.
Make the machine with `machine.create`; `machine.start` runs it at once, with nothing to run.

| Now | New | Note |
|---|---|---|
| `device.attach` only | `machine.mount` reaches the same drives | the ND-100 has to list its drives for it |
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
| `nd100.add-symbol`, `nd100.list-symbols`, `nd100.load-symbols`, `nd100.clear-symbols` | `symbol.add`, `symbol.list`, `symbol.load`, `symbol.clear` | built on the ND-100; useful for every machine |
| `nd100.analyze`, `nd100.analyze-hybrid` | `analysis.run <start> <end> [--execute] [--max n]` | built on the ND-100 |
| `nd100.analysis-...` (ten) | `analysis.blocks`, `.flow`, `.coverage`, `.deadcode`, `.hotspots`, `.indirect`, `.options`, `.strings`, `.symbols`, `.xref` | built on the ND-100 |
| `nd100.opcodes` | `cpu.opcodes` | built on the ND-100 |

## Console, lines and settings

| Now | New | Note |
|---|---|---|
| `nd100.console` | goes; `help console` lists them | |
| `nd100.console-send` | `console.queue "text"` (also `console.type`) | built: the shared command was there before, for the console that is shown; it now also knows `\e` for ESC |
| `nd100.console-wait` | `console.wait [--console name] [--timeout ms] [--new] text`, MCP tool `console_wait` | built, shared, made like `bus.wait`: it does not wait on the machine's own thread, because the machine stands still there. In a set-up file `console.auto-reply` does "wait for this, then type that" |
| `nd100.console-tail` | `console.tail [--console name] [count]` | built, shared; the console ports of the hosts already keep the last 262,144 bytes (`console.stats`), so nothing is lost before the first command as it is today |
| `nd100.console-log` | `console.log [--console name] <file>` or `off` | built, shared; each line with the host's time |
| `nd100.console-autologin` | `nd100.console.autologin [user]` | built; stays an ND-100 command: ESC, the name and the empty password, and `SET-AVAILABLE` are SINTRAN's own |
| `nd100.connection-list`, `-servers`, `-drop`, `-trace` | `connection.list`, `connection.servers`, `connection.drop`, `connection.trace` | built |
| `nd100.tcp-start`, `nd100.tcp-status`, `nd100.tcp-console` | `connection.serve <port>`, `connection.servers`, `console.serve <port>` | built; `nd100.tcp-status` shows the same table as `connection.servers` and is still there until question 59 is answered |
| `nd100.config <name> <value>`, `nd100.cpu-config --name=value ...` | `nd100.config.set` | built; `nd100.config.set sintran K` sets one value, `nd100.config.set --cpu=ND110CX --memory=4096` sets several and builds the CPU again |
| `nd100.config`, `nd100.show-config` | `nd100.config.show [name] [--all]` | built; `--all` adds the TCP servers, the cards and the files in the drives |
| `nd100.charset` | `nd100.console.charset` | built |
| `nd100.rtc-status`, `nd100.rtc-reset` | `nd100.rtc.status`, `nd100.rtc.reset` | built |
| `nd100.debug-trace` | `log.level`, `log.dest` | shared |
| `nd100.log-id` | `log.id` | built, shared |

## Still to be ported

The old commands left in the plan's list get their row here, in the new structure, before they are
written.
