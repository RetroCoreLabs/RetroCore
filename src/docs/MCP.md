# Controlling RetroCore through MCP

MCP (Model Context Protocol) is the open standard AI assistants use to call tools in other programs. RetroCore has an MCP
server inside, so an assistant such as Claude Code can choose and set up a machine, type on it, read its screen, load a
program into it and debug it. A script of your own can do the same: the protocol is plain text over a network port.

The assistant works on the same running machine you see. What it changes shows on your screen, and what you change it
can read.

## What it can do

| You want to | The assistant can |
|---|---|
| Set up a machine | List the machines, change options, choose cards, mount disks, tapes and cartridges, put ROM files in place, connect the network, save and load setups |
| Use a machine | Start, pause and reset it, type text and key combinations, move the mouse, use a virtual game pad, read the text on the screen, wait until a console prints a prompt, save a picture |
| Find software | Search the web archives RetroCore knows for the machine, download a file and mount it |
| Work with disk images | List, copy in, copy out and convert files on disk images |
| Debug a program | Load it, set breakpoints and watches, step, read and change registers and memory, disassemble, trace the processor |
| Find out why something fails | Record what goes over the machine's buses, wait for an event there, and stop the machine when it comes |

What a machine has decides how much of this applies: a C64 has a serial bus to follow, a PC has ISA cards, and a CP/M board has only
its console.

## Turn the server on

The server is in both programs, `RetroCore.exe` and `retrocore-cli`. It is off until you turn it on.

| Where | How |
|---|---|
| `RetroCore.exe`, every time | **File > Settings**, tab **MCP**: "Start the MCP server when RetroCore launches". It counts from the next launch |
| Either program, this time | Start it with `--mcp`, or `--mcp=46001` for another port |
| Either program, while it runs | `mcp.start` in the console; `mcp.status` shows the state and `mcp.stop` turns it off |

The port is **46000** unless you choose another. In `retrocore-cli` the order is: `--mcp=PORT`, then the environment variable
`RETROCORE_MCP_PORT`, then the port saved in the settings, then 46000.

## Connect an assistant

The server listens on a plain TCP port on your own computer. Claude Code and many other assistants start a small program and
talk to that instead, so RetroCore has one that passes the messages on:
[`mcp-stdio-bridge.py`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Commands/RetroCore.Commands.Mcp/tools/mcp-stdio-bridge.py).
It needs Python 3 and nothing else. Save it anywhere, then for Claude Code:

```
claude mcp add --transport stdio --scope user retrocore -- python <folder>/mcp-stdio-bridge.py 127.0.0.1 46000
```

For an assistant that is set up with a JSON file, the entry has this form:

```json
{
  "mcpServers": {
    "retrocore": {
      "command": "python",
      "args": ["<folder>/mcp-stdio-bridge.py", "127.0.0.1", "46000"]
    }
  }
}
```

You can start the assistant before RetroCore, and restart RetroCore while the assistant runs: the bridge connects again at the
next call. The list of tools is there from the start.
[Connect Claude Code](../Commands/RetroCore.Commands.Mcp/CONNECTING.md) goes through it step by step, with what to do when it
does not work.

## The tools

There are 25 tools. The first three reach everything RetroCore can do; the others are shortcuts for tracing and waiting.

### Commands

| Tool | Arguments | What it does |
|---|---|---|
| `cli_run` | `command` | Runs one command line, the same as you type in RetroCore's console, and gives its text back |
| `cli_commands` | `filter`, `details` | Lists the commands there are now. `details: true` adds every argument and option |
| `cli_output` | `maxLines` (50) | The latest lines of the console |

The set of commands follows the machine: a machine with a sound chip or a memory management unit adds commands for it. `cli_run`
says so when the set changes.

### Waiting for a console

