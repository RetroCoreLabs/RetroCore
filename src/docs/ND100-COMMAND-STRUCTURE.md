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

`device.add ETH 0 --net=select` lists the network cards of this computer and asks which one to use;
`--net=select:192.168.1` takes the card on that network without asking. Both work in a set-up file.

Afterwards the network of the card is changed with the commands every machine has: `net.status`,
`net.nat`, `net.pcap`, `net.link`, `net.forward`, `net.off`. With two Ethernet cards add `--card=1` or
the card's name, `--card=ethernet0`.

`device.add ND5000 0 --cpus=2` puts in the Octobus card with two ND-5000 processors behind it, 0 to
4; without `--cpus` it is the card alone. `device.add ND500 0 --cpus=1` puts in the older ND-500
interface card (3022) with its one processor. The processors run ND-500 programs directly.
`--microcode=<file>` makes the one processor run the real microcode in the file instead, and
`--accp` (ND5000 with `--microcode`) also puts in the real control processor card. `nd100.nd500.status`
tells what each processor is doing.

`device.boot` always starts from unit 0 of a card (`BD0`, `FD0`, `HD0`). The ND-100 runs at full speed from
the start; `machine.speed normal` gives the real speed.

`device.boot` refuses when the ND-100 is running, the card is missing or no file is in the drive.
Make the machine with `machine.create`; `machine.start` runs it at once, with nothing to run.

| Now | New | Note |
|---|---|---|
| `device.attach` only | `machine.slots`, `machine.mount smd0 <file> [--unit n] [--readonly true]`, `machine.unmount` reach the same drives | built: one slot for each disk, floppy, SCSI and paper tape card, and `machine.slots` shows the ND names (`BD0`) beside the unit numbers |
| old `Nd5000 attach`, `Nd500 attach`, `nd5000 status` | `--cpus`, `--microcode`, `--accp` on `device.add`; `nd100.nd500.status` | built; the processors come with the card. The old `--norunthread` (a processor that never runs, for fault finding) is not ported |
| `nd100.dir` | `disk.dir <image> [user]`, `disk.get <image> <file> <newfile>` | built, shared. On an ND disk the folders are the users; a file is `\USER\NAME:TYPE` or `(USER)NAME:TYPE`. ND disks are read, not changed |

## Loading programs and memory

| Now | New | Note |
|---|---|---|
| `nd100.bpun`, `nd100.prog`, `nd100.load-srecord`, `nd100.load` | `machine.load <file> [--address, --length, --offset]` | shared; goes with the shared program loaders (decision 50) |
| `nd100.mem`, `nd100.mem-physical`, `nd100.mem-program` | `mem.dump <address> [--count n] [--physical] [--words]` | built, shared: `--physical` is `phys:` in front of the address; `--words` shows 16-bit words, eight a line, in the number base that is set, and counts words. The address at the start of each line counts as the machine does (an ND-100 address is a word) |
| `nd100.deposit` | `mem.write [--physical] [--words] <address> <values ...>` | built, shared. With `--words` the values are 16-bit words in the number base that is set. Several values go to the addresses that follow, so "the address after the last one" needs no memory of its own: `mem.write --physical --words 1000 044004 134004 124376` |
| `nd100.deposit-out` | `mem.dump <address> --as write` | built, shared: prints `mem.write` lines that can be run again |
| `nd100.dump` | `nd100.file.lookat <file> [outfile]` | built; writes text for SINTRAN's LOOK-AT MEMORY |

## Stops, symbols and analysis

