//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The disassembly window over the registers of the virt machine's chips changes nothing in them.
/// </summary>
[TestFixture]
public sealed class RiscVDebuggerLookTests
{
    /// <summary>
    /// A read of the UART's receive register takes the byte out of the chip; a listing over it does not.
    /// </summary>
    [Test]
    public void ADisassemblyOverTheUart_LeavesTheReceivedByte()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        const byte received = 0x55, dataReady = 0x01;
        const uint lineStatus = RiscVVirt.UartBase + 5;
        machine.Uart.Receive(received);

        DisassemblyWindow.Build(machine.RiscVCpu, RiscVVirt.UartBase, 0, 2, 0);

        Assert.That(machine.Uart.PeekByte(lineStatus) & dataReady, Is.EqualTo(dataReady), "a byte is still waiting");
        Assert.That(machine.Bus.ReadMemory(RiscVVirt.UartBase), Is.EqualTo(received), "the program's read");
        Assert.That(machine.Uart.PeekByte(lineStatus) & dataReady, Is.Zero, "the program's read takes it");
    }

    /// <summary>
    /// A page table address in satp that points at a chip by mistake: the walk done for a look does not read the
    /// chip for real either.
    /// </summary>
    [Test]
    public void ALookThroughAPageTableAtTheUart_LeavesTheReceivedByte()
    {
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        const byte received = 0x55, dataReady = 0x01;
        const uint lineStatus = RiscVVirt.UartBase + 5;
        const ulong sv39 = 8ul << 60;
        machine.RiscVCpu.State.Csrs.Write(CSRFile.SATP, sv39 | (RiscVVirt.UartBase >> 12));
        Assert.That(machine.RiscVCpu.State.Csrs.PagingMode, Is.Not.Zero, "paging is on");
        machine.RiscVCpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        machine.Uart.Receive(received);

        machine.RiscVCpu.ReadByteForDebugger(0);
        DisassemblyWindow.Build(machine.RiscVCpu, 0, 0, 2, 0);

        Assert.That(machine.Uart.PeekByte(lineStatus) & dataReady, Is.EqualTo(dataReady), "a byte is still waiting");
    }
}
