# The debugger window

RetroCore's own debugger. Open it with **View > Debugger** while a machine runs. It works on every machine, and it is the
same debugger the [commands](Debug_Commands_Guide.md) and [Visual Studio Code](Debugging_With_VS_Code.md) use: a breakpoint
set in one is in all of them.

## Which machine

The window starts on the machine that runs in the program. The **File** menu changes that.

| Entry | What it does |
|---|---|
| Connect | Looks at a machine in another program, over the network, a named pipe or a Unix socket. With a program file it starts that program there. |
| Attach to Running Machine | Goes back to the machine in this program |
| Launch | Loads a program file into the machine and starts it, or only loads it and stands still |
| Disconnect | Leaves the machine. It runs on. |

An entry that cannot be used now is grey, and its tip says why.

## Stops

The status bar says why the machine stands still: which breakpoint and its condition, which address was read or written and
with what value, which register changed, a step, a pause or a fault.

A star marks each register and each watch that differs from the stop before. The marks stay until the next stop
or step. While the machine runs nothing is marked.

## Breakpoints

| List | Stops when |
|---|---|
| Instruction | The processor comes to an address. A double-click in the disassembly sets one too. |
| Source | It comes to a line of a source file, where the symbols know the lines |
| Watchpoints | An address is read or written, or a register changes or gets a value |

Each can have:

- a **condition**, for example `A == 0x10 && [0x400] != 0`;
- a **count**: `3` stops the third time, `>= 3` from then on;
- a **text to write**, for example `A is {A}`. It is written in the Console panel and the machine does not stop.

The box in front switches one off and keeps it in the list. A stop on a register cannot be switched off, only removed. An
address is hexadecimal.

## Panels

**View** brings a panel to the front, also one that was closed.

| Panel | What it shows |
|---|---|
| Source | The source file of the current instruction, where the symbols name one |
| Disassembly | The code around the current instruction |
| Memory | A dump from any address, with a search |
| Symbols | The names known for the machine. `symbol.add` and `symbol.load` give it some. |
| Location | Where the machine stands |
| Modules | The programs and ROMs the debugger names. RetroCore's own names none; some other debuggers do. |
| Variables | The registers |
| Watch | The registers, memory (`*0x400`) and sums you add |
| Debug Status | The connection, the state and what the debugger can do |
| Stack | The calls that led here |
| Threads | The processors of the machine |
| CPU Trace | The last instructions that ran. **Enable** turns it on; the machine is slower while it is. |
| Console | What happened, and a line to work out an expression |
| DAP Log | The messages of the debugger |
| Terminal I/O | What the machine writes on its serial console, and a line to type there. A machine without one says so. |

## Keys

| Key | |
|---|---|
| F5 | Continue |
| F6 | Break |
| F10 | Step over |
| F11 | Step in |
| Shift+F11 | Step out |
| F9 | Step back, where the debugger can; RetroCore's own cannot |

## By command

Everything the window does is also a command, `ui.debugger.*`. `help ui.debugger` lists them, and `ui.state` tells what the
window shows.
