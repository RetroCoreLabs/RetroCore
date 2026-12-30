# Old debugger commands to new retrocore-cli commands

This table is for people moving old scripts from the old RetroCore debugger console (`Emulated.Debugger`) to the new command set used by retrocore-cli (`Nuget/`). Made by reading both codes: every `new DebugCommand(...)` under `Emulated.Debugger` and the method behind it, and every `[Command(...)]` in `Nuget/` (test and demo modules left out). A row gives a new command only where both the old handler and the new method were read and do the same job. "no new command found" means the whole list of new commands (names and descriptions) was gone through and nothing does that job. "not checked" means a new command looks related, but its code (or the old code) was not read, so it is not claimed as a match. Counts, one per row (239 rows, 236 different names; `ADDSYM`, `SYNC` and `S!` are registered twice): **matched 183** (48 of them are the machine start commands such as `C64`, `ND100`, `Sun3`), **no new command found 39**, **not checked 17**.

Things that catch people out:

- New command names are not case sensitive, and many old short names still work as aliases (`bp`, `wp`, `s`, `c`, `m`, `d`, `regs`, `set`, `hex`).
- `run` in the new set means "continue the CPU" (alias of `cpu.continue`). The old `Run` started from an address.
- `?` in the new set means `eval` (work out an expression). The old `?` was help.
- `clear` in the new set clears the screen (old `CLS`). The old `CLEAR` dropped the machine; that is `machine.stop` now.
- `pc` in the new set only shows the PC. To set it, use `cpu.reg.set PC <addr>`.
- Old commands took plain words in order; new ones take named options such as `--addr`, `--count`, `--unit`.
- The script words (`GOTO`, `GOSUB`, `VAR`, `UNSET`, `@`, `SHOWMENU`, `MENU`, labels, menus) are kept in the script language; see `src/Commands/RetroCore.Commands.Scripting/README.md`.

## Moving an old ND-100 set-up file

Every line that the old ND-100 set-up files use, and what to write in its place. Lines that are
not in this table (`GOTO`, `GOSUB`, `RETURN`, `VAR`, `UNSET`, `IF`, `INCLUDE`, `MENUSTART`, `MENUCHOICE`,
`MENUVAR`, `MENUEND`, `EOF`, labels, `@` and `#` lines) stay as they are.

| Old line | New line | Note |
|---|---|---|
| `ND` | `machine.create nd100` | |
| `ND ND-100-HDLC`, `ND ND-100-SCSI`, `ND` with any other name | `machine.create nd100` | the old program did not use the name: the cards are the ones the `device add` lines put in |
| `ND --charset=no` | `machine.create nd100` and `nd100.console.charset no` | two lines |
| `cpu config --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=4096` | `nd100.config.set --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=4096` | |
| `Config sintran K` | `nd100.config.set sintran K` | |
| `show config` | `nd100.config.show --all` | |
| `device add FX 0` | `device.add FX 0` | the options are the same |
| `device add ND5000 0` and then `Nd5000 attach` | `device.add ND5000 0 --cpus=1` | one line; 1 to 4 processors in place of `Nd5000 attach --cpu=2` and so on |
| `device add ND500 0` and then `Nd500 attach` | `device.add ND500 0 --cpus=1` | one line |
| `Nd5000 attach --microword <file> --accp` | `device.add ND5000 0 --cpus=1 --microcode=<file> --accp` | `Nd500 attach --microword <file>` in the same way; the file is always given |
| `nd5000 status` | `nd100.nd500.status` | |
| `attach SMD0 disk.img`, `boot SMD0` | `device.attach BD0 disk.img`, `device.boot BD0` | |
| `device types`, `device list`, `device remove` | `device.types`, `device.list`, `device.remove` | |
| `attach BD0 disk.img` | `device.attach BD0 disk.img` | |
| `MOUNT floppy0 0 disk.img` | `machine.mount floppy0 disk.img --unit 0` | `machine.slots` shows the names |
| `boot BD0` | `device.boot BD0` | |
| `BPUN prog.bpun` | `bpun prog.bpun` | unchanged |
| `RUN` | `run` | unchanged |
| `tcp start 9001` | `connection.serve 9001` | not needed any more: `device.add TERM n --port=P` and `console.serve P` open the port themselves |
| `tcp console 9001` | `console.serve 9001` | `console.serve off` takes it off; `connection.port 5 9005` does the same for terminal 5 |
| Ctrl-E typed on that line, then commands, then `CONT` | Ctrl-E, then the new commands, then `cont` or `machine.run` | the machine stands still meanwhile; hanging up leaves it stopped |
| `tcp status` | `connection.servers` | |
| (a TDV 2200 connected to the console port) | `console.terminal tdv2200` | new: the terminal runs in the same program. The TCP port still works beside it |
| `console autologin SYSTEM` | `nd100.console.autologin SYSTEM` | |
| `console send DATCL\r` | `console.queue "DATCL\r"` | types into the console that is shown (`console.show`) |
| `console wait ENTER 30000` | `console.wait --timeout 30000 ENTER` | options go before the text. In a set-up file, use `console.auto-reply` for "wait for this, then type that" |
| `console tail 200` | `console.tail 200` | |
| `console log boot.txt`, `console log off` | `console.log boot.txt`, `console.log off` | from the first character on: start option `--console-log boot.txt` |
| `charset no` | `nd100.console.charset no` | |
| `DEBUGTRACE 2 5` | `log.level 2` and `log.dest nats` | two lines. The first number, 0 to 9, is the same for `log.level`. The second: 0 `off`, 1 `console`, 2 or left out `trace`, 4 `file`, 5 `nats`; 3 (events) has no word |
| `SetLogID 2002` | `log.id 2002` | |
| `DAPSTART 4202` | `dap.start 4202` | `dapstart 4202` works too |
| `loadsym SYMBOLS.TXT` | `symbol.load SYMBOLS.TXT` | |
| `dir disk.img` | `disk.dir disk.img` | shows the users; `disk.dir disk.img USER` shows the files of one |
| `dir disk.img NAME out.bin` | `disk.get disk.img (USER)NAME:TYPE out.bin` | the user and the type are given; a file that is there already is not written over |
| `m 1000 20` | `mem.dump 1000 --count 20 --words` | numbers follow `radix` |
| `m! 1000 20`, `mp 1000 20` | `mem.dump 400 --count 20 --physical` | the old address counted bytes; `mem.dump` counts as the ND-100 does, in words, so halve it (1000 octal is 400 octal). The count is still in bytes. On an ND-100 `mp` read the same bytes as `m!` |
| `deposit 1000 044004` and then `deposit 134004` | `mem.write --physical --words 1000 044004 134004` | the words go to one address after the other, all on one line |
| `depositout 1000 1010` | `mem.dump 1000 --count 9 --words --physical --as write` | count, not end address; prints `mem.write` lines |
| `wr A` | `watch.reg.set A change` | |
| `rbp A READ`, `rbp A WRITE`, `rbp A READWRITE` | `watch.reg.set A read`, `write`, `readwrite` | the machine stops after the instruction that used the register |
| `wr add A value 1`, `regbp add A value 1` | `watch.reg.set A == 1` | also `!=`, `<`, `>`, `<=`, `>=`, `bitset`, `bitclear` |
| `wr list`, `regbp list` | `watch.reg.list` | |
| `wr remove 1` | `watch.reg.clear --id=1` | |
| `wr A clear`, `removeregisterbreakpoint A` | `watch.reg.clear A` | |
| `wr clear` | `watch.reg.clear` | |
| `rtc status`, `rtc reset` | `nd100.rtc.status`, `nd100.rtc.reset` | |

