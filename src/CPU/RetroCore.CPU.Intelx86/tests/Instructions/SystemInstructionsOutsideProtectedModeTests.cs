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
    /// SLDT, STR, LLDT, LTR, VERR, VERW, LAR and LSL are invalid opcodes (interrupt 6) in real
    /// mode and in virtual-8086 mode, with the saved CS:IP naming the instruction.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), each instruction's page, Real Address
    /// Mode Exceptions, "Interrupt 6; the ... instruction is not recognized in Real Address
    /// Mode", and Virtual 8086 Mode Exceptions, "Same exceptions as in Real Address Mode":
    /// LAR 486prm.txt line 30174, LLDT 30548-30552, LSL 30914, LTR 30948, SLDT 33522, STR 33809,
    /// VERR and VERW 34000.</para>
    /// <para>Until 2026-11-10 group 6 (0F 00) ran in both modes (SLDT and STR stored the
    /// selector, LLDT and LTR loaded one), and LAR and LSL cleared ZF and went on; their
    /// comment said the core had no way to raise interrupt 6 yet. Found comparing the core with
    /// the manual.</para>
    /// </remarks>
    [TestFixture]
    public class SystemInstructionsOutsideProtectedModeTests
    {
        private const uint IdtBase = 0x00010000u;

        private static readonly object[] Forms =
        {
            new object[] { "SLDT AX", new byte[] { 0x0F, 0x00, 0xC0 } },
            new object[] { "STR AX", new byte[] { 0x0F, 0x00, 0xC8 } },
            new object[] { "LLDT AX", new byte[] { 0x0F, 0x00, 0xD0 } },
            new object[] { "LTR AX", new byte[] { 0x0F, 0x00, 0xD8 } },
            new object[] { "VERR AX", new byte[] { 0x0F, 0x00, 0xE0 } },
            new object[] { "VERW AX", new byte[] { 0x0F, 0x00, 0xE8 } },
            new object[] { "LAR AX,BX", new byte[] { 0x0F, 0x02, 0xC3 } },
            new object[] { "LSL AX,BX", new byte[] { 0x0F, 0x03, 0xC3 } },
        };

        [TestCaseSource(nameof(Forms))]
        public void InV86_IsAnInvalidOpcode(string what, byte[] code)
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(code);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = 0x1234;
            s.EBX = 0x0008;
            // IDT[6]: a 32-bit interrupt gate to 0008:00003000.
            uint gate = IdtBase + 6u * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;

            cpu.ExecuteOne();

            Assert.That(s.Vm, Is.False, what + ": the monitor was entered");
            Assert.That(s.EIP, Is.EqualTo(0x00003000u), what + ": the invalid opcode handler");
            // No error code: nine dwords from ESP0 0800, EIP at 07DC.
            Assert.That(bus.ReadMemory32(0x07DC), Is.EqualTo(0x0100u), what + ": the saved IP is the instruction");
            Assert.That(s.TrSelector, Is.EqualTo((ushort)0), what + ": TR not loaded");
            Assert.That(s.LdtrSelector, Is.EqualTo((ushort)0), what + ": LDTR not loaded");
        }

        [TestCaseSource(nameof(Forms))]
        public void InRealMode_IsAnInvalidOpcode(string what, byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            // IVT[6] = 0700:0040.
            bus.Memory[6 * 4 + 0] = 0x40;
            bus.Memory[6 * 4 + 1] = 0x00;
            bus.Memory[6 * 4 + 2] = 0x00;
            bus.Memory[6 * 4 + 3] = 0x07;
            SegmentLoader.Load(ref s, 1, 0x1000);
            SegmentLoader.Load(ref s, 2, 0x2000);
            s.EIP = 0x0100;
            s.ESP = 0xFFF0;
            s.EAX = 0x1234;
            s.EBX = 0x0008;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[0x10100 + i] = code[i];
            }

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo((ushort)0x0700), what + ": the invalid opcode handler");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0040), what + ": the invalid opcode handler");
            // Pushed FLAGS, CS, IP: IP at 2000:FFEA, CS at 2000:FFEC.
            Assert.That(bus.Memory[0x2FFEA] | (bus.Memory[0x2FFEB] << 8), Is.EqualTo(0x0100), what + ": the saved IP is the instruction");
            Assert.That(bus.Memory[0x2FFEC] | (bus.Memory[0x2FFED] << 8), Is.EqualTo(0x1000), what + ": the saved CS");
            Assert.That(s.TrSelector, Is.EqualTo((ushort)0), what + ": TR not loaded");
            Assert.That(s.LdtrSelector, Is.EqualTo((ushort)0), what + ": LDTR not loaded");
        }

        // Real mode: IVT[6] = 0700:0040, the handler the asserts below expect.
        internal static void SeedRealModeInvalidOpcodeVector(TestBus bus)
        {
            bus.Memory[6 * 4 + 0] = 0x40;
            bus.Memory[6 * 4 + 1] = 0x00;
            bus.Memory[6 * 4 + 2] = 0x00;
            bus.Memory[6 * 4 + 3] = 0x07;
        }

        // Real mode: interrupt 6 was taken (CS:IP = 0700:0040) and the IP it pushed is the
        // instruction's own, at 1000:0000 in the 80286 test fixtures.
        internal static void AssertRealModeInvalidOpcode(Cpu8086 cpu, TestBus bus, string what)
        {
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0700), what + ": interrupt 6 was taken");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0040), what + ": interrupt 6 was taken");
            uint top = (uint)(cpu.Registers.SS << 4) + cpu.Registers.SP;
            Assert.That(bus.Memory[top] | (bus.Memory[top + 1] << 8), Is.EqualTo(0x0000), what + ": the saved IP is the instruction");
            Assert.That(bus.Memory[top + 2] | (bus.Memory[top + 3] << 8), Is.EqualTo(0x1000), what + ": the saved CS");
        }
    }
}
