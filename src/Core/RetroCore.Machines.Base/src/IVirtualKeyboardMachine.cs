//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability for a machine that can describe its own keyboard as a virtual-keyboard layout.
    /// </summary>
    /// <remarks>
    /// A host shows an on-screen keyboard that matches the real machine by querying this interface.
    /// A machine with a scanned matrix typically returns
    /// <c>MatrixKeyboardBase.BuildKeyboardLayout()</c>; a latch / non-matrix machine (Apple II,
    /// Macintosh, Sun) returns an authored layout, usually from a shared family keyboard package.
    /// Either way every key (including special keys a PC keyboard cannot produce — BREAK, RESET,
    /// RUN/STOP, graphic characters) is present and wired to the same input path as physical typing.
    /// Machines that do not implement this expose no on-screen keyboard (the host shows none rather
    /// than a made-up one).
    /// </remarks>
    public interface IVirtualKeyboardMachine
    {
        /// <summary>
        /// Builds the keyboard layout describing this machine's keyboard.
        /// </summary>
        /// <returns>
        /// A layout the host renders as clickable keys.
        /// </returns>
        KeyboardLayout GetKeyboardLayout();

        /// <summary>
        /// Resolves a host key to the matrix cell of the on-screen key that backs it,
        /// so the host can highlight that key when its physical counterpart is pressed.
        /// </summary>
        /// <remarks>
        /// The returned <paramref name="matrixColumn"/> / <paramref name="matrixRow"/>
        /// match the <c>KeyDefinition.MatrixColumn</c> / <c>MatrixRow</c> of the layout
        /// from <see cref="GetKeyboardLayout"/>. The default implementation reports no
        /// mapping; matrix-keyboard machines override it.
        /// </remarks>
        /// <param name="key">The host key whose on-screen cell is wanted.</param>
        /// <param name="matrixColumn">On success, the key's matrix column.</param>
        /// <param name="matrixRow">On success, the key's matrix row.</param>
        /// <returns><see langword="true"/> when the key maps to an on-screen cell.</returns>
        bool TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        /// <summary>
        /// Reports the live on/off state of an indicator lamp (LED) on this machine's keyboard.
        /// </summary>
        /// <remarks>
        /// The lamp ids match the <c>KeyboardIndicator.Id</c> values in the layout from
        /// <see cref="GetKeyboardLayout"/> (both standalone lamps and on-key lamps). The machine
        /// keeps the live state by translating a chip signal (e.g. an addressable-latch output line
        /// or a cassette motor relay) into a lamp state; the host polls this to draw the lamp lit or
        /// unlit. The default implementation reports no lamp; machines with lamps override it.
        /// </remarks>
        /// <param name="id">The indicator id whose state is wanted.</param>
        /// <param name="on">On success, <see langword="true"/> when the lamp is lit.</param>
        /// <returns><see langword="true"/> when the machine has a lamp with that id.</returns>
        bool TryGetIndicatorState(string id, out bool on)
        {
            on = false;
            return false;
        }
    }
}
