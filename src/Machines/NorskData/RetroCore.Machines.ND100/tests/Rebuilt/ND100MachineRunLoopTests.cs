//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 machine's run method and its scheduler, which were written new for this
    /// repository (the old machine hooked a per-tick event of the old CPU base class).
    /// </summary>
    /// <remarks>
    /// What must hold, read in the old code: every old clock tick ran exactly one instruction
    /// and then clocked the connection manager and every card once. So here one finished
    /// instruction is one scheduler tick, a card's Clock is called once per instruction, and a
    /// CPU that stands still gives the cards no time.
    /// </remarks>
    [TestFixture]
    public class ND100MachineRunLoopTests
    {
        /// <summary>JMP * : octal 124000, a jump to its own address (P relative, displacement 0).</summary>
        private const ushort JumpToSelf = 0xA800;

        /// <summary>Word address the one-instruction program is put at.</summary>
        private const ushort ProgramAddress = 0x0600;

        /// <summary>The clock card's register numbers (IOX 10 to 13 on thumbwheel 0).</summary>
        private const int RtcClearCounter = 1;
        private const int RtcReadStatus = 2;

        /// <summary>Status bit 3: "ready for transfer", set by each 20 ms pulse.</summary>
        private const ushort RtcReadyForTransfer = 1 << 3;

        /// <summary>
        /// The clock card's count for one pulse in the test environment. Written here as a
        /// number on purpose: the old emulator's figure (NDBusRTC.TicksPer20Ms, 10150 clocks
        /// for 20 ms), not taken from the machine's constant.
        /// </summary>
        private const int RtcClocksPerPulse = 10150;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
        }

        /// <summary>Puts the endless one-instruction program in memory and sets the CPU running at it.</summary>
        private void StartJumpToSelf()
        {
            _cpu.WriteVirtualMemory(ProgramAddress, JumpToSelf, CpuND100.PageTable.StandardPageTable);
            _regs.currentRegisters.P = ProgramAddress;
            _regs.runState = Registers.STATE.RUN;
        }

        private NDBusRTC FindRtc()
        {
            var devices = _machine.Bus.GetIODevices16();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is NDBusRTC rtc) return rtc;
            }

            Assert.Fail("the machine has no clock card on its bus");
            return null!;
        }

        [Test]
        public void Run_GivesTheSchedulerOneTickForEachFinishedInstruction()
        {
            StartJumpToSelf();
            long ticksBefore = _machine.DeviceScheduler!.CurrentTick;
            long instructionsBefore = _cpu.TotalInstructionsExecuted;
            long cyclesBefore = _cpu.TotalCycles;

            long ran = _machine.Run(1000);

            Assert.That(ran, Is.EqualTo(1000), "Run returns the instructions it ran");
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(ProgramAddress), "the program is a jump to itself");
            Assert.That(_cpu.TotalInstructionsExecuted - instructionsBefore, Is.EqualTo(1000), "instructions counted by the CPU");
            Assert.That(_cpu.TotalCycles - cyclesBefore, Is.EqualTo(1000), "one tick per instruction");
            Assert.That(_machine.DeviceScheduler.CurrentTick - ticksBefore, Is.EqualTo(1000), "scheduler ticks fed by Run");
        }

        [Test]
        public void Run_WithAHaltedCpu_RunsNothingAndTimeStandsStill()
        {
            // The CPU's own halt (the old emulator's StopCpu): run state HALT.
            _cpu.StopCpu();
            Assert.That(_regs.runState, Is.EqualTo(Registers.STATE.HALT));
            long ticksBefore = _machine.DeviceScheduler!.CurrentTick;

            long ran = _machine.Run(100);

            Assert.That(ran, Is.EqualTo(0));
            Assert.That(_machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticksBefore), "no instruction, no time for the cards");
            Assert.That(_cpu.StopMode, Is.Not.EqualTo(StopMode.NONE), "the CPU says why it stands still");
            Assert.That(_machine.RunState, Is.Not.EqualTo(MachineRunState.Running));
        }

        [Test]
        public void ClockCard_GetsOneClockForEachInstruction()
        {
            StartJumpToSelf();
            NDBusRTC rtc = FindRtc();
            Assert.That(rtc.WallClockPacing, Is.False, "the test environment counts clocks, not host time");

            // "Clear real-time clock counter": the next pulse comes exactly one period later.
            rtc.Write(RtcClearCounter, 0);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(0));

            _machine.Run(RtcClocksPerPulse - 1);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(0),
                "one instruction before the period is over there is no pulse yet");

            _machine.Run(1);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(RtcReadyForTransfer),
                "the pulse comes with the instruction that completes the period");
        }

        /// <summary>
        /// The ND-500 page wait trial gets its call from the scheduler, once every 512 instructions
        /// (the rate the ND-100 CPU made it at itself until 2026-12-29), however many ND-500s are
        /// attached. When the trial is off, which is the normal case, there is no call at all.
        /// </summary>
        [Test]
        public void PageWaitTrial_IsCalledEvery512Instructions_AndOnlyWhenSwitchedOn()
        {
            StartJumpToSelf();
            _machine.RegisterNd500PageWaitClock(trialIsOn: false);
            long before = Nd500CpuProcessBridge.s_pollCallCount;
            _machine.Run(5120);
            Assert.That(Nd500CpuProcessBridge.s_pollCallCount - before, Is.EqualTo(0), "trial off");

            _machine.RegisterNd500PageWaitClock(trialIsOn: true);
            _machine.RegisterNd500PageWaitClock(trialIsOn: true);   // a second ND-500
            _machine.Run(1);   // the scheduler calls a new part once at its first tick, and then at its own rate
            before = Nd500CpuProcessBridge.s_pollCallCount;
            _machine.Run(5120);
            Assert.That(Nd500CpuProcessBridge.s_pollCallCount - before, Is.EqualTo(10), "5120 instructions, one call for each 512");
        }
    }
}
