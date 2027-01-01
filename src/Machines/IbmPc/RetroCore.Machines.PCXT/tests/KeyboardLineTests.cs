//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The serial line from the keyboard to port A of the PC/XT: when a scan code may come, and what clears it.
    /// </summary>
    /// <remarks>
    /// Source: IBM Personal Computer XT Technical Reference, March 1986, page 4-5 (drawing of the interface) and
    /// pages 4-32 and 4-33 (clock and data signals).
    /// </remarks>
    [TestFixture]
    public sealed class KeyboardLineTests
    {
        private const double MicrosecondsPerCycle = 1.0 / 4.77;
        private const byte Running = 0x48, Clear = 0xC8, ClockLow = 0x08;

        private readonly List<byte> _codes = new List<byte>();
        private PcXtMachine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _codes.Clear();
            _machine = new PcXtMachine();
            _machine.OnScanCodeDelivered += code => _codes.Add(code);

            // JMP to itself at 0100:0000, with interrupts off: the time goes on and nobody touches port 61h.
            _machine.Bus.WriteMemory(0x1000, 0xEB);
            _machine.Bus.WriteMemory(0x1001, 0xFE);
            _machine.Intel8086.Registers.State.CS = 0x0100;
            _machine.Intel8086.Registers.State.IP = 0;
            _machine.Intel8086.Registers.State.IF = false;
            _machine.Ppi.WritePort(0x61, Running);
        }

        [TearDown]
        public void TearDown() => _machine.Dispose();

        // The pulse INT 09h gives: bit 7 high, and back.
        private void ClearCode()
        {
            _machine.Ppi.WritePort(0x61, Clear);
            _machine.Ppi.WritePort(0x61, Running);
        }

        private void Wait(double microseconds)
        {
            long end = _machine.Intel8086.TotalCycles + (long)(microseconds / MicrosecondsPerCycle);
            while (_machine.Intel8086.TotalCycles < end) _machine.Run(1);
        }

        // Microseconds until the given number of codes has come.
        private double TimeUntil(int count)
        {
            long start = _machine.Intel8086.TotalCycles;
            while (_codes.Count < count)
            {
                _machine.Run(1);
                Assert.That(_machine.Intel8086.TotalCycles - start, Is.LessThan(1_000_000), "the code never comes");
            }

            return (_machine.Intel8086.TotalCycles - start) * MicrosecondsPerCycle;
        }

        // The interrupt requests the 8259 has (OCW3 0Ah, then a read).
        private bool KeyboardRequest()
        {
            _machine.Pic.WritePort(0x20, 0x0A);
            return (_machine.Pic.ReadPort(0x20) & 0x02) != 0;
        }

        /// <summary>
        /// A code stays until it is cleared. Reading port 60h does not clear it.
        /// </summary>
        [Test]
        public void Code_StaysUntilTheClear()
        {
            _machine.SendKeyScanCode(0x1E);
            _machine.SendKeyScanCode(0x9E);
            for (int i = 0; i < 10; i++)
            {
                Assert.That(_machine.Ppi.ReadPort(0x60), Is.EqualTo(0x1E));
                Wait(1_000);
            }

            Assert.That(_codes, Is.EqualTo(new byte[] { 0x1E }));
            ClearCode();
            Assert.That(_machine.Ppi.ReadPort(0x60), Is.Zero);
        }

        /// <summary>
        /// The next code comes after the answer time and nine bits. The limits of the manual: 60 and nine times 25
        /// microseconds with 5 between two pulses, and 120 and nine times 50 with the clock low as long as high.
        /// </summary>
        [Test]
        public void NextCode_TakesTheTimeOfNineBits()
        {
            _machine.SendKeyScanCode(0x1E);
            _machine.SendKeyScanCode(0x9E);
            ClearCode();
            double time = TimeUntil(2);
            Assert.That(time, Is.InRange(60 + (9 * 25) + (8 * 5), 120 + (9 * 100)), "what the manual allows");
            Assert.That(time, Is.EqualTo(765).Within(10), "the middle of the times of the manual");
            Assert.That(_machine.Ppi.ReadPort(0x60), Is.EqualTo(0x9E));
        }

        /// <summary>
        /// Every code of a row needs its own time.
        /// </summary>
        [Test]
        public void EveryCode_NeedsItsOwnTime()
        {
            for (byte code = 1; code <= 5; code++) _machine.SendKeyScanCode(code);
            for (int count = 2; count <= 5; count++)
            {
                ClearCode();
                Assert.That(TimeUntil(count), Is.GreaterThan(325), "code " + count);
            }

            Assert.That(_codes, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
        }

        /// <summary>
        /// A key pressed while a code is on its way comes behind it.
        /// </summary>
        [Test]
        public void KeyPressedWhileACodeIsSent_ComesAfterIt()
        {
            _machine.SendKeyScanCode(0x2A);
            _machine.SendKeyScanCode(0x1E);
            ClearCode();
            Wait(100);
            _machine.SendKeyScanCode(0x9E);
            TimeUntil(2);
            ClearCode();
            TimeUntil(3);
            Assert.That(_codes, Is.EqualTo(new byte[] { 0x2A, 0x1E, 0x9E }));
        }

        /// <summary>
        /// A key pressed right after the clear, with nothing in the buffer, cannot be there at once.
        /// </summary>
        [Test]
        public void KeyPressedRightAfterTheClear_NeedsItsTimeToo()
        {
            _machine.SendKeyScanCode(0x1E);
            ClearCode();
            _machine.SendKeyScanCode(0x9E);
            Assert.That(_codes, Has.Count.EqualTo(1));
            Assert.That(TimeUntil(2), Is.GreaterThan(325));
        }

        /// <summary>
        /// After the line has been free for a while a key is there at once.
        /// </summary>
        [Test]
        public void KeyOnAFreeLine_IsThereAtOnce()
        {
            _machine.SendKeyScanCode(0x1E);
            ClearCode();
            Wait(2_000);
            _machine.SendKeyScanCode(0x9E);
            Assert.That(_codes, Has.Count.EqualTo(2));
        }

        /// <summary>
        /// "If the host system forces the 'clock' line to an inactive level, keyboard transmission is inhibited."
        /// </summary>
        [Test]
        public void NothingIsSent_WhileTheClockLineIsLow()
        {
            _machine.SendKeyScanCode(0x1E);
            _machine.SendKeyScanCode(0x9E);
            ClearCode();
            Wait(500);
            _machine.Ppi.WritePort(0x61, ClockLow);
            Wait(5_000);
            _machine.SendKeyScanCode(0x1F);
            Assert.That(_codes, Has.Count.EqualTo(1));
            _machine.Ppi.WritePort(0x61, Running);
            Assert.That(TimeUntil(2), Is.GreaterThan(325), "the code is sent from its first bit");
            ClearCode();
            TimeUntil(3);
            Assert.That(_codes, Is.EqualTo(new byte[] { 0x1E, 0x9E, 0x1F }));
        }

        /// <summary>
        /// A key on a free line waits too while the clock line is low.
        /// </summary>
        [Test]
        public void KeyOnAFreeLine_WaitsForTheClockLine()
        {
            _machine.Ppi.WritePort(0x61, ClockLow);
            _machine.SendKeyScanCode(0x1E);
            Wait(5_000);
            Assert.That(_codes, Is.Empty);
            _machine.Ppi.WritePort(0x61, Running);
            TimeUntil(1);
            Assert.That(_codes, Is.EqualTo(new byte[] { 0x1E }));
        }

        /// <summary>
        /// Bit 7 alone clears the register and the request, whatever bit 6 says.
        /// </summary>
        [Test]
        public void Clear_DropsTheCodeAndTheRequest()
        {
            _machine.SendKeyScanCode(0x1E);
            Assert.That(KeyboardRequest(), Is.True);
            _machine.Ppi.WritePort(0x61, 0x88);
            Assert.That(_machine.Ppi.ReadPort(0x60), Is.Zero);
            Assert.That(KeyboardRequest(), Is.False);
        }

        /// <summary>
        /// A code that stood in port A when the machine was reset does not block the first key after it.
        /// </summary>
        [Test]
        public void KeyAfterAReset_RaisesItsInterrupt()
        {
            _machine.SendKeyScanCode(0x1E);
            _machine.Reset();
            ClearCode();
            Assert.That(KeyboardRequest(), Is.False);
            _machine.SendKeyScanCode(0x1F);
            Assert.That(KeyboardRequest(), Is.True);
            Assert.That(_machine.Ppi.ReadPort(0x60), Is.EqualTo(0x1F));
        }
    }
}
