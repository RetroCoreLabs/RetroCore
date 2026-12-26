//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>I/O port instruction tests — IN / OUT byte / word, imm8 / DX-indirect.</summary>
    [TestFixture]
    public class IoTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [Test]
        public void OpE4_InAlImm_ReadsByte()
        {
            var (cpu, bus) = MakeCpu(0xE4, 0x60);
            bus.DefaultIOReadValue = 0xAB;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0xAB));
        }

        [Test]
        public void OpE5_InAxImm_ReadsWord()
        {
            var (cpu, bus) = MakeCpu(0xE5, 0x60);
            bus.DefaultIOReadValue = 0xAB;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xABAB));
        }

        [Test]
        public void OpE6_OutImmAl_WritesPort()
        {
            var (cpu, bus) = MakeCpu(0xE6, 0x60);
            cpu.Registers.AL = 0x5A;
            cpu.ExecuteOne();
            Assert.That(bus.LastWritePort, Is.EqualTo(0x0060));
            Assert.That(bus.LastWriteByte, Is.EqualTo(0x5A));
        }

        [Test]
        public void OpE7_OutImmAx_WritesPort()
        {
            var (cpu, bus) = MakeCpu(0xE7, 0x20);
            cpu.Registers.AX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(bus.LastWritePort, Is.EqualTo(0x0020));
        }

        [Test]
        public void OpEC_InAlDx_UsesDxAsPort()
        {
            var (cpu, bus) = MakeCpu(0xEC);
            cpu.Registers.DX = 0x03F8;
            bus.DefaultIOReadValue = 0xCD;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0xCD));
        }

        [Test]
        public void OpED_InAxDx_UsesDxAsPort()
        {
            var (cpu, bus) = MakeCpu(0xED);
            cpu.Registers.DX = 0x03F8;
            bus.DefaultIOReadValue = 0xCD;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xCDCD));
        }

        [Test]
        public void OpEE_OutDxAl_WritesPort()
        {
            var (cpu, bus) = MakeCpu(0xEE);
            cpu.Registers.DX = 0x03F8;
            cpu.Registers.AL = 0x42;
            cpu.ExecuteOne();
            Assert.That(bus.LastWritePort, Is.EqualTo(0x03F8));
            Assert.That(bus.LastWriteByte, Is.EqualTo(0x42));
        }

        [Test]
        public void OpEF_OutDxAx_WritesPort()
        {
            var (cpu, bus) = MakeCpu(0xEF);
            cpu.Registers.DX = 0x03F8;
            cpu.Registers.AX = 0xBEEF;
            cpu.ExecuteOne();
            Assert.That(bus.LastWritePort, Is.EqualTo(0x03F8));
        }
    }
}
