//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// CMPXCHG writes its destination whether or not the compare succeeds.
    /// </summary>
    /// <remarks>
    /// Intel SDM vol. 2, CMPXCHG: "the destination operand receives a write cycle without regard
    /// to the result of the comparison" ("ELSE ZF := 0; accumulator := TEMP; DEST := TEMP"). The
    /// i486 PRM 1992 lists "#GP(0) if the result is in a nonwritable segment" for it. So a failed
    /// compare on a read-only segment faults.
    /// </remarks>
    [TestFixture]
    public class CmpxchgWriteCycleTests
    {
        [Test]
        public void AFailedCompare_OnAReadOnlySegment_IsGeneralProtection()
        {
            // cmpxchg [00006000],ecx with EAX different from the dword there.
            var (cpu, bus) = Test386FindingsTests.MakeRing0(0x0F, 0xB1, 0x0D, 0x00, 0x60, 0x00, 0x00);
            SegmentLoader.Load(ref cpu.Registers.State, 3, Test386FindingsTests.ReadOnly32);
            bus.Memory[0x6000] = 0x11;
            cpu.Registers.State.EAX = 0x22;
            cpu.Registers.State.ECX = 0x33;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(Test386FindingsTests.GeneralProtectionHandler), "#GP");
            Assert.That(bus.ReadMemory32(0x7FF0), Is.EqualTo(0u), "error code 0");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x22u), "EAX is put back by the fault");
        }

        [Test]
        public void AFailedCompare_OnAWritableSegment_LeavesTheDestinationAsItWas()
        {
            var (cpu, bus) = Test386FindingsTests.MakeRing0(0x0F, 0xB1, 0x0D, 0x00, 0x60, 0x00, 0x00);
            bus.Memory[0x6000] = 0x11;
            cpu.Registers.State.EAX = 0x22;
            cpu.Registers.State.ECX = 0x33;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x11u), "EAX gets the destination");
            Assert.That(bus.ReadMemory32(0x6000), Is.EqualTo(0x11u), "the destination keeps its value");
            Assert.That(cpu.Registers.State.ZF, Is.False);
        }
    }
}
