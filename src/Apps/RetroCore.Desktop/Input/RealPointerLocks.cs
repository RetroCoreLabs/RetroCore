//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// Makes the pointer lock that fits a window, or null when there is none for it.
    /// </summary>
    /// <param name="window">
    /// The window the machine's picture is in.
    /// </param>
    /// <returns>
    /// The lock, or null.
    /// </returns>
    public delegate IRealPointerLock? RealPointerLockMaker(TopLevel window);

    /// <summary>
    /// Chooses the pointer lock for a window by the kind of window it really is.
    /// </summary>
    public static class RealPointerLocks
    {
        /// <summary>
        /// Makes the pointer lock for a window.
        /// </summary>
        /// <remarks>
        /// The window's handle says what it is: HWND on Windows, XID on X11 (also under Wayland,
        /// where the program is an X11 window through XWayland). A window of a test without a screen
        /// has neither, so a test can never take the user's mouse.
        /// </remarks>
        /// <param name="window">
        /// The window the machine's picture is in.
        /// </param>
        /// <returns>
        /// The lock, or null when the window is of another kind.
        /// </returns>
        public static IRealPointerLock? For(TopLevel window)
        {
            IPlatformHandle? handle = window.TryGetPlatformHandle();
            if (handle == null) return null;
            if (OperatingSystem.IsWindows() && string.Equals(handle.HandleDescriptor, "HWND", StringComparison.Ordinal))
            {
                return new WindowsPointerHold();
            }
            if (OperatingSystem.IsLinux() && string.Equals(handle.HandleDescriptor, "XID", StringComparison.Ordinal))
            {
                return new X11PointerHold(handle.Handle, work => Dispatcher.UIThread.Post(() => work(), DispatcherPriority.Input));
            }
            return null;
        }
    }
}
