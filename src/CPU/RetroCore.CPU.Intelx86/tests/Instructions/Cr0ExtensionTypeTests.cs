//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// CR0 bit 4 (ET, extension type) reads 1 on the i486 whatever is written to it; on the
    /// 80386 it holds what software wrote, which is how a 386 BIOS records an 80287 or 80387.
    /// </summary>
    /// <remarks>
    /// i486 Programmer's Reference Manual (1992), chapter 22, differences from the Intel386,
    /// control register bits (486prm.txt lines 21880-21886): "The ET (Extention Type) bit of
    /// the CR0 control register is used in the Intel386 processor to indicate whether the math
    /// coprocessor in the system is an Intel287 (ET = 0) or an Intel387 DX (ET = 1). This bit
    /// is not used by Intel486 processor hardware. The ET bit is hardwired to 1." Until
    /// 2026-11-10 MOV CR0 stored bit 4 as written on the 486 too. Found comparing the core with
    /// the manual.
    /// </remarks>
    [TestFixture]
    public class Cr0ExtensionTypeTests
    {
        [Test]
        public void I486_MovCr0WithEtClear_StillReadsEtSet()
        {
            Cpu8086 cpu = Run(CpuLevel.Intel80486, 0x00000000u);

            Assert.That(cpu.Registers.State.CR0 & 0x10u, Is.EqualTo(0x10u));
        }

        [Test]
        public void I386_MovCr0WithEtClear_ReadsEtClear()
        {
            Cpu8086 cpu = Run(CpuLevel.Intel80386, 0x00000000u);

            Assert.That(cpu.Registers.State.CR0 & 0x10u, Is.EqualTo(0u));
        }

        // Real mode, MOV CR0,EAX (0F 22 C0) at 1000:0000 with EAX = value.
        private static Cpu8086 Run(CpuLevel level, uint value)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.State.EAX = value;
            bus.Memory[0x10000] = 0x0F;
            bus.Memory[0x10001] = 0x22;
            bus.Memory[0x10002] = 0xC0;
            cpu.ExecuteOne();
            return cpu;
        }
    }
}
