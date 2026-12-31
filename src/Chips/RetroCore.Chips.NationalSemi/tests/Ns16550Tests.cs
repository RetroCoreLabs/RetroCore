//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.NationalSemi;
using NUnit.Framework;

namespace RetroCore.Chips.NationalSemi.Tests;

/// <summary>
/// NS16550A / NS16450 registers, FIFO, interrupt priorities, loopback (PC16550D data sheet).
/// </summary>
[TestFixture]
public class Ns16550Tests
{
    private const uint Base = 0x1000_0000;
    private const uint THR = 0, RBR = 0, IER = 1, IIR = 2, FCR = 2, LCR = 3, MCR = 4, LSR = 5, MSR = 6, SCR = 7;

    private Ns16550 _uart = null!;
    private List<byte> _sent = null!;
    private bool _intr;

    [SetUp]
    public void SetUp()
    {
        _uart = new Ns16550(Base, 0x100);
        _sent = new List<byte>();
        _uart.OnTransmit += _sent.Add;
        _uart.OnInterruptChanged += level => _intr = level;
        _intr = false;
    }

    [Test]
    public void AfterReset_LsrSaysTransmitterEmpty_IirSaysNothingPending()
    {
        Assert.That(R(LSR), Is.EqualTo(0x60));
        Assert.That(R(IIR), Is.EqualTo(0x01));
        Assert.That(R(IER), Is.EqualTo(0));
        Assert.That(R(LCR), Is.EqualTo(0));
    }

