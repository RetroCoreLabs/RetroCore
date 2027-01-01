# RetroCore Debug Commands — How-To Guide

Every CLI debugger command in the RetroCore stack routes through the
**Debug Adapter Protocol (DAP)**. The same protocol drives:

- the in-process CLI overlay (retrocore-cli, future Avalonia host)
- VS Code's debug panel
- any external tool that speaks DAP

This guide covers:

1. **Command reference** — every command, its arguments, aliases, and the underlying DAP request.
2. **How-to scenarios** — step a ROM, set a breakpoint, watch memory, inspect registers, recover from a crash.
3. **External-debugger transports** — TCP / Unix domain socket / named pipe / stdio, with VS Code `launch.json` snippets.
4. **Numeric formatting** — `radix` and what the `0x`/`$`/`o`/`d` prefixes do.

> Every command in this guide assumes a machine is attached. Type
> `machine.list` to see candidates, then `machine.start <id>` (e.g.
> `machine.start dragon32`).

---

## 1. Command reference

All debug commands marshal automatically onto the machine thread (they
are tagged `RequiresMachineThread = true`), so when you type
`cpu.regs` from the UI thread the framework guarantees CPU state is
quiescent before the read happens.

### CPU execution control

| Command          | Aliases                  | DAP request    | What it does                                              |
|------------------|--------------------------|----------------|-----------------------------------------------------------|
| `cpu.continue [addr]` | `c`, `g`, `run`, `cont` | `goto`, `continue` | Resume execution. With an address, the program counter is moved there first: `run 0x1000`. |
| `cpu.pause`      | `p`                      | `pause`        | Stop the CPU at the next instruction boundary.            |
| `cpu.step`       | `s`, `stepi`, `si`       | `stepIn`       | Step one instruction, descending into calls.              |
| `cpu.next`       | `n`                      | `next`         | Step over — one instruction; a called subroutine runs to its end. |
| `cpu.stepout`    | `so`                     | `stepOut`      | Run until the current frame returns.                      |
| `cpu.reset`      | —                        | `restart`      | Reset machine, clear breakpoints + call stack.            |
| `cpu.stack`      | `bt`, `where`            | `stackTrace`   | Show call stack (frame 0 = current PC).                    |

### Registers

| Command                                  | Aliases                  | DAP request          | What it does                                              |
|------------------------------------------|--------------------------|----------------------|-----------------------------------------------------------|
| `cpu.regs`                               | `regs`, `r`              | `scopes` + `variables` | Dump every register with value + type (e.g. `8-bit`).   |
| `cpu.pc`                                 | `pc`                     | `evaluate "PC"`      | Show the program counter only.                            |
| `cpu.reg <name>`                         | —                        | `evaluate <name>`    | Show one register by name (case-insensitive).             |
| `cpu.reg.set <name> <value>`             | `set`                    | `setVariable`        | Write a register. Value supports `0x`, `$`, `o`, `d`.     |

### Memory

| Command                                  | Aliases       | DAP request    | What it does                                              |
|------------------------------------------|---------------|----------------|-----------------------------------------------------------|
| `mem.read <addr> [--count=N]`            | —             | `readMemory`   | Read raw bytes — output is base64 + length.               |
| `mem.write [--physical] [--words] <addr> <hex>` | —      | `writeMemory`  | Write raw bytes. `<hex>` is `0AFF01`, `0A,FF,01` or `0A FF 01`. With `--words`: 16-bit words in the number base that is set. The options go before the values. |
| `mem.dump <addr> [--count=N] [--physical] [--words] [--as write]` | `m`, `dm` | `readMemory` | Hex + ASCII side-by-side. Best for human reading. `--words`: 16-bit words, eight a line, and the count is words. `--as write`: `mem.write` lines that put the memory back. |

The address is the one the program uses: on a processor with address translation it goes through the
page tables, and a page that is not there shows `FF`. `phys:` in front of the address (`mem.dump phys:0x5000`)
reads physical memory instead, and so does `--physical`. The x86 processors and the ND-100 can do that today; the others refuse it.
The address at the start of each `mem.dump` line counts as the processor does: on the ND-100 one address is a 16-bit word.

### Disassembly

| Command                                          | Aliases             | DAP request    | What it does                                              |
|--------------------------------------------------|---------------------|----------------|-----------------------------------------------------------|
| `cpu.disasm [--addr=X] [--count=N]`              | `d`, `u`, `disasm`  | `disassemble`  | Disassemble N (default 10) instructions starting at addr (default PC). |

