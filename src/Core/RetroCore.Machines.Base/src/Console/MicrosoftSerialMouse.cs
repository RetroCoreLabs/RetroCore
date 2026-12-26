//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// A two-button Microsoft serial mouse: what it sends down its line (the bytes a serial port
    /// receives) when it is moved or a button changes, and its identification byte.
    /// </summary>
    /// <remarks>
    /// <para>The protocol, from the Linux mouse(4) manual page (man-pages 6.19, 2025-05-17,
    /// "Microsoft protocol"): 1 start bit, 7 data bits, no parity, 1 stop bit at 1200 baud, data in
    /// 3-byte packets:</para>
    /// <code>
    /// byte   d6   d5    d4    d3    d2    d1    d0
    ///    1   1    lb    rb    dy7   dy6   dx7   dx6
    ///    2   0    dx5   dx4   dx3   dx2   dx1   dx0
    ///    3   0    dy5   dy4   dy3   dy2   dy1   dy0
    /// </code>
    /// <para>dx (positive means right) and dy (positive means down) are two's complement; lb and rb
    /// are set while the left and right buttons are held. Bit 6 is set only in the first byte, so a
    /// receiver can find the start of a packet.</para>
    /// <para>Identification: "The mouse driver can recognize a mouse by dropping RTS to low and
    /// raising it again. About 14 ms later the mouse will send 0x4D ('M') on the data line" (same
    /// page). The mouse takes its power from the port's control lines, so while RTS is low it is
    /// off: it sends nothing and forgets movement. <see cref="SetRts"/> tells it the level; the
    /// serial line around it waits the 14 ms (<see cref="IdentifyDelayMicroseconds"/>) before it
    /// takes the 'M'.</para>
    /// <para>Movement larger than one packet can carry (-128 to 127 on each axis) is kept and sent
    /// in the packets that follow, so a fast host movement is not cut short. The mouse sends a
    /// packet only when something changed.</para>
    /// <para>Not modelled: the line speed and framing belong to the mouse (1200 baud, 7N1). The
    /// serial line hands the bytes over at whatever speed and framing the guest programmed, because
    /// the UART has no framing errors yet (Nuget/BUGS.md, NS16550 row); a driver that programs the
    /// wrong speed reads clean bytes where a real port would read garbage.</para>
    /// </remarks>
    public sealed class MicrosoftSerialMouse
    {
        /// <summary>The time from RTS rising to the identification byte, 14 ms (mouse(4)).</summary>
        public const int IdentifyDelayMicroseconds = 14_000;

        /// <summary>The identification byte, 'M'.</summary>
        public const byte IdentifyByte = 0x4D;

        // Bytes waiting to go down the line: at most one identification byte and one packet.
        private readonly byte[] _out = new byte[4];
        private int _outHead;
        private int _outCount;

        private bool _rts;
        private bool _identifyPending;
        private int _dx;
        private int _dy;
        private bool _left;
        private bool _right;
        private bool _sentLeft;
        private bool _sentRight;

        /// <summary>
        /// Gets whether the mouse has power: RTS is high.
        /// </summary>
        public bool Powered => _rts;

        /// <summary>
        /// Gets whether the identification byte waits for its 14 ms after RTS rose.
        /// </summary>
        public bool IdentifyPending => _identifyPending;

        /// <summary>
        /// Sets the level of the port's RTS output, which powers the mouse.
        /// </summary>
        /// <param name="high">True while RTS is high (active).</param>
        /// <remarks>
        /// Low: the mouse is off, and every byte not yet sent and all movement are lost. Low to
        /// high: the mouse starts up and will send 'M' once the line calls <see cref="Identify"/>,
        /// 14 ms later.
        /// </remarks>
        public void SetRts(bool high)
        {
            if (high == _rts)
            {
                return;
            }
            _rts = high;
            _outHead = 0;
            _outCount = 0;
            _dx = 0;
            _dy = 0;
            _sentLeft = _left;
            _sentRight = _right;
            _identifyPending = high;
        }

        /// <summary>
        /// The 14 ms after RTS rose have passed: the identification byte goes on the line.
        /// </summary>
        public void Identify()
        {
            if (!_identifyPending || !_rts)
            {
                return;
            }
            _identifyPending = false;
            Put(IdentifyByte);
        }

        /// <summary>
        /// The host moved the mouse or changed a button.
        /// </summary>
        /// <param name="deltaX">Movement to the right, in mouse counts (negative: left).</param>
        /// <param name="deltaY">Movement down, in mouse counts (negative: up).</param>
        /// <param name="left">True while the left button is held.</param>
        /// <param name="right">True while the right button is held.</param>
        public void Move(int deltaX, int deltaY, bool left, bool right)
        {
            _left = left;
            _right = right;
            if (!_rts)
            {
                return;
            }
            _dx += deltaX;
            _dy += deltaY;
        }

        /// <summary>
        /// Takes the next byte the mouse sends, building a packet when the last one has gone and
        /// something changed.
        /// </summary>
        /// <param name="value">The byte, when there is one.</param>
        /// <returns>True when a byte was taken.</returns>
        public bool TryTakeByte(out byte value)
        {
            if (_outCount == 0 && _rts && !_identifyPending)
            {
                BuildPacket();
            }
            if (_outCount == 0)
            {
                value = 0;
                return false;
            }
            value = _out[_outHead];
            _outHead = (_outHead + 1) & 3;
            _outCount--;
            return true;
        }

        // One packet from the movement and buttons not yet sent, when anything changed.
        private void BuildPacket()
        {
            if (_dx == 0 && _dy == 0 && _left == _sentLeft && _right == _sentRight)
            {
                return;
            }
            int dx = _dx < -128 ? -128 : (_dx > 127 ? 127 : _dx);
            int dy = _dy < -128 ? -128 : (_dy > 127 ? 127 : _dy);
            _dx -= dx;
            _dy -= dy;
            _sentLeft = _left;
            _sentRight = _right;
            byte ux = (byte)dx;
            byte uy = (byte)dy;
            Put((byte)(0x40 | (_left ? 0x20 : 0) | (_right ? 0x10 : 0) | ((uy >> 4) & 0x0C) | ((ux >> 6) & 0x03)));
            Put((byte)(ux & 0x3F));
            Put((byte)(uy & 0x3F));
        }

        private void Put(byte value)
        {
            if (_outCount == _out.Length)
            {
                return;
            }
            _out[(_outHead + _outCount) & 3] = value;
            _outCount++;
        }
    }
}
