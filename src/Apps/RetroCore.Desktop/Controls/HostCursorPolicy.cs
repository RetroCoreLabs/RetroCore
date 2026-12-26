//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Decides whether the Windows cursor is hidden over the machine's display, and whether the
    /// display holds the pointer after a click.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is its own type</b></para>
    /// The rule was two inline expressions in <see cref="EmulatorDisplayControl"/>, readable only
    /// by moving a real mouse over a real window. Kept here it can be checked against real
    /// machine objects in a headless test, without a pointer device.
    ///
    /// <para><b>The two kinds of machine</b></para>
    /// An <see cref="IAbsolutePointerMachine"/> (Macintosh, Commodore LCD) keeps exactly the rule
    /// it had before this type existed: the cursor is hidden only while absolute delivery is
    /// ACTIVE and the machine asks for it. Changing that would change the Mac, which works.
    ///
    /// <para>Any other <see cref="IPointerInputMachine"/> that is also an
    /// <see cref="IHostCursorMachine"/> (Sun-3, Atari ST, CoCo 3) has only a relative mouse, so
    /// there is no absolute mode to wait for: its <c>host-cursor</c> option alone decides.</para>
    ///
    /// <para><b>Hidden means held</b></para>
    /// Whenever the cursor is hidden the first click also takes the pointer, exactly as on the
    /// Mac. With the Windows arrow gone the user steers by the guest's arrow, and the guest arrow
    /// lags and drifts from the real pointer, so the real pointer would leave the display while
    /// the user still thinks it is inside. A held pointer keeps sending motion to the display;
    /// Ctrl+Alt+End gives it back, and the status bar says so.</para>
    /// </remarks>
    public static class HostCursorPolicy
    {
        /// <summary>
        /// Whether the machine wants the Windows cursor hidden while the pointer is over its display.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or <see langword="null"/> when nothing is attached.
        /// </param>
        /// <returns>
        /// <see langword="true"/> to hide the host cursor over the display.
        /// </returns>
        public static bool HidesHostCursor(object? machine)
        {
            if (machine is IAbsolutePointerMachine absolute)
            {
                // Unchanged Mac rule: only while absolute delivery is on.
                return absolute.AbsolutePointerSupported
                       && absolute.AbsolutePointerEnabled
                       && !absolute.ShowHostCursor;
            }

            // A relative-only mouse: the option alone decides. A machine that takes no mouse
            // input never hides the cursor, whatever it says, because nothing would follow it.
            return machine is IPointerInputMachine
                   && machine is IHostCursorMachine cursor
                   && !cursor.ShowHostCursor;
        }

        /// <summary>
        /// Whether a click into the display should hold the pointer for the machine.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or <see langword="null"/> when nothing is attached.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a grab is worth taking.
        /// </returns>
        /// <remarks>
        /// The same answer as <see cref="HidesHostCursor"/>. A machine that shows the host cursor
        /// needs no grab: the user can see exactly where the real pointer is.
        /// </remarks>
        public static bool WantsPointerGrab(object? machine)
        {
            return HidesHostCursor(machine);
        }
    }
}