### Breakpoints

| Command                       | Aliases       | DAP request                       | What it does                                              |
|-------------------------------|---------------|-----------------------------------|-----------------------------------------------------------|
| `break.set <addr> [CLEAR] [--processor=NAME] [--program=N] [--if=EXPR] [--hits=N]` | `b`, `bp` | `setInstructionBreakpoints` | Add an instruction breakpoint. With the word `CLEAR` it takes the one at that address away. `--if "A == 5"` stops only when that holds; `--hits 3` from the third arrival (`==3`, `>3`, `%3` also work). The address may say more, see below. |
| `break.clear [--addr=X] [--processor=NAME] [--program=N]`      | `bc`          | `setInstructionBreakpoints`       | Remove those at one address (`--addr`) or all breakpoints, those of an editor too. |
| `break.list`                  | `bl`          | `listInstructionBreakpoints`      | List currently-installed breakpoints (authoritative), with on or off, how often each was reached, and its condition. |
| `break.off <n>`, `break.on <n>` | -           | `setBreakpointEnabled`            | Switch one breakpoint off and on again by its number in the list. It keeps its number, count and switch when others are set or cleared. |

### Watchpoints (data breakpoints)

| Command                                   | Aliases       | DAP request                | What it does                                              |
|-------------------------------------------|---------------|----------------------------|-----------------------------------------------------------|
| `watch.set <addr> [--mode=read\|write\|readwrite] [--processor=NAME] [--program=N] [--if=EXPR] [--hits=N]` | `w`, `wp` | `setDataBreakpoints` | Add a watchpoint.  Default mode: `readwrite`. `--if "VALUE == 5"` and `--hits` as for `break.set`. `phys:` in front of the address: the address on the bus. |
| `watch.clear [--addr=X] [--processor=NAME] [--program=N]` | `wc`          | `setDataBreakpoints`       | Clear those at one address, or every watchpoint. |
| `watch.list`                              | `wl`          | `listDataBreakpoints`      | List currently-installed watchpoints.                    |
| `watch.off <n>`, `watch.on <n>`           | -             | `setBreakpointEnabled`     | Switch one watchpoint on memory or an I/O port off and on again by its number in the list. |
| `watch.reg.set <reg> [condition] [value]` | -             | `setDataBreakpoints`       | Stop when a CPU register changes, or comes to meet a condition: `watch.reg.set A`, `watch.reg.set A > 100`, `watch.reg.set A bitset 0x40`. On the ND-100 also when an instruction uses it: `read`, `write` (also of the value that is there), `readwrite`. |
| `watch.reg.list`                          | -             | `listDataBreakpoints`      | List the stops on registers. |
| `watch.reg.clear [reg] [--id=N]`          | -             | `setDataBreakpoints`       | Take away the stops on one register, one stop by its number, or all of them. Watchpoints on memory stay. |

### Physical addresses, processors and programs

`break.set` and `watch.set` take `[processor/][space:]address[@level]`, with `--processor` and `--program` beside it:

| Typed | Stops when |
|-------|------------|
| `break.set phys:0x5000` | the instruction at physical address 5000 runs, whatever virtual address the program uses |
| `break.set 0x2000 --program=3` or `--program=context:3` | the program in context 3 comes to its address 2000 |
| `break.set z80/0x1300` or `break.set 0x1300 --processor=z80` | the Z80 of a C128 comes to 1300 |
| `watch.set 0x2000@5 --mode=write` | program level 5 of an ND-100 writes its address 2000 |
| `watch.set VIC-II/phys:0x0400` | the video chip of a C64 reads the byte; without the name only the processor counts, `any/` is everybody |

`cpu.list` shows the processors and `cpu.info` the program that runs now. The lists have a column "Bound to". What a
machine cannot do is refused with the reason. `break.clear --addr=...` and `watch.clear --addr=...` take the same
and remove the ones that fit every part typed. A debugger client writes the program behind the address, `0x2000#3`; on a
command line `#` starts a comment, so there it is `--program=3`. All parts are described in [DAP.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/docs/DAP.md), section 11.

### Inspection

| Command            | Aliases               | DAP request      | What it does                                              |
|--------------------|-----------------------|------------------|-----------------------------------------------------------|
| `eval <expr>`      | `?`, `print`          | `evaluate`       | Evaluate a register name or numeric literal.             |
| `modules`          | —                     | `modules`        | List hardware modules / devices attached to the machine. |
| `sources`          | —                     | `loadedSources`  | List loaded source files (when symbols are present).     |