| Tool | Arguments | What it does |
|---|---|---|
| `console_wait` | `text`, `console`, `timeoutMs` (60000), `new`, `command` | Waits until the machine's console prints a text, such as `login:`. `command` is run once the waiting has begun, so a quick answer is not missed. `new: true` counts only what is printed from now on |

### Tracing the processor

| Tool | Arguments | What it does |
|---|---|---|
| `cpu_trace_on` | `ring` (1024), `pc` | Keeps the last instructions with their registers, all of them or only the one at `pc` |
| `cpu_trace_filter` | `pc` | Changes that choice; without `pc` everything is kept |
| `cpu_trace_dump` | `count` | Shows what was kept, oldest first |
| `cpu_trace_off` | | Stops the trace |

### Recording the buses

| Tool | Arguments | What it does |
|---|---|---|
| `bus_list` | | The machine's buses, and whether each is being recorded |
| `bus_trace_on` | `bus`, `filter`, `ring` (65536), `mode` | Starts recording. `mode` is `first` (stop when full) or `newest` (keep the latest) |
| `bus_trace_off` | `bus` | Stops recording; what was recorded stays |
| `bus_trace_filter` | `bus`, `filter` | Changes what is recorded. A minus sign in front of a term leaves those events out |
| `bus_trace_dump` | `bus`, `count` (100), `last`, `since`, `raw`, `show` | Shows the records in words. Bus `all` puts every bus and the processor trace in one list, in order |
| `bus_trace_clear` | `bus` | Forgets the records |
| `bus_trace_mark` | `text` | Puts a note among the records, to find a moment again |
| `bus_read` | `bus`, `after`, `count` (200), `show`, `json` | The records after one you know. Answers at once |
| `bus_follow` | `bus`, `after`, `count` (200), `show`, `timeoutMs` (10000), `json` | The same, but when nothing new is there it waits until something comes. Call it again and again to get the events as they happen |
| `bus_save` | `bus`, `file`, `format`, `transfers`, `replace` | Saves the records as text, CSV or JSON |

### Filtering what a bus shows and records

Every bus has its own filter words: `kind:`, `port:`, `device:`, `line:` and so on. A filter is
terms with spaces between, and all must fit. Values in a term go with commas, and any may fit. A
minus sign in front of a term leaves those events out.

```text
kind:bytes dir:in          only bytes that come from a device
-kind:lines                everything but the line changes
port:3F8-3FF -kind:irq     the ports 3F8 to 3FF, no interrupts
text:"READ ERROR"          events whose words hold this text
```

The same words are used in two places. `bus_trace_filter` sets what is **recorded**: what it leaves
out is never stored. `show` on `bus_trace_dump`, `bus_read` and `bus_follow` sets what is **given**
of what was recorded, and changes nothing in the recording. `show` on `bus_transfers` does the same
for the pieces of work, in words that are the same on every bus: `device:`, `channel:`,
`result:ok,failed,note,going`, `bytes:`, `block:` and `text:"words"`.

| Tool | Arguments | What it does |
|---|---|---|
| `bus_filter_fields` | `bus`, `json` | Reads the filter a bus records with, every filter word of the bus with its values, and the saved filters |
| `bus_filter_save` | `bus`, `name`, `filter` | Saves a filter under a name. Without `filter`, the one the bus records with |
| `bus_filter_load` | `bus`, `name` | Records with a saved filter |
| `bus_filter_list` | `bus`, `json` | The saved filters |
| `bus_filter_delete` | `bus`, `name` | Takes a saved filter away |

[Filtering the bus monitor](Bus_Filter.md) has the words of every bus and pictures of the window.

A saved filter is for a kind of bus: one saved on the IEC bus of a Commodore 64 is there on a
Commodore 128 too. Give `@name` as `show` to look through a saved filter. The Bus Activity window
shows the same saved filters.

To follow a bus as the machine runs, switch its recording on and call `bus_follow` in a loop:

```text
bus_trace_on  {"bus": "iec"}
bus_follow    {"bus": "iec", "show": "kind:bytes", "json": true}
bus_follow    {"bus": "iec", "show": "kind:bytes", "json": true, "after": 1234}
```

