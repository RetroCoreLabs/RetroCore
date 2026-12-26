//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 0 + Phase 1 of the 286/386/486 mode-handling fix
    /// (docs/protected-mode.md). Validates the IOPL/NT/VM/AC EFLAGS
    /// foundation: PackEFlags / UnpackEFlags, the SetFlagsMasked generation
    /// reserved-bit + privilege-mask ladder, the silicon-accurate reset values,
    /// and the POPF / PUSHF / PUSHFD instruction wiring. Each expected value
    /// follows the dosbox-x rule cited inline (CPU_SetFlags cpu.cpp:721-748,
    /// CPU_POPF/PUSHF cpu.cpp:774-800).
    /// </summary>
    [TestFixture]
    public class ModeFlagsTests
    {
        // ── Helpers ──────────────────────────────────────────────────────

        /// <summary>Build a bare state with a given silicon level + baseline + mode.</summary>
        private static CpuState8086 MakeState(CpuLevel level, bool pmode)
        {
            var s = new CpuState8086();
            s.Level = (byte)level;
            s.FlagsBaseline = level < CpuLevel.Intel80286 ? (ushort)0xF002 : (ushort)0x0002;
            s.Pmode = pmode;
            return s;
        }

        // ── PackEFlags / UnpackEFlags ────────────────────────────────────

        [Test]
        public void PackEFlags_8086_ForcesBits12To15Set()
        {
            // 8086 baseline 0xF002 forces bits 12-15 to 1 (no IOPL/NT/VM).
            var s = MakeState(CpuLevel.Intel8086, pmode: false);
            uint f = FlagCompute.PackEFlags(ref s);
            Assert.That(f & 0xF000u, Is.EqualTo(0xF000u), "8086 forces 12-15 set");
            // Low 16 must equal PackFlags (no SingleStepTests regression).
            Assert.That((ushort)f, Is.EqualTo(FlagCompute.PackFlags(ref s)));
        }

        [Test]
        public void PackEFlags_286_EmitsIoplAndNt()
        {
            // 286 baseline 0x0002: IOPL/NT come from the typed fields.
            var s = MakeState(CpuLevel.Intel80286, pmode: true);
            s.Iopl = 3;
            s.Nt = true;
            uint f = FlagCompute.PackEFlags(ref s);
            Assert.That(f & FlagCompute.F_IOPL, Is.EqualTo(FlagCompute.F_IOPL), "IOPL=3 emitted");
            Assert.That(f & FlagCompute.F_NT, Is.EqualTo(FlagCompute.F_NT), "NT emitted");
            Assert.That(f & 0x8000u, Is.EqualTo(0u), "bit 15 stays 0 on 286+");
        }

        [Test]
        public void PackUnpackEFlags_Roundtrip_PreservesSystemBits()
        {
            var s = MakeState(CpuLevel.Intel80486, pmode: true);
            s.CF = true; s.ZF = true; s.IF = true;
            s.Iopl = 2; s.Nt = true; s.Vm = false; s.Rf = true; s.Ac = true;
            uint packed = FlagCompute.PackEFlags(ref s);

            var s2 = MakeState(CpuLevel.Intel80486, pmode: true);
            FlagCompute.UnpackEFlags(ref s2, packed);
            Assert.That(s2.Iopl, Is.EqualTo((byte)2));
            Assert.That(s2.Nt, Is.True);
            Assert.That(s2.Rf, Is.True);
            Assert.That(s2.Ac, Is.True);
            Assert.That(s2.CF, Is.True);
            Assert.That(s2.IF, Is.True);
        }

        // ── SetFlagsMasked — generation reserved-bit rule ────────────────

        [Test]
        public void SetFlagsMasked_286RealMode_DoesNotSetIopl()
        {
            // dosbox CPU_SetFlags: 286 real-mode forces 12-15 = 0. A POPF of
            // 0x3000 must leave IOPL at 0.
            var s = MakeState(CpuLevel.Intel80286, pmode: false);
            FlagCompute.SetFlagsMasked(ref s, FlagCompute.F_IOPL, FlagCompute.FMASK_ALL);
            Assert.That(s.Iopl, Is.EqualTo((byte)0), "286 real mode cannot set IOPL");
        }

        [Test]
        public void SetFlagsMasked_286ProtectedMode_SetsIopl()
        {
            var s = MakeState(CpuLevel.Intel80286, pmode: true);
            FlagCompute.SetFlagsMasked(ref s, FlagCompute.F_IOPL, FlagCompute.FMASK_ALL);
            Assert.That(s.Iopl, Is.EqualTo((byte)3), "286 protected mode allows IOPL");
        }

        [Test]
        public void SetFlagsMasked_386RealMode_SetsIopl()
        {
            // The 386 (unlike the 286) allows IOPL/NT in real mode too.
            var s = MakeState(CpuLevel.Intel80386, pmode: false);
            FlagCompute.SetFlagsMasked(ref s, FlagCompute.F_IOPL, FlagCompute.FMASK_ALL);
            Assert.That(s.Iopl, Is.EqualTo((byte)3), "386 real mode allows IOPL");
        }

        [Test]
        public void SetFlagsMasked_MaskExcludesIopl_LeavesIoplUnchanged()
        {
            var s = MakeState(CpuLevel.Intel80386, pmode: true);
            s.Iopl = 1;
            // Mask without F_IOPL → a 0x3000 value cannot change IOPL.
            uint mask = FlagCompute.FMASK_ALL & ~FlagCompute.F_IOPL;
            FlagCompute.SetFlagsMasked(ref s, FlagCompute.F_IOPL, mask);
            Assert.That(s.Iopl, Is.EqualTo((byte)1), "masked-out IOPL is frozen");
        }

        [Test]
        public void SetFlagsMasked_MaskExcludesIf_LeavesIfUnchanged()
        {
            var s = MakeState(CpuLevel.Intel80386, pmode: true);
            s.IF = true;
            // Value clears IF, but mask excludes IF → IF stays set.
            uint mask = FlagCompute.FMASK_ALL & ~(uint)FlagCompute.F_IF;
            FlagCompute.SetFlagsMasked(ref s, 0, mask);
            Assert.That(s.IF, Is.True, "masked-out IF is frozen");
        }

        // ── Reset values (Phase 0) ───────────────────────────────────────

        [Test]
        public void Reset_LeavesCpuInRealMode_PmodeFalse()
        {
            var cpu = new Cpu8086(new TestBus(), CpuLevel.Intel80386);
            cpu.Reset();
            Assert.That(cpu.Registers.State.Pmode, Is.False, "reset is real mode");
            Assert.That(cpu.Registers.State.Level, Is.EqualTo((byte)CpuLevel.Intel80386));
        }

        [Test]
        public void Reset_IdtrLimit_Is3FF_GdtrLimit_FFFF()
        {
            var cpu = new Cpu8086(new TestBus(), CpuLevel.Intel80286);
            cpu.Reset();
            Assert.That(cpu.Registers.State.IdtrLimit, Is.EqualTo((ushort)0x3FF));
            Assert.That(cpu.Registers.State.GdtrLimit, Is.EqualTo((ushort)0xFFFF));
        }

        // ── POPF / PUSHF wiring (real mode) ──────────────────────────────

        [Test]
        public void Popf_286RealMode_IoplStaysZero()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.SS = 0; s.SP = 0x100; s.OperandSize = 2;
            bus.WriteMemory16(0x100, 0x3000);    // IOPL=3 in the popped image
            Insn.OpPopf_9D(ref s);
            Assert.That(s.Iopl, Is.EqualTo((byte)0), "286 real-mode POPF cannot set IOPL");
        }

        [Test]
        public void Popf_386RealMode_IoplBecomesThree()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.SS = 0; s.SP = 0x100; s.OperandSize = 2;
            bus.WriteMemory16(0x100, 0x3000);
            Insn.OpPopf_9D(ref s);
            Assert.That(s.Iopl, Is.EqualTo((byte)3), "386 real-mode POPF sets IOPL");
        }

        [Test]
        public void Pushfd_ClearsRfAndVmInPushedImage()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.SS = 0; s.SP = 0x100; s.OperandSize = 4;
            s.Rf = true; s.Vm = false;   // VM stays false (not in V86), RF set
            // Set IOPL so we can confirm the rest of the image survives.
            s.Iopl = 2;
            Insn.OpPushf_9C(ref s);
            uint image = bus.ReadMemory32(0x100 - 4);
            Assert.That(image & FlagCompute.F_RF, Is.EqualTo(0u), "PUSHFD clears RF in image");
            Assert.That(image & FlagCompute.F_VM, Is.EqualTo(0u), "PUSHFD clears VM in image");
            Assert.That(image & FlagCompute.F_IOPL, Is.EqualTo(FlagCompute.F_IOPL & (2u << 12)),
                "IOPL preserved in PUSHFD image");
        }

        [Test]
        public void Popfd_386_RestoresIopl()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.SS = 0; s.SP = 0x100; s.OperandSize = 4;
            bus.WriteMemory32(0x100, 0x00003000u);   // IOPL=3
            Insn.OpPopf_9D(ref s);
            Assert.That(s.Iopl, Is.EqualTo((byte)3));
        }
    }
}
