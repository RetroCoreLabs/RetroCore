//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Chips.RiscV;
using RetroCore.Hosting.Drop;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// An ELF file dropped on a host window: every host classifies the drop with
/// <see cref="DropClassifier"/> and loads a program through the machine's program loader.
/// </summary>
/// <remarks>
/// Before the RISC-V machines declared their program files, a dropped ELF was refused with
/// "This machine doesn't accept .elf files", in the browser host and the desktop app alike;
/// only the command line could load one (then <c>kb.load</c>; now <c>machine.load</c>).
/// </remarks>
[TestFixture]
public class RiscVProgramDropTests
{
    [Test]
    public void ADroppedElf_IsAProgram_AndRunsToItsPowerOff()
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", "00-registers", "registers-rv32.elf");
        RiscV32BareMachine machine = new RiscV32BareMachine();

        DropAction action = DropClassifier.Classify(machine, path);
        Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program), action.Message);

        // The host calls the loader through the interface, as DropRouter does.
        Assert.That(((IProgramLoadable)machine).LoadProgramFile(path, true), Is.True);
        Assert.That(machine.EntryPoint, Is.EqualTo(0x8000_0000ul), "the ELF's entry");
        machine.Run(10_000);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
        Assert.That((uint)machine.RiscVCpu.State.X12, Is.EqualTo(2u), "a2 from the lab program");
    }

    [Test]
    public void BytesThatAreNotAnElf_AreRefused()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(machine.LoadProgram(new byte[] { 1, 2, 3, 4 }, true), Is.False);
    }
}
