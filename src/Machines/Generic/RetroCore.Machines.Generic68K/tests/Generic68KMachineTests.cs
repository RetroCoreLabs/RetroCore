//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Generic68K.Tests
{
    /// <summary>
    /// Smoke tests for <see cref="Generic68KMachine"/>: verifies that
    /// MountProgram seeds the SSP / PC reset vectors correctly, the CPU
    /// fetches its first opcode from RAM, and the run loop honors the
    /// CPU's StopMode for clean debugger pause semantics.
    /// </summary>
    [TestFixture]
    public class Generic68KMachineTests
    {
        [Test]
        public void Construct_Default_BusAndCpuWired()
        {
            Generic68KMachine machine = new Generic68KMachine();
            Assert.That(machine.Cpu, Is.SameAs(machine.MC68K));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void MountProgram_SeedsResetVectors_AndPcMatchesOrigin()
        {
            Generic68KMachine machine = new Generic68KMachine();

            // NOP + BRA *  (0x4E71, 0x60FE) — NOP, then branch-to-self
            byte[] program = new byte[] { 0x4E, 0x71, 0x60, 0xFE };
            machine.MountProgram(program);

            // Reset() inside MountProgram reads SSP from $0..$3 and PC from $4..$7.
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Generic68KMachine.ProgramOrigin),
                "PC must be loaded from the patched reset vector at $000004.");
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(Generic68KMachine.ResetStackPointer),
                "SSP must be loaded from the seeded reset vector at $000000.");
        }

        [Test]
        public void Run_NopThenBranchToSelf_AdvancesPastNopAndIdles()
        {
            Generic68KMachine machine = new Generic68KMachine();

            // $1000: NOP   (4E 71)
            // $1002: BRA * (60 FE) — branch to self, signed -2 from end of opcode
            byte[] program = new byte[] { 0x4E, 0x71, 0x60, 0xFE };
            machine.MountProgram(program);

            machine.Run(maxInstructions: 1);
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Generic68KMachine.ProgramOrigin + 2u),
                "After 1 instruction PC must be past the NOP.");

            // BRA-to-self idles — PC stays at $1002 forever.
            machine.Run(maxInstructions: 5);
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Generic68KMachine.ProgramOrigin + 2u),
                "BRA-to-self must keep PC pinned at $1002.");
        }

        [Test]
        public void MountProgram_RefusesOddOrigin()
        {
            Generic68KMachine machine = new Generic68KMachine();
            byte[] program = new byte[] { 0x4E, 0x71 };
            Assert.Throws<System.ArgumentException>(
                () => machine.MountProgram(program, origin: 0x1001));
        }

        [Test]
        public void Construct_With68020Level_AffectsAddressMask()
        {
            Generic68KMachine machine = new Generic68KMachine(CpuLevel.M68020);
            // 68020+ has full 32-bit address bus (mask 0xFFFFFFFF) versus
            // 68000's 24-bit mask (0x00FFFFFF). Smoke-check that the level
            // propagated through to the CPU.
            Assert.That(machine.MC68K.AddressMask, Is.EqualTo(0xFFFFFFFFu));
        }

        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            Generic68KMachine machine = new Generic68KMachine();
            BusSeesEveryAccessCheck.Run(machine, machine.MC68K, 0x4000, 0x4000);
        }

        [Test]
        public void ADataBreakpoint_StopsInBothForms()
        {
            Generic68KMachine machine = new Generic68KMachine();
            DataBreakpointFormsCheck.Run(machine, machine.MC68K, AccessLoop.For68000(0x4000, 0x4100));
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = new Generic68KMachine();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(0x4000, 0x4100));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => new Generic68KMachine(), AccessLoop.For68000(0x4000, 0x4100));
    }
}
