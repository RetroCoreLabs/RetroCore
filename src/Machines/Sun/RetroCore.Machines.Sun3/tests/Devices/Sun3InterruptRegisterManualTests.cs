//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Sun3.Devices;

namespace RetroCore.Machines.Sun3.Tests.Devices
{
    /// <summary>
    /// Checks <see cref="Sun3InterruptRegister"/> against the Sun-3 Architecture Manual 2.0, interrupt
    /// register, and the 3/60 CPU board manual.
    /// </summary>
    [TestFixture]
    public class Sun3InterruptRegisterManualTests
    {
        private Sun3InterruptRegister _register = null!;

        /// <summary>
        /// A register after a reset.
        /// </summary>
        [SetUp]
        public void SetUp() => _register = new Sun3InterruptRegister();

        private void Write(int value) => _register.WriteByte(Sun3InterruptRegister.OBIO_BASE, (byte)value);

        /// <summary>
        /// The clock request stands after the clock chip let go of its line, until the enable bit is written 0.
        /// </summary>
        /// <param name="enable">
        /// The enable bit.
        /// </param>
        /// <param name="level">
        /// The level of the request.
        /// </param>
        [TestCase(Sun3InterruptRegister.IREG_CLOCK_ENAB_5, 5)]
        [TestCase(Sun3InterruptRegister.IREG_CLOCK_ENAB_7, 7)]
        public void ClockRequest_StandsUntilItsEnableBitIsCleared(byte enable, int level)
        {
            Write(1 | enable);
            _register.SetClockPending(true);
            _register.SetClockPending(false);
            Assert.That(_register.LastIplDriven, Is.EqualTo(level));

            Write(1);
            Assert.That(_register.LastIplDriven, Is.Zero);
            Write(1 | enable);
            Assert.That(_register.LastIplDriven, Is.Zero, "the old request is gone");
            _register.SetClockPending(true);
            Assert.That(_register.LastIplDriven, Is.EqualTo(level));
        }

        /// <summary>
        /// A clock tick with both enable bits off leaves nothing behind.
        /// </summary>
        [Test]
        public void ClockRequest_IsNotKeptWhileDisabled()
        {
            Write(1);
            _register.SetClockPending(true);
            _register.SetClockPending(false);
            Write(0xA1);
            Assert.That(_register.LastIplDriven, Is.Zero);
        }

        /// <summary>
        /// The master enable holds back every level, the memory error at level 7 too.
        /// </summary>
        [Test]
        public void MasterEnable_HoldsBackEveryLevel()
        {
            Write(0xBE);
            _register.SetMemoryErrorPending(true);
            _register.SetSccConsolePending(true);
            _register.SetVideoPending(true);
            _register.SetLancePending(true);
            _register.SetScsiPending(true);
            _register.SetClockPending(true);
            Assert.That(_register.LastIplDriven, Is.Zero);

            Write(0xBF);
            Assert.That(_register.LastIplDriven, Is.EqualTo(7));
        }

        /// <summary>
        /// Every source has its level; taking the highest away shows the next one.
        /// </summary>
        [Test]
        public void Levels_StepDownOneByOne()
        {
            Write(0x3F); // all but the clock at level 7
            _register.SetMemoryErrorPending(true);
            _register.SetSccKeyboardPending(true);
            _register.SetVideoPending(true);
            _register.SetClockPending(true);
            _register.SetClockPending(false);
            Assert.That(_register.LastIplDriven, Is.EqualTo(7), "memory error");
            _register.SetMemoryErrorPending(false);
            Assert.That(_register.LastIplDriven, Is.EqualTo(6), "serial chips");
            _register.SetSccKeyboardPending(false);
            Assert.That(_register.LastIplDriven, Is.EqualTo(5), "clock");
            Write(0x1F);
            Assert.That(_register.LastIplDriven, Is.EqualTo(4), "video");
            Write(0x0F);
            Assert.That(_register.LastIplDriven, Is.EqualTo(3), "software 3");
            Write(0x07);
            Assert.That(_register.LastIplDriven, Is.EqualTo(2), "software 2");
            Write(0x03);
            Assert.That(_register.LastIplDriven, Is.EqualTo(1), "software 1");
            _register.SetLancePending(true);
            Assert.That(_register.LastIplDriven, Is.EqualTo(3), "Ethernet");
            _register.SetLancePending(false);
            _register.SetScsiPending(true);
            Assert.That(_register.LastIplDriven, Is.EqualTo(2), "SCSI");
        }

        /// <summary>
        /// A reset clears the register and the kept clock request.
        /// </summary>
        [Test]
        public void Reset_ClearsTheRegisterAndTheClockRequest()
        {
            Write(0x81);
            _register.SetClockPending(true);
            _register.SetClockPending(false);
            _register.Reset();
            Assert.That(_register.Register, Is.Zero);
            Write(0x81);
            Assert.That(_register.LastIplDriven, Is.Zero);
        }
    }
}
