//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability for a machine that can place its pointer at an ABSOLUTE guest-screen
    /// position, instead of only accumulating relative movement.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a second path exists at all</b></para>
    /// <see cref="IPointerInputMachine.MovePointer"/> feeds the guest's real pointing hardware:
    /// the compact Macintosh's quadrature lines, the IIci's Apple Desktop Bus mouse, a Sun's
    /// serial mouse. That is what a program reading the raw device expects, and it is the only
    /// path a button can travel. It has two costs a windowed emulator feels immediately. The
    /// guest applies its OWN acceleration curve on top of the host's, and the two pointers drift
    /// apart the moment the host pointer is stopped by a window edge while the guest pointer
    /// still has room.
    ///
    /// <para>Absolute delivery avoids both: the position is handed to the guest as a coordinate,
    /// so the guest pointer lands on exactly the pixel the host pointer is over, with no
    /// acceleration in between and no accumulated drift. The price is that a program reading the
    /// pointing device directly sees no movement, which is why this is a MODE and not a
    /// replacement — a grabbed or full-screen host, and anything reading the raw device, still
    /// wants the relative path.</para>
    ///
    /// <para><b>Buttons never travel this path</b></para>
    /// Only motion is delivered absolutely; button state continues to go through
    /// <see cref="IPointerInputMachine.MovePointer"/> and the real hardware, because a button is
    /// not a coordinate and the guest has no other way to learn about it.
    ///
    /// <para>The pattern follows Basilisk II and SheepShaver, which pick between the two at run
    /// time on whether the host has grabbed the mouse.</para>
    /// </remarks>
    public interface IAbsolutePointerMachine : IHostCursorMachine
    {
        /// <summary>
        /// Whether this machine can deliver absolute pointer positions AT ALL.
        /// </summary>
        /// <value>
        /// <see langword="true"/> when the machine has an absolute path implemented. A host must
        /// check this before offering the mode, because a machine may implement the interface and
        /// still be unable to use it in its current configuration.
        /// </value>
        bool AbsolutePointerSupported { get; }

        /// <summary>
        /// Whether absolute delivery is currently switched on.
        /// </summary>
        /// <value>
        /// <see langword="true"/> to deliver motion as absolute coordinates through
        /// <see cref="MovePointerAbsolute"/>. The DEFAULT belongs to the machine, not to this
        /// contract, and is exposed as its <c>absolute-mouse</c> option; every machine that
        /// implements this today defaults it on. Setting it on a machine whose
        /// <see cref="AbsolutePointerSupported"/> is <see langword="false"/> has no effect.
        /// </value>
        bool AbsolutePointerEnabled { get; set; }

        // ShowHostCursor moved to IHostCursorMachine, which this interface extends, so that a
        // machine with only a relative mouse (a Sun-3, an Atari ST) can answer the same question.
        // Its documentation moved with it.

        /// <summary>
        /// Width of the guest screen in pixels, so a host can map its own window coordinates.
        /// </summary>
        /// <value>
        /// Guest screen width; 0 when the machine has no display yet.
        /// </value>
        int PointerScreenWidth { get; }

        /// <summary>
        /// Height of the guest screen in pixels, so a host can map its own window coordinates.
        /// </summary>
        /// <value>
        /// Guest screen height; 0 when the machine has no display yet.
        /// </value>
        int PointerScreenHeight { get; }

        /// <summary>
        /// Place the pointer at an absolute position in guest-screen pixels.
        /// </summary>
        /// <param name="x">
        /// Horizontal position, 0 at the left edge. Values outside the screen are pinned by the
        /// machine, so a host may pass a coordinate from a letterboxed or scaled window without
        /// checking it first.
        /// </param>
        /// <param name="y">
        /// Vertical position, 0 at the TOP edge — host convention. A machine whose guest counts
        /// from the bottom flips the sign itself.
        /// </param>
        /// <param name="button1">
        /// <see langword="true"/> while the primary (left) button is held.
        /// </param>
        /// <param name="button2">
        /// <see langword="true"/> while the secondary (right) button is held; ignored by
        /// single-button protocols such as the classic Apple mouse.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the position was delivered to the guest. It returns
        /// <see langword="false"/> while the mode is off, while the machine cannot support it, or
        /// while the guest is not yet far enough through its boot to own the pointer — a host
        /// should treat that as "not yet" and simply carry on, not as an error.
        /// </returns>
        bool MovePointerAbsolute(int x, int y, bool button1, bool button2);
    }
}