## Analysis

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `ADDSYM` |  | ADDSYM [addr] [name] - Add user-defined symbol | `symbol.add` | For every machine. |
| `ANALYZE` |  | ANALYZE [start] [end] - Perform static code analysis | `analysis.run START END` | With an ND-100 attached. |
| `ANALYZEH` |  | ANALYZEH [start] [end] [max_inst] - Hybrid analysis with controlled execution | `analysis.run START END --execute [--max N]` | With an ND-100 attached. |
| `AOPTS` |  | AOPTS - Show/set analysis options | `analysis.options` | With an ND-100 attached. |
| `BLOCKS` |  | BLOCKS - Show basic blocks from analysis | `analysis.blocks` | With an ND-100 attached. |
| `CFG` |  | CFG - Display control flow graph from last analysis | `analysis.flow` | With an ND-100 attached. |
| `COVERAGE` |  | COVERAGE - Show code coverage from last hybrid analysis | `analysis.coverage` | With an ND-100 attached. |
| `DEADCODE` |  | DEADCODE - Find unreachable code sections | `analysis.deadcode` | With an ND-100 attached. |
| `DELSYM` |  | DELSYM [addr] - Delete user-defined symbol | no new command found |  |
| `HOTSPOTS` |  | HOTSPOTS [threshold] - Show execution hotspots (default threshold: 100) | `analysis.hotspots` | With an ND-100 attached. |
| `INDIRECT` |  | INDIRECT [addr] - Show resolved indirect jump/call at address | `analysis.indirect` | With an ND-100 attached. |
| `STRINGS` |  | STRINGS - Find and list all string literals | `analysis.strings` | With an ND-100 attached. |
| `SYMBOLS` |  | SYMBOLS - List all discovered symbols | `analysis.symbols` | With an ND-100 attached. |
| `XREF` |  | XREF [addr] - Show cross-references to/from address | `analysis.xref` | With an ND-100 attached. |
| `AH` | yes | AH [start] [end] [max_inst] - Hybrid analysis (alias) | `analysis.run START END --execute [--max N]` | With an ND-100 attached. |
| `AZ` | yes | AZ [start] [end] - Perform static code analysis (alias) | `analysis.run START END` | With an ND-100 attached. |
| `SYM` | yes | SYM - List all discovered symbols (alias) | `analysis.symbols` | With an ND-100 attached. |

## Breakpoints

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `ClearBreakpoints` |  | Clear all breakpoints (deprecated: use BPS CLEAR) ClearBreakpoints DEPRECATED: Use 'BPS CLEAR' instead. | break.clear (no address) (alias bc) | Same job: clears every breakpoint. |
| `RemoveBreakpoint` |  | Remove a breakpoint (deprecated: use BP <address> CLEAR) RemoveBreakpoint <address> [type] DEPRECATED: Use 'BP | break.clear --addr <addr> (alias bc) | Old took an optional breakpoint type as a third word; new removes instruction breakpoints only. |
| `Breakpoints` |  | List or clear execution breakpoints BPS BPS [CLEAR] Lists or clears execution breakpoints.  Parameters:   CLEA | break.list (alias bl) | Old "BPS CLEAR" cleared all; new uses break.clear for that. |
| `BPS` | yes |  | break.list (alias bl) | Old "BPS CLEAR" cleared all; new uses break.clear for that. |
| `Breakpoint` |  | Set or remove execution breakpoint at address BP BP <address> [CLEAR] [description] Sets or removes an executi | break.set <addr> (aliases b, bp) | Old also took CLEAR and a description after the address; new takes the address only. |
| `BP` | yes |  | break.set <addr> (aliases b, bp) | Old also took CLEAR and a description after the address; new takes the address only. |

