//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The interrupt input of the SuperSPARC: a new level reaches the processor after its three-clock
    /// synchronizer ("The Viking Microprocessor User Documentation", Sun 800-4510-02, in front of 7.5).
    /// </summary>
    [TestFixture]
    public class SuperSparcInterruptInputTests
    {
        private SuperSparcInterruptInput _input = null!;
        private int _level;
        private int _changes;

        [SetUp]
        public void SetUp()
        {
            _input = new SuperSparcInterruptInput();
            _input.LevelPresented += OnLevel;
            _level = 0;
            _changes = 0;
        }

        private void OnLevel(int level)
        {
            _level = level;
            _changes++;
        }

        private void Clocks(int count)
        {
            _input.Clock(new SchedulerTick(0, 0, count));
        }

        [Test]
        public void ALevel_ArrivesOnTheThirdClock()
        {
            _input.Apply(9, clocksIntoInstruction: 0);
            Clocks(1);
            Clocks(1);
            Assert.That(_level, Is.EqualTo(0));
            Clocks(1);
            Assert.That(_level, Is.EqualTo(9));
        }

        // The clocks the running instruction has already waited come first: they are not yet counted by
        // the scheduler when the level changes.
        [Test]
        public void TheWaitsOfTheRunningInstruction_AreNotSpentTwice()
        {
            _input.Apply(9, clocksIntoInstruction: 40);
            Clocks(42);
            Assert.That(_level, Is.EqualTo(0));
            Clocks(1);
            Assert.That(_level, Is.EqualTo(9));
        }

        // A level that goes away within the three clocks is never seen.
        [Test]
        public void AShortPulse_IsNotSeen()
        {
            _input.Apply(9, clocksIntoInstruction: 0);
            Clocks(2);
            _input.Apply(0, clocksIntoInstruction: 0);
            Clocks(10);
            Assert.That(_changes, Is.EqualTo(0));
        }

        // The chip sleeps while nothing changes and says when it must run.
        [Test]
        public void ClocksUntilWork_NamesTheThirdClock()
        {
            Assert.That(_input.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
            _input.Apply(9, clocksIntoInstruction: 0);
            Assert.That(_input.ClocksUntilWork(), Is.EqualTo(2));
            Clocks(3);
            Assert.That(_input.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void Reset_TakesTheLevelAway()
        {
            _input.Apply(9, clocksIntoInstruction: 0);
            Clocks(3);
            _input.Reset();
            Assert.That(_level, Is.EqualTo(0));
        }
    }
}