### CPU execution tracing (RetroCore extension)

| Command                          | DAP request          | What it does                                              |
|----------------------------------|----------------------|-----------------------------------------------------------|
| `trace.on [N] [--ring=N]`        | `setCpuTracing`      | Enable trace + allocate ring buffer (default 1024 entries). The size may be a plain word, ten-based without a mark: `trace on 4096`. |
| `trace.off`                      | `setCpuTracing`      | Disable trace.                                            |
| `trace.file [name\|off] [append]` | `setCpuTraceFile`    | Write every trace line to a file while tracing is on. `append` adds to the end; without it the file is emptied first. `trace.file off` closes it; no word tells whether one is open. |
| `trace [N] [--count=N]`          | `getCpuTraceRing`    | Dump the most-recent N (default: all retained) trace lines. The number may be a plain word: `trace d20`. |

### DAP transport (in `dap.*` module)

| Command                              | What it does                                              |
|--------------------------------------|-----------------------------------------------------------|
| `dap.start [N] [--port=N]`           | Start a TCP listener (default port `4711`). The port may be a plain word, and `dapstart` is the same command: `DapStart 5566`. |
| `dap.stop`                           | Tear down every transport. Also `dapstop`.                |
| `dap.status`                         | Show attach state + listener port.                        |
| `dap.monitor [on\|off]`              | Show the server's traffic line by line as it happens, and the first register group when the CPU stops. No word switches over. Also `dapmonitor`. |
| `dap.history [--count=N] [--filter=TEXT]` | List the server's last requests, answers and events. Also `daplist`. |
| `dap.stats`                          | Show the TCP port, the client connections with their counts, and the last 20 messages. Also `dapstat`. |

### Host-local commands (do NOT touch DAP)

| Command                                 | What it does                                              |
|-----------------------------------------|-----------------------------------------------------------|
| `radix [hex \| dec \| oct \| cmbhex]`   | Set the global number-display radix.                      |
| `hex` / `dec` / `oct`                   | Shorthand for `radix <value>`.                            |
| `log.on [--level=N]`                    | Route the diagnostic logger to the console.               |
| `log.off`                               | Silence the diagnostic logger.                            |
| `log.level <N>`                         | Set the log level only.                                   |
| `log.dest <console \| trace \| disabled>` | Route logs to a specific destination.                  |

### CLI-framework introspection

| Command          | Aliases                | What it does                                              |
|------------------|------------------------|-----------------------------------------------------------|
| `diag.modules`   | `debug.modules`        | List every command module the dispatcher has registered. |
| `diag.commands`  | `debug.commands`       | List every active command path.                           |

---

## 2. How-to scenarios

### 2.1 Step into a ROM at boot

```text
machine.create dragon32        # attach paused — auto-tick OFF
cpu.regs                       # see the reset PC + initial register state
cpu.disasm --count=10          # 10 instructions at PC
cpu.step                       # step one instruction
cpu.regs                       # confirm the register changes
cpu.disasm --count=5           # next 5 instructions
machine.run                    # resume the auto-tick when you're done poking
```

### 2.2 Set a breakpoint, run to it, examine state

```text
machine.start dragon32
cpu.pause                      # stop wherever the CPU happens to be
break.set $A027                # break when PC == $A027
cpu.continue                   # auto-tick resumes; CPU stops at the bp
cpu.regs                       # registers at the breakpoint
mem.dump $0400 --count=128     # examine screen RAM
break.clear --addr=$A027       # tidy up
cpu.continue
```

The `$` prefix is the Commodore-style hex prefix; `0xA027` works equally
well, and so does `o24047` (octal) or `d40999` (decimal-forced).

### 2.3 Watch a memory location for any access

```text
watch.set $0400 --mode=write   # break when anything writes to screen RAM[0]
cpu.continue                   # CPU stops the moment a write hits $0400
cpu.stack                      # see who did the write
cpu.disasm --count=1           # the writing instruction itself
```

> Watchpoints are listed by `watch.list` (aliased `wl`).

### 2.4 Read and write registers

```text
cpu.reg PC                     # show one register
cpu.reg.set PC 0xC000          # jump the CPU to $C000 (cold)
cpu.continue
```

