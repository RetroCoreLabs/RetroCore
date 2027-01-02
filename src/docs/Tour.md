# A tour of RetroCore

What is in the menus, and what it is good for.

## Look inside

| Menu | What you see |
|---|---|
| **View > Debugger** | The program in the processor: disassembly or your own source, registers, memory, breakpoints, watches, the call stack and the last instructions |
| **View > Chip Inspector…** | The chips of the machine, and the registers of the one you choose, by name: what each holds at this moment, which of them change, what the bits mean, and a button to change a value |
| **View > Memory Map…** | How the address space is laid out: RAM, ROM, chips and I/O ports, and which banks are switched in now |
| **View > Bus Activity…** | What goes over the buses of the machine, a page for each: IEC, SCSI, ATA, ISA, Econet and the memory. It draws the bus with what hangs on it and tells each piece of work in plain words, for example "Disk 3: read 64 blocks from block 0", with its steps, its bytes and why it went wrong. One more page puts all buses in one order. The story and the records each have a filter row that says what is shown and what is hidden: **Add** offers every word as "show only" or "hide", a right-click on a line offers the same for what that line holds, and **Saved** keeps filters under a name. The page of the memory lists its records under the picture, with the same row. [Filtering the bus monitor](Bus_Filter.md) shows it with pictures |
| **View > IEC Bus…** | The same window with the page of the Commodore serial bus: each LOAD, SAVE and directory as one line, with its steps, the signal lines and the bytes. "File not found" is there in words |
| **View > MMU Inspector…** | On machines with a memory management unit, such as the SPARCstations, RISC-V and the Color Computer 3: which address leads where |
| **View > Serial Byte Trace…** | The bytes in and out of each serial port, in hex and as text |
| **View > Log Messages…** | What the chips and controllers themselves have to say |

The Chip Inspector on three machines: a Commodore 64, a Dragon 32 and a PC/AT.

![The Chip Inspector: a timer of the Commodore 64's CIA counts, a control register is opened into its bits, then the MC6821 of a Dragon 32 and the VGA card of a PC/AT](images/readme/chips.gif)

The Bus Activity window: a `LOAD` that fails and one that works on a Commodore 64, then a SPARCstation 5 that starts SunOS from its disk.

![The Bus Activity window: a LOAD on a Commodore 64 that fails because the file is not there, one that works with its bytes, the signal lines of a directory, and a SPARCstation 5 that reads its SCSI disk](images/readme/bus.gif)

The commands do the same. `chip.list` and `chip.read` are the Chip Inspector, `mmu.map` the MMU Inspector, and `bus.trace`, `bus.stop`
and `bus.save` record a bus, stop the machine at an event on it, and write the recording to a file.

## Build and debug your own program

Load a program straight into the machine and stop at a breakpoint. With Visual Studio Code you do it from the source: F5 builds a program for the
Commodore 64, starts it and stops at your line. [Debugging with Visual Studio Code](Debugging_With_VS_Code.md) shows how, and
[Debugger commands](Debug_Commands_Guide.md) lists what the console can do.

RetroCore has its own debugger window too, on every machine: breakpoints with conditions, steps, registers, memory, the call stack,
watches and the last instructions that ran. [The debugger window](Debugger_Window.md) describes it.

![The built-in debugger on a small Commodore 64 program: a breakpoint, steps with registers and memory changing, the call stack, watches, the last instructions, and a breakpoint with a condition](images/readme/debugger.gif)

![Visual Studio Code: a 6502 program is built, started in a Commodore 64 and debugged on its own source lines](images/readme/vscode.gif)

An AI assistant can do it too, through [MCP](MCP.md).

## Set up the machine

- **Machine > Configure…** has the options of the machine: memory, cards, processor, whatever that model could have.
- **Machine > Storage / Disks…** puts disks, tapes and CDs in the drives.
- **Machine > Speed** and the speed in the bottom row set how fast the machine runs, from slower than the real one to as fast as your PC can.
- Printers, game pads, serial ports, cartridges and networks have windows of their own, on the machines that have them.

A setup of a machine can be saved under a name, so one PC can be a DOS PC today and a Windows 95 PC tomorrow. **File > Export Setup…** writes
a setup to a file. **File > Export Machine (Backup)…** packs the whole machine into one.

## Make it yours

- **Nine themes**, in **File > Settings**: Dark, Light, Retro Green, Amber CRT, Nord, Synthwave '84, Solarized Dark, High Contrast and Retro Dark.
- **The side panel** open, narrow or hidden, and **full screen** with F11.
- **On-screen keyboards** drawn like the real ones: **View > Keyboard > Virtual Keyboard**.

![On-screen keyboards of ten machines](images/readme/keyboards.gif)

- **Scripts.** **File > Edit Startup Script…** holds commands that run each time the machine starts: turn on a trace, load a program, set the speed.