    [Test]
    public void ThrWrite_SendsTheByte()
    {
        W(THR, 0x41);
        W(THR, 0x0A);
        Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x0A }));
        Assert.That(R(LSR) & 0x60, Is.EqualTo(0x60));
    }

    [Test]
    public void Dlab_SwitchesOffsets0And1ToTheDivisorLatch()
    {
        W(LCR, 0x83);
        W(0, 0x12);
        W(1, 0x34);
        Assert.That(R(0), Is.EqualTo(0x12));
        Assert.That(R(1), Is.EqualTo(0x34));
        Assert.That(_sent, Is.Empty, "a DLL write is not a transmit");
        W(LCR, 0x03);
        Assert.That(R(IER), Is.EqualTo(0));
    }

    [Test]
    public void Registers_RepeatEveryEightBytes()
    {
        W(SCR, 0x5A);
        Assert.That(_uart.ReadByte(Base + 8 + SCR), Is.EqualTo(0x5A));
    }

    [Test]
    public void Receive_NoFifo_SetsDataReady_SecondByteOverruns()
    {
        _uart.Receive(1);
        Assert.That(R(LSR) & 0x01, Is.EqualTo(1));
        Assert.That(_uart.CanReceive, Is.False);
        _uart.Receive(2);
        Assert.That(R(LSR) & 0x02, Is.EqualTo(2), "overrun");
        Assert.That(R(LSR) & 0x02, Is.EqualTo(0), "reading LSR cleared it");
        Assert.That(R(RBR), Is.EqualTo(2), "the new byte overwrote the old");
        Assert.That(R(LSR) & 0x01, Is.EqualTo(0));
    }

    [Test]
    public void Fifo_KeepsSixteenBytes_InOrder()
    {
        W(FCR, 0x01);
        Assert.That(R(IIR) & 0xC0, Is.EqualTo(0xC0));
        for (int i = 0; i < 16; i++) _uart.Receive((byte)i);
        Assert.That(_uart.CanReceive, Is.False);
        _uart.Receive(99);
        Assert.That(R(LSR) & 0x02, Is.EqualTo(2), "17th byte lost, overrun");
        for (int i = 0; i < 16; i++) Assert.That(R(RBR), Is.EqualTo(i));
        Assert.That(R(LSR) & 0x01, Is.EqualTo(0));
    }

    [Test]
    public void Fifo_ReceiveInterrupt_WaitsForTheTriggerLevel()
    {
        W(FCR, 0x41);   // FIFO on, trigger 4
        W(IER, 0x01);
        for (int i = 0; i < 3; i++) _uart.Receive((byte)i);
        Assert.That(_intr, Is.False);
        _uart.Receive(3);
        Assert.That(_intr, Is.True);
        Assert.That(R(IIR), Is.EqualTo(0xC4));
        R(RBR);
        Assert.That(_intr, Is.False, "below the trigger again");
    }

    [Test]
    public void FcrRxReset_EmptiesTheFifo()
    {
        W(FCR, 0x01);
        _uart.Receive(1);
        W(FCR, 0x03);
        Assert.That(R(LSR) & 0x01, Is.EqualTo(0));
    }

    [Test]
    public void ThrEmptyInterrupt_RaisedOnEnable_ClearedByReadingIir()
    {
        W(IER, 0x02);
        Assert.That(_intr, Is.True, "THR is empty when the interrupt is enabled");
        Assert.That(R(IIR), Is.EqualTo(0x02));
        Assert.That(_intr, Is.False, "reading IIR cleared it");
        W(THR, 0x41);
        Assert.That(_intr, Is.True, "THR empty again after the byte left");
    }

    [Test]
    public void PeekIir_KeepsTheThrEmptyInterrupt_ThatAReadClears()
    {
        W(IER, 0x02);
        Assert.That(P(IIR), Is.EqualTo(0x02));
        Assert.That(P(IIR), Is.EqualTo(0x02), "a peek did not clear it");
        Assert.That(_intr, Is.True);
        Assert.That(R(IIR), Is.EqualTo(0x02));
        Assert.That(P(IIR), Is.EqualTo(0x01), "the read cleared it");
    }

    [Test]
    public void PeekRbrLsrMsr_ShowWhatAReadWould_AndChangeNothing()
    {
        W(IER, 0x0D);   // receive, line status and modem status interrupts
        _uart.Receive(1);
        _uart.Receive(2);   // overrun
        _uart.SetModemInputs(true, false, false, false);
        for (int i = 0; i < 2; i++)
        {
            Assert.That(P(RBR), Is.EqualTo(2), "peek " + i);
            Assert.That(P(LSR) & 0x03, Is.EqualTo(0x03), "data ready and overrun, peek " + i);
            Assert.That(P(MSR) & 0x11, Is.EqualTo(0x11), "CTS and its delta, peek " + i);
        }
        Assert.That(_intr, Is.True, "the peeks cleared no interrupt");

        // The same reads done for real clear what the data sheet says they clear.
        Assert.That(R(LSR) & 0x03, Is.EqualTo(0x03));
        Assert.That(P(LSR) & 0x03, Is.EqualTo(0x01), "overrun cleared, data still ready");
        Assert.That(R(MSR) & 0x11, Is.EqualTo(0x11));
        Assert.That(P(MSR) & 0x11, Is.EqualTo(0x10), "delta cleared, CTS still on");
        Assert.That(R(RBR), Is.EqualTo(2));
        Assert.That(P(LSR) & 0x01, Is.EqualTo(0), "the byte was taken");
    }

    [Test]
    public void PeekRbr_WithTheFifoOn_DoesNotAdvanceIt()
    {
        W(FCR, 0x01);
        _uart.Receive(7);
        _uart.Receive(8);
        Assert.That(P(RBR), Is.EqualTo(7));
        Assert.That(P(RBR), Is.EqualTo(7));
        Assert.That(R(RBR), Is.EqualTo(7));
        Assert.That(R(RBR), Is.EqualTo(8));
        Assert.That(P(LSR) & 0x01, Is.EqualTo(0));
    }

    // The COM1 state measured under SCO Xenix 386 2.3.4 while its modem dialer runs (2026-11-21):
    // IER 07, LCR 03 (8N1), MCR 0B, no FIFO. PC16550D data sheet, Table IV: received data
    // available is priority 2, reset by reading RBR; THR empty is priority 3, reset by reading
    // IIR (when it is the source) or writing THR. INTRPT is one line, high while any enabled
    // source is pending, so a byte that arrives while another source holds it high adds no edge.
    [Test]
    public void ReceiveInterrupt_EveryByteRaisesTheLine_WhenNothingElseIsPending()
    {
        W(LCR, 0x03);
        W(MCR, 0x0B);
        W(IER, 0x07);
        Assert.That(R(IIR), Is.EqualTo(0x02), "THR empty is pending after the enable");
        Assert.That(_intr, Is.False, "reading IIR cleared the THR-empty interrupt");
        int rises = 0;
        _uart.OnInterruptChanged += level => { if (level) rises++; };
        for (int i = 0; i < 6; i++)
        {
            _uart.Receive(0x0D);
            Assert.That(_intr, Is.True, "byte " + i + " raises the line");
            Assert.That(R(IIR), Is.EqualTo(0x04), "byte " + i + ": IIR says received data");
            Assert.That(R(RBR), Is.EqualTo(0x0D));
            Assert.That(_intr, Is.False, "byte " + i + ": reading RBR drops the line");
        }
        Assert.That(rises, Is.EqualTo(6));
    }

    [Test]
    public void ReceiveInterrupt_WhileThrEmptyIsPending_TheLineStaysHigh_UntilBothAreServed()
    {
        W(LCR, 0x03);
        W(MCR, 0x0B);
        W(IER, 0x07);   // THR empty pending, line high
        Assert.That(_intr, Is.True);
        _uart.Receive(0x0D);
        Assert.That(_intr, Is.True);
        Assert.That(R(IIR), Is.EqualTo(0x04), "received data beats THR empty");
        Assert.That(R(RBR), Is.EqualTo(0x0D));
        Assert.That(_intr, Is.True, "THR empty still holds the line");
        Assert.That(R(IIR), Is.EqualTo(0x02));
        Assert.That(_intr, Is.False, "reading IIR with THR empty as the source clears it");
        Assert.That(R(LSR) & 0x01, Is.EqualTo(0), "no byte left behind");
    }

    [Test]
    public void InterruptPriority_LineStatusBeatsReceiveBeatsThrEmpty()
    {
        W(IER, 0x07);
        _uart.Receive(1);
        _uart.Receive(2);   // overrun
        Assert.That(R(IIR), Is.EqualTo(0x06), "line status first");
        R(LSR);
        Assert.That(R(IIR), Is.EqualTo(0x04), "then received data");
        R(RBR);
        Assert.That(R(IIR), Is.EqualTo(0x02), "then THR empty");
    }

    [Test]
    public void Loopback_SendsToItsOwnReceiver_AndModemOutputsBecomeInputs()
    {
        W(MCR, 0x10 | 0x01 | 0x02);   // loop, DTR, RTS
        W(THR, 0x77);
        Assert.That(_sent, Is.Empty);
        Assert.That(R(RBR), Is.EqualTo(0x77));
        int msr = R(MSR);
        Assert.That(msr & 0x30, Is.EqualTo(0x30), "CTS from RTS, DSR from DTR");
        Assert.That(msr & 0x03, Is.EqualTo(0x03), "both changed");
        Assert.That(R(MSR) & 0x0F, Is.EqualTo(0), "reading MSR cleared the deltas");
    }

    [Test]
    public void Loopback_CutsOffTheSerialInput()
    {
        W(MCR, 0x10);
        Assert.That(_uart.CanReceive, Is.False);
        _uart.Receive(5);
        Assert.That(R(LSR) & 0x01, Is.EqualTo(0));
    }

    [Test]
    public void McrUpperBits_ReadZero()
    {
        W(MCR, 0xFF);
        Assert.That(R(MCR), Is.EqualTo(0x1F));
    }

    [Test]
    public void Ns16450_HasNoFifos()
    {
        Ns16550 uart = new Ns16550(Base, 8, Ns16550Variant.Ns16450);
        uart.WriteByte(Base + FCR, 0x01);
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0x01));
    }

    [Test]
    public void Reset_KeepsDivisorAndScratch()
    {
        W(LCR, 0x80);
        W(0, 0x0C);
        W(LCR, 0);
        W(SCR, 0x99);
        _uart.Reset();
        Assert.That(R(SCR), Is.EqualTo(0x99));
        W(LCR, 0x80);
        Assert.That(R(0), Is.EqualTo(0x0C));
    }

    // ── Receive-FIFO character timeout (PC16550D "FIFO Interrupt Mode Operation") ──
    // The clock runs at the crystal rate, so one tick is one crystal clock. Divisor 2, 8N1:
    // 10 bits x 16 clocks x 2 = 320 clocks per character, 1280 for four.

    [Test]
    public void Timeout_AfterFourCharacterTimes_IirSaysC_ReadClearsIt()
    {
        Ns16550 uart = Timed(out ulong[] now);
        uart.Receive(0x41);
        Assert.That(uart.NextDeadline, Is.EqualTo(1280ul));

        now[0] = 1279;
        uart.Update();
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0xC1), "not yet: below the trigger level of 8");

        now[0] = 1280;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True);
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0xCC), "character timeout");

        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x41));
        Assert.That(uart.InterruptAsserted, Is.False);
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0xC1));
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue), "FIFO empty: no timer");
    }

    [Test]
    public void Timeout_EachReceivedByteStartsTheFourCharacterTimesAgain()
    {
        Ns16550 uart = Timed(out ulong[] now);
        uart.Receive(0x41);
        now[0] = 1000;
        uart.Receive(0x42);
        now[0] = 1280;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False);
        Assert.That(uart.NextDeadline, Is.EqualTo(2280ul));
    }

    [Test]
    public void Timeout_ReadingOneOfTwoBytes_StartsTheTimerAgain()
    {
        Ns16550 uart = Timed(out ulong[] now);
        uart.Receive(0x41);
        uart.Receive(0x42);
        now[0] = 1280;
        uart.Update();
        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x41));
        Assert.That(uart.InterruptAsserted, Is.False, "the read clears the timeout");
        Assert.That(uart.NextDeadline, Is.EqualTo(2560ul));

        now[0] = 2560;
        uart.Update();
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0xCC), "the byte left over times out again");
    }

    [Test]
    public void Timeout_ReceiveDataAtTheTriggerLevelIsReportedFirst()
    {
        Ns16550 uart = Timed(out ulong[] now);
        for (int i = 0; i < 8; i++) uart.Receive((byte)i);
        now[0] = 1280;
        uart.Update();
        Assert.That(uart.ReadByte(Base + IIR), Is.EqualTo(0xC4));
    }

    // Four characters of N bits at divisor 1: 4 x N x 16 clocks.
    [TestCase(0x03, 640ul)]     // 8N1: 10 bits
    [TestCase(0x0C, 544ul)]     // 5 bits, parity, 1.5 stop bits: 8.5 bits
    [TestCase(0x0F, 768ul)]     // 8 bits, parity, 2 stop bits: 12 bits
    public void Timeout_CharacterTimeFollowsLcr(int lcr, ulong expected)
    {
        Ns16550 uart = Timed(out _, (byte)lcr, 1);
        uart.Receive(0x41);
        Assert.That(uart.NextDeadline, Is.EqualTo(expected));
    }

    [Test]
    public void Timeout_TimeSourceAtAnotherRate_RoundsUp()
    {
        // 1280 crystal clocks at 3.6864 MHz is 3472.2 ticks of a 10 MHz clock.
        ulong[] now = new ulong[1];
        Ns16550 uart = new Ns16550(Base, 0x100, Ns16550Variant.Ns16550A, 0, () => now[0], 10_000_000, 3_686_400);
        Program(uart, 0x03, 2);
        uart.Receive(0x41);
        Assert.That(uart.NextDeadline, Is.EqualTo(3473ul));
    }

    [Test]
    public void Timeout_DivisorZero_NoTimer()
    {
        Ns16550 uart = Timed(out _, 0x03, 0);
        uart.Receive(0x41);
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Timeout_FifosOffOrNoTimeSource_NoTimer()
    {
        Ns16550 uart = Timed(out _);
        uart.WriteByte(Base + FCR, 0x00);
        uart.Receive(0x41);
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue), "FIFOs off");

        W(FCR, 0x81);
        _uart.Receive(0x41);
        Assert.That(_uart.NextDeadline, Is.EqualTo(ulong.MaxValue), "no time source");
    }

    // ── Transmit timing (PC16550D / NS16450 "Transmitter Timing": tHR, tSI) ──
    // The clock runs at the crystal rate. Divisor 2: one bit is 16 x 2 = 32 clocks; 8N1 is
    // 10 bits, 320 clocks per character.

    [Test]
    public void Transmit_ThrWrite_DropsTheThrEmptyInterrupt_ItComesBackOneBitLater()
    {
        Ns16550 uart = TimedTransmitter(out ulong[] now, out List<byte> sent, out List<bool> edges);
        Assert.That(uart.InterruptAsserted, Is.True, "THR empty, interrupt enabled");

        uart.WriteByte(Base + THR, 0x41);
        Assert.That(uart.InterruptAsserted, Is.False, "tHR: the write clears the THRE interrupt");
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x00), "THRE and TEMT clear");
        Assert.That(sent, Is.Empty);
        Assert.That(uart.NextDeadline, Is.EqualTo(32ul), "tSI: 16 BAUDOUT, one bit");

        now[0] = 31;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False);

        now[0] = 32;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True, "the byte moved into the shifter: THR empty again");
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x20), "THRE set, shifter still busy");
        Assert.That(edges, Is.EqualTo(new[] { true, false, true }), "a new rising edge for the PIC");
        Assert.That(sent, Is.Empty, "the character is still on the line");
        Assert.That(uart.NextDeadline, Is.EqualTo(352ul));

        now[0] = 352;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }), "the last stop bit is sent");
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x60), "TEMT set");
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Transmit_SecondByteWaitsInThr_MovesInWhenTheFirstCharacterEnds()
    {
        Ns16550 uart = TimedTransmitter(out ulong[] now, out List<byte> sent, out _);
        uart.WriteByte(Base + THR, 0x41);
        now[0] = 32;
        uart.Update();
        now[0] = 40;
        uart.WriteByte(Base + THR, 0x42);
        Assert.That(uart.InterruptAsserted, Is.False);
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x00));

        now[0] = 352;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }));
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x20), "0x42 moved into the shifter: THRE set");
        // The THRE interrupt for a following byte rises tSTI = 8 BAUDOUT (16 ticks at divisor 2)
        // after the stop bit, not at it: PC16550D data sheet (TI SNLS378C) page 10, Timing
        // Requirements, tSTI "Delay from Stop to Interrupt (THRE)" min 8 max 8 BAUDOUT cycles;
        // page 12, Figure 7, where tSTI runs from the end of STOP to the rise of INTERRUPT (THRE).
        Assert.That(uart.InterruptAsserted, Is.False, "tSTI: the THRE interrupt waits 8 BAUDOUT after the stop bit");
        Assert.That(uart.NextDeadline, Is.EqualTo(368ul));

        now[0] = 368;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True, "8 BAUDOUT after the stop bit: THRE interrupt");

        now[0] = 672;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x60));
    }

    [Test]
    public void Transmit_LateUpdate_RunsEveryEventItOwes()
    {
        Ns16550 uart = TimedTransmitter(out ulong[] now, out List<byte> sent, out _);
        uart.WriteByte(Base + THR, 0x41);
        now[0] = 32;
        uart.Update();
        uart.WriteByte(Base + THR, 0x42);
        now[0] = 10_000;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x60));
    }

    [Test]
    public void Transmit_Loopback_TheByteReachesTheReceiverAfterOneCharacterTime()
    {
        Ns16550 uart = TimedTransmitter(out ulong[] now, out List<byte> sent, out _);
        uart.WriteByte(Base + MCR, 0x10);
        uart.WriteByte(Base + THR, 0x5A);
        now[0] = 32;
        uart.Update();
        Assert.That(uart.ReadByte(Base + LSR) & 0x01, Is.EqualTo(0), "not received yet");
        now[0] = 352;
        uart.Update();
        Assert.That(uart.ReadByte(Base + LSR) & 0x01, Is.EqualTo(1));
        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x5A));
        Assert.That(sent, Is.Empty, "loopback: nothing on the serial output");
    }

    [Test]
    public void Transmit_FifoMode_ThrEmptyOnlyOnceTheLastByteMovedIntoTheShifter()
    {
        ulong[] now = new ulong[1];
        Ns16550 uart = new Ns16550(Base, 0x100, Ns16550Variant.Ns16550A, 0, () => now[0], 3_686_400, 3_686_400, pacedTransmit: true);
        List<byte> sent = new List<byte>();
        uart.OnTransmit += sent.Add;
        uart.WriteByte(Base + LCR, 0x80);
        uart.WriteByte(Base + 0, 2);
        uart.WriteByte(Base + 1, 0);
        uart.WriteByte(Base + LCR, 0x03);
        uart.WriteByte(Base + FCR, 0x01);
        uart.WriteByte(Base + IER, 0x02);
        uart.WriteByte(Base + THR, 0x31);
        uart.WriteByte(Base + THR, 0x32);
        uart.WriteByte(Base + THR, 0x33);

        now[0] = 32;
        uart.Update();
        Assert.That(uart.ReadByte(Base + LSR) & 0x20, Is.EqualTo(0), "two bytes still in the FIFO");
        now[0] = 352 + 320;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x31, 0x32 }));
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x20), "FIFO empty, shifter sends 0x33");
        // 0x33 moved in at the end of 0x32's stop bit, so the THRE interrupt rises tSTI (8
        // BAUDOUT, 16 ticks) later: PC16550D page 10, tSTI min 8 max 8; page 12, Figure 7. Three
        // bytes were in the FIFO at once, so the FIFO-mode delay does not apply (page 16, 8.4.1,
        // transmitter item 2).
        Assert.That(uart.InterruptAsserted, Is.False, "tSTI");
        Assert.That(uart.NextDeadline, Is.EqualTo(352ul + 320 + 16));
        now[0] = 352 + 320 + 16;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True);
        now[0] = 352 + 640;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x31, 0x32, 0x33 }));
    }

    [Test]
    public void Transmit_DivisorZero_TheByteGoesOutAtOnce()
    {
        ulong[] now = new ulong[1];
        Ns16550 uart = new Ns16550(Base, 0x100, Ns16550Variant.Ns16550A, 0, () => now[0], 3_686_400, 3_686_400);
        List<byte> sent = new List<byte>();
        uart.OnTransmit += sent.Add;
        uart.WriteByte(Base + THR, 0x41);
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }));
        Assert.That(uart.ReadByte(Base + LSR) & 0x60, Is.EqualTo(0x60));
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Transmit_Reset_ForgetsTheCharacterInFlight()
    {
        Ns16550 uart = TimedTransmitter(out ulong[] now, out List<byte> sent, out _);
        uart.WriteByte(Base + THR, 0x41);
        uart.Reset();
        Assert.That(uart.NextDeadline, Is.EqualTo(ulong.MaxValue));
        Assert.That(uart.ReadByte(Base + LSR), Is.EqualTo(0x60));
        now[0] = 1000;
        uart.Update();
        Assert.That(sent, Is.Empty);
    }

    // An NS16450 whose clock ticks at the crystal rate, divisor 2, 8N1, THRE interrupt enabled.
    private static Ns16550 TimedTransmitter(out ulong[] now, out List<byte> sent, out List<bool> edges)
    {
        ulong[] clock = new ulong[1];
        now = clock;
        List<byte> bytes = new List<byte>();
        List<bool> levels = new List<bool>();
        sent = bytes;
        edges = levels;
        Ns16550 uart = new Ns16550(Base, 8, Ns16550Variant.Ns16450, 0, () => clock[0], 3_686_400, 3_686_400, pacedTransmit: true);
        uart.OnTransmit += bytes.Add;
        uart.OnInterruptChanged += levels.Add;
        uart.WriteByte(Base + LCR, 0x80);
        uart.WriteByte(Base + 0, 2);
        uart.WriteByte(Base + 1, 0);
        uart.WriteByte(Base + LCR, 0x03);
        uart.WriteByte(Base + IER, 0x02);
        return uart;
    }

    // A UART whose clock ticks at the crystal rate, FIFOs on with trigger level 8, receive
    // interrupt enabled, and the given line settings.
    private static Ns16550 Timed(out ulong[] now, byte lcr = 0x03, int divisor = 2)
    {
        ulong[] clock = new ulong[1];
        now = clock;
        Ns16550 uart = new Ns16550(Base, 0x100, Ns16550Variant.Ns16550A, 0, () => clock[0], 3_686_400, 3_686_400);
        Program(uart, lcr, divisor);
        return uart;
    }

    private static void Program(Ns16550 uart, byte lcr, int divisor)
    {
        uart.WriteByte(Base + LCR, 0x80);
        uart.WriteByte(Base + 0, (byte)divisor);
        uart.WriteByte(Base + 1, (byte)(divisor >> 8));
        uart.WriteByte(Base + LCR, lcr);
        uart.WriteByte(Base + FCR, 0x81);
        uart.WriteByte(Base + IER, 0x01);
    }

    /// <summary>
    /// The baud rate divisor and the FIFO settings are shown by name while the divisor latch is closed and the FIFO
    /// register cannot be read by a program.
    /// </summary>
    [Test]
    public void DivisorAndFifoControl_AreShownByName()
    {
        Ns16550 uart = Timed(out _, divisor: 0x0123);

        Assert.That(uart.PeekIndirectRegister(0, (int)Ns16550LatchRegister.DivisorLow), Is.EqualTo(0x23));
        Assert.That(uart.PeekIndirectRegister(0, (int)Ns16550LatchRegister.DivisorHigh), Is.EqualTo(0x01));
        Assert.That(uart.PeekIndirectRegister(0, (int)Ns16550LatchRegister.InterruptEnable), Is.EqualTo(0x01));
        Assert.That(uart.PeekIndirectRegister(0, (int)Ns16550LatchRegister.FifoControl) & 0x81, Is.EqualTo(0x81));
    }

    private void W(uint register, byte value) => _uart.WriteByte(Base + register, value);

    private int R(uint register) => _uart.ReadByte(Base + register);

    private int P(uint register) => _uart.PeekByte(Base + register);
}
