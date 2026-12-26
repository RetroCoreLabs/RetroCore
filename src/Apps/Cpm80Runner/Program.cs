//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Interactive console runner for CP/M 2.2 .COM programs against CPM80Machine.
// Wires Console.ReadKey for input + Console.Write for output + Console.KeyAvailable
// for non-blocking input status so polling-style waits don't spin the host at 100%.
//
// Usage:
//   cpm80run <directory> <COM-file>
//
// Example:
//   cpm80run .\zork ZORK1.COM

using System;
using System.IO;
using System.Threading;
using RetroCore.Machines.Base;
using RetroCore.Machines.CPM80;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: cpm80run <directory> <COM-file>");
    Console.Error.WriteLine("Example: cpm80run .\\zork ZORK1.COM");
    return 1;
}

string dir = Path.GetFullPath(args[0]);
string com = args[1];
string comPath = Path.Combine(dir, com);

if (!Directory.Exists(dir))
{
    Console.Error.WriteLine($"Directory not found: {dir}");
    return 2;
}
if (!File.Exists(comPath))
{
    Console.Error.WriteLine($"Binary not found: {comPath}");
    return 3;
}

byte[] comImage = File.ReadAllBytes(comPath);

CPM80Machine machine = new CPM80Machine();
machine.Reset();
machine.FileSystem = new HostDirectoryCpmFileSystem(dir);

// ── Console wiring ──────────────────────────────────────────────────────
// Port-based: subscribe to PrimaryConsole.OnByteOutput for stdout, push
// stdin bytes via TryWriteByte from a background thread. The machine's
// BDOS Function 1 / 10 spin-yield in EnableBlockingConsoleInput mode
// until the ring has a byte. Drop 0x1A on output (CP/M end-of-text pad).

machine.EnableBlockingConsoleInput();
machine.PrimaryConsole.OnByteOutput += b =>
{
    if (b == 0x1A) return;
    Console.Write((char)b);
};

System.Threading.CancellationTokenSource stdinCts = new System.Threading.CancellationTokenSource();
Thread stdinPump = new Thread(() =>
{
    while (!stdinCts.IsCancellationRequested)
    {
        if (!Console.KeyAvailable)
        {
            Thread.Sleep(10);
            continue;
        }
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        byte b = key.Key switch
        {
            ConsoleKey.Enter => (byte)0x0D,
            ConsoleKey.Backspace => (byte)0x08,
            ConsoleKey.Escape => (byte)0x1B,
            ConsoleKey.Tab => (byte)0x09,
            _ => (byte)key.KeyChar,
        };
        machine.PrimaryConsole.TryWriteByte(b);
    }
})
{ IsBackground = true, Name = "Cpm80Runner stdin" };
stdinPump.Start();

Console.WriteLine($"[cpm80run] Drive A: = {dir}");
Console.WriteLine($"[cpm80run] Running {com} ({comImage.Length} bytes) ...");
Console.WriteLine();

machine.LoadCom(comImage);

// Run in smallish chunks so Ctrl-C can interrupt promptly and so no single
// Run call needs an int.MaxValue-sized budget. A full Zork session retires
// tens to hundreds of millions of instructions — loop until the program
// terminates or the user hits Ctrl-C.
const int ChunkSize = 500_000;
long totalRetired = 0;
bool userQuit = false;
Console.CancelKeyPress += (sender, e) =>
{
    e.Cancel = true;
    userQuit = true;
    machine.Stop();
};

while (!machine.Terminated && !userQuit)
{
    long retired = machine.Run(ChunkSize);
    totalRetired += retired;
    if (machine.RunState == MachineRunState.Halted) break;
}

Console.WriteLine();
Console.WriteLine($"[cpm80run] Program {(machine.Terminated ? "terminated" : "interrupted")} after {totalRetired:N0} instructions.");
machine.ShutdownConsole();
stdinCts.Cancel();
return 0;
