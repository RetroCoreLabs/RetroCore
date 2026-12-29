//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// A card that is plugged in after the machine was made (the floppy, the terminals and the
    /// disks of every set-up: <c>CreateAndRegisterDevice</c>) gets its time and its interrupt
    /// lines like the cards the machine starts with.
    /// </summary>
    /// <remarks>
    /// What must hold, read in the old code: the old machine walked its whole card list after
    /// every instruction (<c>ClockIODevices</c>), and that list was made again each time a card
    /// was added, so a new card was called from the next instruction on and its interrupt bits
    /// were in the value handed to the CPU. Here the scheduler calls the cards, so a new card
    /// needs a clock of its own and a connection to the interrupt lines.
    /// The fault these tests were written for: the clocks were given out once, in the
    /// constructor, and a card added later stood still. The TPE test floppy then never booted:
    /// the bootstrap waited for the floppy card for ever.
    /// </remarks>
    [TestFixture]
    public class ND100MachineLateCardTests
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
        /// number on purpose: the old emulator's figure (10150 clocks for 20 ms), not taken
        /// from the machine's constant.
        /// </summary>
        private const int RtcClocksPerPulse = 10150;

        /// <summary>Interrupt level of a terminal card's input side.</summary>
        private const byte TerminalInputLevel = 12;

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

        private NDBusTerminal PlugInTerminal(byte number)
        {
            NDBusDeviceBase card = _machine.CreateAndRegisterDevice("TERM", number);
            Assert.That(card, Is.InstanceOf<NDBusTerminal>(), "the machine made a terminal card");
            return (NDBusTerminal)card;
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
        public void CardPluggedInLater_GetsItsClock()
        {
            NDBusTerminal terminal = PlugInTerminal(5);
            StartJumpToSelf();

            // A key waits in the card's input queue until the card's Clock takes it: nothing
            // else takes it out.
            terminal.KeysPressed("A");
            Assert.That(terminal.DiagInputQueueLength, Is.EqualTo(1));

            // The card takes a key once per character time of its line (LineTicks clocks).
            _machine.Run(terminal.LineTicks + 1);

            Assert.That(terminal.DiagInputQueueLength, Is.EqualTo(0),
                "the card's Clock was called and took the key");
        }

        [Test]
        public void CardPluggedInLater_ItsInterruptLineReachesTheCpu()
        {
            NDBusTerminal terminal = PlugInTerminal(5);
            Assert.That(_machine.AggregatedInterruptBits & (1 << TerminalInputLevel), Is.EqualTo(0));

            terminal.SetInterruptBit(TerminalInputLevel, true);
            Assert.That(_machine.AggregatedInterruptBits & (1 << TerminalInputLevel), Is.EqualTo(1 << TerminalInputLevel),
                "the card asks on level 12 and the line into the CPU shows it");

            terminal.SetInterruptBit(TerminalInputLevel, false);
            Assert.That(_machine.AggregatedInterruptBits & (1 << TerminalInputLevel), Is.EqualTo(0),
                "the card lets go and the line follows");
        }

        [Test]
        public void TwoCardsPluggedInLater_BothGetTheirClock()
        {
            NDBusTerminal first = PlugInTerminal(5);
            NDBusTerminal second = PlugInTerminal(6);
            StartJumpToSelf();

            first.KeysPressed("A");
            second.KeysPressed("B");

            int clocks = first.LineTicks > second.LineTicks ? first.LineTicks : second.LineTicks;
            _machine.Run(clocks + 1);

            Assert.That(first.DiagInputQueueLength, Is.EqualTo(0), "first card");
            Assert.That(second.DiagInputQueueLength, Is.EqualTo(0), "second card");
        }

        [Test]
        public void PluggingInACard_DoesNotGiveTheOtherCardsASecondClock()
        {
            PlugInTerminal(5);
            StartJumpToSelf();
            NDBusRTC rtc = FindRtc();
            Assert.That(rtc.WallClockPacing, Is.False, "the test environment counts clocks, not host time");

            // "Clear real-time clock counter": the next pulse comes exactly one period later.
            rtc.Write(RtcClearCounter, 0);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(0));

            _machine.Run(RtcClocksPerPulse - 1);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(0),
                "one instruction before the period is over there is no pulse yet: the clock card still gets one clock per instruction");

            _machine.Run(1);
            Assert.That(rtc.Read(RtcReadStatus) & RtcReadyForTransfer, Is.EqualTo(RtcReadyForTransfer),
                "the pulse comes with the instruction that completes the period");
        }
    }
}
