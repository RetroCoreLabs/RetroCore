//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Decode;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Decode
{
    /// <summary>
    /// Operand-access helpers — verify the 8-bit / 16-bit / segment register
    /// encoding tables, the byte-half preservation rule (writing AL leaves AH
    /// untouched), the segment-override-aware ModR/M-resolved access paths,
    /// and the 8086 SS-write interrupt-inhibit errata behaviour.
    /// </summary>
    [TestFixture]
    public class OperandTests
    {
        // ── 8-bit register read encoding ─────────────────────────────────

        [Test]
        public void ReadReg8_AllEightIndices_ReturnExpectedBytes()
        {
            var cpu = new CpuState8086
            {
                AX = 0xAA11,   // AH=0xAA AL=0x11
                CX = 0xCC22,   // CH=0xCC CL=0x22
                DX = 0xDD33,   // DH=0xDD DL=0x33
                BX = 0xBB44,   // BH=0xBB BL=0x44
            };

            Assert.That(Operand.ReadReg8(in cpu, 0), Is.EqualTo(0x11), "AL");
            Assert.That(Operand.ReadReg8(in cpu, 1), Is.EqualTo(0x22), "CL");
            Assert.That(Operand.ReadReg8(in cpu, 2), Is.EqualTo(0x33), "DL");
            Assert.That(Operand.ReadReg8(in cpu, 3), Is.EqualTo(0x44), "BL");
            Assert.That(Operand.ReadReg8(in cpu, 4), Is.EqualTo(0xAA), "AH");
            Assert.That(Operand.ReadReg8(in cpu, 5), Is.EqualTo(0xCC), "CH");
            Assert.That(Operand.ReadReg8(in cpu, 6), Is.EqualTo(0xDD), "DH");
            Assert.That(Operand.ReadReg8(in cpu, 7), Is.EqualTo(0xBB), "BH");
        }

        // ── 8-bit register write — half preservation ─────────────────────

        [Test]
        public void WriteReg8_Al_PreservesAh()
        {
            var cpu = new CpuState8086 { AX = 0xAABB };
            Operand.WriteReg8(ref cpu, 0, 0x77);
            Assert.That(cpu.AX, Is.EqualTo(0xAA77));
        }

        [Test]
        public void WriteReg8_Ah_PreservesAl()
        {
            var cpu = new CpuState8086 { AX = 0xAABB };
            Operand.WriteReg8(ref cpu, 4, 0x77);
            Assert.That(cpu.AX, Is.EqualTo(0x77BB));
        }

        [Test]
        public void WriteReg8_AllEightIndices_TargetCorrectHalf()
        {
            var cpu = new CpuState8086();
            Operand.WriteReg8(ref cpu, 0, 0x11); Assert.That(cpu.AX, Is.EqualTo(0x0011), "AL");
            Operand.WriteReg8(ref cpu, 1, 0x22); Assert.That(cpu.CX, Is.EqualTo(0x0022), "CL");
            Operand.WriteReg8(ref cpu, 2, 0x33); Assert.That(cpu.DX, Is.EqualTo(0x0033), "DL");
            Operand.WriteReg8(ref cpu, 3, 0x44); Assert.That(cpu.BX, Is.EqualTo(0x0044), "BL");
            Operand.WriteReg8(ref cpu, 4, 0x55); Assert.That(cpu.AX, Is.EqualTo(0x5511), "AH (AL=0x11 preserved)");
            Operand.WriteReg8(ref cpu, 5, 0x66); Assert.That(cpu.CX, Is.EqualTo(0x6622), "CH");
            Operand.WriteReg8(ref cpu, 6, 0x77); Assert.That(cpu.DX, Is.EqualTo(0x7733), "DH");
            Operand.WriteReg8(ref cpu, 7, 0x88); Assert.That(cpu.BX, Is.EqualTo(0x8844), "BH");
        }

        // ── 16-bit register access ───────────────────────────────────────

        [Test]
        public void ReadReg16_AllEightIndices()
        {
            var cpu = new CpuState8086
            {
                AX = 0x1111, CX = 0x2222, DX = 0x3333, BX = 0x4444,
                SP = 0x5555, BP = 0x6666, SI = 0x7777, DI = 0x8888,
            };

            Assert.That(Operand.ReadReg16(in cpu, 0), Is.EqualTo(0x1111), "AX");
            Assert.That(Operand.ReadReg16(in cpu, 1), Is.EqualTo(0x2222), "CX");
            Assert.That(Operand.ReadReg16(in cpu, 2), Is.EqualTo(0x3333), "DX");
            Assert.That(Operand.ReadReg16(in cpu, 3), Is.EqualTo(0x4444), "BX");
            Assert.That(Operand.ReadReg16(in cpu, 4), Is.EqualTo(0x5555), "SP");
            Assert.That(Operand.ReadReg16(in cpu, 5), Is.EqualTo(0x6666), "BP");
            Assert.That(Operand.ReadReg16(in cpu, 6), Is.EqualTo(0x7777), "SI");
            Assert.That(Operand.ReadReg16(in cpu, 7), Is.EqualTo(0x8888), "DI");
        }

        [Test]
        public void WriteReg16_AllEightIndices()
        {
            var cpu = new CpuState8086();
            Operand.WriteReg16(ref cpu, 0, 0x1111); Assert.That(cpu.AX, Is.EqualTo(0x1111));
            Operand.WriteReg16(ref cpu, 1, 0x2222); Assert.That(cpu.CX, Is.EqualTo(0x2222));
            Operand.WriteReg16(ref cpu, 2, 0x3333); Assert.That(cpu.DX, Is.EqualTo(0x3333));
            Operand.WriteReg16(ref cpu, 3, 0x4444); Assert.That(cpu.BX, Is.EqualTo(0x4444));
            Operand.WriteReg16(ref cpu, 4, 0x5555); Assert.That(cpu.SP, Is.EqualTo(0x5555));
            Operand.WriteReg16(ref cpu, 5, 0x6666); Assert.That(cpu.BP, Is.EqualTo(0x6666));
            Operand.WriteReg16(ref cpu, 6, 0x7777); Assert.That(cpu.SI, Is.EqualTo(0x7777));
            Operand.WriteReg16(ref cpu, 7, 0x8888); Assert.That(cpu.DI, Is.EqualTo(0x8888));
        }

        /// <summary>
        /// The numbers 0 to 7 name EAX, ECX, EDX, EBX, ESP, EBP, ESI and EDI (80386 Programmer's Reference
        /// Manual, table 17-3); a 16-bit write leaves the upper half of the register alone.
        /// </summary>
        [Test]
        public void Reg32_AllEightIndices_ReadAndWriteTheirOwnRegister()
        {
            CpuState8086 cpu = new CpuState8086();
            for (int i = 0; i < 8; i++) Operand.WriteReg32(ref cpu, i, 0x11110000u * (uint)(i + 1) + (uint)i);
            uint[] held = { cpu.EAX, cpu.ECX, cpu.EDX, cpu.EBX, cpu.ESP, cpu.EBP, cpu.ESI, cpu.EDI };
            for (int i = 0; i < 8; i++)
            {
                uint expected = 0x11110000u * (uint)(i + 1) + (uint)i;
                Assert.That(held[i], Is.EqualTo(expected), $"register {i} written");
                Assert.That(Operand.ReadReg32(in cpu, i), Is.EqualTo(expected), $"register {i} read");
                Operand.WriteReg16(ref cpu, i, 0xBEEF);
                Assert.That(Operand.ReadReg32(in cpu, i), Is.EqualTo((expected & 0xFFFF0000u) | 0xBEEFu), $"register {i} after a 16-bit write");
            }
            Assert.That(cpu.EIP, Is.EqualTo(0u), "nothing written behind the registers");
        }

        /// <summary>
        /// The segment registers are numbered ES, CS, SS, DS, FS, GS (80386 Programmer's Reference Manual,
        /// MOV to and from segment registers).
        /// </summary>
        [Test]
        public void SelectorOf_AllSixIndices_ReadsTheirOwnRegister()
        {
            CpuState8086 cpu = new CpuState8086 { ES = 10, CS = 11, SS = 12, DS = 13, FS = 14, GS = 15 };
            for (byte i = 0; i < 6; i++)
            {
                Assert.That(Translation.SegmentRegisterIndex.SelectorOf(ref cpu, i), Is.EqualTo(10 + i), $"segment register {i}");
            }
        }

        // ── Segment register access ──────────────────────────────────────

        [Test]
        public void ReadSeg_AllFourIndices()
        {
            var cpu = new CpuState8086 { ES = 0x1000, CS = 0x2000, SS = 0x3000, DS = 0x4000 };
            Assert.That(Operand.ReadSeg(in cpu, 0), Is.EqualTo(0x1000), "ES");
            Assert.That(Operand.ReadSeg(in cpu, 1), Is.EqualTo(0x2000), "CS");
            Assert.That(Operand.ReadSeg(in cpu, 2), Is.EqualTo(0x3000), "SS");
            Assert.That(Operand.ReadSeg(in cpu, 3), Is.EqualTo(0x4000), "DS");
        }

        [Test]
        public void WriteSeg_Ss_DoesNotSetTheInterruptHoldOff()
        {
            // The hold-off belongs to the MOV SS and POP SS instructions, which set it
            // themselves (MovTests, StackTests, InterruptShadowTests). Writing SS as such
            // does not: LSS writes SS the same way and has no hold-off, "If the LSS
            // instruction is used to modify the contents of the SS register, the problem
            // does not occur" (i486 PRM 1992, 486prm.txt lines 10087-10091). Until
            // 2026-11-09 this test expected the write to set it.
            var cpu = new CpuState8086 { InterruptInhibit = false };
            Operand.WriteSeg(ref cpu, 2, 0x5000);   // index 2 = SS
            Assert.That(cpu.SS, Is.EqualTo(0x5000));
            Assert.That(cpu.InterruptInhibit, Is.False, "an SS write by itself holds off nothing");
        }

        [Test]
        public void WriteSeg_NonSs_DoesNotSetInhibit()
        {
            var cpu = new CpuState8086 { InterruptInhibit = false };
            Operand.WriteSeg(ref cpu, 0, 0x5000);   // ES — no inhibit
            Operand.WriteSeg(ref cpu, 3, 0x6000);   // DS — no inhibit
            Assert.That(cpu.InterruptInhibit, Is.False);
        }

        // ── ModR/M-resolved 8-bit operand (register-direct) ──────────────

        [Test]
        public void ReadRm8_RegisterDirect_ReturnsReg8()
        {
            var cpu = new CpuState8086 { AX = 0x1234 };
            var m = new DecodedModRm(mod: 0b11, reg: 0, rm: 0 /* AL */, ea: 0, seg: 0, isRegister: true);
            Assert.That(Operand.ReadRm8(ref cpu, in m), Is.EqualTo(0x34));
        }

        [Test]
        public void WriteRm8_RegisterDirect_WritesReg8()
        {
            var cpu = new CpuState8086 { AX = 0x1200 };
            var m = new DecodedModRm(mod: 0b11, reg: 0, rm: 0 /* AL */, ea: 0, seg: 0, isRegister: true);
            Operand.WriteRm8(ref cpu, in m, 0x99);
            Assert.That(cpu.AX, Is.EqualTo(0x1299));
        }

        // ── ModR/M-resolved 8-bit operand (memory via bus) ───────────────

        [Test]
        public void ReadRm8_Memory_FetchesFromResolvedSegment()
        {
            var bus = new TestBus();
            // Put 0xAB at linear 0x20100 (DS=0x2000 → segbase 0x20000, EA=0x0100).
            bus.Memory[0x20100] = 0xAB;
            var cpu = new CpuState8086 { Bus = bus };
            var m = new DecodedModRm(mod: 0, reg: 0, rm: 0, ea: 0x0100, seg: 0x2000, isRegister: false);

            byte v = Operand.ReadRm8(ref cpu, in m);

            Assert.That(v, Is.EqualTo(0xAB));
            Assert.That(cpu.ActiveSegment, Is.EqualTo(0x2000), "Operand must set ActiveSegment from the decoded ModR/M.");
        }

        [Test]
        public void WriteRm8_Memory_WritesToResolvedSegment()
        {
            var bus = new TestBus();
            var cpu = new CpuState8086 { Bus = bus };
            var m = new DecodedModRm(mod: 0, reg: 0, rm: 0, ea: 0x0200, seg: 0x3000, isRegister: false);

            Operand.WriteRm8(ref cpu, in m, 0x5A);

            Assert.That(bus.Memory[0x30200], Is.EqualTo(0x5A));
        }

        // ── ModR/M-resolved 16-bit operand (memory) ──────────────────────

        [Test]
        public void ReadRm16_Memory_LittleEndian()
        {
            var bus = new TestBus();
            bus.Memory[0x20100] = 0x34;
            bus.Memory[0x20101] = 0x12;   // little-endian: 0x1234
            var cpu = new CpuState8086 { Bus = bus };
            var m = new DecodedModRm(mod: 0, reg: 0, rm: 0, ea: 0x0100, seg: 0x2000, isRegister: false);

            ushort v = Operand.ReadRm16(ref cpu, in m);

            Assert.That(v, Is.EqualTo(0x1234));
        }

        [Test]
        public void WriteRm16_Memory_LittleEndian()
        {
            var bus = new TestBus();
            var cpu = new CpuState8086 { Bus = bus };
            var m = new DecodedModRm(mod: 0, reg: 0, rm: 0, ea: 0x0100, seg: 0x2000, isRegister: false);

            Operand.WriteRm16(ref cpu, in m, 0xCAFE);

            Assert.That(bus.Memory[0x20100], Is.EqualTo(0xFE));
            Assert.That(bus.Memory[0x20101], Is.EqualTo(0xCA));
        }
    }
}
