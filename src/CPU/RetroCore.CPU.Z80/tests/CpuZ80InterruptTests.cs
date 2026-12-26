//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Interrupt-service pipeline tests — NMI + INT in modes 0 / 1 / 2. Asserts
    /// vector, PC push, IFF flip-flop side-effects, cycle counts, and HALT
    /// wake behaviour.
    /// </summary>
    [TestFixture]
    public class CpuZ80InterruptTests : CpuZ80TestFixture
    {
        // ─── NMI ───────────────────────────────────────────────────────────

        [Test]
        public void NMI_Services_JumpsTo_0x0066_PushesPC_CopiesIFF1ToIFF2()
        {
            cpu.Registers.PC = 0x1234;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.IFF1 = true;
            cpu.Registers.IFF2 = false;

            cpu.SetNMI();
            int cycles = cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0066));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFEFE));
            ushort pushed = (ushort)((bus.Memory[0xFEFF] << 8) | bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.IFF1, Is.False, "NMI clears IFF1.");
            Assert.That(cpu.Registers.IFF2, Is.True,  "NMI copies old IFF1 → IFF2.");
            Assert.That(cycles, Is.EqualTo(11));
        }

        [Test]
        public void NMI_FiresEvenWhenInterruptsDisabled()
        {
            cpu.Registers.IFF1 = false;
            cpu.SetNMI();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0066), "NMI is non-maskable.");
        }

        // ─── INT IM 1 ──────────────────────────────────────────────────────

        [Test]
        public void INT_IM1_JumpsTo_0x0038_PushesPC_ClearsBothIFFs()
        {
            cpu.Registers.PC = 0x5000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.IFF1 = true;
            cpu.Registers.IFF2 = true;
            cpu.Registers.InterruptMode = InterruptMode.Mode1;

            cpu.SetINT();
            int cycles = cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
            Assert.That(cpu.Registers.IFF1, Is.False);
            Assert.That(cpu.Registers.IFF2, Is.False);
            Assert.That(cycles, Is.EqualTo(13));
        }

        [Test]
        public void INT_Ignored_WhenIFF1False()
        {
            cpu.Registers.IFF1 = false;
            cpu.Registers.PC = 0x0100;
            bus.Memory[0x0100] = 0x00; // NOP
            cpu.SetINT();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0101), "Normal NOP executed — INT not serviced.");
        }

        // ─── INT IM 2 ──────────────────────────────────────────────────────

        [Test]
        public void INT_IM2_VectorsThroughItable()
        {
            // Vector table at (I << 8) | (data & 0xFE).
            // I = 0x30, data = 0x04 → table addr 0x3004, 16-bit pointer = 0x8000.
            cpu.Registers.I = 0x30;
            cpu.Registers.IFF1 = true;
            cpu.Registers.InterruptMode = InterruptMode.Mode2;
            cpu.Registers.PC = 0x2000;
            cpu.Registers.SP = 0xFF00;
            bus.Memory[0x3004] = 0x00; // low byte of jump target
            bus.Memory[0x3005] = 0x80; // high byte

            cpu.SetINT(0x04);
            int cycles = cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(cycles, Is.EqualTo(19));
            ushort pushed = (ushort)((bus.Memory[0xFEFF] << 8) | bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x2000));
        }

        // ─── HALT wake ─────────────────────────────────────────────────────

        [Test]
        public void HALT_ThenINT_WakesCpu_AndServices()
        {
            cpu.Registers.PC = 0x1000;
            bus.Memory[0x1000] = 0x76; // HALT
            cpu.ExecuteOne();         // enters HALT
            Assert.That(cpu.Registers.State.IsHalted, Is.True);

            cpu.Registers.IFF1 = true;
            cpu.Registers.InterruptMode = InterruptMode.Mode1;
            cpu.SetINT();
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.IsHalted, Is.False, "Interrupt service woke the CPU.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
        }

        // ─── RETN restores IFF1 from IFF2 after NMI return ─────────────────

        [Test]
        public void NMI_Then_RETN_Restores_IFF1()
        {
            cpu.Registers.PC = 0x1234;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.IFF1 = true;
            cpu.Registers.IFF2 = false;

            cpu.SetNMI();
            cpu.ExecuteOne();   // service NMI: IFF1=false, IFF2=true (old IFF1)

            bus.Memory[0x0066] = 0xED;  // RETN
            bus.Memory[0x0067] = 0x45;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IFF1, Is.True, "RETN copied IFF2 → IFF1, restoring pre-NMI enable state.");
        }
    }
}