## CPUSpecific_ND

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `AOUT500` |  | Load A.OUT file ND500 AOUT500 <filename> | `nd500.aout.load` | |
| `BPUN` |  | Load BPUN file ND100 ND110 | no new command found |  |
| `CHARSET` |  | CHARSET [off/no/se/de] - Local console national char set ND100 CHARSET [off/no/se/de] | `nd100.console.charset` | With an ND-100 attached. |
| `DIR` |  | DIR | `disk.dir`, `disk.get` | Reads Norsk Data disks too; works on a file, no machine needed. |
| `DOMAIN` |  | Domain management (list/switch/symbols) ND500 DOMAIN [n/SWITCH n/SYMBOLS n] Unified domain management for ND-5 | `nd500.domain.list`, `nd500.domain.show`, `nd500.domain.switch` | `DOMAIN SYMBOLS` has no new command: it set a number that nothing read. |
| `DOMLOAD` |  | DOMLOAD <file> [domain] [autostart] [-v] - Load DOM file ND500 DOMLOAD <filepath> [domain] [autostart] [-v/--v | `nd500.domain.load` | `--domain n` for the domain, `--no-start` in place of leaving out autostart, `--verbose` for `-v`. |
| `DUMP` |  | DUMP file | `nd100.file.lookat` | With an ND-100 attached. Writes text for SINTRAN's LOOK-AT MEMORY. |
| `DUMPPT` |  | DUMPPT <psn> [start] [count] - Dump page table entries ND500 DUMPPT <psn> [start] [count] DUMPPT <psn> L2 <l1_ | `nd500.mmu.table` | `--second n` in place of `L2 n`. |
| `FILE` |  | Show details for open file FILE <file_number> Show detailed information for a specific open file.  Parameters: | `nd500.file.show` | |
| `FILES` |  | List open SINTRAN files FILES List all open SINTRAN files.  Shows file numbers 64-127 (octal 100-177) with the | `nd500.file.list` | |
| `HEAP` |  | HEAP - Dump heap variables at TOS register ND500 HEAP | `nd500.heap.show` | |
| `LISTPCB` |  | LISTPCB - List configured PCB domains ND500 LISTPCB | `nd500.capability.list` | |
| `LISTPST` |  | LISTPST - List configured PST entries ND500 LISTPST | `nd500.mmu.segments` | |
| `MEMMAP` |  | MEMMAP [domain/PHYS/PHYS DETAIL] - Display memory maps ND500 MEMMAP [domain/PHYS/PHYS DETAIL] | `nd500.memory.map` | `--physical` and `--detail` in place of `PHYS` and `DETAIL`. |
| `MMU` |  | MMU [on/off] [program/data] - Control ND-500 MMU enable state ND500 MMU [on/off] [program/data] | `nd500.mmu.set` | |
| `MMUSETUP` |  | MMUSETUP [numDomains] - Initialize ND-500 MMU with domains and segment 31 setup ND500 | `nd500.mmu.demo` | |
| `MON` |  | SINTRAN MON call management MON <subcommand> [args] | `nd500.mon.log`, `.status`, `.list`, `.info`, `.break` | `MON inprog` is `nd500.mon.break --in-progress`. |
| `NDConnect` |  | Connect to ND110 Debugger | no new command found |  |
| `PHYLADR` |  | PHYLADR <virtual_address> - Translate virtual to physical address ND500 PHYLADR <virtual_address> | `nd500.mmu.translate` | |
| `PROG` |  | Load PROG file ND100 ND110 | no new command found |  |
| `PSEG` |  | PSEG <pseg_file> <dseg_file> [domain] - Load PSEG/DSEG files ND500 PSEG <pseg_file> <dseg_file> [domain] | `nd500.segments.load` | |
| `RR` |  | RR [address] - Remote read memory | no new command found |  |
| `SHOWCAP` |  | SHOWCAP [domain] - Show capability tables for a domain ND500 | `nd500.capability.show` | |
| `SHOWMMU` |  | SHOWMMU [domain] - Show ND-500 MMU status and capabilities ND500 SHOWMMU [domain] | `nd500.mmu.show` | |
| `SHOWPAGES` |  | SHOWPAGES <domain> [segment] - Show ND-500 page mappings ND500 SHOWPAGES <domain> [segment] | `nd500.mmu.pages` | |
| `SHOWPCB` |  | SHOWPCB [domain] - Show complete PCB structure ND500 SHOWPCB [domain] | `nd500.domain.table` | |
| `SHOWPST` |  | SHOWPST [psn] - Show PST entry details ND500 SHOWPST [psn] | `nd500.mmu.segment` | |
| `STACKFRAME` |  | STACKFRAME - Dump current stack frame at B register ND500 SF STACKFRAME | `nd500.stack.frame` | |
| `SYNC` |  | Sync REGS CORE -> ND110 | no new command found |  |
| `UNLOAD` |  | UNLOAD <domain> - Unload domain ND500 UNLOAD <domain> Unload ND-500 domain and free all resources.  Frees:   - | `nd500.domain.unload` | |
| `USER` |  | Show/set SINTRAN user USER [username] Show or set the current SINTRAN user.  The current user is used for path | `nd500.user.show`, `nd500.user.set` | |
| `WRM` |  | WRM [address] [value] - Remote write memory | no new command found |  |
| `SF` | yes | SF - Dump current stack frame (alias) ND500 | `nd500.stack.frame` | |

## Configuration

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `console` |  | console send/wait/tail/log console send <text> / console wait <text> [timeoutMs] / console tail [n] / console  | `console.queue`, `console.wait`, `console.tail`, `console.log`, `nd100.console.autologin` | See the set-up file table above. |
| `cpu config` |  | Configure CPU settings cpu config [--cpu=TYPE] [--mms=TYPE] [--fpp=TYPE] [--memory=KB] | `nd100.config.set --NAME=VALUE ...` | With an ND-100 attached. |
| `cpu info` |  | Show CPU configuration cpu info Shows the current CPU configuration parameters.  Displays CPU type, MMS type,  | no new command found | cpu.info exists but shows the CPU name and clock, not the old CPU option list; no command sets CPU options. |
| `DEC` |  | DEC - Enable default DECIMAL DEC Sets the default numeric output format to decimal for all debugger displays.  | dec (or radix dec) | Same job. New also prints "Radix: Decimal". |
| `GRAPHICS` |  | Set graphics mode for next machine initialization GRAPHICS [ON/OFF] | not checked (looks related: display.open) | Not read. |
| `HEX` |  | HEX - Enable default HEX HEX Sets the default numeric output format to hexadecimal for all debugger displays.  | hex (or radix hex) | Same job. New also prints "Radix: Hex". |
| `mouse` |  | Show or set mouse sensitivity mouse [sensitivity <value>] Show mouse configuration or set sensitivity.  Usage: | mouse.status | Old also showed and set mouse sensitivity (mouse sensitivity 0.25-4.0); new has no sensitivity setting. |
| `OCT` |  | OCT - Enable default OCTAL OCT Sets the default numeric output format to octal for all debugger displays.  Oct | oct (or radix oct) | Same job. New also prints "Radix: Octal". |
| `Config` |  | CONFIG {param} {value} CONFIG [param] [value] | `nd100.config.set NAME VALUE, nd100.config.show` | With an ND-100 attached. |
| `show config` |  | Show complete machine configuration show config Displays the complete machine state in one view: CPU, memory,  | `nd100.config.show --all` | With an ND-100 attached. |

## Controllers

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `connection drop` |  | Force-disconnect a device conn drop connection drop <deviceId> Force-disconnect a specific device by its ID. T | `connection.drop` | With an ND-100 attached. |
| `connection servers` |  | Show TCP server status conn servers connection servers Shows all TCP telnet servers with port, name, active co | `connection.servers` | With an ND-100 attached. |
| `connection trace` |  | Toggle live trace on a device conn trace connection trace <deviceId> [on/off] Toggle live hex+ASCII trace on a | `connection.trace` | With an ND-100 attached. |
| `controller add` |  | Add a controller to machine controller add <type> <id> | no new command found |  |
| `controller remove` |  | Remove controller (hot-unplug) controller remove <controller> Removes a device controller from the machine (ho | no new command found |  |
| `device add` |  | Add device to machine device add <type> <param> [--port=PORT/--listen=PORT/--connect=host:port/--bitrate=BPS/- | no new command found |  |
| `device remove` |  | Remove device from machine device remove <index> Removes a device by its index (from 'device list').  Note: Ca | no new command found |  |
| `rtc reset` |  | Set the real-time clock pulse counters to zero rtc reset Sets the pulse counters shown by 'rtc status' to zero | `nd100.rtc.reset` | With an ND-100 attached. |
| `rtc status` |  | Show real-time clock health (pulses due, raised, lost) rtc status | `nd100.rtc.status` | With an ND-100 attached. |
| `scsi config` |  | Show or set SCSI device config scsi config <controller> <unit> [key=value ...] Shows or modifies SCSI device c | machine.scsi.setup [slot] [unit] [KEY=value ...] | New: the slot and unit are those of machine.slots. |
| `scsi create` |  | Create SCSI device in empty slot scsi create <controller> <unit> <type/preset> Creates a new SCSI device in an | machine.mount <slot> <file> --unit N --type T --model M | New: the drive comes with the file that is mounted. |
| `scsi list` |  | List SCSI devices on a controller scsi list <controller> Lists all SCSI device slots on a controller with type | machine.scsi.setup | New: without words it lists every drive on the machine's SCSI buses; machine.slots shows the empty places too. |
| `scsi preset` |  | Apply named SCSI preset to device scsi preset <controller> <unit> <preset_name> Replaces the SCSI device at th | machine.mount <slot> <file> --unit N --model M | New: the model is chosen when the file is mounted. |
| `scsi presets` |  | List available SCSI device presets scsi presets Lists all available named SCSI device presets with their type, | machine.scsi.models [disk/tape/cdrom/optical] |  |
| `scsi remove` |  | Remove SCSI device from slot scsi remove <controller> <unit> Removes a SCSI device from a slot. Unmounts stora | machine.unmount <slot> --unit N |  |
| `conn drop` | yes | Force-disconnect a device | `connection.drop` | With an ND-100 attached. |
| `conn servers` | yes | Show TCP server status | `connection.servers` | With an ND-100 attached. |
| `conn trace` | yes | Toggle live trace on a device | `connection.trace` | With an ND-100 attached. |
| `tcp console` |  | Expose the CONSOLE terminal on a TCP port tcp console <port> | `console.serve PORT` | With an ND-100 attached. |
| `tcp start` |  | Start TCP telnet server tcp start <port> [--name=\ ] Starts a TCP telnet server on the given port.  Terminals  | `connection.serve PORT` | With an ND-100 attached. |
| `tcp status` |  | Show TCP server status tcp status Shows all TCP telnet servers, connections, and assigned devices.  Related: t | `connection.servers` | With an ND-100 attached. |
| `connection list` |  | Show all connections with stats conn list connection list Shows all registered device connections with statist | `connection.list` | With an ND-100 attached. |
| `conn list` | yes | Show all connections with stats | `connection.list` | With an ND-100 attached. |
| `controller list` |  | List all device controllers controller list | machine.controllers | Both list the machine's controllers; new also shows unit, file and size. |
| `controller show` |  | Show controller details controller show <controller> Shows detailed information about a specific controller.   | not checked (looks related: machine.slots / machine.controllers) | Not read. |
| `device list` |  | List all IO devices device list Lists all registered IO devices in the machine.  Displays device index, type,  | not checked (looks related: modules / isa.cards) | Not read. |
| `device types` |  | Show available device types device types Shows all device types available for the 'device add' command with de | not checked (looks related: modules / isa.cards) | Not read. |
| `net` |  | Ethernet network backend management net <list/attach/detach/status> [interface] | net.devices / net.pcap / net.nat / net.link / net.off / net.status / net.forward | Old was one command with words (list, attach, off, status, forward, dump); new has one command per word. On an ND-100 they are for its Ethernet cards (since 2026-12-29); with more than one card add `--card=1` or `--card=ethernet0`. "NET dump" (show last frames) has no new command. |
| `net list` |  | NET LIST List host network interfaces | net.devices | Both list host network adapters, numbered. Old numbers from 0, new from 1. |

## DAP

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `DapList` |  | List DAP communication history DapList [count] [filter] Show recent DAP protocol messages (requests, responses | no new command found |  |
| `DapMonitor` |  | Toggle live DAP activity monitor DapMonitor [on/off] Toggle live monitoring of DAP activity. When active, ever | no new command found |  |
| `DapStart` |  | Start DAP server on [port] (default: {DapConstants.DefaultPort}) DapStart [port] Start a Debug Adapter Protoco | dap.start --port N | Old needed a machine first; new starts the listener on its own. |
| `DapStat` |  | Show DAP server connection statistics DapStat Display connection statistics: bytes sent/received, request coun | no new command found | dap.status exists but shows listener state (attached, port), not the old message statistics. |
| `DapStop` |  | Stop DAP server DapStop Stop the running DAP TCP server and disconnect all clients. | dap.stop | Old also took the CPU back if the debug client had left it running. |

## Disassembly

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `A` |  | Assemble [statement] A [address] <assembly_statement> Assembles assembly language instructions directly into m | no new command found |  |
| `ASM` |  | Assemble [asm file] [output bin file] ASM <asm_file> [output_file] Assembles an assembly language source file  | no new command found |  |
| `ASM!` |  | Assemble [asm file]  ASM! <asmfile> [binfile] | no new command found |  |
| `Opcodes` |  | Dump all CPU Opcodes Opcodes | `cpu.opcodes` | With an ND-100 attached. |
| `D` |  | Dissassemble memory [start] [end] D [start] [end] Disassembles machine code into assembly language mnemonics.  | cpu.disasm --addr X --count N (aliases d, u, disasm) | Old took start and end address and an optional output file; new takes start and a count (default 10). |

## Execution

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `Run400` |  | Run code from address 0x0400 RUN400 Starts execution from address 0x0400. Convenience command for systems wher | no new command found |  |
| `StepSync` |  | STEP cpu's and compare syncstep S! StepSync [count] | no new command found |  |
| `S!` | yes | STEP cpu's and compare | no new command found |  |
| `S!` | yes | STEP cpu n opcodes and compare | no new command found |  |
| `S#` | yes | SYNC: STEP cpu 1 opcode and compare, repeat S# | no new command found |  |
| `syncstep` | yes | STEP cpu's and compare | no new command found |  |
| `Run` |  | Run code {address / default current address} G RUN [address] Begins or continues program execution. If address | no new command found | No command runs from a given address. Careful: "run" in new is an alias of cpu.continue. Nearest: cpu.reg.set PC <addr>, then cpu.continue. |
| `ResetRun` |  | Reset and run code from resetvector RESETRUN Resets the CPU and immediately begins execution from the reset ve | `cpu.reset --run` | Same job in one line. |
| `C` |  | Continue execution (alias for CONT) | cpu.continue (aliases c, cont, g, run) | Old CONT also handed the console keyboard and screen back to the running machine; new only resumes the CPU. |
| `CONT` |  | Continue execution after breakpoint or HALT CONT / C Continues execution from the current PC after a breakpoin | cpu.continue (aliases c, cont, g, run) | Old CONT also handed the console keyboard and screen back to the running machine; new only resumes the CPU. |
| `Reset` |  | Reset CPU and Mem RESET Resets the CPU and memory to initial state. All registers are cleared and program coun | cpu.reset | Same job: both send a debugger restart. (machine.reset also exists; it calls the machine's own Reset.) |
| `Step` |  | Step CPU {number of opcodes / default 1} S STEP [count] Executes one or more CPU instructions in single-step m | `cpu.step [count]` (aliases s, stepi, si) | The count is ten-based. |
| `S` | yes |  | `cpu.step [count]` (aliases s, stepi, si) | The count is ten-based. |
| `STATUS` |  | Show CPU stop status and reason ? STATUS Shows the current CPU status including:    - Stop mode (NONE, CRASHED | `cpu.info` | Also shows name, type and clock. |
| `Launch` |  | Launch program {filename} [stopOnEntry] LAUNCH <filename> [stopOnEntry] Loads and executes a program file. If  | not checked (looks related: machine.load <path>) | Old used the debugger "launch" request with a stop-on-entry choice; machine.load body was only partly read. |

## FileOperations

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `LOADS` |  | LOADS [filename] LOADS <filename> Loads a Motorola S-Record (SREC) format file into memory.  S-Record files co | no new command found |  |
| `Nd500 attach` |  | Nd500 attach [--microword [path]] [--norunthread] Nd500 attach [--microword [path]] [--norunthread] Attaches a | `device.add` with `--cpus` | The processors come with the interface card. |
| `Nd5000` |  | Nd5000 attach [--microword [path]] [--accp] [--norunthread] Nd5000 attach [--microword [path]] [--accp] [--nor | `device.add ND5000 0 --cpus=1` | 1 to 4 processors. |
| `mount list` |  | List all mounted block devices mount list Lists all currently mounted block devices across all controllers.  D | machine.controllers | Both list controllers with what is mounted; table columns differ. |
| `Attach` |  | Attach [device] [filename] Attach <device> <filename> | not checked (looks related: machine.load / machine.mount) | Not read. |
| `LoadPapertape` |  | Load papertape - .ptap file LoadPapertape <filename> | not checked (looks related: machine.load / machine.mount) | Not read. |
| `ptap` |  | Load papertape - .ptap file PTAP <filename> Loads a paper tape image file into machine memory.  Short form of  | not checked (looks related: machine.load / machine.mount) | Not read. |
| `LOAD` |  | LOAD [filename] {address} {len} {offset} LOAD <filename> [address] [length] [offset] | no new command found | machine.load is a different job: it uses the machine's own loader by file type. Old LOAD put raw file bytes at an address (default 0x400). |
| `mount` |  | Mount disk image to controller mount <controller> <device> <filepath> [--readonly] | machine.mount <slot> <path> --unit N --readonly true | Old: mount <controller> <device> <file> [--readonly]. New: a slot id from machine.slots, unit is an option. |
| `mount show` |  | Show device slots for controller mount show <controller> Shows all device slots for a specific controller and  | not checked (looks related: machine.slots / machine.controllers) | Not read. |
| `eject` |  | Eject (unmount) a device eject <controller> <device> Ejects a disk image from a controller device slot. This i | machine.unmount <slot> --unit N | Old: <controller> <device>. New: slot id plus --unit. |
| `unmount` |  | Unmount a device unmount <controller> <device> Unmounts a disk image from a controller device slot.  Closes th | machine.unmount <slot> --unit N | Old: <controller> <device>. New: slot id plus --unit. |

## Help

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `HELP` |  | HELP [category/command/ALL] - Show help information H ? HELP [category/command/ALL] | help [command] | Old "HELP ALL" listed every command; in new use the command "commands" (not read). |
| `H` | yes | Show help | help [command] | Old "HELP ALL" listed every command; in new use the command "commands" (not read). |
| `?` | yes | Show help | help | Careful: "?" in new is an alias of eval (work out an expression), not help. |

## MachineControl

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `NDSHELL` |  | Enter the SINTRAN shell on the current ND-500 machine NDSHELL [--tcp=PORT] [--root=PATH] Enter the SINTRAN III | `nd500.shell.serve` | `--port` in place of `--tcp`. It returns at once; the old one held the debugger until the session ended. |
| `PC` |  | SET Program Counter | cpu.reg.set PC <addr> | Old PC with no address set PC to 0x200. New "pc" (alias of cpu.pc) only SHOWS the PC, it does not set it. |
| `.` | yes | SET Program Counter | cpu.reg.set PC <addr> | Old PC with no address set PC to 0x200. New "pc" (alias of cpu.pc) only SHOWS the PC, it does not set it. |
| `6502` |  | Initialize simple 6502 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `68000` |  | Initialize simple 68000 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `6809` |  | Initialize simple 6809 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `8080` |  | Initialize simple 8080 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `8085` |  | Initialize simple 8085 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `8086` |  | Initialize simple 8086 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Apple` |  | Initialize Apple II machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `AtariST` |  | Initialize Atari ST machine (520/1040/MEGA2/MEGA4) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `BBC` |  | Initialize BBC machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `C128` |  | Initialize C128 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `C64` |  | Initialize C64 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Dragon32` |  | Initialize Dragon32 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Dragon32n` |  | Initialize Dragon32n machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Dragon64` |  | Initialize Dragon64 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ETH_II` |  | ND Ethernet II - 68k | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Macintosh` |  | Initialize Macintosh machine (128/512/PLUS) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ND100` |  | Initialize ND-100 Machine. Optionally with specific {machine config} | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ND3201` |  | Initialize ND 3201 SCSI Controller | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ND500` |  | Initialize ND-500 Machine. Optionally with specific {machine config} ND500 [config] [--tcp=PORT] [--root=PATH] | `machine.create nd500` | The stand-alone ND-500. `nd500.shell.serve --port n --root folder` for `--tcp` and `--root`. |
| `PDPII` |  | Initialize PDP-11 Machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `RISCV` |  | Initialize simple RiscV RV32I machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun2` |  | Initialize Sun 2 VME machine (50/120) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3` |  | Initialize Sun-3 machine (50/60/75/110/140/160/260) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3110` |  | Initialize Sun-3/110 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3140` |  | Initialize Sun-3/140 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3160` |  | Initialize Sun-3/160 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3260` |  | Initialize Sun-3/260 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun350` |  | Initialize Sun-3/50 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun360` |  | Initialize Sun-3/60 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun375` |  | Initialize Sun-3/75 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3x460` |  | Initialize Sun-3x/460 Pegasus (68030) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun3x80` |  | Initialize Sun-3x/80 Hydra (68030) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Sun4` |  | Initialize Sun-4 SPARCstation (ss1/ss2, default ss2) | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `TDV2215` |  | Initialize TDV2215 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `TERMINAL` |  | Initialize terminal emulator | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `TIKI` |  | Initialize Tiki-100 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `VIC20` |  | Initialize VIC20 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Z80` |  | Initialize simple Z80 machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Z80CPM` |  | Initialize Z80 with CPM | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ZX` |  | Initialize ZX Spectrum machine | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `68k` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `Mac` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ND` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `PDP` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `SS1` | yes | Initialize Sun-4/60 SPARCstation 1 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `SS2` | yes | Initialize Sun-4/75 SPARCstation 2 | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `ST` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `TDV` | yes |  | machine.create <id> (then machine.run), or machine.start <id> | Old: builds the machine from the old in-process code. New: builds it from the catalogue; find the id with machine.list. Whether this exact machine is in the new catalogue was not checked. |
| `EMU` |  | Run emulation with graphical display EMU Shows machine selector menu and starts emulation in graphics mode.    | not checked (looks related: machine.list / machine.start) | Not read. |
| `CART` |  | Load cartridge [filename] CART <filename> Load a cartridge file into the machine.   Parameters:    filename -  | not checked (looks related: machine.mount / machine.unmount / machine.slots (cart slot)) | The old cartridge handlers were not read. |
| `CARTEJECT` |  | Eject/unload current cartridge CARTUNLOAD CARTEJECT Eject the currently loaded cartridge.   Examples:    CARTE | not checked (looks related: machine.mount / machine.unmount / machine.slots (cart slot)) | The old cartridge handlers were not read. |
| `CARTINFO` |  | Show cartridge information CARTINFO Display information about cartridge support and current cartridge.   Shows | not checked (looks related: machine.mount / machine.unmount / machine.slots (cart slot)) | The old cartridge handlers were not read. |
| `CARTUNLOAD` | yes | Alias for CARTEJECT | not checked (looks related: machine.mount / machine.unmount / machine.slots (cart slot)) | The old cartridge handlers were not read. |
| `CLEAR` |  | Clear current machine CLEAR Clears the currently initialized machine, returning to uninitialized state.   Use  | machine.stop | Same job: drops the current machine. Note: "clear" in new clears the SCREEN (old CLS). |

## Memory

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `DepositOut` |  | Create Deposit from memory DepositOut <start> <end> | `mem.dump <address> --as write` | Prints `mem.write` lines that can be run again. |
| `MP` |  | DUMP program memory [start] [len] - uses program MMU (PC) MP [address] [length] Dumps memory via PROGRAM MMU ( | `mem.dump ADDR --physical` | Options `--count`, `--words`. |
| `M` |  | DUMP memory information [start] [count] M [address] [count] | mem.dump <addr> --count N [--words] (aliases m, dm) | Old went on from the last address when none was given; new needs an address. New shows bytes (hex + text), or with --words 16-bit words. |
| `Deposit` |  | Deposit code to memory Deposit <address> <byte1> [byte2] [byte3] ... | mem.write <addr> <hexbytes>, or mem.write --words <addr> <word> <word> ... | Old wrote one 16-bit word and stepped the address by one for the next Deposit; new writes all the bytes or words given, one after the other. |
| `MAP` |  | Show memory map [<addr>/MEMORY/IO/CHIPS/BANKS/BANK <n>/ALL/HELP] MAP [option] | not checked (looks related: mmu.map / bus.list) | Not read. |
| `M!` |  | DUMP physical memory [start] [len] - bypasses MMU M! [address] [length] Dumps PHYSICAL memory contents bypassi | mem.dump --physical <addr> --count N [--words] | The address form phys:<addr> does the same. |

## Registers

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `SET` |  | SET register value [register] [value] SET <register> <value> | cpu.reg.set <name> <value> (alias set) | Old "SET ?" listed the registers; in new use cpu.regs. |
| `Regs` |  | Dump register values Regs Displays all CPU register values in a formatted table.  Shows current state of:   -  | cpu.regs (aliases regs, r) | Old printed registers in groups with descriptions; new prints a Name / Value / Type table. |

## Scripting

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `GOSUB` |  | Call subroutine at label, resume on RETURN/EOF GOSUB <label> Jump to a label in the active script and execute  | GOTO / GOSUB script lines | Kept in the script language (script lexer); read in the lexer only, not tried as a typed command. |
| `GOTO` |  | Jump to label in active script | GOTO / GOSUB script lines | Kept in the script language (script lexer); read in the lexer only, not tried as a typed command. |
| `MENU` |  | Re-show the root menu Re-displays the first registered menu and restarts script execution from the selected la | MENU script line (same as SHOWMENU) | Old MENU with a script loaded re-ran the whole script; new MENU is just another name for SHOWMENU. |
| `LABELS` |  | List all labels in active script List all labels defined in the active script (main + included files). Labels  | no new command found | No command lists the labels of the running script. |
| `SHOWMENU` |  | Show a menu from registry SHOWMENU [menu_name] Show a previously defined menu or list all available menus.  Us | SHOWMENU script line | Kept in the script language (MENUSTART / MENUCHOICE / MENUEND define a menu). |
| `@` |  | Echo/display text (variables expanded) @ <text> Display/echo text to output.  Variables are expanded before di | echo <text>; also @text as a script line | Same job: print text. |
| `VAR` |  | Set, show, or list script variables VAR [NAME[=value]] Manage script variables for use in scripts.  Usage mode | script.set <name> <value> / script.vars; also the VAR NAME=value script line | Old VAR NAME=value and VAR (list) work as script lines (script lexer). As typed commands: script.set takes name and value as two words, script.vars lists. |
| `UNSET` |  | Remove a script variable UNSET <NAME> Remove a script variable from memory.  Examples:   UNSET DISKPATH | script.unset <name>; also the UNSET script line | Old upper-cased the name; new removes the name as typed. |

## Symbols

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `ADDSYM` |  | ADDSYM <addr> <symbol> ADDSYM <address> <symbol_name> | `symbol.add` | For every machine. |
| `CLEARSYM` |  | CLEARSYM CLEARSYM Clears all loaded symbol definitions from the symbol table.  This removes all user-level sym | `symbol.clear` | For every machine. |
| `LISTSYM` |  | LISTSYM <addr> / <symbol> LISTSYM [address / symbol] | `symbol.list` | For every machine. |
| `LOADKSYM` |  | LOADKSYM [filename]  LOADKSYM <filename> Loads kernel-level symbol definitions into a separate kernel symbol t | `symbol.load --kernel <file>` | For every machine. The addresses are read as hex, as the kernel writes them. |
| `LOADSYM` |  | LOADSYM [filename]  LOADSYM <filename> | `symbol.load` | For every machine. |

## System

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `-` |  | SIMH passthrough | no new command found |  |
| `GDB` |  | Start GDB Server | goes; use `dap.start` | The debugger server that VS Code and other programs can join. |
| `HISTORY` |  | Display and manage command history HISTORY [N / CLEAR / DELETE <N> / SEARCH <pattern> / SAVE] | history [text] [--count N] | New: CLEAR, DELETE and SAVE have no counterpart; the list starts empty when the program starts. |
| `SimhStart` |  | Start SIMH listener | no new command found |  |
| `SYNC` |  | SIMH SYNC | no new command found |  |
| `SYNC!` |  | Sync REGS CORE -> SIMH | no new command found |  |
| `CLS` |  | Clear screen CLS Clears the console screen.   Examples:    CLS         # Clear screen | clear | Same job: clears the console screen. |
| `Boot` |  | Boot [device] | not checked (looks related: machine.start) | Not read. |

## Tracing

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `SetLogID` |  | Set unique log id | `log.id TEXT` | All machines. |
| `DebugTrace` |  | Enable debug trace logging [level] DebugTrace [level] [destination] Turn on the debug trace from the emulated  | `log.level`, `log.dest` | The old second number is a word now: see the set-up file table above. |
| `NoLog` |  | Disable debug log | log.off | Same job. |
| `DebugLog` |  | Enable debug log [level] | log.on --level <level> | Same job: log to the console at a level. |
| `Trace` | yes | List the last CPU statemens - Trace [n] Trace [n] / Trace on [len] / Trace off / Trace filter <pc>/off / Trace | trace --count N; trace.on --ring N; trace.off; trace.filter <pc> | Old was one command with words: Trace [n] / ON [n] / OFF / FILTER <pc\|OFF> / FILE <name>. New splits it in four commands. "Trace FILE" (write trace to a file) has no new command. |

## Watchpoints

| Old command | Alias of | What the old one did | New command | Differences / note |
|---|---|---|---|---|
| `REGBP` |  | Advanced register watchpoints (deprecated: use WR) REGBP <ADD/LIST/REMOVE/CLEAR> [options] DEPRECATED: Use 'WR | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `RegisterBreakpoint` |  | Set register breakpoint (deprecated: use WR) RBP RBP <register> [CLEAR / READ/WRITE/READWRITE] [description] D | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `RemoveRegisterBreakpoint` |  | Remove register breakpoint (deprecated: use WR <reg> CLEAR) RemoveRegisterBreakpoint <register> [type] DEPRECA | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `WatchRegister` |  | Set register watchpoint WR WR <register> [READ/WRITE/RW/CHANGE] [description] | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `RBP` | yes |  | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `WR` | yes |  | watch.reg.set, watch.reg.list, watch.reg.clear | `read`, `write` and `readwrite` stop after the instruction that used the register: A, D, T, L, X and B of the ND-100. |
| `Watchpoints` |  | List or clear all watchpoints WPS WPS [CLEAR] Lists or clears all watchpoints (memory and register).  Paramete | watch.list (alias wl) | Old also listed register watches; "WPS CLEAR" is watch.clear in new. |
| `WPS` | yes |  | watch.list (alias wl) | Old also listed register watches; "WPS CLEAR" is watch.clear in new. |
| `DataBreakpoint` |  | Set data breakpoint (deprecated: use WP) DBP DBP <address> [type] [condition] [hitCondition] DEPRECATED: Use ' | watch.set (see WP) | Old printed "deprecated, use WP" and then ran WP. |
| `DBP` | yes |  | watch.set (see WP) | Old printed "deprecated, use WP" and then ran WP. |
| `MEMBP` |  | Advanced memory watchpoints (deprecated: use WP) MEMBP <ADD/LIST/REMOVE/CLEAR> [options] DEPRECATED: Use 'WP'  | not checked (looks related: watch.set / watch.list / watch.clear) | Old ran its own memory-breakpoint handler, which was not read. |
| `Watch` |  | Set memory watchpoint (read/write/readwrite) WP WP <address> [READ/WRITE/RW] [condition] [hitCondition] Sets a | watch.set <addr> --mode read\|write\|readwrite (aliases w, wp) | Old also took a condition, a hit count, and sub-words ADD/LIST/REMOVE/CLEAR; new takes the address, --mode, --if and --hits. `watch.clear --addr X` clears one, watch.clear clears all. |
| `WP` | yes |  | watch.set <addr> --mode read\|write\|readwrite (aliases w, wp) | Old also took a condition, a hit count, and sub-words ADD/LIST/REMOVE/CLEAR; new takes the address, --mode, --if and --hits. `watch.clear --addr X` clears one, watch.clear clears all. |
