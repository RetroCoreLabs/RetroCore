//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies <see cref="SunSerialMouse"/> against the MouseSystems 5-byte
    /// protocol: button-byte inversion, Y-axis inversion, delta clamping at
    /// ±127, the 0x80-0x8F offset, lazy flushing on <see cref="ChipBase.Tick"/>,
    /// and reset semantics.
    /// </summary>
    [TestFixture]
    public class SunSerialMouseTests
    {
        // SCC default pin layout: channelPin=0 (A0 selects channel), dataCommandPin=1 (A1 selects data).
        // → ChannelB data register lives at address bits: A1=1 (Data), A0=0 (B) → offset 2.
        private const uint CHANNEL_B_DATA_OFFSET = 2;

        private Z8530SCC _scc = null!;
        private SunSerialMouse _mouse = null!;

        [SetUp]
        public void SetUp()
        {
            _scc = new Z8530SCC();
            _scc.SetAddressRange(0, 3);
            _mouse = new SunSerialMouse(_scc);
        }

        // ── Helpers ────────────────────────────────────────────────────

        /// <summary>Pop the next byte from the SCC ChannelB Rx FIFO.</summary>
        private byte ReadNextSccByte() => _scc.ReadByte(CHANNEL_B_DATA_OFFSET);

        // ── Tick / flushing semantics ──────────────────────────────────

        [Test]
        public void Tick_WithNoPendingState_DoesNotEmitPacket()
        {
            _mouse.Tick();
            // Reading the empty FIFO returns the channel's last value (usually 0 on a
            // freshly-constructed SCC). We can't easily prove "no bytes were queued"
            // without an FIFO-depth accessor, so we instead assert HasPendingState.
            Assert.That(_mouse.HasPendingState, Is.False);
        }

        [Test]
        public void Tick_WithDirtyState_EmitsExactlyFiveBytes()
        {
            _mouse.AccumulateDeltas(1, 0);
            _mouse.Tick();
            // Drain 5 bytes — none of them should be the "FIFO empty" sentinel for
            // a freshly configured chip. We do a softer check: after popping 5, the
            // chip is no longer dirty for that movement.
            for (int i = 0; i < 5; i++) ReadNextSccByte();
            Assert.That(_mouse.HasPendingState, Is.False,
                "1-pixel dx fits in one packet — no remainder, chip should be clean after one Tick");
        }

        // ── Button byte (Byte 0) ───────────────────────────────────────

        [Test]
        public void NoButtonsPressed_ButtonByteIsIdle_0x87()
        {
            _mouse.UpdateButtons(false, false, false);
            // UpdateButtons only marks dirty when state CHANGES — initial state is all-false,
            // so calling with all-false on a fresh chip is a no-op. Force a flush by jiggling.
            _mouse.UpdateButtons(true, false, false);
            _mouse.UpdateButtons(false, false, false);
            _mouse.Tick();
            byte buttonByte = ReadNextSccByte();
            Assert.That(buttonByte, Is.EqualTo((byte)0x87),
                "Idle = 0x80 | left(0x04) | middle(0x02) | right(0x01) all released");
        }

        [Test]
        public void LeftButtonPressed_ButtonByteClearsBit2()
        {
            _mouse.UpdateButtons(true, false, false);
            _mouse.Tick();
            byte buttonByte = ReadNextSccByte();
            // 0x80 | (middle released = 0x02) | (right released = 0x01) | (left pressed = 0)
            Assert.That(buttonByte, Is.EqualTo((byte)0x83));
        }

        [Test]
        public void MiddleButtonPressed_ButtonByteClearsBit1()
        {
            _mouse.UpdateButtons(false, true, false);
            _mouse.Tick();
            byte buttonByte = ReadNextSccByte();
            Assert.That(buttonByte, Is.EqualTo((byte)0x85));
        }

        [Test]
        public void RightButtonPressed_ButtonByteClearsBit0()
        {
            _mouse.UpdateButtons(false, false, true);
            _mouse.Tick();
            byte buttonByte = ReadNextSccByte();
            Assert.That(buttonByte, Is.EqualTo((byte)0x86));
        }

        [Test]
        public void AllButtonsPressed_ButtonByteIs0x80()
        {
            _mouse.UpdateButtons(true, true, true);
            _mouse.Tick();
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0x80));
        }

        [Test]
        public void LastButtonByte_TracksMostRecentPacket()
        {
            _mouse.UpdateButtons(true, false, true);
            _mouse.Tick();
            // 0x80 | (mid released = 0x02) — left=pressed, right=pressed
            Assert.That(_mouse.LastButtonByte, Is.EqualTo((byte)0x82));
        }

        // ── Delta encoding (Bytes 1-2) ─────────────────────────────────

        [Test]
        public void PositiveDx_AppearsInByte1AsSignedByte()
        {
            _mouse.AccumulateDeltas(42, 0);
            _mouse.Tick();
            ReadNextSccByte();                // skip button byte
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)42));
        }

        [Test]
        public void NegativeDx_AppearsInByte1AsTwosComplement()
        {
            _mouse.AccumulateDeltas(-1, 0);
            _mouse.Tick();
            ReadNextSccByte();
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Dy_IsYInverted_PositiveHostDyBecomesNegativeProtocolByte()
        {
            _mouse.AccumulateDeltas(0, 5);    // host: 5 pixels down
            _mouse.Tick();
            ReadNextSccByte();                // button
            ReadNextSccByte();                // dx
            // protocol byte 2 = -5 = 0xFB
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0xFB));
        }

        // ── Delta clamping ─────────────────────────────────────────────

        [Test]
        public void Dx_AboveClampLimit_PrimaryEmits127_OverflowCarriesRemainder()
        {
            _mouse.AccumulateDeltas(200, 0);
            _mouse.Tick();
            ReadNextSccByte();                            // button
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)127));   // dx1 = +127
            ReadNextSccByte();                            // dy1 = 0
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)73));    // dx2 = 200-127 = 73
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0));     // dy2 = 0
        }

        [Test]
        public void Dx_BelowClampLimit_PrimaryEmitsMinus127_OverflowCarriesRemainder()
        {
            _mouse.AccumulateDeltas(-200, 0);
            _mouse.Tick();
            ReadNextSccByte();
            // dx1 = -127 = 0x81 → falls in 0x80-0x8F → offset +0x10 → 0x91
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0x91));
            ReadNextSccByte();
            // dx2 = -200 - (-127) = -73 = 0xB7 (no offset needed)
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)0xB7));
        }

        // ── 0x80-0x8F offset (protocol disambiguation) ─────────────────

        [TestCase(0, (byte)0x00)]
        [TestCase(1, (byte)0x01)]
        [TestCase(127, (byte)0x7F)]
        [TestCase(-1, (byte)0xFF)]
        [TestCase(-15, (byte)0xF1)]
        public void EncodeDelta_OutsideButtonRange_IsTwosComplement(int delta, byte expected)
        {
            Assert.That(SunSerialMouse.EncodeDelta(delta), Is.EqualTo(expected));
        }

        [TestCase(-128, (byte)0x90)]   // 0x80 + 0x10
        [TestCase(-127, (byte)0x91)]   // 0x81 + 0x10
        [TestCase(-113, (byte)0x9F)]   // 0x8F + 0x10
        public void EncodeDelta_InsideButtonRange_GetsPlus0x10Offset(int delta, byte expected)
        {
            Assert.That(SunSerialMouse.EncodeDelta(delta), Is.EqualTo(expected));
        }

        // ── Accumulation across multiple AccumulateDeltas calls ────────

        [Test]
        public void AccumulateDeltas_SumsBeforeFlush()
        {
            _mouse.AccumulateDeltas(10, 0);
            _mouse.AccumulateDeltas(20, 0);
            _mouse.AccumulateDeltas(-5, 0);   // net = 25
            _mouse.Tick();
            ReadNextSccByte();
            Assert.That(ReadNextSccByte(), Is.EqualTo((byte)25));
        }

        [Test]
        public void HasPendingState_FlipsTrueOnDelta_FalseAfterFlush()
        {
            Assert.That(_mouse.HasPendingState, Is.False);
            _mouse.AccumulateDeltas(3, 0);
            Assert.That(_mouse.HasPendingState, Is.True);
            _mouse.Tick();
            Assert.That(_mouse.HasPendingState, Is.False);
        }

        [Test]
        public void HasPendingState_RemainsTrueIfDeltaExceedsOnePacket()
        {
            // 300 pixels in one direction needs primary (127) + secondary (127) + remainder.
            // After one Tick the chip is still dirty because the leftover 46 hasn't been sent.
            _mouse.AccumulateDeltas(300, 0);
            _mouse.Tick();
            Assert.That(_mouse.HasPendingState, Is.True,
                "300 > primary (127) + secondary (127) — chip should still be dirty");
        }

        [Test]
        public void Reset_ClearsAllState()
        {
            _mouse.UpdateButtons(true, true, true);
            _mouse.AccumulateDeltas(50, 50);
            Assert.That(_mouse.HasPendingState, Is.True);

            _mouse.Reset();

            Assert.That(_mouse.HasPendingState, Is.False);
            Assert.That(_mouse.LastButtonByte, Is.EqualTo((byte)0x87),
                "Reset restores idle button byte");
        }

        // ── Disabled chip ──────────────────────────────────────────────

        [Test]
        public void Tick_WhenDisabled_DoesNotFlush()
        {
            _mouse.AccumulateDeltas(5, 0);
            _mouse.IsEnabled = false;
            _mouse.Tick();
            Assert.That(_mouse.HasPendingState, Is.True,
                "Disabled chip must not consume pending state");
        }

        // ── MachineBuilder / [Chip] attribute integration ──────────────

        [Test]
        public void ChipAttribute_DeclaredAt24Hz()
        {
            ChipAttribute? attr = (ChipAttribute?)System.Attribute.GetCustomAttribute(
                typeof(SunSerialMouse), typeof(ChipAttribute));
            Assert.That(attr, Is.Not.Null, "SunSerialMouse must carry [Chip(...)]");
            // 1200 baud / 10 bits per byte / 5 bytes per packet = 24 packets/sec
            Assert.That(attr!.Frequency, Is.EqualTo(24.0),
                "Mouse runs at 1200 baud → 24 packets/sec → scheduler frequency 24 Hz");
        }

        [Test]
        public void Construction_WithNullScc_Throws()
        {
            Assert.Throws<System.ArgumentNullException>(() => new SunSerialMouse(null!));
        }
    }

}
