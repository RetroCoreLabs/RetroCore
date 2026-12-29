//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Port note (2026-05): lifted from Emulated.HW/Sun/Mouse/SunSerialMouse.cs.
//
// The legacy class consumed a CPU-cycle-based Clock(int ticksElapsed) and used a
// counter against DEFAULT_TICKS_PER_PACKET (10882 ticks at a 16.67 MHz CPU with a
// 64-cycle device tick) to gate one 5-byte packet per ~1/24 sec. The Sun-3
// briefing's "no manual tick" rule (see retrocore-machine-integration §"Layer 7")
// forbids chips doing time-driven work synchronously inside register writes and
// requires Tick()-driven scheduling at a declared chip frequency.
//
// In the NuGet port the chip declares [Chip(24)] — one Tick() per emulated
// 1/24 sec, which corresponds exactly to one 5-byte packet at 1200 baud 8N1
// (1200 baud / 10 bits per byte / 5 bytes per packet = 24 packets/sec). All
// internal rate-limiter state is gone: a Tick() flushes when there's a pending
// state change, otherwise it does nothing.
//
// The wire-protocol encoding (MouseSystems 5-byte packets, Y inversion, button
// inversion, 0x80-0x8F overlap offset) is preserved verbatim.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// MouseSystems 5-byte protocol encoder for Sun workstations.
    /// Feeds bytes to a <see cref="Z8530SCC"/> Channel B (zs1) at 1200 baud.
    /// </summary>
    /// <remarks>
    /// Packet format:
    ///   Byte 0: <c>0x80</c> | button_bits (bit2=left, bit1=middle, bit0=right; 0=pressed, 1=released)
    ///   Byte 1: X delta (signed int8, -127..+127)
    ///   Byte 2: Y delta (signed int8, inverted: host-down = negative)
    ///   Byte 3: second X delta (overflow, usually 0)
    ///   Byte 4: second Y delta (overflow, usually 0)
    ///
    /// Rate: 1200 baud, 8N1 = 120 bytes/sec = ~24 packets/sec. The chip
    /// declares <c>[Chip(24)]</c> so the scheduler invokes <see cref="Tick"/>
    /// at exactly that rate. A Tick() with no pending state change is a no-op.
    ///
    /// References:
    ///   Mouse Systems protocol: 5-byte encoding, 0x80-0x8F handling
    ///   SunOS: sundev/ms.c (msinput state machine, Y inversion)
    /// </remarks>
    [Chip(24,
        Name = "SUNMOUSE",
        Manufacturer = "Sun Microsystems",
        Description = "MouseSystems 5-byte serial mouse encoder feeding Z8530 SCC Channel B at 1200 baud",
        Year = 1984)]
    public sealed class SunSerialMouse : ChipBase
    {
        // ── Protocol constants (verbatim from legacy) ──
        private const byte BUTTON_IDLE = 0x87;  // All buttons released: 0x80 | 0x04 | 0x02 | 0x01
        private const int MAX_DELTA = 127;
        private const int BitsPerSecond = 1200;

        // ── Hardware reference ──
        private readonly Z8530SCC _scc;

        // ── Button state (true = pressed) ──
        private bool _leftPressed;
        private bool _middlePressed;
        private bool _rightPressed;

        // ── Accumulated deltas between packets ──
        private int _pendingDx;
        private int _pendingDy;

        // ── Change tracking ──
        private byte _lastButtonByte = BUTTON_IDLE;
        private bool _dirty;

        /// <summary>
        /// Construct a Sun serial mouse encoder bound to the given SCC.
        /// </summary>
        /// <param name="scc">
        /// Z8530 SCC instance whose Channel B carries the mouse byte stream
        /// (channel A is the keyboard on a Sun-3).
        /// </param>
        /// <param name="name">
        /// Chip instance name for diagnostics; default <c>"SUNMOUSE"</c>.
        /// </param>
        public SunSerialMouse(Z8530SCC scc, string name = "SUNMOUSE")
        {
            _scc = scc ?? throw new ArgumentNullException(nameof(scc));
            Name = name;
        }

        /// <summary>
        /// Last button byte sent to the SCC (or <c>BUTTON_IDLE</c> when no
        /// packet has ever been transmitted). Diagnostic.
        /// </summary>
        public byte LastButtonByte => _lastButtonByte;

        /// <summary>
        /// Whether the mouse currently has pending state to flush on the next
        /// <see cref="Tick"/>. Diagnostic.
        /// </summary>
        public bool HasPendingState => _dirty;

        /// <summary>
        /// Update button state. Called from the machine when a host button
        /// changes; marks the chip dirty so the next <see cref="Tick"/>
        /// flushes a packet.
        /// </summary>
        /// <param name="left">
        /// <c>true</c> when the host's left button is held.
        /// </param>
        /// <param name="middle">
        /// <c>true</c> when the host's middle button is held.
        /// </param>
        /// <param name="right">
        /// <c>true</c> when the host's right button is held.
        /// </param>
        public void UpdateButtons(bool left, bool middle, bool right)
        {
            if (left != _leftPressed || middle != _middlePressed || right != _rightPressed)
            {
                _leftPressed = left;
                _middlePressed = middle;
                _rightPressed = right;
                _dirty = true;
            }
        }

        /// <summary>
        /// Accumulate mouse movement deltas. Called from the machine when the
        /// host pointer moves.
        /// </summary>
        /// <param name="dx">
        /// Horizontal delta in pixels; positive = right.
        /// </param>
        /// <param name="dy">
        /// Vertical delta in pixels; positive = down (host convention; the
        /// encoder flips the sign for Sun protocol).
        /// </param>
        public void AccumulateDeltas(int dx, int dy)
        {
            _pendingDx += dx;
            _pendingDy += dy;

            // Clamp accumulated deltas to reasonable range
            if (_pendingDx > 255) _pendingDx = 255;
            else if (_pendingDx < -255) _pendingDx = -255;
            if (_pendingDy > 255) _pendingDy = 255;
            else if (_pendingDy < -255) _pendingDy = -255;

            if (dx != 0 || dy != 0)
                _dirty = true;
        }

        /// <summary>
        /// Scheduler-driven tick. The chip is registered at 24 Hz so each
        /// invocation corresponds to one 1200-baud 5-byte packet's worth of
        /// time; when state is dirty, one packet is encoded and queued onto
        /// the SCC Channel B receive FIFO.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;
            if (!_dirty) return;
            EncodeAndSend();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _leftPressed = false;
            _middlePressed = false;
            _rightPressed = false;
            _pendingDx = 0;
            _pendingDy = 0;
            _lastButtonByte = BUTTON_IDLE;
            _dirty = false;
        }

        private void EncodeAndSend()
        {
            // Encode button byte (inverted: 0 = pressed, 1 = released)
            byte buttons = (byte)(0x80
                | (_leftPressed ? 0 : 0x04)
                | (_middlePressed ? 0 : 0x02)
                | (_rightPressed ? 0 : 0x01));

            // Clamp primary deltas to ±127
            int dx1 = Math.Clamp(_pendingDx, -MAX_DELTA, MAX_DELTA);
            int dy1 = Math.Clamp(-_pendingDy, -MAX_DELTA, MAX_DELTA); // Y inverted

            // Compute remainder for overflow bytes
            int dxRemain = _pendingDx - dx1;
            int dyRemain = _pendingDy - (-dy1); // undo inversion for remainder

            int dx2 = Math.Clamp(dxRemain, -MAX_DELTA, MAX_DELTA);
            int dy2 = Math.Clamp(-dyRemain, -MAX_DELTA, MAX_DELTA);

            // SunOS opens the line at 9600 and goes down to the speed of the mouse by the breaks it
            // then sees, so the receiver has to know at what speed the bytes come.
            _scc.ReceiveCharacter(channelA: false, data: buttons, BitsPerSecond);
            _scc.ReceiveCharacter(channelA: false, data: EncodeDelta(dx1), BitsPerSecond);
            _scc.ReceiveCharacter(channelA: false, data: EncodeDelta(dy1), BitsPerSecond);
            _scc.ReceiveCharacter(channelA: false, data: EncodeDelta(dx2), BitsPerSecond);
            _scc.ReceiveCharacter(channelA: false, data: EncodeDelta(dy2), BitsPerSecond);

            // Consume the deltas that were sent
            _pendingDx -= (dx1 + dx2);
            _pendingDy -= (-dy1 + -dy2); // undo inversion

            _lastButtonByte = buttons;
            _dirty = (_pendingDx != 0 || _pendingDy != 0);
        }

        /// <summary>
        /// Encode a signed delta as a protocol byte. Bytes in range
        /// <c>0x80..0x8F</c> are ambiguous with the button header byte, so add
        /// 0x10 offset in the Mouse Systems protocol.
        /// </summary>
        /// <param name="delta">
        /// Signed pixel delta to encode.
        /// </param>
        /// <returns>
        /// Protocol byte safe to feed into the SCC stream.
        /// </returns>
        internal static byte EncodeDelta(int delta)
        {
            byte b = unchecked((byte)delta);
            // Range 0x80-0x8F overlaps with button byte header (0x80 | flags)
            if (b >= 0x80 && b <= 0x8F)
                b += 0x10;
            return b;
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Known limitations / legacy preservation notes
    // ────────────────────────────────────────────────────────────────────
    //
    //  - The legacy class was 'internal' inside Emulated.HW. The port elevates
    //    it to 'public sealed' so the Machines.Sun3 package (and host code that
    //    wires the mouse from the UI thread) can reference it directly.
    //
    //  - The legacy DEFAULT_TICKS_PER_PACKET=10882 mapping to "16.67 MHz / 64
    //    cycle device tick / 24 packets-per-sec" is replaced by the explicit
    //    [Chip(24)] frequency. Real Sun keyboards/mice were physically wired at
    //    1200 baud regardless of CPU clock — pinning the chip to wall-clock
    //    24 Hz is closer to the real hardware than the legacy CPU-cycle proxy.
    //
    //  - Encoding deviations from the protocol (e.g. delta clamping
    //    asymmetries, the negative-zero quirk where two -127s and two clamps
    //    interact with the 0x80-0x8F offset) are preserved verbatim from the
    //    legacy implementation. They match recorded traces.
    //
    //  - The chip does NOT raise IRQ on its own; the SCC raises Rx-data IRQ
    //    when Channel B receives the queued bytes. Wiring the SCC IRQ to the
    //    machine's IRQ aggregator is the machine's job, not this chip's.
}
