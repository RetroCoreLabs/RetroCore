// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;
using RetroCore.Chips.NationalSemi;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// The disassembly window over a chip's registers changes nothing in the chip.
/// </summary>
/// <remarks>
/// No machine in the repository has a PowerPC, so the chip is a UART on a bus of its own.
/// </remarks>
[TestFixture]
public sealed class DisassemblyPeekTests
{
    /// <summary>
    /// A read of the UART's receive register takes the byte out of the chip; a listing over it does not. The listing
    /// still shows the registers in the PowerPC's byte order.
    /// </summary>
    [Test]
    public void ADisassemblyOverAUart_LeavesTheReceivedByte()
    {
        const uint start = 0x8000_0000, lineStatus = start + 5;
        const byte received = 0x55, dataReady = 0x01;
        SystemBus.SystemBus bus = new SystemBus.SystemBus();
        Ns16550 uart = new Ns16550(start, 8);
        bus.AttachMemoryDevice(uart);
        PowerPCCpu cpu = new PowerPCCpu(bus);
        uart.Receive(received);
        uint word = 0;
        for (uint i = 0; i < 4; i++)
        {
            word = (word << 8) | uart.PeekByte(start + i);
        }

        string text = cpu.DebuggerDisassembler!.DisassembleSingleInstruction(start);
        DisassemblyWindow.Build(cpu, start, 0, 2, 0);

        Assert.That(text, Is.EqualTo(PowerPCDisassembler.DisassembleInstruction(word, start)));
        Assert.That(uart.PeekByte(lineStatus) & dataReady, Is.EqualTo(dataReady), "a byte is still waiting");
        Assert.That(bus.ReadMemory(start), Is.EqualTo(received), "the program's read");
        Assert.That(uart.PeekByte(lineStatus) & dataReady, Is.Zero, "the program's read takes it");
    }
}