`cpu.reg.set` works for any register the concrete CPU exposes — A, X,
Y, S, U, DP, CC on Dragon32 (MC6809E); A, B, C, D, E, H, L on Z80; etc.

### 2.5 Trace ring — answer "what did the CPU just do?"

```text
trace.on --ring=2048
machine.run
# ... it crashes / hangs / behaves wrong ...
cpu.pause
trace --count=64               # last 64 instructions before the freeze
trace.off                      # stop collecting
```

The trace ring is a circular buffer in `CpuBase`; `trace.on` allocates
it, `trace.off` releases. `trace --count=N` dumps the most recent N
entries (default: all retained).

### 2.6 Recovering after a crash / hang

```text
cpu.pause                      # stop everything
cpu.regs                       # what state were we in?
cpu.stack                      # call chain
cpu.disasm --count=4           # the stuck instruction + a few after
trace --count=32               # the last 32 instructions before the hang
mem.dump <stack-pointer> --count=64   # peek at the stack
cpu.reset                      # nuclear option: full reset
```

### 2.7 Change number display per machine

Different ecosystems have different conventions. Switch the global
display once and every numeric output reflects it:

```text
radix cmbhex      # Commodore-style $FFFF
radix oct         # PDP / Norsk Data 0177777
radix hex         # everyone else
radix             # show current
```

A number typed with no prefix is read in the same radix. The prefixes
(`0x`, `$`, leading-`0` for octal, `o`, `d`) work whatever the radix is.

---

## 3. External DAP debuggers — connection options

`DapDebugSession` supports four wire transports. Pick whichever suits
your environment. None of them affect the CLI — both can drive the
same session simultaneously.

### 3.1 TCP (most common — VS Code, IntelliJ, web UIs)

Inside the running emulator (CLI):

```text
dap.start --port=4711          # default port; pass 0 for OS-assigned
dap.status                     # confirm "listening: yes  tcp-port: 4711"
```

For VS Code, with a plugin and a `launch.json`, see
[Debugging with Visual Studio Code](Debugging_With_VS_Code.md). In the snippets below, `"type"` is the type name of the
debugger plugin you have installed in VS Code.

### 3.2 Unix domain socket (Linux / macOS, lower latency than TCP)

The CLI command exposes only TCP today; Unix sockets are reachable via
the underlying API. From a host program embedding `DapDebugSession`:

```csharp
session.StartUnixSocket("/tmp/retrocore-dap.sock");
```

VS Code:

```jsonc
{
  "name": "Attach to RetroCore (UDS)",
  "type": "debug-adapter",
  "request": "attach",
  "debugServer": "/tmp/retrocore-dap.sock"
}
```

### 3.3 Named pipe (Windows, lower latency than TCP)

Embedding host:

```csharp
session.StartNamedPipe("retrocore-dap");
```

VS Code:

```jsonc
{
  "name": "Attach to RetroCore (named pipe)",
  "type": "debug-adapter",
  "request": "attach",
  "debugServer": "\\\\.\\pipe\\retrocore-dap"
}
```

### 3.4 Stdio (adapter mode — VS Code launches the emulator)

Run the emulator with a stdio adapter so VS Code spawns it as a child
process. Embedding host:

```csharp
session.StartStdio();             // reads stdin, writes stdout
```

VS Code:

```jsonc
{
  "name": "Launch RetroCore (stdio)",
  "type": "debug-adapter",
  "request": "launch",
  "program": "C:\\Path\\To\\retrocore-cli.exe",
  "args": ["--dap-stdio"]            // your launcher's flag
}
```

### 3.5 In-process (the CLI's own usage)

retrocore-cli (and any future Avalonia host) registers the
`DapDebugSession` instance through `IDapRequestSink` in its DI
container. Both `DebugCommandModule` and `DapCommandModule` resolve
the SAME instance, so a CLI command and a TCP debugger see the same
breakpoints, the same paused CPU, the same memory.

```csharp
DapDebugSession dapSession = new DapDebugSession();
CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
{
    // ... other options ...
    ExtraServices = new object[] { dapSession },
});
```

`RunnerServiceCollection.AddByRuntimeType` registers the instance
under both its concrete type AND every non-system interface it
implements, so a single `ExtraServices` entry makes it resolvable as
both `DapDebugSession` and `IDapRequestSink`.

---

## 4. Numeric input formats

Every address / value argument runs through `NumberText.TryParseTyped`,
which understands these prefixes:

