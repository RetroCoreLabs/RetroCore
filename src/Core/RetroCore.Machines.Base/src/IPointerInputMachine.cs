//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines that accept POINTER (mouse) input
    /// from the host. The counterpart of <see cref="IInputMachine"/> (keyboard).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host runner forwards relative mouse movement and button state through
    /// the single <see cref="MovePointer"/> method using UI-neutral relative
    /// deltas; the machine translates to its own wire protocol — the IIci's
    /// Apple Desktop Bus mouse (<c>ADBBus.SetMouseDelta</c>), the compact Mac's
    /// quadrature mouse, the Sun's MouseSystems serial encoder, etc.
    /// </para>
    /// <para>
    /// Live SDL events map as: <c>SDL_MOUSEMOTION</c> → <see cref="MovePointer"/>
    /// with <c>(xrel, yrel)</c> and the current held-button state;
    /// <c>SDL_MOUSEBUTTONDOWN</c>/<c>SDL_MOUSEBUTTONUP</c> → <see cref="MovePointer"/>
    /// with zero deltas and the updated button state. The host forwards only while
    /// the CLI overlay is closed (so the machine surface is the active target).
    /// </para>
    /// <para>
    /// A machine that wants the host to capture the mouse must ALSO declare a
    /// non-<c>None</c> <c>[Machine] Mouse</c> protocol so the host knows mouse
    /// capture is meaningful; the two are complementary (the attribute is the
    /// host-capture hint, this interface is the data sink).
    /// </para>
    /// </remarks>
    public interface IPointerInputMachine
    {
        /// <summary>
        /// Deliver relative pointer movement and the current button state.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement since the last event, in host pixels; positive = right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement since the last event, in host pixels; positive = down
        /// (host convention — the machine flips the sign if its protocol needs it).
        /// </param>
        /// <param name="button1">
        /// <see langword="true"/> while the primary (left) button is held.
        /// </param>
        /// <param name="button2">
        /// <see langword="true"/> while the secondary (right) button is held (ignored
        /// by single-button protocols such as the classic Apple/ADB mouse).
        /// </param>
        void MovePointer(int deltaX, int deltaY, bool button1, bool button2);

        /// <summary>
        /// Deliver relative pointer movement and the state of three buttons. This is the one the
        /// host calls; a machine whose mouse has a middle button implements it.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement since the last event, in host pixels; positive = right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement since the last event, in host pixels; positive = down.
        /// </param>
        /// <param name="button1">
        /// <see langword="true"/> while the primary (left) button is held.
        /// </param>
        /// <param name="button2">
        /// <see langword="true"/> while the secondary (right) button is held.
        /// </param>
        /// <param name="button3">
        /// <see langword="true"/> while the middle button is held. A machine that does not
        /// implement this method never hears of it.
        /// </param>
        void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            MovePointer(deltaX, deltaY, button1, button2);
        }
    }
}
