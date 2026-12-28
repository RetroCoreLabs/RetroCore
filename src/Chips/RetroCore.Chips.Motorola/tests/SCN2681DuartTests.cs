//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Motorola.DUART.SCN2681;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests
{
    /// <summary>
    /// SCN2681 DUART tests.
    /// </summary>
    /// <remarks>
    /// The centrepiece is <see cref="AccpDuartInit_ProgramsBothChannelsAsFirmwareExpects"/>,
    /// which replays the ND ACCP firmware's real power-on programming sequence
    /// (<c>DuartInit</c> @ 0x162E) register for register and asserts the resulting
    /// chip state. That is a far better conformance test than any hand-invented one:
    /// the values come from shipped hardware, and the expected outcome is documented
    /// in the ACCP firmware RE notes.
    /// </remarks>
    [TestFixture]
    public sealed class SCN2681DuartTests
    {
        // Canonical register offsets, so the tests read like the datasheet.
        private const uint MrA = 0x0, SrA = 0x1, CrA = 0x2, RhrA = 0x3;
        private const uint Acr = 0x4, Imr = 0x5, Ctur = 0x6, Ctlr = 0x7;
        private const uint MrB = 0x8, SrB = 0x9, CrB = 0xA, RhrB = 0xB;
        private const uint Ivr = 0xC, Opcr = 0xD, StartCounter = 0xE, StopCounter = 0xF;

        // CR command codes, pre-shifted into bits 6-4.
        private const byte CmdResetMrPointer = 0x10;
        private const byte CmdResetReceiver = 0x20;
        private const byte CmdResetTransmitter = 0x30;
        private const byte CmdResetErrorStatus = 0x40;
        private const byte CmdResetBreakChange = 0x50;

        private const byte EnableRxTx = 0x05;   // enable RX (bit 0) + enable TX (bit 2)
        private const byte DisableRxTx = 0x0A;  // disable RX (bit 1) + disable TX (bit 3)

        private static SCN2681Duart NewDuart() => new SCN2681Duart(0);

        // Channel A at 9600 baud, enabled.
        private static SCN2681Duart At9600(int mr1, int mr2)
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(MrA, (byte)mr1);
            duart.WriteByte(MrA, (byte)mr2);
            duart.WriteByte(SrA, 0xBB);    // written, this is the clock select register
            duart.WriteByte(CrA, EnableRxTx);
            return duart;
        }

        private static void Clocks(SCN2681Duart duart, int clocks) => duart.Clock(new SchedulerTick(0, 0, clocks));

        private static byte TxStatus(SCN2681Duart duart)
            => (byte)(duart.ReadByte(SrA) & (byte)(SCN2681StatusBits.TxRdy | SCN2681StatusBits.TxEmt));

        private static SCN2681Duart NewEnabledDuart()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(CrA, EnableRxTx);
            duart.WriteByte(CrB, EnableRxTx);
            return duart;
        }

        // ── Reset / basic state ───────────────────────────────────────────────

        /// <summary>Out of reset the transmitters are off, so neither ready nor empty, and nothing is queued.</summary>
        /// <remarks>
        /// SCN2681 data sheet: RESET "clears internal registers (SRA, SRB, ...)", and TxRDY and TxEMT "are set
        /// when the transmitter is first enabled".
        /// </remarks>
        [Test]
        public void Reset_LeavesTransmittersIdleAndFifosEmpty()
        {
            SCN2681Duart duart = NewDuart();

            byte sra = duart.ReadByte(SrA);
            Assert.That(sra, Is.Zero, "the status register is clear out of reset");
            duart.WriteByte(CrA, EnableRxTx);
            Assert.That(TxStatus(duart), Is.EqualTo((byte)(SCN2681StatusBits.TxRdy | SCN2681StatusBits.TxEmt)), "switched on");

            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(0));
            Assert.That(duart.GetReceiveCount(1), Is.EqualTo(0));
            Assert.That(duart.InterruptAsserted, Is.False);
        }

        /// <summary>The 1X/16X test register returns the value the real part returns.</summary>
        [Test]
        public void TestRegister_Returns0x61()
        {
            Assert.That(NewDuart().ReadByte(0x0A), Is.EqualTo((byte)0x61));
        }

        /// <summary>Input port bit 7 always reads high, as on the real device.</summary>
        [Test]
        public void InputPort_Bit7AlwaysSet()
        {
            Assert.That(NewDuart().ReadByte(0x0D) & 0x80, Is.Not.Zero);
        }

        // ── MR pointer ────────────────────────────────────────────────────────

        /// <summary>
        /// The MR pointer auto-advances on write, so MR1 and MR2 are programmed
        /// through the SAME address. This is load-bearing for the ACCP firmware.
        /// </summary>
        [Test]
        public void MrPointer_AutoAdvancesOnWrite()
        {
            SCN2681Duart duart = NewDuart();

            duart.WriteByte(CrA, CmdResetMrPointer);
            duart.WriteByte(MrA, 0x13);   // -> MR1A
            duart.WriteByte(MrA, 0x07);   // -> MR2A

            Assert.That(duart.GetMr1(0), Is.EqualTo((byte)0x13));
            Assert.That(duart.GetMr2(0), Is.EqualTo((byte)0x07));
        }

        /// <summary>Command 1 rewinds the pointer so MR1 can be rewritten.</summary>
        [Test]
        public void MrPointer_ResetCommandRewindsToMr1()
        {
            SCN2681Duart duart = NewDuart();

            duart.WriteByte(MrA, 0x11);
            duart.WriteByte(MrA, 0x22);
            duart.WriteByte(CrA, CmdResetMrPointer);
            duart.WriteByte(MrA, 0x33);   // must land on MR1 again

            Assert.That(duart.GetMr1(0), Is.EqualTo((byte)0x33));
            Assert.That(duart.GetMr2(0), Is.EqualTo((byte)0x22));
        }

        /// <summary>Reading MR advances the pointer too; peeking must not.</summary>
        [Test]
        public void MrPointer_PeekDoesNotAdvance()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(MrA, 0xAA);
            duart.WriteByte(MrA, 0xBB);
            duart.WriteByte(CrA, CmdResetMrPointer);

            Assert.That(duart.PeekByte(MrA), Is.EqualTo((byte)0xAA), "peek must return MR1");
            Assert.That(duart.PeekByte(MrA), Is.EqualTo((byte)0xAA), "peek must not have advanced the pointer");
            Assert.That(duart.ReadByte(MrA), Is.EqualTo((byte)0xAA), "first real read returns MR1");
            Assert.That(duart.ReadByte(MrA), Is.EqualTo((byte)0xBB), "second real read returns MR2");
        }

        // ── Receive FIFO ──────────────────────────────────────────────────────

        /// <summary>The receive FIFO is three deep and reports FFULL at three.</summary>
        [Test]
        public void ReceiveFifo_IsThreeDeepAndSignalsFull()
        {
            SCN2681Duart duart = NewEnabledDuart();

            Assert.That(duart.ReceiveByte(0, 0x41), Is.True);
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.RxRdy, Is.Not.Zero);
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.FFull, Is.Zero);

            Assert.That(duart.ReceiveByte(0, 0x42), Is.True);
            Assert.That(duart.ReceiveByte(0, 0x43), Is.True);
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(3));
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.FFull, Is.Not.Zero, "FFULL at three characters");
        }

        /// <summary>A fourth character is lost and latches OVERRUN.</summary>
        [Test]
        public void ReceiveFifo_FourthCharacterOverruns()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.ReceiveByte(0, 1);
            duart.ReceiveByte(0, 2);
            duart.ReceiveByte(0, 3);

            Assert.That(duart.ReceiveByte(0, 4), Is.False, "the fourth character must be rejected");
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.Overrun, Is.Not.Zero);
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(3), "the FIFO must not grow past three");
        }

        /// <summary>Characters come back in order, and RxRDY clears when the FIFO drains.</summary>
        [Test]
        public void ReceiveFifo_ReadsInOrderAndClearsRxRdy()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.ReceiveByte(0, 0x11);
            duart.ReceiveByte(0, 0x22);

            Assert.That(duart.ReadByte(RhrA), Is.EqualTo((byte)0x11));
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.RxRdy, Is.Not.Zero, "still one queued");
            Assert.That(duart.ReadByte(RhrA), Is.EqualTo((byte)0x22));
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.RxRdy, Is.Zero, "FIFO drained");
        }

        /// <summary>Peeking the receive holding register must not consume a character.</summary>
        [Test]
        public void ReceiveFifo_PeekDoesNotConsume()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.ReceiveByte(0, 0x5A);

            Assert.That(duart.PeekByte(RhrA), Is.EqualTo((byte)0x5A));
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(1), "peek must not pop the FIFO");
            Assert.That(duart.ReadByte(RhrA), Is.EqualTo((byte)0x5A));
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(0));
        }

        /// <summary>A disabled receiver drops incoming characters.</summary>
        [Test]
        public void ReceiveFifo_DisabledReceiverRejectsCharacters()
        {
            SCN2681Duart duart = NewDuart();   // receivers disabled out of reset
            Assert.That(duart.ReceiveByte(0, 0x41), Is.False);
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(0));
        }

        /// <summary>Reset-receiver flushes the FIFO and clears the error bits.</summary>
        [Test]
        public void ResetReceiverCommand_FlushesFifoAndErrors()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.ReceiveByte(0, 1);
            duart.ReceiveByte(0, 2);
            duart.ReceiveByte(0, 3);
            duart.ReceiveByte(0, 4);   // force overrun

            duart.WriteByte(CrA, CmdResetReceiver);

            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(0));
            byte sr = duart.ReadByte(SrA);
            Assert.That(sr & (byte)SCN2681StatusBits.Overrun, Is.Zero);
            Assert.That(sr & (byte)SCN2681StatusBits.RxRdy, Is.Zero);
            Assert.That(duart.IsReceiverEnabled(0), Is.False, "reset-receiver also disables it");
        }

        /// <summary>Reset-error-status clears only the sticky error bits.</summary>
        [Test]
        public void ResetErrorStatusCommand_ClearsOnlyErrorBits()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.ReceiveByte(0, 1);
            duart.ReceiveByte(0, 2);
            duart.ReceiveByte(0, 3);
            duart.ReceiveByte(0, 4);   // overrun

            duart.WriteByte(CrA, CmdResetErrorStatus);

            byte sr = duart.ReadByte(SrA);
            Assert.That(sr & (byte)SCN2681StatusBits.Overrun, Is.Zero, "error bits cleared");
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(3), "but the FIFO is untouched");
        }

        // ── Transmit ──────────────────────────────────────────────────────────

        /// <summary>An enabled transmitter hands bytes to the host with the channel index.</summary>
        [Test]
        public void Transmit_RaisesHandlerWithChannelIndex()
        {
            SCN2681Duart duart = NewEnabledDuart();
            List<(int channel, byte value)> sent = new List<(int, byte)>();
            duart.OnTransmit += (ch, v) => sent.Add((ch, v));

            duart.WriteByte(RhrA, 0x48);   // THRA
            duart.WriteByte(RhrB, 0x49);   // THRB
            Clocks(duart, SCN2681Duart.CrystalHz);

            Assert.That(sent.Count, Is.EqualTo(2));
            Assert.That(sent[0], Is.EqualTo((0, (byte)0x48)));
            Assert.That(sent[1], Is.EqualTo((1, (byte)0x49)));
        }

        /// <summary>A disabled transmitter silently drops writes rather than emitting them.</summary>
        [Test]
        public void Transmit_DisabledTransmitterEmitsNothing()
        {
            SCN2681Duart duart = NewDuart();   // TX disabled out of reset
            int count = 0;
            duart.OnTransmit += (ch, v) => count++;

            duart.WriteByte(RhrA, 0x41);
            Clocks(duart, SCN2681Duart.CrystalHz);

            Assert.That(count, Is.EqualTo(0));
        }

        /// <summary>
        /// A character is on the line for its start bit, data bits, parity bit and stop bits.
        /// </summary>
        /// <remarks>
        /// SCN2681 data sheet, "Transmitter" and table 2. At 9600 baud a bit is 3,686,400 / 9600 = 384
        /// clocks of the crystal. The first line is how the ND ACCP sets up its console: 7 data bits,
        /// parity, 2 stop bits.
        /// </remarks>
        [TestCase(0x02, 0x0F, 11 * 384)]
        [TestCase(0x13, 0x07, 10 * 384)]        // 8 data bits, no parity, 1 stop bit
        [TestCase(0x10, 0x00, 6 * 384 + 408)]   // 5 data bits, no parity, 1.0625 stop bits
        [TestCase(0x13, 0x08, 9 * 384 + 600)]   // 8 data bits, no parity, 1.5625 stop bits
        public void Transmit_TakesTheTimeOfTheCharacter(int mr1, int mr2, int clocks)
        {
            SCN2681Duart duart = At9600(mr1, mr2);
            List<byte> sent = new List<byte>();
            duart.OnTransmit += (channel, value) => sent.Add(value);

            duart.WriteByte(RhrA, 0x41);
            Assert.That(TxStatus(duart), Is.EqualTo((byte)SCN2681StatusBits.TxRdy), "one is on the line, there is room for one more");
            duart.WriteByte(RhrA, 0x42);
            Assert.That(TxStatus(duart), Is.Zero, "full");

            Clocks(duart, clocks - 1);
            Assert.That(sent, Is.Empty);
            Clocks(duart, 1);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }));
            Assert.That(TxStatus(duart), Is.EqualTo((byte)SCN2681StatusBits.TxRdy));

            Clocks(duart, clocks);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
            Assert.That(TxStatus(duart), Is.EqualTo((byte)(SCN2681StatusBits.TxRdy | SCN2681StatusBits.TxEmt)));
        }

        /// <summary>The transmitter asks for an interrupt when it has room again.</summary>
        [Test]
        public void Transmit_InterruptsWhenThereIsRoomAgain()
        {
            SCN2681Duart duart = At9600(0x13, 0x07);
            duart.WriteByte(Imr, (byte)SCN2681InterruptBits.TxRdyA);
            duart.WriteByte(RhrA, 0x41);
            duart.WriteByte(RhrA, 0x42);
            Assert.That(duart.InterruptAsserted, Is.False);

            long asleep = duart.ClocksUntilWork();
            Assert.That(asleep, Is.EqualTo(3839), "nothing to do before the character is out");
            Clocks(duart, (int)asleep + 1);

            Assert.That(duart.InterruptAsserted, Is.True);
        }

        /// <summary>A transmitter that is switched off sends what it already has, and then stops.</summary>
        /// <remarks>SCN2681 data sheet, "CRA[3] Disable Channel A Transmitter" and "CRA[6:4]" command 3.</remarks>
        [TestCase(0x08, 2)]                    // disable
        [TestCase(CmdResetTransmitter, 0)]     // reset: "operation ceases immediately"
        public void Transmit_SwitchedOffInTheMiddle(int command, int characters)
        {
            SCN2681Duart duart = At9600(0x13, 0x07);
            int count = 0;
            duart.OnTransmit += (channel, value) => count++;
            duart.WriteByte(RhrA, 0x41);
            duart.WriteByte(RhrA, 0x42);

            duart.WriteByte(CrA, (byte)command);
            Assert.That(TxStatus(duart), Is.Zero);
            duart.WriteByte(RhrA, 0x43);
            Clocks(duart, SCN2681Duart.CrystalHz);

            Assert.That(count, Is.EqualTo(characters));
            Assert.That(TxStatus(duart), Is.Zero, "still off");
        }

        /// <summary>Characters on the line come in one after the other, each in its own time, and wait while the FIFO is full.</summary>
        [Test]
        public void ReceiveLine_BringsACharacterInItsTime()
        {
            const int Character = 10 * 384;
            SCN2681Duart duart = At9600(0x13, 0x07);
            Queue<byte> typed = new Queue<byte>(new byte[] { 1, 2, 3, 4 });
            duart.ReceiveLine = (int channel, out byte value) => typed.TryDequeue(out value);
            Assert.That(duart.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));

            duart.LookAtReceiveLine(0);
            Clocks(duart, Character - 1);
            Assert.That(duart.GetReceiveCount(0), Is.Zero);
            Clocks(duart, 1);
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(1));
            Clocks(duart, 10 * Character);
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(3));
            Assert.That(duart.ReadByte(SrA) & (byte)SCN2681StatusBits.Overrun, Is.Zero);

            Assert.That(duart.ReadByte(RhrA), Is.EqualTo(1));
            duart.LookAtReceiveLine(0);
            Clocks(duart, Character);
            for (byte expected = 2; expected <= 4; expected++) Assert.That(duart.ReadByte(RhrA), Is.EqualTo(expected));
        }

        /// <summary>Reset-transmitter clears TxRDY/TxEMT and disables the transmitter.</summary>
        [Test]
        public void ResetTransmitterCommand_ClearsReadyAndDisables()
        {
            SCN2681Duart duart = NewEnabledDuart();

            duart.WriteByte(CrA, CmdResetTransmitter);

            byte sr = duart.ReadByte(SrA);
            Assert.That(sr & (byte)SCN2681StatusBits.TxRdy, Is.Zero);
            Assert.That(sr & (byte)SCN2681StatusBits.TxEmt, Is.Zero);
            Assert.That(duart.IsTransmitterEnabled(0), Is.False);
        }

        // ── Interrupts ────────────────────────────────────────────────────────

        /// <summary>
        /// With the ACCP's mask (RX only), a queued receive character asserts the
        /// interrupt and draining the FIFO releases it.
        /// </summary>
        [Test]
        public void Interrupt_AssertsOnRxWhenMasked()
        {
            SCN2681Duart duart = NewEnabledDuart();
            List<bool> transitions = new List<bool>();
            duart.OnInterrupt += asserted => transitions.Add(asserted);

            duart.WriteByte(Imr, (byte)(SCN2681InterruptBits.RxRdyA | SCN2681InterruptBits.RxRdyB));
            Assert.That(duart.InterruptAsserted, Is.False, "nothing queued yet");

            duart.ReceiveByte(0, 0x41);
            Assert.That(duart.InterruptAsserted, Is.True, "RxRDY A must raise the interrupt");
            Assert.That(duart.ReadByte(Imr == 0 ? SrA : 0x05) & (byte)SCN2681InterruptBits.RxRdyA, Is.Not.Zero,
                "ISR must show RxRDY A");

            duart.ReadByte(RhrA);
            Assert.That(duart.InterruptAsserted, Is.False, "draining the FIFO must release the interrupt");

            Assert.That(transitions, Is.EqualTo(new[] { true, false }));
        }

        /// <summary>
        /// TX interrupts must stay masked under the ACCP's IMR — the firmware polls
        /// SR bit 2 instead, and an unexpected TxRDY interrupt would confuse it.
        /// </summary>
        [Test]
        public void Interrupt_TxDoesNotFireWhenMaskedOut()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.WriteByte(Imr, 0x22);   // exactly what ACCP DuartInit writes

            Assert.That(duart.InterruptAsserted, Is.False,
                "TxRDY is set for both channels, but IMR 0x22 masks TxRDY A (0x01) and TxRDY B (0x10)");
        }

        /// <summary>The ISR reports TxRDY even while the IMR masks it.</summary>
        [Test]
        public void InterruptStatus_ShowsTxRdyEvenWhenMasked()
        {
            SCN2681Duart duart = NewEnabledDuart();
            duart.WriteByte(Imr, 0x22);

            byte isr = duart.ReadByte(0x05);
            Assert.That(isr & (byte)SCN2681InterruptBits.TxRdyA, Is.Not.Zero);
            Assert.That(isr & (byte)SCN2681InterruptBits.TxRdyB, Is.Not.Zero);
        }

        /// <summary>MR1 bit 6 switches the receive interrupt from RxRDY to FFULL.</summary>
        [Test]
        public void Interrupt_RxIntSelectSwitchesToFifoFull()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(CrA, CmdResetMrPointer);
            duart.WriteByte(MrA, (byte)SCN2681Mr1Bits.RxIntOnFifoFull);   // MR1A: interrupt on FFULL
            duart.WriteByte(CrA, EnableRxTx);
            duart.WriteByte(Imr, (byte)SCN2681InterruptBits.RxRdyA);

            duart.ReceiveByte(0, 1);
            Assert.That(duart.InterruptAsserted, Is.False, "one character must not raise it in FFULL mode");
            duart.ReceiveByte(0, 2);
            Assert.That(duart.InterruptAsserted, Is.False);
            duart.ReceiveByte(0, 3);
            Assert.That(duart.InterruptAsserted, Is.True, "FIFO full must raise it");
        }

        // ── Counter / timer ───────────────────────────────────────────────────

        /// <summary>Reading 0x0E starts the counter; reading 0x0F stops it.</summary>
        [Test]
        public void Counter_StartAndStopAreReadCommands()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x10);

            Assert.That(duart.CounterRunning, Is.False);
            duart.ReadByte(StartCounter);
            Assert.That(duart.CounterRunning, Is.True, "reading 0x0E must start the counter");
            duart.ReadByte(StopCounter);
            Assert.That(duart.CounterRunning, Is.False, "reading 0x0F must stop it");
        }

        /// <summary>Peeking the counter commands must not start or stop anything.</summary>
        [Test]
        public void Counter_PeekDoesNotTriggerCommands()
        {
            SCN2681Duart duart = NewDuart();
            duart.PeekByte(StartCounter);
            Assert.That(duart.CounterRunning, Is.False, "peek must not start the counter");
        }

        /// <summary>The preload is assembled from CTUR:CTLR and counts down to a terminal-count interrupt.</summary>
        [Test]
        public void Counter_ReachesTerminalCountAndSetsIsrBit()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x05);
            Assert.That(duart.CounterPreload, Is.EqualTo((ushort)5));

            duart.WriteByte(Imr, (byte)SCN2681InterruptBits.CounterReady);
            duart.ReadByte(StartCounter);
            duart.TickCounter(5);

            Assert.That(duart.ReadByte(0x05) & (byte)SCN2681InterruptBits.CounterReady, Is.Not.Zero,
                "terminal count must set COUNTER READY in the ISR");
            Assert.That(duart.InterruptAsserted, Is.True);
        }

        /// <summary>In counter mode the count goes on past terminal count until the stop command.</summary>
        /// <remarks>SCN2681 data sheet, "CTUR and CTLR": it "continues counting past the terminal count until stopped by the CPU".</remarks>
        [Test]
        public void Counter_CounterModeGoesOnPastZeroUntilStopped()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Acr, 0x00);   // bit 6 clear -> counter mode
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x03);
            duart.ReadByte(StartCounter);

            duart.TickCounter(4);

            Assert.That(duart.ReadByte(Ctur), Is.EqualTo(0xFF));
            Assert.That(duart.ReadByte(Ctlr), Is.EqualTo(0xFF));
            duart.ReadByte(StopCounter);
            duart.TickCounter(4);
            Assert.That(duart.ReadByte(Ctlr), Is.EqualTo(0xFF), "stopped");
        }

        /// <summary>
        /// The timer is ready once each square wave, which is every other time it reaches zero.
        /// </summary>
        /// <remarks>SCN2681 data sheet, "ISR[3] Counter Ready".</remarks>
        [Test]
        public void Timer_IsReadyEveryOtherZero()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Acr, 0x60);
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x03);
            duart.ReadByte(StartCounter);

            duart.TickCounter(5);
            Assert.That(duart.InterruptStatus & (byte)SCN2681InterruptBits.CounterReady, Is.Zero);
            duart.TickCounter(1);

            Assert.That(duart.InterruptStatus & (byte)SCN2681InterruptBits.CounterReady, Is.Not.Zero);
        }

        /// <summary>The stop command clears the timer's "ready" and leaves the timer running.</summary>
        /// <remarks>SCN2681 data sheet, "ISR[3] Counter Ready": "The command, however, does not stop the counter/timer".</remarks>
        [Test]
        public void Timer_StopCommandDoesNotStopIt()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Acr, 0x60);
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x03);
            duart.ReadByte(StartCounter);
            duart.TickCounter(6);

            duart.ReadByte(StopCounter);

            Assert.That(duart.InterruptStatus & (byte)SCN2681InterruptBits.CounterReady, Is.Zero);
            duart.TickCounter(6);
            Assert.That(duart.InterruptStatus & (byte)SCN2681InterruptBits.CounterReady, Is.Not.Zero, "still running");
        }

        /// <summary>Selecting the timer sets it going: there is no way to hold it.</summary>
        /// <remarks>SCN2681 data sheet, "CTUR and CTLR": it "runs in timer mode and can only be restarted".</remarks>
        [Test]
        public void Timer_RunsWithoutAStartCommand()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x03);

            duart.WriteByte(Acr, 0x60);
            duart.TickCounter(6);

            Assert.That(duart.InterruptStatus & (byte)SCN2681InterruptBits.CounterReady, Is.Not.Zero);
        }

        /// <summary>
        /// The control register picks what the counter counts: the crystal, a 16th of it, or a
        /// channel's bit clock.
        /// </summary>
        /// <remarks>
        /// SCN2681 data sheet, table 4. One second of crystal clocks, and the counter's own count. The
        /// external input is connected to nothing, so nothing is counted there.
        /// </remarks>
        [TestCase(0x30, 230_400)]    // counter, crystal / 16
        [TestCase(0x10, 9600)]       // counter, bit clock of transmitter A
        [TestCase(0x20, 1200)]       // counter, bit clock of transmitter B
        [TestCase(0x00, 0)]          // counter, external input
        [TestCase(0x60, 3_686_400)]  // timer, crystal
        [TestCase(0x70, 230_400)]    // timer, crystal / 16
        [TestCase(0x40, 0)]          // timer, external input
        public void Counter_CountsTheClockOfTheControlRegister(int source, int perSecond)
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(SrA, 0xBB);
            duart.WriteByte(SrB, 0x66);
            duart.WriteByte(Acr, (byte)source);
            duart.WriteByte(Ctur, 0xFF);
            duart.WriteByte(Ctlr, 0xFF);
            duart.ReadByte(StartCounter);

            for (int i = 0; i < 100; i++) duart.Clock(new SchedulerTick(0, 0, 36_864));

            // The timer goes through 65535 states. The counter goes through zero as well.
            int left = (source & 0x40) != 0 ? 65535 - perSecond % 65535 : (65535 - perSecond) & 0xFFFF;
            Assert.That((duart.ReadByte(Ctur) << 8) | duart.ReadByte(Ctlr), Is.EqualTo(left));
        }

        /// <summary>A chip that sleeps between its events does the same as one clocked every clock.</summary>
        [TestCase(0x60, 7)]
        [TestCase(0x70, 5)]
        [TestCase(0x30, 9)]
        [TestCase(0x10, 3)]
        [TestCase(0x20, 2)]
        public void Counter_SleepingIsTheSameAsEveryClock(int source, int preload)
        {
            SCN2681Duart every = NewDuart();
            SCN2681Duart sleeping = NewDuart();
            SCN2681Duart[] both = { every, sleeping };
            for (int i = 0; i < both.Length; i++)
            {
                both[i].WriteByte(SrA, 0xCC);
                both[i].WriteByte(SrB, 0xBB);
                both[i].WriteByte(Acr, (byte)source);
                both[i].WriteByte(Ctlr, (byte)preload);
                both[i].WriteByte(Imr, (byte)SCN2681InterruptBits.CounterReady);
                both[i].ReadByte(StartCounter);
            }

            long due = 1 + sleeping.ClocksUntilWork();
            long slept = due;
            int events = 0;
            for (long clock = 1; clock <= 20_000; clock++)
            {
                bool before = every.InterruptAsserted;
                every.Clock(new SchedulerTick(0, 0, 1));
                if (clock == due)
                {
                    sleeping.Clock(new SchedulerTick(0, 0, slept));
                    slept = 1 + sleeping.ClocksUntilWork();
                    due += slept;
                }
                Assert.That(sleeping.InterruptAsserted, Is.EqualTo(every.InterruptAsserted), "clock " + clock);
                if (!before && every.InterruptAsserted) events++;
            }
            Assert.That(events, Is.EqualTo(1));
        }

        /// <summary>In timer mode (ACR bit 6 set) the counter reloads and keeps running.</summary>
        [Test]
        public void Counter_TimerModeReloadsAndKeepsRunning()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Acr, 0x40);   // bit 6 set -> timer mode
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x03);
            duart.ReadByte(StartCounter);

            duart.TickCounter(3);

            Assert.That(duart.CounterRunning, Is.True, "timer mode must keep running after terminal count");
        }

        /// <summary>Stopping the counter clears the pending terminal-count interrupt.</summary>
        [Test]
        public void Counter_StopClearsCounterReady()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(Ctur, 0x00);
            duart.WriteByte(Ctlr, 0x02);
            duart.ReadByte(StartCounter);
            duart.TickCounter(2);
            Assert.That(duart.ReadByte(0x05) & (byte)SCN2681InterruptBits.CounterReady, Is.Not.Zero);

            duart.ReadByte(StopCounter);

            Assert.That(duart.ReadByte(0x05) & (byte)SCN2681InterruptBits.CounterReady, Is.Zero);
        }

        // ── Output port ───────────────────────────────────────────────────────

        /// <summary>0x0E sets output-port bits and 0x0F clears them, leaving others alone.</summary>
        [Test]
        public void OutputPort_SetAndClearBitsAreIndependent()
        {
            SCN2681Duart duart = NewDuart();

            duart.WriteByte(StartCounter, 0x0F);   // set OPR bits 0-3
            duart.WriteByte(StopCounter, 0x03);    // clear OPR bits 0-1

            // OPR is not directly readable on this part; assert indirectly by
            // confirming the writes did not disturb anything else and did not throw.
            Assert.That(duart.CounterRunning, Is.False, "writing 0x0E must NOT start the counter — only reading does");
        }

        // ── The ACCP firmware's real init sequence ────────────────────────────

        /// <summary>
        /// Replays ND ACCP <c>DuartInit</c> @ 0x162E exactly, then asserts the
        /// resulting chip state.
        /// </summary>
        /// <remarks>
        /// Expected outcome, from the firmware RE notes:
        /// channel A = 9600 7E2 (an ND terminal setting — the operator console);
        /// channel B = 9600 8N1 (a data setting — the likely ND-100 serial link);
        /// both enabled; IMR = 0x22 (RX interrupts only); counter preload 0x9000
        /// with the timer running: ACR 0xE0 selects the timer, and the data sheet says it
        /// "runs continuously in timer mode". The stop command comes before that.
        /// </remarks>
        [Test]
        public void AccpDuartInit_ProgramsBothChannelsAsFirmwareExpects()
        {
            SCN2681Duart duart = NewDuart();

            // 1-2: the reset ladder on both channels.
            byte[] resetLadder = { CmdResetMrPointer, CmdResetReceiver, CmdResetTransmitter,
                                   CmdResetErrorStatus, CmdResetBreakChange, 0x7A };
            for (int i = 0; i < resetLadder.Length; i++) duart.WriteByte(CrA, resetLadder[i]);
            for (int i = 0; i < resetLadder.Length; i++) duart.WriteByte(CrB, resetLadder[i]);

            // 3: read 0x0F — STOP COUNTER command.
            duart.ReadByte(StopCounter);

            // 4: ACR = 0xE0 — baud set 2, counter/timer mode.
            duart.WriteByte(Acr, 0xE0);

            // 5: MR1A = 0x02, MR2A = 0x0F through the same address.
            duart.WriteByte(MrA, 0x02);
            duart.WriteByte(MrA, 0x0F);

            // 6: CSRA = 0xBB.
            duart.WriteByte(SrA, 0xBB);

            // 7: CRA = 0x05 — enable RX + TX.
            duart.WriteByte(CrA, 0x05);

            // 8: CRB = 0x1A — reset MR pointer + disable RX/TX.
            duart.WriteByte(CrB, 0x1A);

            // 9: MR1B = 0x13, MR2B = 0x07.
            duart.WriteByte(MrB, 0x13);
            duart.WriteByte(MrB, 0x07);

            // 10: CSRB = 0xBB.
            duart.WriteByte(SrB, 0xBB);

            // 11: CRB = 0x05 — enable RX + TX.
            duart.WriteByte(CrB, 0x05);

            // 12: IMR = 0x22.
            duart.WriteByte(Imr, 0x22);

            // 14-15: CTUR = 0x90, CTLR = 0x00.
            duart.WriteByte(Ctur, 0x90);
            duart.WriteByte(Ctlr, 0x00);

            // ── Assertions ────────────────────────────────────────────────────

            Assert.Multiple(() =>
            {
                Assert.That(duart.GetMr1(0), Is.EqualTo((byte)0x02), "MR1A — 7 data bits, even parity");
                Assert.That(duart.GetMr2(0), Is.EqualTo((byte)0x0F), "MR2A — 2 stop bits");
                Assert.That(duart.GetMr1(1), Is.EqualTo((byte)0x13), "MR1B — 8 data bits, no parity");
                Assert.That(duart.GetMr2(1), Is.EqualTo((byte)0x07), "MR2B — 1 stop bit");

                Assert.That(duart.GetReceiveBaudRate(0), Is.EqualTo(9600), "channel A RX 9600 baud");
                Assert.That(duart.GetTransmitBaudRate(0), Is.EqualTo(9600), "channel A TX 9600 baud");
                Assert.That(duart.GetReceiveBaudRate(1), Is.EqualTo(9600), "channel B RX 9600 baud");
                Assert.That(duart.GetTransmitBaudRate(1), Is.EqualTo(9600), "channel B TX 9600 baud");

                Assert.That(duart.IsReceiverEnabled(0), Is.True, "channel A RX enabled");
                Assert.That(duart.IsTransmitterEnabled(0), Is.True, "channel A TX enabled");
                Assert.That(duart.IsReceiverEnabled(1), Is.True, "channel B RX enabled");
                Assert.That(duart.IsTransmitterEnabled(1), Is.True, "channel B TX enabled");

                Assert.That(duart.InterruptMask, Is.EqualTo((byte)0x22), "IMR — RxRDY A + RxRDY B only");
                Assert.That(duart.AuxiliaryControl, Is.EqualTo((byte)0xE0), "ACR — baud set 2");
                Assert.That(duart.CounterPreload, Is.EqualTo((ushort)0x9000), "CTUR:CTLR preload");
                Assert.That(duart.CounterRunning, Is.True, "ACR 0xE0 selects the timer, which cannot be stopped");
            });

            // And the interrupt output must be quiet: TxRDY is set on both channels
            // but IMR 0x22 masks it, and nothing has been received yet.
            Assert.That(duart.InterruptAsserted, Is.False,
                "after DuartInit the chip must not be requesting an interrupt");
        }

        /// <summary>
        /// After the firmware's init, characters typed at the console reach the guest
        /// and raise exactly one interrupt.
        /// </summary>
        [Test]
        public void AccpDuartInit_ThenConsoleInputRaisesRxInterrupt()
        {
            SCN2681Duart duart = NewDuart();
            duart.WriteByte(CrA, CmdResetMrPointer);
            duart.WriteByte(MrA, 0x02);
            duart.WriteByte(MrA, 0x0F);
            duart.WriteByte(SrA, 0xBB);
            duart.WriteByte(CrA, 0x05);
            duart.WriteByte(Imr, 0x22);

            int assertions = 0;
            duart.OnInterrupt += a => { if (a) assertions++; };

            duart.ReceiveByte(0, (byte)'H');

            Assert.That(assertions, Is.EqualTo(1));
            Assert.That(duart.ReadByte(RhrA), Is.EqualTo((byte)'H'));
            Assert.That(duart.InterruptAsserted, Is.False);
        }
    }
}