| Now | New | Note |
|---|---|---|
| `nd100.watch-register`, `nd100.regbp`, `nd100.register-breakpoint`, `nd100.remove-register-breakpoint` | `watch.reg.set <register> [change, ==, !=, <, >, <=, >=, bitset, bitclear] [value]`, `watch.reg.list`, `watch.reg.clear [register] [--id n]` | built, shared: every machine has them. A stop on a register being read is refused, because the value is looked at between instructions. The four old commands are still there until question 59 is answered |
| - | `break.off <n>`, `break.on <n>`, `watch.off <n>`, `watch.on <n>` | built, shared: switch one stop off and on by the number in the list |
| - | `break.set`, `watch.set` with `--if <condition>` and `--hits <count>` | built, shared: the old `WP` and `MEMBP` took a condition and a hit count |
| `nd100.add-symbol`, `nd100.list-symbols`, `nd100.load-symbols`, `nd100.clear-symbols` | `symbol.add <address> <name> [--kind function, variable or label]`, `symbol.list`, `symbol.load [--kernel] <file>`, `symbol.clear` | for every machine (`SymbolCommandModule`). An address can have several names. `--kernel` reads a Linux kernel list or `nm` output (the old `LOADKSYM`) |
| `nd100.analyze`, `nd100.analyze-hybrid` | `analysis.run <start> <end> [--execute] [--max n]` | built on the ND-100 |
| `nd100.analysis-...` (ten) | `analysis.blocks`, `.flow`, `.coverage`, `.deadcode`, `.hotspots`, `.indirect`, `.options`, `.strings`, `.symbols`, `.xref` | built on the ND-100 |
| `nd100.opcodes` | `cpu.opcodes` | built on the ND-100 |

## Console, lines and settings

| Now | New | Note |
|---|---|---|
| `nd100.console` | stays: lists the console commands above and below | |
| `nd100.console-send` | `console.queue "text"` (also `console.type`) | built: the shared command was there before, for the console that is shown; it now also knows `\e` for ESC |
| `nd100.console-wait` | `console.wait [--console name] [--timeout ms] [--new] text`, MCP tool `console_wait` | built, shared, made like `bus.wait`: it does not wait on the machine's own thread, because the machine stands still there. In a set-up file `console.auto-reply` does "wait for this, then type that" |
| `nd100.console-tail` | `console.tail [--console name] [count]` | built, shared; the console ports of the hosts already keep the last 262,144 bytes (`console.stats`), so nothing is lost before the first command as it is today |
| `nd100.console-log` | `console.log [--console name] <file>` or `off` | built, shared; each line with the host's time. From the moment the machine is made: start option `--console-log <file>` |
| `nd100.console-autologin` | `nd100.console.autologin [user]` | built; stays an ND-100 command: ESC, the name and the empty password, and `SET-AVAILABLE` are SINTRAN's own |
| `nd100.connection-list`, `-servers`, `-drop`, `-trace` | `connection.list`, `connection.servers`, `connection.drop`, `connection.trace` | built |
| `nd100.tcp-start`, `nd100.tcp-status`, `nd100.tcp-console` | `connection.serve <port> [--name]`, `connection.servers`, `console.serve <port or off>` | built; `connection.serve` is only needed to give a port a name or keep it open with no terminal on it |
| Ctrl-E on the console's TCP line | the same key: it stops the machine, and the program's commands can then be typed on that line until `cont` or `machine.run` runs it again; the answers are also shown in the program | built |
| - | `connection.port <terminal> <port or off>` | built: puts a terminal on a TCP port, moves it, or takes it off, while the machine runs. Terminal 1 is the console. The port is opened when it is asked for and closed with its last terminal; a caller on the old port is hung up |
| - | machine settings `console-port` and `terminal` (one `number:port` a line, such as `5:9005`) | built: the same, saved in the settings window's Ports tab, or given at the start: `--machine nd100 --machine-args "--console-port=9001 --terminal=5:9005"` |
| - | `console.terminal <terminal or text> [port]` | built, shared: a console port of any machine on a complete emulated terminal with its own firmware, screen and keyboard (`tdv2200`, `tdv2215`). It needs that terminal's ROM files. `console.show` brings the text screen in front and leaves the terminal connected; `console.terminal text` takes it away; with nothing behind it the command lists the terminals |
| - | machine setting `console-terminal` (`text`, `tdv2200`, `tdv2215`) | built: the same for the operator's console, saved in the settings window's Ports tab, or given at the start: `--machine nd100 --machine-args "--console-terminal=tdv2200"` |
| `nd100.config <name> <value>`, `nd100.cpu-config --name=value ...` | `nd100.config.set` | built; `nd100.config.set sintran K` sets one value, `nd100.config.set --cpu=ND110CX --memory=4096` sets several and builds the CPU again |
| `nd100.config`, `nd100.show-config` | `nd100.config.show [name] [--all]` | built; `--all` adds the TCP servers, the cards and the files in the drives |
| `nd100.charset` | `nd100.console.charset` | built |
| `nd100.rtc-status`, `nd100.rtc-reset` | `nd100.rtc.status`, `nd100.rtc.reset` | built |
| `nd100.debug-trace` | `log.level`, `log.dest` | shared |
| `nd100.log-id` | `log.id` | built, shared |

