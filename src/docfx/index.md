---
_layout: landing
---

# RetroCore

RetroCore emulates retro computers: their processors, chips, buses, disks and screens, put
together as whole machines you can start, use and look inside. Use and play with the machines and the software
made for them, build your own code, load it into a machine and debug it, or let an AI assistant help through MCP.
It comes as a program with windows, as a light command-line program that also runs in Docker, and as a set of .NET
packages (one per processor, chip, device and machine) for building emulators of your own.

The source code is on GitHub: <https://github.com/RetroCoreLabs/RetroCore>.

## Start here

 - **[Get started](get-started.md)**: get the program, pick a machine, add its ROM files.
 - **[A tour of RetroCore](../docs/Tour.md)**: what is in the menus and windows, and what it is good for.
 - **[Build the program](get-started.md#get-the-program)**: one command makes it as one file. There is no ready-made
   program to download at the moment.
 - **[Debugging with Visual Studio Code](../docs/Debugging_With_VS_Code.md)**: load your program into a machine and
   step through it.
 - **[Controlling RetroCore through MCP](../docs/MCP.md)**: what an AI assistant can do, and how to connect one.
 - **[Packages and guides](packages/index.md)**: the README of every package.
 - **[API reference](api/index.md)**: every public type and member, from the comments in the code.

## ROM files are not included

RetroCore does not come with the ROM software of the computers it emulates. You supply those
files yourself; [Adding ROM files](../docs/Adding_ROM_Files.md) says where they go.