| Prefix      | Base    | Example     | Notes                                     |
|-------------|---------|-------------|-------------------------------------------|
| `0x` / `0X` | hex     | `0xC000`    | Standard.                                  |
| `$`         | hex     | `$C000`     | Commodore convention.                     |
| `0`         | octal   | `0177777`   | A leading zero, on every machine.         |
| `o`         | octal   | `o177777`   | Explicit.                                 |
| `d`         | decimal | `d49152`    | Force decimal even when radix is hex.     |
| `B` at the end | octal | `1234B`   | Not when radix is hex: B is a digit there. |
| (none)      | radix   | `49152`     | Whatever the current `radix` is set to.   |

Counts and sizes (the `--count=N`, `--ring=N` options) parse strictly
as decimal regardless of `radix`, so `--count=1024` always means
exactly 1024.

---

## 5. Aliases — legacy single-letter compatibility

Most aliases come from the legacy `Emulated.Debugger` CLI. They live
on the new commands so old muscle memory still works:

| Legacy | New                | Example                        |
|--------|--------------------|--------------------------------|
| `R`    | `cpu.regs`         | `r` shows registers             |
| `D`    | `cpu.disasm`       | `d --count=20`                  |
| `M`    | `mem.dump`         | `m $C000`                       |
| `B`    | `break.set`        | `b $A027`                       |
| `BC`   | `break.clear`      | `bc`                            |
| `BL`   | `break.list`       | `bl`                            |
| `W`    | `watch.set`        | `w $0400 --mode=write`          |
| `WC`   | `watch.clear`      | `wc`                            |
| `WL`   | `watch.list`       | `wl`                            |
| `S`    | `cpu.step`         | `s` step in                     |
| `N`    | `cpu.next`         | `n` step over                   |
| `SO`   | `cpu.stepout`      | `so`                            |
| `C`    | `cpu.continue`     | `c` go                          |
| `G`    | `cpu.continue`     | `g` go (same as c)              |
| `P`    | `cpu.pause`        | `p`                             |
| `PC`   | `cpu.pc`           | `pc`                            |
| `BT`   | `cpu.stack`        | `bt`                            |
| `?`    | `eval`             | `? PC + 4`                      |
| `SET`  | `cpu.reg.set`      | `set A 0xFF`                    |

---

## 6. Where to look when something doesn't work

| Symptom                                                                    | Likely cause                                                                                        |
|----------------------------------------------------------------------------|-----------------------------------------------------------------------------------------------------|
| "DAP X failed: No machine attached"                                       | You ran a command without `machine.start <id>` first.                                              |
| Address shows `0x4-bit` etc.                                               | Old version — pull latest; the bit-width fix lives at `DapDebugSession.HandleVariables`.            |
| `break.set` accepted but the breakpoint never fires                        | The DAP server's `ShouldBreak` runs on every fetch; verify `cpu.continue` was issued.               |
| Watchpoint set but never trips                                             | `watch.list` shows the address and whether it waits for reads, writes or both.                      |
| `cpu.disasm` shows `.db 0xNN` byte records                                 | The bytes are not an instruction of that processor, or the machine has no disassembler.             |
| `--count=1024` interpreted as `0x1024`                                     | Old version. Counts force decimal in current code.                                                  |
| `dap.start` fails with port-in-use                                         | Another listener already bound. `dap.stop` first, or pass `--port=0` for OS-assigned.               |

---

## 7. Files that own this surface

| File                                                                                                         | Owns                                                  |
|--------------------------------------------------------------------------------------------------------------|-------------------------------------------------------|
| `src/Commands/RetroCore.Commands.BuiltIn/src/Modules/DebugCommandModule.cs`                                | All `cpu.*` / `mem.*` / `break.*` / `watch.*` / `trace.*` / `radix` / `log.*` commands. |
| `src/Debugger/RetroCore.Debugger.Dap.Cli/src/DapCommandModule.cs`                                   | `dap.start` / `dap.stop` / `dap.status`.              |
| `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`                                 | DAP request dispatch, transport listeners, attach/detach. |
| `src/Debugger/RetroCore.Debugger.Dap.Protocol/src/`                                                 | Wire DTOs (Requests/Responses/Types/Constants).       |
| `src/Core/RetroCore.Common/src/Numeric.cs`                                                      | Numeric parser + formatter (the radix engine).        |
| `src/Core/RetroCore.CPU.Base/src/CpuBase.cs`                                                    | Trace ring, `TracingEnabled`, `GetTraceRingSnapshot`. |