Each answer holds `after`, the number to give in the next call. The server answers a call and
cannot send by itself, so this is how a stream is read.

### Waiting and stopping on a bus event

| Tool | Arguments | What it does |
|---|---|---|
| `bus_wait` | `bus`, `event`, `timeoutMs` (10000), `command`, `json` | Waits until something happens on the bus while the machine runs |
| `bus_stop` | `bus`, `event` | Stops the machine each time it happens, as a breakpoint does |
| `bus_stop_list` | `json` | The events that stop the machine, and how often each came |
| `bus_stop_clear` | `number` | Takes one away, or all |

The bus must be recording for these. The longest wait for `bus_wait`, `bus_follow` and `console_wait` is 600000 ms, ten minutes.
An event can also be written in the filter words of the bus: `kind:irq -irq:5` on an ISA bus.

### The Commodore serial bus

| Tool | Arguments | What it does |
|---|---|---|
| `bus_transfers` | `bus`, `count` (20), `errors`, `show`, `json` | Each LOAD, SAVE, directory and disk command with its result. Start here when a LOAD fails |
| `bus_transfer` | `bus`, `number`, `bytes`, `json` | One of them step by step, with its data if you ask |
| `bus_lines` | `bus`, `json` | Which lines are low now, and which device holds them |
| `iec_state` | `device`, `json` | Each device: its disk, and for a drive with its real ROM the head, motor and lights |

### Filter and event words

Words are separated by spaces and all must fit. Values in one word are separated by commas and any may fit.

| Bus | Filter words |
|---|---|
| ISA | `card:` slot or name, `port:3F8-3FF`, `kind:io,in,out,irq,dma` |
| Memory | `addr:` address or range, `kind:read,write,fetch,in,out,io,dma`, `space:`, `by:cpu` or `by:` and a chip that reads memory by itself (`by:VIC-II`) |
| IDE | `reg:`, `kind:read,write,data,command`, `drive:0,1` |
| SCSI | `kind:control,data,command`, `phase:data-out,data-in,command,status,msg-out,msg-in`, `target:0-7` |
| IEC | `kind:lines,bytes,fastload`, `line:atn,clk,data,srq,reset` |
| Econet | `station:`, `port:` |

Events on the IEC bus: `transfer-end`, `error`, `device:8`, `channel:0`, `dir:in`, `command:listen`, `byte:`, `text:"READ ERROR"`,
`line:atn`. On every other bus: `text:"words in a record"`.

## The commands behind `cli_run`

`retrocore-cli` has more than 300 commands before a machine is started. The groups an assistant uses most:

| Group | For |
|---|---|
| `machine.*` | List, start, pause, reset and stop machines; options, setups, disks and other media, ROM files, printers, export and import |
| `kb.*`, `mouse.*`, `controller.*` | Typing, key combinations, mouse, game pads |
| `machine.screen.text`, `display.*`, `host.screenshot` | Reading the screen as text, saving it as a picture |
| `console.*` | The machine's serial consoles: type, read, wait, connect one to a network port |
| `media.*`, `disk.*` | Finding software in web archives; files on disk images |
| `net.*` | The machine's network card: built-in network, forwarded ports, a real network |
| `cpu.*`, `mem.*`, `break.*`, `watch.*`, `trace.*`, `symbol.*` | Debugging; see [Debugger commands](Debug_Commands_Guide.md) |
| `bus.*`, `isa.*`, `chip.*`, `mmu.*` | Looking inside: buses, cards, chip registers, address translation |
| `dap.*` | The port an editor connects to for debugging |
| `settings.*`, `storage.*`, `script.*` | Settings, where files are kept, command scripts |
| `ui.*` | The windows of `RetroCore.exe` |

Commands that belong to one program are only there in that program. `help` lists the groups, `help <command>` explains one.

## Examples

