//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// A move of the held pointer, or a change of its buttons.
    /// </summary>
    /// <param name="deltaX">
    /// How far it moved to the right, in screen pixels.
    /// </param>
    /// <param name="deltaY">
    /// How far it moved down, in screen pixels.
    /// </param>
    /// <param name="left">
    /// Whether the left button is down.
    /// </param>
    /// <param name="middle">
    /// Whether the middle button is down.
    /// </param>
    /// <param name="right">
    /// Whether the right button is down.
    /// </param>
    public delegate void HeldPointerMoved(double deltaX, double deltaY, bool left, bool middle, bool right);

    /// <summary>
    /// The pointer was given back without being asked for.
    /// </summary>
    public delegate void HeldPointerLost();

    /// <summary>
    /// Holds the real pointer of the computer for a machine that has captured the mouse, so it can
    /// be moved without end and cannot leave the picture.
    /// </summary>
    /// <remarks>
    /// There are two kinds. On Windows the pointer stays with the window: it is kept inside the
    /// picture and the caller puts it back on the centre after every move it sees
    /// (<see cref="PutBack"/>). On X11 the lock takes the pointer over: the window sees no pointer
    /// events while it is held, and the lock reports the moves and buttons itself
    /// (<see cref="ReportsMoves"/>). Used on the UI thread only; the events come there too.
    /// </remarks>
    public interface IRealPointerLock
    {
        /// <summary>
        /// Gets a value indicating whether the lock reports moves and buttons with
        /// <see cref="OnMoved"/>, in place of the window's own pointer events.
        /// </summary>
        bool ReportsMoves { get; }

        /// <summary>
        /// Raised for moves and buttons, when <see cref="ReportsMoves"/> is true.
        /// </summary>
        event HeldPointerMoved? OnMoved;

        /// <summary>
        /// Raised when the lock let the pointer go by itself.
        /// </summary>
        event HeldPointerLost? OnLost;

        /// <summary>
        /// Takes the pointer.
        /// </summary>
        /// <param name="picture">
        /// The machine's picture, in screen pixels.
        /// </param>
        /// <param name="centre">
        /// The centre of the picture, in screen pixels.
        /// </param>
        /// <returns>
        /// False when the pointer could not be taken; it is free then, and a later try may work.
        /// </returns>
        bool Hold(PixelRect picture, PixelPoint centre);

        /// <summary>
        /// Puts the pointer back on the centre after a move. Does nothing when
        /// <see cref="ReportsMoves"/> is true.
        /// </summary>
        /// <param name="centre">
        /// The centre of the picture, in screen pixels.
        /// </param>
        void PutBack(PixelPoint centre);

        /// <summary>
        /// Gives the pointer back. Safe to call when it is not held.
        /// </summary>
        void LetGo();
    }
}
