//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;

namespace RetroCore.Machines.Base.Apple
{
    /// <summary>
    /// Places a classic Macintosh pointer at an absolute position by writing the System's own
    /// cursor globals in low memory.
    /// </summary>
    /// <remarks>
    /// <para><b>The mechanism</b></para>
    /// Every 68k Mac ROM keeps its pointer in a handful of low-memory globals. Writing the
    /// position into them directly bypasses the ROM's delta accumulation and its acceleration
    /// table, which is exactly the point: the guest pointer lands on the same pixel the host
    /// pointer is over.
    ///  - <c>$0828</c> MTemp — a Point, vertical word then horizontal word, big-endian. The
    ///    un-pinned accumulated position the interrupt path normally maintains.
    ///  - <c>$082C</c> RawMouse — the same Point, pinned to the screen.
    ///  - <c>$08CE</c> CrsrNew — set from <c>$08CF</c> CrsrCouple to ask the ROM's cursor task to
    ///    redraw. Copying rather than writing 1 is what makes a DECOUPLED cursor stay put: an
    ///    application that has unhooked the cursor from the mouse sets CrsrCouple to zero, and
    ///    copying zero correctly asks for nothing.
    ///  - <c>$0830</c> Mouse — deliberately NOT written. The ROM derives it from RawMouse when it
    ///    processes CrsrNew, and writing it here would fight the ROM for ownership.
    ///
    /// <para><b>Why a readiness check matters</b></para>
    /// The globals are not the System's until the ROM has initialised them, and writing them
    /// earlier scribbles on whatever the ROM is using the space for during early boot. Movement
    /// that arrives too soon is DROPPED rather than queued, which is correct: a pointer position
    /// from before the desktop existed is not worth replaying afterwards. Telling a booted System
    /// from a dark machine needs two facts rather than one — see
    /// <see cref="GuestHasStarted"/>.
    ///
    /// <para><b>What this does not do</b></para>
    /// It carries no button state. A button is not a coordinate and the System learns about it
    /// only from the real hardware, so buttons keep travelling the machine's normal relative path
    /// (quadrature lines on a compact Mac, an ADB packet on the IIci) even while this mode is on.
    ///
    /// <para>Modelled on the delivery path Basilisk II uses for 68k ROMs when the host mouse is
    /// not grabbed.</para>
    /// </remarks>
    public sealed class MacLowMemoryPointer
    {
        /// <summary>
        /// MTemp — the un-pinned position, a Point of vertical word then horizontal word.
        /// </summary>
        public const uint MTempAddress = 0x0828;

        /// <summary>
        /// RawMouse — the pinned position, same Point layout.
        /// </summary>
        public const uint RawMouseAddress = 0x082C;

        /// <summary>
        /// Mouse — the position the OS has accepted. Read only; the ROM owns it.
        /// </summary>
        public const uint MouseAddress = 0x0830;

        /// <summary>
        /// CrsrNew — set to ask the cursor task for a redraw.
        /// </summary>
        public const uint CrsrNewAddress = 0x08CE;

        /// <summary>
        /// CrsrCouple — non-zero while the cursor follows the mouse.
        /// </summary>
        public const uint CrsrCoupleAddress = 0x08CF;

        /// <summary>
        /// WarmStart — holds <c>'WLSC'</c> once the Mac has started.
        /// </summary>
        public const uint WarmStartAddress = 0x0CFC;

        /// <summary>
        /// The <c>'WLSC'</c> signature the ROM leaves at <see cref="WarmStartAddress"/>.
        /// </summary>
        public const uint WarmStartSignature = 0x574C5343;

        private readonly ISystemBus _bus;
        private readonly uint _addressMask;

        private int _lastVertical = int.MinValue;
        private int _lastHorizontal = int.MinValue;

        /// <summary>
        /// Create a writer over a machine's system bus.
        /// </summary>
        /// <param name="bus">
        /// The bus whose low memory holds the System globals.
        /// </param>
        /// <param name="addressMask">
        /// Mask applied to every address, so a 24-bit machine reaches RAM the same way its CPU
        /// does. Pass <c>0x00FF_FFFF</c> for a 24-bit compact Mac, <c>0xFFFF_FFFF</c> for a
        /// 32-bit machine.
        /// </param>
        public MacLowMemoryPointer(ISystemBus bus, uint addressMask)
        {
            _bus = bus;
            _addressMask = addressMask;
        }

