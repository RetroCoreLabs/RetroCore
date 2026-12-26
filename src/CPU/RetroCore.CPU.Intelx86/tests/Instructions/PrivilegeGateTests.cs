//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 2 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates the IOPL / CPL privilege gates on CLI / STI / IN / OUT: each
    /// must raise #GP(0) when the current privilege level may not touch IF or
    /// the I/O ports, and must proceed otherwise. The #GP is made observable by
    /// installing a gate at IDT[13] whose offset is 0x1234 — after a #GP the
    /// handler is entered and IP == 0x1234. dosbox-x reference: CPU_CLI/STI
    /// (cpu.cpp:756-772) and CPU_IO_Exception (cpu.cpp:1093-1111).
    /// </summary>
    [TestFixture]
    public class PrivilegeGateTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint TssBase = 0x00040000u;
        private const ushort GpHandlerOffset = 0x1234;

        // GDT: 0x08 ring0 code, 0x10 ring0 data, 0x18 ring3 code (sel 0x1B),
        //      0x20 ring3 data (sel 0x23).
        private static (Cpu8086 cpu, TestBus bus) MakePm(CpuLevel level)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0, 0x9A, 0);   // ring0 code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0, 0x92, 0);   // ring0 data
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0, 0xFA, 0);   // ring3 code (DPL3)
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0, 0xF2, 0);   // ring3 data (DPL3)

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x00FF;

            // #GP gate (vector 13): 16-bit interrupt gate, offset 0x1234,
            // selector 0x08 (ring0 code), present, DPL0.
            uint gpGate = IdtBase + 13u * 8u;
            bus.Memory[gpGate + 0] = (byte)(GpHandlerOffset & 0xFF);
            bus.Memory[gpGate + 1] = (byte)(GpHandlerOffset >> 8);
            bus.Memory[gpGate + 2] = 0x08;
            bus.Memory[gpGate + 3] = 0x00;
            bus.Memory[gpGate + 5] = 0x86;       // P=1 DPL0 type=6 (16-bit int gate)

            // 16-bit TSS for the CPL3→CPL0 stack switch: SP0 at +2, SS0 at +4.
            // Type 3 (busy 286 TSS) — the layout follows the type, and 0x8B
            // would be a 386 TSS with ESP0 at +4 / SS0 at +8. A 286 has only
            // the 286 TSS type.
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x83;
            bus.Memory[TssBase + 2] = 0x00; bus.Memory[TssBase + 3] = 0x08;   // SP0 = 0x0800
            bus.Memory[TssBase + 4] = 0x10; bus.Memory[TssBase + 5] = 0x00;   // SS0 = 0x10

            // Enter protected mode (sets Pmode + swaps the segmenter).
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            return (cpu, bus);
        }

        /// <summary>Place the CPU at ring 3 with a valid ring3 CS/SS shadow and a stack.</summary>
        private static void EnterCpl3(Cpu8086 cpu)
        {
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1B);   // CS = ring3 code
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x23);   // SS = ring3 data
            cpu.Registers.State.SP = 0x1000;
            cpu.Registers.State.IP = 0x0500;
        }

        /// <summary>Place the CPU at ring 0.</summary>
        private static void EnterCpl0(Cpu8086 cpu)
        {
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);   // CS = ring0 code
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);   // SS = ring0 data
            cpu.Registers.State.SP = 0x1000;
            cpu.Registers.State.IP = 0x0500;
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

        private static bool TookGp(Cpu8086 cpu) => cpu.Registers.IP == GpHandlerOffset;

        // ── CLI / STI ────────────────────────────────────────────────────

        [Test]
        public void Cli_Cpl3_Iopl0_RaisesGp()
        {
            var (cpu, _) = MakePm(CpuLevel.Intel80386);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 0;          // IOPL < CPL(3)
            cpu.Registers.State.IF = true;
            Insn.OpCli_FA(ref cpu.Registers.State);
            // The CLI faulted before touching IF; the #GP is delivered through a
            // 16-bit interrupt gate (which itself clears IF on handler entry, so
            // IF is not a reliable post-condition here — the #GP delivery is).
            Assert.That(TookGp(cpu), Is.True, "CLI at CPL3/IOPL0 must #GP");
        }

        [Test]
        public void Cli_Cpl0_Permitted()
        {
            var (cpu, _) = MakePm(CpuLevel.Intel80386);
            EnterCpl0(cpu);
            cpu.Registers.State.Iopl = 0;          // IOPL == CPL(0) → allowed
            cpu.Registers.State.IF = true;
            Insn.OpCli_FA(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.False, "CLI at CPL0 must not fault");
            Assert.That(cpu.Registers.State.IF, Is.False, "CLI cleared IF");
        }

        // ── LLDT (privileged) ────────────────────────────────────────────

        /// <summary>
        /// LLDT from a ring-3 code segment loaded by a real protected-mode CS load is #GP(0).
        /// Pairs with <see cref="PrivilegeAfterProtectedModeSwitchTests"/>: there a real-mode
        /// CS value that happens to end in binary 11 must NOT count as ring 3.
        /// </summary>
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void Lldt_Cpl3_RaisesGp(CpuLevel level)
        {
            var (cpu, bus) = MakePm(level);
            EnterCpl3(cpu);
            bus.Memory[0x0500] = 0x0F;   // LLDT AX
            bus.Memory[0x0501] = 0x00;
            bus.Memory[0x0502] = 0xD0;
            cpu.Registers.State.AX = 0;
            cpu.ExecuteOne();
            Assert.That(TookGp(cpu), Is.True, "LLDT at CPL3 must #GP");
        }

        [Test]
        public void Sti_Cpl3_Iopl3_Permitted()
        {
            var (cpu, _) = MakePm(CpuLevel.Intel80386);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 3;          // IOPL >= CPL(3) → allowed
            cpu.Registers.State.IF = false;
            Insn.OpSti_FB(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.False, "STI at CPL3/IOPL3 must not fault");
            Assert.That(cpu.Registers.State.IF, Is.True, "STI set IF");
        }

        [Test]
        public void Sti_Cpl3_Iopl2_RaisesGp()
        {
            var (cpu, _) = MakePm(CpuLevel.Intel80386);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 2;          // IOPL(2) < CPL(3)
            Insn.OpSti_FB(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.True, "STI at CPL3/IOPL2 must #GP");
        }

        // ── IN / OUT — 80286 (no I/O bitmap) ─────────────────────────────

        [Test]
        public void In_286_Cpl3_Iopl0_RaisesGp()
        {
            var (cpu, bus) = MakePm(CpuLevel.Intel80286);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 0;
            // IN AL, DX (port in DX).
            cpu.Registers.State.DX = 0x0060;
            Insn.OpIn_EC_AlDx(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.True, "286 IN at CPL3/IOPL0 must #GP (no bitmap)");
        }

        [Test]
        public void In_286_Cpl0_Permitted()
        {
            var (cpu, _) = MakePm(CpuLevel.Intel80286);
            EnterCpl0(cpu);
            cpu.Registers.State.Iopl = 0;
            cpu.Registers.State.DX = 0x0060;
            Insn.OpIn_EC_AlDx(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.False, "286 IN at CPL0 proceeds");
            Assert.That(cpu.Registers.State.AX & 0xFF, Is.EqualTo(0xFF), "read the tri-stated bus");
        }

        // ── IN / OUT — 80386 TSS I/O permission bitmap ───────────────────

        [Test]
        public void Out_386_BitmapClearsBit_Permitted()
        {
            var (cpu, bus) = MakePm(CpuLevel.Intel80386);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 0;          // forces bitmap consultation
            // I/O map base at TSS+0x66 → 0x68; bitmap bytes left zero = all allowed.
            bus.Memory[TssBase + 0x66] = 0x68; bus.Memory[TssBase + 0x67] = 0x00;
            cpu.Registers.State.TrLimit = 0x200;   // bitmap fits within the TSS
            cpu.Registers.State.DX = 0x0060;
            Insn.OpOut_EE_DxAl(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.False, "cleared bitmap bit permits the OUT");
            Assert.That(bus.LastWritePort, Is.EqualTo((ushort)0x0060));
        }

        [Test]
        public void In_386_BitmapSetsBit_RaisesGp()
        {
            var (cpu, bus) = MakePm(CpuLevel.Intel80386);
            EnterCpl3(cpu);
            cpu.Registers.State.Iopl = 0;
            bus.Memory[TssBase + 0x66] = 0x68; bus.Memory[TssBase + 0x67] = 0x00;
            cpu.Registers.State.TrLimit = 0x200;
            // Port 0x60 → bitmap byte 0x68 + (0x60>>3=12) = 0x74, bit 0x60&7 = 0.
            bus.Memory[TssBase + 0x74] = 0x01;
            cpu.Registers.State.DX = 0x0060;
            Insn.OpIn_EC_AlDx(ref cpu.Registers.State);
            Assert.That(TookGp(cpu), Is.True, "set bitmap bit denies the IN → #GP");
        }
    }
}
