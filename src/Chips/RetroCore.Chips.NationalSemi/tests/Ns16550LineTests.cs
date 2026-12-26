//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.NationalSemi;
using NUnit.Framework;

namespace RetroCore.Chips.NationalSemi.Tests;

/// <summary>
/// NS16450 / NS16550A transmitter interrupt timing (tSTI, the FIFO-mode delay) and receive
/// errors (parity, framing, break, LSR bit 7), from the PC16550D data sheet (TI SNLS378C).
/// </summary>
/// <remarks>
/// Every clock here ticks at the crystal rate, so one tick is one crystal clock. Divisor 2: one
/// BAUDOUT is 2 ticks, one bit (16 BAUDOUT) is 32 ticks, 8N1 is 10 bits or 320 ticks.
/// </remarks>
[TestFixture]
public class Ns16550LineTests
{
    private const uint Base = 0x1000_0000;
    private const uint THR = 0, RBR = 0, IER = 1, IIR = 2, FCR = 2, LCR = 3, LSR = 5;
    private const ulong Crystal = 3_686_400;

    // ── tSTI: PC16550D page 10, tSTI "Delay from Stop to Interrupt (THRE)" 8 BAUDOUT; page 12,
    // Figure 7: from the end of STOP to the rise of the THRE interrupt. ──

