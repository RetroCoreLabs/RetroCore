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
    /// Wave 4.5b — functional tests for the 80286+ system / descriptor-table
    /// instructions encoded as <c>0x0F 0x00 /reg</c> (Group 6) —
    /// SLDT, STR, LLDT, LTR, VERR, VERW. The handlers are real-mode stubs
    /// (the emulator has no protected-mode descriptor-table machinery) so
    /// these tests assert the stub semantics that match the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{SLDT,STR,VERR,VERW}.cs</c>
    /// bodies.
    /// </summary>
    /// <remarks>
    /// Every CPU constructed here passes <see cref="CpuLevel.Intel80286"/> so
    /// the per-instance dispatch table wires <c>Secondary[0x00]</c> to the
    /// Group 6 sub-dispatch handler. On pre-80286 silicon byte 0x0F decodes
    /// as POP CS (left OpInvalid) — that filter is asserted in
    /// <c>DispatchTablePerCpuLevelTests</c>.
    /// </remarks>
    [TestFixture]
    public class System80286Tests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu286(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── SLDT (Group 6 /0) ────────────────────────────────────────────

        [Test]
        public void OpSldt_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; SLDT is not recognized in Real Address Mode" (286prm.txt line 13496).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xC0);   // SLDT AX
            cpu.Registers.AX = 0xBEEF;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "SLDT");
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0xBEEF), "AX unchanged");
        }

        // ── STR (Group 6 /1) ─────────────────────────────────────────────

        [Test]
        public void OpStr_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; STR is not recognized in Real Address Mode" (286prm.txt line 13663).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xC9);   // STR CX
            cpu.Registers.CX = 0xDEAD;
            cpu.Registers.State.TrSelector = 0x0028;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "STR");
            Assert.That(cpu.Registers.CX, Is.EqualTo((ushort)0xDEAD), "CX unchanged");
        }

        // ── LLDT (Group 6 /2) ────────────────────────────────────────────

        [Test]
        public void OpLldt_FromRegister_DoesNotModifyState()
        {
            // 0x0F 0x00 ModR/M(mod=11,reg=2=LLDT,rm=3=BX)
            // LLDT loads the LDTR from BX — but we have no LDTR, so the
            // stub consumes BX and discards. Verify it doesn't smash any
            // other state.
            var (cpu, _) = MakeCpu286(0x0F, 0x00, 0xD3);
            cpu.Registers.BX = 0x1234;
            cpu.Registers.AX = 0xAAAA;
            cpu.Registers.CX = 0xCCCC;
            bool cfBefore = cpu.Registers.CF;
            bool zfBefore = cpu.Registers.ZF;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0xAAAA),
                "LLDT must not modify AX.");
            Assert.That(cpu.Registers.CX, Is.EqualTo((ushort)0xCCCC),
                "LLDT must not modify CX.");
            Assert.That(cpu.Registers.BX, Is.EqualTo((ushort)0x1234),
                "LLDT must not modify BX (source register).");
            Assert.That(cpu.Registers.CF, Is.EqualTo(cfBefore),
                "LLDT must not modify CF.");
            Assert.That(cpu.Registers.ZF, Is.EqualTo(zfBefore),
                "LLDT must not modify ZF.");
        }

        // ── LTR (Group 6 /3) ─────────────────────────────────────────────

        [Test]
        public void OpLtr_FromRegister_NullSelector_SilentReturn()
        {
            // 0x0F 0x00 ModR/M(mod=11,reg=3=LTR,rm=2=DX)
            // LTR with selector=0 would normally raise #GP(0) — the legacy
            // stub returns silently; we mirror.
            var (cpu, _) = MakeCpu286(0x0F, 0x00, 0xDA);
            cpu.Registers.DX = 0x0000;

            cpu.ExecuteOne();

            // No exception, no state mutation — just a silent return.
            Assert.That(cpu.Registers.DX, Is.EqualTo((ushort)0),
                "LTR with null selector must silently return without modifying DX.");
        }

        // ── VERR (Group 6 /4) ────────────────────────────────────────────

        [Test]
        public void OpVerr_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; VERR is not recognized in Real Address Mode" (286prm.txt line 13795).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xE0);   // VERR AX
            cpu.Registers.AX = 0x0008;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "VERR");
        }

        [Test]
        public void OpVerr_NullSelector_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; VERR is not recognized in Real Address Mode" (286prm.txt line 13795).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xE0);   // VERR AX
            cpu.Registers.AX = 0x0000;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "VERR");
        }

        [Test]
        public void OpVerr_NullIndexRpl3_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; VERR is not recognized in Real Address Mode" (286prm.txt line 13795).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xE0);   // VERR AX
            cpu.Registers.AX = 0x0007;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "VERR");
        }

        // ── VERW (Group 6 /5) ────────────────────────────────────────────

        [Test]
        public void OpVerw_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; VERW is not recognized in Real Address Mode" (286prm.txt line 13795).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xE8);   // VERW AX
            cpu.Registers.AX = 0x0010;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "VERW");
        }

        [Test]
        public void OpVerw_NullSelector_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; VERW is not recognized in Real Address Mode" (286prm.txt line 13795).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x00, 0xE8);   // VERW AX
            cpu.Registers.AX = 0x0000;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "VERW");
        }
    }
}
