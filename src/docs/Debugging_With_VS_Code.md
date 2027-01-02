# Debugging with Visual Studio Code

RetroCore has a debugger server inside that speaks DAP (Debug Adapter Protocol), the protocol Visual Studio Code uses for all its
debuggers. The editor can send your program into the emulated machine, set breakpoints, step, and show registers, memory and the call
stack. The machine does not know it is being debugged.

You do not need an editor to debug: RetroCore's own debugger is under **View > Debugger**, and its commands are in
[Debugger commands](Debug_Commands_Guide.md). Both work on the same debugger, so you can use them side by side.

## Turn the debugger server on

| Program | How |
|---|---|
| `RetroCore.exe` | It is on when the program starts, on port **4712**. Port and switch: **File > Settings**, tab **DAP** |
| `retrocore-cli` | Start it with `--dap`, or `--dap=4712` for a port of your choice |
| Either, while it runs | `dap.start 4712` in the console, and `dap.status` to look. Without a number `dap.start` uses 4711 |

With `--machine` and `--dap` together the machine waits before its first instruction until a debugger lets it go. The server listens on
your own computer only.

## Which plugin

| You want to | Plugin |
|---|---|
| Write for the Commodore 64, in 6502 assembly or C | [RetroCore for Visual Studio Code](https://github.com/RetroCoreLabs/vscode-retrocore) |
| Look inside any running machine, without source | [RetroCore for Visual Studio Code](https://github.com/RetroCoreLabs/vscode-retrocore) |
| Write for the Norsk Data ND-100 | [ND Development](https://github.com/RetroCoreLabs/vscode-nd-dev) |

## The Commodore 64, from source

The plugin [RetroCore for Visual Studio Code](https://github.com/RetroCoreLabs/vscode-retrocore) builds with
[cc65](https://cc65.github.io), a free assembler and C compiler for the 6502.

1. Install cc65 and the plugin, as [Get started](https://retrocorelabs.github.io/vscode-retrocore/src/docs/get-started/) shows.
2. Start the Commodore 64 in RetroCore.
3. Open your `.s` or `.c` file, click beside a line to set a breakpoint, and press F5.

The program is built, put into the memory of the C64 and started with `RUN`. It stops at your line, with your own comments around it. F10
goes to the next line, F11 into a routine. When another program still runs, the C64 is switched off and on first.

RetroCore finds the source lines in the file `cl65` writes with `-g -Wl --dbgfile,NAME.dbg`. It has to lie beside `NAME.prg`. A program
that is dropped on the window, or loaded with `machine.load`, gets its names and lines the same way.

## Join a machine that runs

With `"type": "retrocore"`, `"request": "attach"` and `"stopOnEntry": true` in `launch.json`, F5 pauses the machine and opens the
disassembly where it stands. This works on every machine and needs no source.

## The Norsk Data ND-100

[ND Development](https://github.com/RetroCoreLabs/vscode-nd-dev) gives the editor:

- syntax highlighting and code completion;
- help for each instruction when you point at it, with its machine code and the flags it changes;
- compiling, assembling and linking from the editor, with errors in the Problems list;
- debugging with F5.

To install it, clone that repository, build the `.vsix` file as its README says, and choose **Extensions > ... > Install from VSIX** in
Visual Studio Code. The README also lists the ND-100 compiler, assembler and linker it uses.

### Debug an ND-100 program

1. Start the ND-100 in RetroCore (`nd100`).
2. Build the program. Compile C with `-g`; the linker `nd100-ld` with `-m` then writes a file that ends in `.srcmap`. Keep it beside the
   program, with the same name.
3. Put this in `.vscode/launch.json`. The plugin normally starts another emulator; `autoLaunch: false` with RetroCore's port makes it
   use RetroCore:

   ```json
   {
     "version": "0.2.0",
     "configurations": [
       {
         "name": "Debug in RetroCore",
         "type": "ND-100 Assembly",
         "request": "launch",
         "program": "${fileDirname}/${fileBasenameNoExtension}.out",
         "sourceFile": "${file}",
         "autoLaunch": false,
         "stopOnEntry": true,
         "port": 4712
       }
     ]
   }
   ```

4. Open the source file, click beside a line to set a breakpoint, and press F5.

The program is loaded straight into the machine's memory; no disk is involved. The call stack shows the names of the C functions with
their file and line.

## What works on which machine

| | ND-100, ND-500 | All other machines |
|---|---|---|
| Load a program with `launch` | Yes | Yes |
| Breakpoints on an address, with conditions and hit counts | Yes | Yes |
| Stop when memory, a register or an I/O port is used | Yes | Yes |
| Step, registers, memory, disassembly, call stack | Yes | Yes |
| Breakpoints and steps by line of the source | Yes, with the linker's line file | 6502 programs built with cc65 |

- One step is one line where the source is known, and one machine instruction elsewhere.
- C variables are not listed by name. Read them from the registers and memory.
- Running backwards is not possible. The processor trace shows the last instructions instead.
- On the ND-500 the line file comes from `ndlink -m NAME.map`; keep it beside `NAME.DOM`.

## Other editors and programs

Any program that speaks DAP over TCP can connect to the port. Without one, use RetroCore's [debugger window](Debugger_Window.md), its commands or
[MCP](MCP.md).

What `launch` understands:

| Setting | Meaning |
|---|---|
| `program` | The file to load. Motorola S-record and Intel HEX go into every machine, besides the machine's own kinds |
| `stopOnEntry` | `true` stands still at the first instruction. On a C64 the program is started first, and its first instruction is the one the `SYS` in its first BASIC line names; a program without `SYS` is loaded, not started, and waits for `RUN` |
| `textStart` | A hexadecimal address: the file is plain bytes, goes there, and starts there |

Start the machine before you connect. `launch` is refused with "This machine cannot load a program file" when there is none.

## Machines with more than one processor

The port is for the main processor. Others get a port of their own, for example the Z80 of the Commodore 128:

```
retrocore-cli --machine c128 --dap=4712 --dap-cpu z80=4713
```

`cpu.list` shows the processors, and `cpu.switch z80` points RetroCore's own commands at one.