        /// <summary>
        /// Whether the guest has got far enough through its boot to own the cursor globals.
        /// </summary>
        /// <value>
        /// <see langword="true"/> once either readiness signal is present. See the remarks for
        /// why there are two.
        /// </value>
        /// <remarks>
        /// <para><b>Two signals, because one ROM family does not carry the other's</b></para>
        /// Basilisk II gates this on <c>'WLSC'</c> at <see cref="WarmStartAddress"/>, and that is
        /// right for the 32-bit-clean ROMs it supports. A compact Macintosh does not put it
        /// there: measured on a Mac Plus booted to the Finder, <c>$0CFC</c> held
        /// <c>0x00415BCC</c> — an address, not a signature. Gating only on <c>'WLSC'</c>
        /// therefore refused every position on the whole compact family.
        ///
        /// <para>So the fallback takes TWO facts together, because either alone is fooled by a
        /// machine that has not booted. <see cref="CrsrCoupleAddress"/> is the ROM's own "the
        /// cursor follows the mouse" flag — zero on cleared RAM, set once the cursor system is up
        /// (measured as <c>0xFF</c> on a booted Mac Plus). On its own that is not enough: a IIci
        /// with no ROM run reads <c>0xFF</c> from unmapped bus at EVERY one of these addresses,
        /// so "non-zero" and "nobody home" look identical. The second fact is that
        /// <see cref="RawMouseAddress"/> must hold a point actually ON the screen. An unmapped
        /// read gives <c>0xFFFFFFFF</c>, which is the point (-1,-1) and plainly not a cursor
        /// position, so the pair separates a booted System from a dark machine.</para>
        /// </remarks>
        /// <param name="screenWidth">
        /// Guest screen width in pixels.
        /// </param>
        /// <param name="screenHeight">
        /// Guest screen height in pixels.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the guest owns its cursor globals.
        /// </returns>
        public bool GuestHasStarted(int screenWidth, int screenHeight)
        {
            // The signature the 32-bit-clean ROMs leave behind is conclusive on its own.
            if (ReadLong(WarmStartAddress) == WarmStartSignature) return true;

            if (_bus.ReadMemory(CrsrCoupleAddress & _addressMask) == 0) return false;

            ReadCurrent(out int vertical, out int horizontal);
            if (horizontal < 0 || horizontal >= screenWidth) return false;
            if (vertical < 0 || vertical >= screenHeight) return false;
            return true;
        }

        /// <summary>
        /// Forget the last delivered position, so the next call writes even if it repeats it.
        /// </summary>
        /// <remarks>
        /// Call this on machine reset and whenever the mode is switched on. Without it, turning
        /// absolute mode back on after a spell of relative movement would skip the first position
        /// that happens to equal the one delivered before the switch, and the pointer would sit
        /// wrong until the host moved somewhere else.
        /// </remarks>
        public void Forget()
        {
            _lastVertical = int.MinValue;
            _lastHorizontal = int.MinValue;
        }

        /// <summary>
        /// Read back the position the System currently believes the pointer has.
        /// </summary>
        /// <param name="vertical">
        /// Vertical coordinate from RawMouse.
        /// </param>
        /// <param name="horizontal">
        /// Horizontal coordinate from RawMouse.
        /// </param>
        public void ReadCurrent(out int vertical, out int horizontal)
        {
            uint packed = ReadLong(RawMouseAddress);
            vertical = (short)((packed >> 16) & 0xFFFF);
            horizontal = (short)(packed & 0xFFFF);
        }

        /// <summary>
        /// Write an absolute position into the System's cursor globals.
        /// </summary>
        /// <param name="x">
        /// Horizontal position in guest pixels, pinned to the screen by the caller.
        /// </param>
        /// <param name="y">
        /// Vertical position in guest pixels, 0 at the top.
        /// </param>
        /// <param name="screenWidth">
        /// Guest screen width, used by the readiness check.
        /// </param>
        /// <param name="screenHeight">
        /// Guest screen height, used by the readiness check.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the position was written. <see langword="false"/> when the
        /// guest does not own its cursor globals yet, or when the position has not changed since
        /// the last write — repeating a position would ask the ROM to redraw for nothing.
        /// </returns>
        public bool Deliver(int x, int y, int screenWidth, int screenHeight)
        {
            if (!GuestHasStarted(screenWidth, screenHeight)) return false;
            if (y == _lastVertical && x == _lastHorizontal) return false;

            _lastVertical = y;
            _lastHorizontal = x;

            // A Mac Point is VERTICAL first, then horizontal. Getting the two the wrong way round
            // gives a pointer that moves diagonally mirrored while still looking alive, which is
            // a far more confusing failure than one that does not move at all.
            WritePoint(MTempAddress, y, x);
            WritePoint(RawMouseAddress, y, x);

            // Ask for a redraw, but only as strongly as the cursor is coupled. See the remarks on
            // this class for why this is a COPY and not a constant.
            byte couple = _bus.ReadMemory(CrsrCoupleAddress & _addressMask);
            _bus.WriteMemory(CrsrNewAddress & _addressMask, couple);
            return true;
        }

        /// <summary>
        /// Write a Mac Point — vertical word then horizontal word, big-endian.
        /// </summary>
        /// <param name="address">
        /// Address of the Point.
        /// </param>
        /// <param name="vertical">
        /// Vertical coordinate.
        /// </param>
        /// <param name="horizontal">
        /// Horizontal coordinate.
        /// </param>
        private void WritePoint(uint address, int vertical, int horizontal)
        {
            uint at = address & _addressMask;
            _bus.WriteMemory(at, (byte)((vertical >> 8) & 0xFF));
            _bus.WriteMemory(at + 1, (byte)(vertical & 0xFF));
            _bus.WriteMemory(at + 2, (byte)((horizontal >> 8) & 0xFF));
            _bus.WriteMemory(at + 3, (byte)(horizontal & 0xFF));
        }

        /// <summary>
        /// Read a big-endian longword from low memory.
        /// </summary>
        /// <param name="address">
        /// Address to read.
        /// </param>
        /// <returns>
        /// The four bytes as one value.
        /// </returns>
        private uint ReadLong(uint address)
        {
            uint at = address & _addressMask;
            uint value = 0;
            for (int b = 0; b < 4; b++)
            {
                value = (value << 8) | _bus.ReadMemory(at + (uint)b);
            }
            return value;
        }
    }
}
