//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerTerminal
{
    /// <summary>
    /// Line timing and the optional send / receive FIFOs of the ND terminal (console) card.
    /// </summary>
    /// <remarks>
    /// One character takes start + data + parity + stop bits at the baud rate. A real 9600 bit/s
    /// console with 7 data bits and 2 stop bits takes about 1.04 ms, which is 528 machine ticks.
    /// TPE SYNC-MODEM B00 depends on that time (DOCS/TPE_SyncModem_B00_Delay_Race_2026-11-23.md).
    /// The card uses that time only when built with ND_TERMINAL_LINE_TIMING; by default it waits the
    /// old fixed time (full speed). The timing tests use LineTicks, so they hold in both builds.
    /// </remarks>
    [TestFixture]
    public class TestNDBusTerminal
    {
        // Register offsets (matching the internal enum Register)
        const int ReadInputData = 0;
        const int ReadInputStatus = 2;
        const int WriteInputControl = 3;
        const int WriteData = 5;
        const int ReadOutputStatus = 6;

        const ushort ReadyForTransfer = 1 << 3;

        // Input control: bits 11-12 = 01 is 7 data bits; bit 13 = 0 is two stop bits
        const ushort Control7Data2Stop = 1 << 11;

        NDBusTerminal _term = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _term = new NDBusTerminal(1);
            _term.Write(WriteInputControl, Control7Data2Stop);
        }

        /// <summary>
        /// 9600 bit/s, 7 data bits, no parity, 2 stop bits = 10 bits = 528 ticks.
        /// </summary>
        [Test]
        public void CharacterTicks_9600_7Data2Stop_Is528()
        {
            Assert.That(_term.CharacterTicks, Is.EqualTo(528));
        }

        /// <summary>
        /// Half the baud rate doubles the character time.
        /// </summary>
        [Test]
        public void CharacterTicks_4800_IsTwice9600()
        {
            _term.BaudRate = 4800;
            Assert.That(_term.CharacterTicks, Is.EqualTo(1057));
        }

        /// <summary>
        /// Without a FIFO the transmitter is busy for one character time after each write.
        /// </summary>
        [Test]
        public void NoFifo_TransmitterBusyForOneCharacterTime()
        {
            int ticks = _term.LineTicks;
            _term.Write(WriteData, 'A');
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.EqualTo(0), "busy right after the write");

            Tick(ticks - 5);
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.EqualTo(0), "still busy before one character time");

            Tick(10);
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "ready after one character time");
        }

        /// <summary>
        /// A send FIFO of 4 stays ready for three writes, is full at the fourth, and frees a place
        /// one character time later.
        /// </summary>
        [Test]
        public void TxFifo_ReadyUntilFull_ThenEmptiesAtLineSpeed()
        {
            _term.TransmitFifoSize = 4;
            int ticks = _term.LineTicks;

            _term.Write(WriteData, 'A');
            _term.Write(WriteData, 'B');
            _term.Write(WriteData, 'C');
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "3 of 4 used: still ready");

            _term.Write(WriteData, 'D');
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.EqualTo(0), "4 of 4 used: full");

            Tick(ticks + 5);
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "one character has gone out");

            _term.Write(WriteData, 'E');
            Assert.That(_term.Read(ReadOutputStatus) & ReadyForTransfer, Is.EqualTo(0), "full again");
        }

        /// <summary>
        /// Without a receive FIFO the next typed character reaches the CPU one character time after the
        /// previous one was read.
        /// </summary>
        [Test]
        public void NoRxFifo_NextCharacterOneCharacterTimeLater()
        {
            int ticks = _term.LineTicks;
            _term.KeysPressed("AB");

            Tick(ticks + 2);
            Assert.That(_term.Read(ReadInputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "first character arrived");
            Assert.That(_term.Read(ReadInputData) & 0x7F, Is.EqualTo('A'));

            Tick(2);
            Assert.That(_term.Read(ReadInputStatus) & ReadyForTransfer, Is.EqualTo(0), "second not yet on the line");

            Tick(ticks);
            Assert.That(_term.Read(ReadInputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "second arrived");
            Assert.That(_term.Read(ReadInputData) & 0x7F, Is.EqualTo('B'));
        }

        /// <summary>
        /// With a receive FIFO, characters that arrived while the CPU was busy are ready at once.
        /// </summary>
        [Test]
        public void RxFifo_WaitingCharacterReadyAtOnce()
        {
            _term.ReceiveFifoSize = 8;
            int ticks = _term.LineTicks;
            _term.KeysPressed("AB");

            Tick(2 * ticks + 2);
            Assert.That(_term.Read(ReadInputData) & 0x7F, Is.EqualTo('A'));

            Tick(1);
            Assert.That(_term.Read(ReadInputStatus) & ReadyForTransfer, Is.Not.EqualTo(0), "B waited in the FIFO");
            Assert.That(_term.Read(ReadInputData) & 0x7F, Is.EqualTo('B'));
        }

        private void Tick(int count)
        {
            for (int i = 0; i < count; i++)
                _term.Clock();
        }
    }
}