    [Test]
    public void Transmit_FollowingByte_ThrEmptyInterruptRisesEightBaudoutAfterTheStopBit()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16450, now, sent, 0x03, false);
        uart.WriteByte(Base + THR, 0x41);
        now[0] = 32;
        uart.Update();
        now[0] = 40;
        uart.WriteByte(Base + THR, 0x42);

        now[0] = 352;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }), "the first character has left");
        Assert.That(uart.PeekByte(Base + LSR) & 0x20, Is.EqualTo(0x20), "THRE: 0x42 moved into the shifter");
        Assert.That(uart.InterruptAsserted, Is.False, "the THRE interrupt waits tSTI");
        Assert.That(uart.NextDeadline, Is.EqualTo(368ul), "8 BAUDOUT = 16 ticks after the stop bit");

        now[0] = 367;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False);

        now[0] = 368;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True);
        Assert.That(uart.ReadByte(Base + IIR) & 0x0F, Is.EqualTo(0x02), "THR empty");
    }

    [Test]
    public void Transmit_ThrWriteInsideTheTstiGap_TheWaitingInterruptNeverRises()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16450, now, sent, 0x03, false);
        uart.WriteByte(Base + THR, 0x41);
        now[0] = 32;
        uart.Update();
        uart.WriteByte(Base + THR, 0x42);
        now[0] = 352;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False, "inside tSTI");

        now[0] = 360;
        uart.WriteByte(Base + THR, 0x43);
        now[0] = 368;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False, "tHR: THR is full again, so nothing rises");
        Assert.That(uart.NextDeadline, Is.EqualTo(672ul), "next event: the end of 0x42");
    }

    // ── FIFO-mode delay: PC16550D page 16, 8.4.1, transmitter item 2, and page 10 note (4). ──

    [Test]
    public void FifoMode_OneByte_ThrEmptyInterruptWaitsOneCharacterLessTheStopBit()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16550A, now, sent, 0x03, true);
        uart.WriteByte(Base + THR, 0x31);

        now[0] = 32;
        uart.Update();
        Assert.That(uart.PeekByte(Base + LSR) & 0x60, Is.EqualTo(0x20), "FIFO empty, shifter busy");
        Assert.That(uart.InterruptAsserted, Is.False, "the delay circuit holds the interrupt");
        Assert.That(uart.NextDeadline, Is.EqualTo(320ul), "32 + (320 - 32): the start of the stop bit");

        now[0] = 319;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.False);
        now[0] = 320;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True);
        Assert.That(sent, Is.Empty, "the stop bit is still on the line");
    }

    [Test]
    public void FifoMode_FirstInterruptAfterFcr0Change_IsImmediate_TheNextOneIsDelayed()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16550A, now, sent, 0x03, false);
        uart.ReadByte(Base + IIR);                  // clear the THRE interrupt the IER write raised
        uart.WriteByte(Base + FCR, 0x01);           // FCR0 changes: FIFOs on
        uart.WriteByte(Base + THR, 0x31);

        now[0] = 32;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True, "first transmitter interrupt after FCR0 changed: immediate");

        uart.WriteByte(Base + THR, 0x32);           // one byte in the FIFO, never two
        now[0] = 352;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x31 }));
        Assert.That(uart.InterruptAsserted, Is.False, "the delay circuit is on again");
        Assert.That(uart.NextDeadline, Is.EqualTo(352ul + 16 + 288), "tSTI plus one character less the stop bit");
    }

    [Test]
    public void FifoMode_TwoBytesAtOnce_OnlyTstiDelaysTheInterrupt()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16550A, now, sent, 0x03, true);
        uart.WriteByte(Base + THR, 0x31);
        uart.WriteByte(Base + THR, 0x32);           // two bytes in the FIFO at the same time

        now[0] = 32;
        uart.Update();
        now[0] = 352;
        uart.Update();
        Assert.That(sent, Is.EqualTo(new byte[] { 0x31 }));
        Assert.That(uart.InterruptAsserted, Is.False, "tSTI");
        Assert.That(uart.NextDeadline, Is.EqualTo(368ul), "no FIFO-mode delay after two bytes at once");
        now[0] = 368;
        uart.Update();
        Assert.That(uart.InterruptAsserted, Is.True);
    }

    [Test]
    public void FifoMode_FiveBitsOneAndAHalfStopBits_DelayIsNotModelled_FailsLoudly()
    {
        ulong[] now = new ulong[1];
        List<byte> sent = new List<byte>();
        Ns16550 uart = Transmitter(Ns16550Variant.Ns16550A, now, sent, 0x04, true);
        uart.WriteByte(Base + THR, 0x11);
        now[0] = 32;
        Assert.Throws<NotSupportedException>(() => uart.Update());
    }

    // ── Receive errors: PC16550D page 20 (LCR bits 2 to 5), page 21 (LSR bits 2 to 4), page 22
    // (LSR bit 7). ──

    [TestCase(0x1B, 0x41, false, 0x00)]   // 8E1: 0x41 has two ones, even parity bit 0: good
    [TestCase(0x1B, 0x41, true, 0x04)]    // 8E1: parity bit 1 is wrong
    [TestCase(0x0B, 0x41, true, 0x00)]    // 8O1: two ones, odd parity bit 1: good
    [TestCase(0x0B, 0x41, false, 0x04)]   // 8O1: parity bit 0 is wrong
    [TestCase(0x3B, 0x41, false, 0x00)]   // stick, bit 4 = 1: checked as 0
    [TestCase(0x3B, 0x41, true, 0x04)]
    [TestCase(0x2B, 0x40, true, 0x00)]    // stick, bit 4 = 0: checked as 1
    [TestCase(0x2B, 0x40, false, 0x04)]
    [TestCase(0x1A, 0xC1, false, 0x00)]   // 7E1: only seven bits count, 0x41 has two ones
    [TestCase(0x03, 0x41, true, 0x00)]    // parity off: the bit is not checked
    public void ReceiveFrame_ChecksParityAsLcrSays(int lcr, int value, bool parityBit, int expectedPe)
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16450, (byte)lcr);
        uart.ReceiveFrame((byte)value, parityBit, true);
        int lsr = uart.ReadByte(Base + LSR);
        Assert.That(lsr & 0x1E, Is.EqualTo(expectedPe));
        Assert.That(lsr & 0x01, Is.EqualTo(0x01), "the character is kept either way");
        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(value));
    }

    [Test]
    public void ReceiveFrame_StopBitSpace_IsAFramingError_LineStatusInterrupt_LsrReadClearsIt()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16450, 0x03);
        uart.WriteByte(Base + IER, 0x05);
        uart.ReceiveFrame(0x41, false, false);
        Assert.That(uart.InterruptAsserted, Is.True);
        Assert.That(uart.ReadByte(Base + IIR) & 0x0F, Is.EqualTo(0x06), "receiver line status, highest priority");
        Assert.That(uart.ReadByte(Base + LSR) & 0x1E, Is.EqualTo(0x08), "FE");
        Assert.That(uart.ReadByte(Base + LSR) & 0x1E, Is.EqualTo(0x00), "cleared by the read");
        Assert.That(uart.ReadByte(Base + IIR) & 0x0F, Is.EqualTo(0x04), "received data still waits");
    }

    [Test]
    public void ReceiveBreak_LoadsOneZeroCharacter_WithBreakAndFramingError()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16450, 0x03);
        uart.ReceiveBreak();
        Assert.That(uart.ReadByte(Base + LSR) & 0x1F, Is.EqualTo(0x19), "DR, FE, BI");
        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x00));
    }

    [Test]
    public void ReceiveBreak_OddParity_ZeroDataNeedsParityOne_SoAlsoParityError()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16450, 0x0B);
        uart.ReceiveBreak();
        Assert.That(uart.ReadByte(Base + LSR) & 0x1E, Is.EqualTo(0x1C), "PE, FE, BI");
    }

    [Test]
    public void Ns16450Mode_LsrBit7_IsAlwaysZero()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16550A, 0x03);
        uart.ReceiveFrame(0x41, false, false);
        Assert.That(uart.ReadByte(Base + LSR) & 0x80, Is.EqualTo(0));
    }

    [Test]
    public void FifoMode_AnErrorShowsWhenItsByteReachesTheTop_Bit7AsSoonAsItIsInTheFifo()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16550A, 0x03);
        uart.WriteByte(Base + FCR, 0x01);
        uart.Receive(0x30);
        uart.ReceiveFrame(0x31, false, false);

        int lsr = uart.ReadByte(Base + LSR);
        Assert.That(lsr & 0x80, Is.EqualTo(0x80), "a byte with an error is in the FIFO");
        Assert.That(lsr & 0x1E, Is.EqualTo(0x00), "the top byte is good");
        Assert.That(uart.ReadByte(Base + LSR) & 0x80, Is.EqualTo(0x80), "the error is behind the top: bit 7 stays");

        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x30));
        lsr = uart.ReadByte(Base + LSR);
        Assert.That(lsr & 0x1E, Is.EqualTo(0x08), "0x31 is at the top now: FE");
        Assert.That(lsr & 0x80, Is.EqualTo(0x80));
        lsr = uart.ReadByte(Base + LSR);
        Assert.That(lsr & 0x9E, Is.EqualTo(0x00), "no later byte has an error: bit 7 cleared by the read before");
        Assert.That(uart.ReadByte(Base + RBR), Is.EqualTo(0x31));
    }

    [Test]
    public void FifoMode_ErrorOnTheFirstByte_ShowsAtOnce()
    {
        Ns16550 uart = Receiver(Ns16550Variant.Ns16550A, 0x1B);
        uart.WriteByte(Base + FCR, 0x01);
        uart.ReceiveFrame(0x41, true, true);
        Assert.That(uart.PeekByte(Base + LSR) & 0x9E, Is.EqualTo(0x84), "PE and bit 7");
    }

    // A UART that sends at line speed: divisor 2, the given LCR, THRE interrupt enabled, FIFOs
    // on (FCR written before IER, so the IER write raises the first transmitter interrupt after
    // the FCR0 change and the delay circuit is armed for the bytes the test writes) or off.
    private static Ns16550 Transmitter(Ns16550Variant variant, ulong[] now, List<byte> sent, byte lcr, bool fifos)
    {
        Ns16550 uart = new Ns16550(Base, 8, variant, 0, () => now[0], Crystal, Crystal, pacedTransmit: true);
        uart.OnTransmit += sent.Add;
        uart.WriteByte(Base + LCR, 0x80);
        uart.WriteByte(Base + 0, 2);
        uart.WriteByte(Base + 1, 0);
        uart.WriteByte(Base + LCR, lcr);
        if (fifos) uart.WriteByte(Base + FCR, 0x01);
        uart.WriteByte(Base + IER, 0x02);
        return uart;
    }

    // A UART with the given line settings and no time source.
    private static Ns16550 Receiver(Ns16550Variant variant, byte lcr)
    {
        Ns16550 uart = new Ns16550(Base, 8, variant);
        uart.WriteByte(Base + LCR, lcr);
        return uart;
    }
}
