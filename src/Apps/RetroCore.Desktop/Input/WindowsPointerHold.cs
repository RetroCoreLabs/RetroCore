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
    /// Holds the pointer on Windows: kept inside the picture and put back on its centre after every
    /// move (<see cref="Win32PointerLock"/>).
    /// </summary>
    public sealed class WindowsPointerHold : IRealPointerLock
    {
        /// <inheritdoc/>
        public bool ReportsMoves => false;

        /// <inheritdoc/>
        /// <remarks>
        /// Never raised: the window goes on getting the moves.
        /// </remarks>
        public event HeldPointerMoved? OnMoved
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Never raised.
        /// </remarks>
        public event HeldPointerLost? OnLost
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public bool Hold(PixelRect picture, PixelPoint centre)
        {
            Win32PointerLock.Clip(picture.X, picture.Y, picture.Right, picture.Bottom);
            Win32PointerLock.MoveTo(centre.X, centre.Y);
            return true;
        }

        /// <inheritdoc/>
        public void PutBack(PixelPoint centre)
        {
            Win32PointerLock.MoveTo(centre.X, centre.Y);
        }

        /// <inheritdoc/>
        public void LetGo()
        {
            Win32PointerLock.Unclip();
        }
    }
}