Each line is a tool and its arguments. You do not write these yourself when you use an assistant: you ask, and it makes the calls.

### Start a machine, type a program and read the answer

```
cli_run  {"command": "machine.start c64"}
cli_run  {"command": "kb.queue 10 PRINT \"HELLO\"\\rRUN\\r"}
cli_run  {"command": "machine.screen.text"}
```

The last call gives the text on the C64's screen, with `HELLO` under `RUN`. Give the machine a few seconds to start before
typing.

### Change a machine and keep the change

```
cli_run  {"command": "machine.option"}
cli_run  {"command": "machine.option video-chip 8565 --restart"}
cli_run  {"command": "machine.setup.saveas Mine"}
```

The first call lists the options with their values. Only one machine is attached at a time: `machine.stop` lets go of it before you
start another kind.

### Wait for a login prompt

```
cli_run       {"command": "machine.create sun3 --setup=SunOS"}
console_wait  {"text": "login:", "timeoutMs": 600000, "command": "machine.run"}
```

`machine.create` builds the machine and leaves it paused, so the waiting begins before the first instruction. `sun3` needs its ROM
files and a setup of that name with a SunOS disk.

### Load your own program and debug it

```
cli_run  {"command": "machine.create cpmz80"}
cli_run  {"command": "machine.load program.hex"}
cli_run  {"command": "cpu.reg.set PC 0x1000"}
cli_run  {"command": "break.set 0x1003"}
cli_run  {"command": "watch.set 0x2000 --mode=write"}
cli_run  {"command": "cpu.continue"}
cli_run  {"command": "cpu.regs"}
cli_run  {"command": "cpu.disasm --count=4"}
```

`machine.load` takes the machine's own program files, and on every machine Motorola S-record and Intel HEX. Any other file goes in
as plain bytes: `machine.load boot.bin --address 0x7C00 --start 0x7C00`.

### Find out why a LOAD fails

```
bus_trace_on   {"bus": "iec"}
bus_wait       {"bus": "iec", "event": "transfer-end device:8", "command": "kb.queue LOAD\"NOFILE\",8\\r"}
bus_transfers  {"bus": "iec", "errors": true}
```

With a disk in drive 8 that has no such file, the answer names it: `LOAD "NOFILE" from drive 8: ERROR, FILE NOT FOUND`.

## Together with an editor

The MCP server, the debugger window, the console and an editor connected through DAP all use the same debugger. A breakpoint set in one
is there in the others, and when the machine stops it is stopped for all. You can step through your program in
[Visual Studio Code](Debugging_With_VS_Code.md) while the assistant reads registers, memory or a bus of the same stopped machine.

Several MCP clients can be connected at once. They share the one machine, and their commands run one after the other.

## Safety

- The server listens on your own computer only (127.0.0.1), and there is **no password**.
- Whoever is connected can do what you can do in RetroCore's console. That includes reading and writing files, such as
  saving a trace or copying files out of a disk image, and overwriting a disk that is mounted for writing.
- `retrocore-cli` has `--mcp-all-addresses`, which lets other computers connect. It is meant for a container. Use it only on a
  network you trust.
- Mount a disk with `--readonly=true`, or work on a copy, when it must not change.

## In Docker

Set `MCP_PORT` and forward the port to your own computer only:

```
docker run -d --name sun3 -v ~/retro:/data -p 2323:2323 -p 127.0.0.1:46000:46000 \
  -e MACHINE=sun3 -e SETUP=SunOS -e MCP_PORT=46000 retrocore-cli
```

## For your own program

The server speaks JSON-RPC 2.0, one message on each line, over TCP. It is not HTTP. The methods are `initialize`, `tools/list`,
`tools/call` and `ping`. For example:

```json
{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"cli_run","arguments":{"command":"machine.list"}}}
```

The code is the package [RetroCore.Commands.Mcp](../Commands/RetroCore.Commands.Mcp/README.md).