## ND-500 and ND-5000 processors

The same commands work on the processors behind an ND-100 and on the stand-alone ND-500 machine.
`--cpu n` chooses the processor, 1 to 4; without it the lowest number is taken. Numbers are read and
shown in the number base that is set.

Looking never changes anything: no page is marked as used and no trap is taken. The tables shown are
the ones the processor itself uses. Behind an ND-100 those are SINTRAN's own tables in memory; on
the stand-alone machine they are the ones the program loader filled in.

A command that loads, unloads or switches is for the stand-alone machine only. Behind an ND-100 it is
refused, because SINTRAN decides there what the processor runs.

| Old | New | Stand-alone only |
|---|---|---|
| `SHOWMMU [domain]` | `nd500.mmu.show` | |
| `PHYLADR <address>` | `nd500.mmu.translate <address> [--domain n] [--program] [--write]` | |
| `SHOWPAGES <domain> [segment]` | `nd500.mmu.pages [segment] [--domain n] [--program]` | |
| `DUMPPT <segment> [start] [count]`, `DUMPPT <segment> L2 <n>` | `nd500.mmu.table <physical segment> [start] [count] [--second n]` | |
| `LISTPST` | `nd500.mmu.segments` | |
| `SHOWPST [segment]` | `nd500.mmu.segment <physical segment>` | |
| `MMU [on/off] [program/data]` | `nd500.mmu.set <on or off> [program or data]` | yes |
| `MMUSETUP [domains]` | `nd500.mmu.demo [domains]` | yes |
| `SHOWCAP [domain]` | `nd500.capability.show [domain]` | |
| `LISTPCB` | `nd500.capability.list` | |
| `SHOWPCB [domain]` | `nd500.domain.table [domain]` | |
| `MEMMAP [domain]`, `MEMMAP PHYS [DETAIL]` | `nd500.memory.map [domain] [--physical] [--detail]` | |
| `STACKFRAME`, `SF` | `nd500.stack.frame` | |
| `HEAP` | `nd500.heap.show` | |
| `DOMAIN`, `DOMAIN n` | `nd500.domain.list`, `nd500.domain.show <domain>` | |
| `DOMAIN SWITCH n` | `nd500.domain.switch <domain>` | yes |
| `DOMLOAD <file> [domain] [autostart] [-v]` | `nd500.domain.load <file> [--domain n] [--no-start] [--verbose]` | yes |
| `UNLOAD <domain>` | `nd500.domain.unload <domain>` | yes |
| `PSEG <program file> <data file> [domain]` | `nd500.segments.load <program file> <data file> [--domain n]` | yes |
| `AOUT500 <file>` | `nd500.aout.load <file>` | yes |
| `MON log`, `status`, `list`, `info`, `break`, `inprog` | `nd500.mon.log`, `.status`, `.list`, `.info`, `.break [--in-progress]` | yes |
| `FILES`, `FILE <n>` | `nd500.file.list`, `nd500.file.show <n>` | yes |
| `USER [name]` | `nd500.user.show`, `nd500.user.set <name>` | yes |
| `NDSHELL [--tcp=port] [--root=path]` | `nd500.shell.serve [--port n] [--root path]` | yes |

All rows are built. The stand-alone ND-500 is made with `machine.create nd500`.

- `DOMAIN SYMBOLS n` has no new command: in the old program it set a number that nothing read.
- `nd500.domain.load` starts the domain unless `--no-start` is given.
- `nd500.shell.serve` returns at once; the command line runs beside the console. It is on the machine's
  own console, or with `--port` on that TCP port for a telnet client. While it is on it has the
  processor, and commands that change the processor are refused until `EXIT` is typed there.

## Still to be ported

The ND-100's own copies of commands that every machine has (`nd100.mem`, `nd100.deposit`,
`nd100.dir`, `nd100.console-send`, `nd100.watch-register` and so on, sixteen in all) are taken out.
`OLD-TO-NEW-COMMANDS.md` has a table, line by line, for moving an old set-up file.

The old commands left in the plan's list get their row here, in the new structure, before they are
written.
