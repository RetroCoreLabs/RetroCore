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
    /// Phase C-11 + C-12 (2026-05-19) — verifies 32-bit IRET dword pop
    /// and IRET CPL restore (pop SS:SP when returning to less-privileged
    /// ring). Width is keyed off the running CS descriptor's D bit;
    /// CPL restore is keyed off the popped CS RPL vs current CPL.
    /// </summary>
    [TestFixture]
    public class IretProtectedModeTests
    {
        private const uint GdtBase = 0x00020000u;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm(bool cs32Bit, byte cpl)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            // GDT[1]: code DPL=0 base 0xA0000 limit 0xFFFFF, flags optionally D=1.
            // The code limits were 0xFFFF until 2026-11-10, when IRET started checking
            // the return offset against the limit ("Instruction pointer must be within
            // code segment boundaries, else #GP(0)", i486 Programmer's Reference Manual,
            // IRET, 486prm.txt line 29456): the 32-bit tests return above 64 KB.
            byte flags0 = (byte)(cs32Bit ? 0x4 : 0x0);  // D bit in flags nibble
            SeedSeg(bus, GdtBase + 0x08, 0xFFFFF, 0x000A0000, 0x9A, flags0);
            // GDT[2]: data DPL=0 base 0xB0000.
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x000B0000, 0x92, 0);
            // GDT[3]: code DPL=3 base 0xE0000 — optional D bit too.
            SeedSeg(bus, GdtBase + 0x18, 0xFFFFF, 0x000E0000, 0xFA, flags0);
            // GDT[4]: data DPL=3 base 0xF0000 — user stack.
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0x000F0000, 0xF2, 0);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Load CS / SS at the requested CPL.
            ushort csSel = (ushort)((cpl == 0 ? 0x08 : 0x18) | cpl);
            ushort ssSel = (ushort)((cpl == 0 ? 0x10 : 0x20) | cpl);
            SegmentLoader.Load(ref cpu.Registers.State, 1, csSel);
            SegmentLoader.Load(ref cpu.Registers.State, 2, ssSel);
            cpu.Registers.SP = 0x0200;
            cpu.Registers.State.InterruptInhibit = false;
            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4));
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void ExecuteIret(Cpu8086 cpu)
        {
            // Encode a single IRET (0xCF) at the current CS:IP and step.
            // CsBase already points to physical 0xA0000 (or 0xE0000 for CPL=3 setup).
            uint codePhys = cpu.Registers.State.CsBase + cpu.Registers.IP;
            cpu.Registers.State.Bus.WriteMemory(codePhys, 0xCF);
            cpu.ExecuteOne();
        }

        // ── Phase C-11 — 32-bit IRET dword pop ──────────────────────────

        [Test]
        public void Iret_32BitCs_PopsDwordFrame()
        {
            var (cpu, bus) = MakeCpu386Pm(cs32Bit: true, cpl: 0);
            // Lay out the return frame at SS:SP = 0xB0000 + 0x200:
            //   [SP+0..3]  = EIP   = 0x000FBEEF (above 64 KB, inside the code limit;
            //                                    0xDEADBEEF until 2026-11-10, past it)
            //   [SP+4..7]  = CS    = 0x0008 (dword, low 16 = selector)
            //   [SP+8..11] = EFLAGS = 0x00000202 (IF + reserved bit 1)
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            WriteDword(bus, stackPhys + 0, 0x000FBEEF);
            WriteDword(bus, stackPhys + 4, 0x00000008);
            WriteDword(bus, stackPhys + 8, 0x00000202);

            ExecuteIret(cpu);

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x000FBEEFu),
                "32-bit IRET must load full 32-bit EIP from the dword frame");
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0008),
                "CS must be loaded from the low 16 bits of the CS dword slot");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0x0200 + 12)),
                "32-bit IRET advances SP by 12 (3 dwords)");
        }

        [Test]
        public void Iret_16BitCs_PopsWordFrame()
        {
            var (cpu, bus) = MakeCpu386Pm(cs32Bit: false, cpl: 0);
            // 16-bit frame: 6 bytes = IP / CS / FLAGS.
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            WriteWord(bus, stackPhys + 0, 0xBEEF);
            WriteWord(bus, stackPhys + 2, 0x0008);
            WriteWord(bus, stackPhys + 4, 0x0202);

            ExecuteIret(cpu);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xBEEF));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0x0200 + 6)),
                "16-bit IRET advances SP by 6 (3 words)");
        }

        // ── Phase C-12 — IRET CPL restore ───────────────────────────────

        [Test]
        public void Iret_ReturnToLessPrivilegedRing_PopsSsSp16Bit()
        {
            // 16-bit IRET from CPL=0 back to CPL=3 user code.
            var (cpu, bus) = MakeCpu386Pm(cs32Bit: false, cpl: 0);
            // CS RPL=3 → triggers CPL restore.
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            WriteWord(bus, stackPhys + 0, 0x1234);   // IP
            WriteWord(bus, stackPhys + 2, 0x001B);   // CS = 0x18 | RPL=3 (user code)
            WriteWord(bus, stackPhys + 4, 0x0202);   // FLAGS
            WriteWord(bus, stackPhys + 6, 0xCAFE);   // SP (user)
            WriteWord(bus, stackPhys + 8, 0x0023);   // SS = 0x20 | RPL=3 (user data)

            ExecuteIret(cpu);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234));
            Assert.That((cpu.Registers.CS & 0x3), Is.EqualTo(3),
                "CPL must now be 3 after CPL restore");
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0023),
                "SS must be restored from the IRET frame");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xCAFE),
                "SP must be restored from the IRET frame");
        }

        [Test]
        public void Iret_ReturnToLessPrivilegedRing_PopsSsSp32Bit()
        {
            // 32-bit IRET from CPL=0 back to CPL=3 user code.
            var (cpu, bus) = MakeCpu386Pm(cs32Bit: true, cpl: 0);
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            WriteDword(bus, stackPhys + 0, 0x000FBEEF);    // EIP
            WriteDword(bus, stackPhys + 4, 0x0000001B);    // CS dword
            WriteDword(bus, stackPhys + 8, 0x00000202);    // EFLAGS
            WriteDword(bus, stackPhys + 12, 0x12345678);   // ESP
            WriteDword(bus, stackPhys + 16, 0x00000023);   // SS dword

            ExecuteIret(cpu);

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x000FBEEFu));
            Assert.That((cpu.Registers.CS & 0x3), Is.EqualTo(3));
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0023));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x12345678u),
                "32-bit IRET CPL restore must pop ESP as a dword");
        }

        [Test]
        public void Iret_SameLevel_DoesNotPopSsSp()
        {
            // 16-bit IRET CPL=0 → CPL=0 — must NOT pop SS:SP.
            var (cpu, bus) = MakeCpu386Pm(cs32Bit: false, cpl: 0);
            ushort origSs = cpu.Registers.SS;
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            WriteWord(bus, stackPhys + 0, 0x1234);
            WriteWord(bus, stackPhys + 2, 0x0008);   // CS RPL=0 — same level
            WriteWord(bus, stackPhys + 4, 0x0202);

            ExecuteIret(cpu);

            Assert.That(cpu.Registers.SS, Is.EqualTo(origSs),
                "Same-CPL IRET must not touch SS");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0x0200 + 6)),
                "Same-CPL IRET advances SP by frame size only (6 bytes)");
        }

        private static void WriteWord(TestBus bus, uint addr, ushort v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
        }

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16);
            bus.Memory[addr + 3] = (byte)(v >> 24);
        }
    }
}
