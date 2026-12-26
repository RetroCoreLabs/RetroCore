//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.InteropServices;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// Holds the Windows mouse pointer inside a screen rectangle and puts it back on a point, for
    /// mouse capture (Nuget/TODO.md item 16). Avalonia 11 has no pointer lock of its own.
    /// </summary>
    /// <remarks>
    /// Used only for a real Windows window (the control checks the window handle is an HWND); a
    /// headless test window never reaches these calls, so tests never move the real mouse.
    /// User32: <c>ClipCursor</c> keeps the pointer inside a rectangle until it is called with null;
    /// <c>SetCursorPos</c> moves the pointer to a screen point.
    /// </remarks>
    internal static class Win32PointerLock
    {
        /// <summary>
        /// Keeps the pointer inside a screen rectangle (physical pixels).
        /// </summary>
        /// <param name="left">Left edge.</param>
        /// <param name="top">Top edge.</param>
        /// <param name="right">Right edge (not included).</param>
        /// <param name="bottom">Bottom edge (not included).</param>
        public static void Clip(int left, int top, int right, int bottom)
        {
            Rect r = new Rect { Left = left, Top = top, Right = right, Bottom = bottom };
            ClipCursor(ref r);
        }

        /// <summary>
        /// Lets the pointer go anywhere again.
        /// </summary>
        public static void Unclip()
        {
            ClipCursor(System.IntPtr.Zero);
        }

        /// <summary>
        /// Moves the pointer to a screen point (physical pixels).
        /// </summary>
        /// <param name="x">Horizontal position.</param>
        /// <param name="y">Vertical position.</param>
        public static void MoveTo(int x, int y)
        {
            SetCursorPos(x, y);
        }

        [DllImport("user32.dll")]
        private static extern bool ClipCursor(ref Rect rect);

        [DllImport("user32.dll")]
        private static extern bool ClipCursor(System.IntPtr rect);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
