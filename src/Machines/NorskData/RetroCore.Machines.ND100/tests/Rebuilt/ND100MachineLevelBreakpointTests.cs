//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// A break point on a change of program level, end to end: the machine keeps the levels,
    /// the CPU asks the machine when it is about to change level, and on "yes" the CPU pauses
    /// and the machine's run method stops. This path was written new for this repository.
    /// </summary>
    /// <remarks>
    /// The change of level is made the way the hardware makes it: a bit in the pending register
    /// (PID) that is also set in the enable register (PIE), with the interrupt system on. Here
    /// that is level 5; the CPU starts on level 0.
    /// </remarks>
    [TestFixture]
    public class ND100MachineLevelBreakpointTests
    {
        /// <summary>JMP * : octal 124000, a jump to its own address.</summary>
        private const ushort JumpToSelf = 0xA800;

        private const ushort Level0Program = 0x0600;
        private const ushort Level5Program = 0x0640;
        private const int RaisedLevel = 5;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;

        /// <summary>A debugger that never stops the CPU on an address; it only has to be attached.</summary>
        private sealed class QuietDebugger : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
            _machine.AttachDebugger(new QuietDebugger());

            _cpu.WriteVirtualMemory(Level0Program, JumpToSelf, CpuND100.PageTable.StandardPageTable);
            _cpu.WriteVirtualMemory(Level5Program, JumpToSelf, CpuND100.PageTable.StandardPageTable);
            Assert.That(_regs.PIL, Is.EqualTo(0), "a new machine is on level 0");
            _regs.currentRegisters.P = Level0Program;
            _regs.generalRegisters[RaisedLevel].P = Level5Program;
            _regs.runState = Registers.STATE.RUN;
        }

        /// <summary>Asks for level 5 the way a device does: pending and enabled, interrupt system on.</summary>
        private void RaiseLevel5()
        {
            _regs.IONI = true;
            _regs.PIE |= 1 << RaisedLevel;
            _regs.PID |= 1 << RaisedLevel;
            _regs.checkit = true;
        }

        [Test]
        public void WithoutABreakpoint_TheLevelChanges_AndTheMachineRunsOn()
        {
            RaiseLevel5();

            long ran = _machine.Run(10);

            Assert.That(ran, Is.EqualTo(10));
            Assert.That(_regs.PIL, Is.EqualTo(RaisedLevel));
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(Level5Program), "running the program of level 5");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void ABreakpointOnTheLevelEntered_PausesTheCpu_AndRunStops()
        {
            Assert.That(_machine.TryAddLevelChangeBreakpoint(RaisedLevel, out _), Is.True);
            RaiseLevel5();

            long ran = _machine.Run(10);

            Assert.That(ran, Is.LessThan(10), "the run ended early");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(_regs.PIL, Is.EqualTo(RaisedLevel), "the change of level itself was carried out");
        }

        [Test]
        public void ABreakpointOnTheLevelLeft_PausesTheCpuToo()
        {
            Assert.That(_machine.TryAddLevelChangeBreakpoint(0, out _), Is.True);
            RaiseLevel5();

            long ran = _machine.Run(10);

            Assert.That(ran, Is.LessThan(10));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void ABreakpointOnAnotherLevel_DoesNotStopThisChange()
        {
            Assert.That(_machine.TryAddLevelChangeBreakpoint(3, out _), Is.True);
            RaiseLevel5();

            long ran = _machine.Run(10);

            Assert.That(ran, Is.EqualTo(10));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_regs.PIL, Is.EqualTo(RaisedLevel));
        }

        [Test]
        public void AfterClearing_TheLevelChangeNoLongerStops()
        {
            Assert.That(_machine.TryAddLevelChangeBreakpoint(RaisedLevel, out _), Is.True);
            _machine.ClearLevelChangeBreakpoints();
            RaiseLevel5();

            long ran = _machine.Run(10);

            Assert.That(ran, Is.EqualTo(10));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }
    }
}
