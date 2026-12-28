//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Tells whether an error from opening a file means that somebody else holds the file.
    /// </summary>
    public static class HeldFile
    {
        // Windows system error codes ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
        private const int WindowsSharingViolation = 32;
        private const int WindowsLockViolation = 33;

        // EAGAIN, the same number as EWOULDBLOCK.
        private const int LinuxLockTaken = 11;
        private const int MacLockTaken = 35;

        /// <summary>
        /// Gets whether the file is open in another program, or in another place in this one, in a
        /// way that shut this open out.
        /// </summary>
        /// <remarks>
        /// <para>
        /// .NET keeps the system's own error number in the low 16 bits of the HResult, and the same
        /// number means different things on different systems, so the system is asked first. Windows
        /// gives 32 or 33. Linux gives 11: measured 2026-12-27 with .NET 11 for a file held by a
        /// stream of this program, for one another program holds with a file lock, and for
        /// <see cref="FileStream.Lock(long, long)"/> on a file another program has a record lock on.
        /// 35 for macOS is from its errno.h and is not measured.
        /// </para>
        /// <para>
        /// Linux refuses less than Windows does. In the same measurement an open was refused only
        /// when it or the holder shared nothing (<see cref="FileShare.None"/>): two writers that
        /// both allow readers get no error at all, so a caller that must be the only writer has to
        /// lock the file too.
        /// </para>
        /// </remarks>
        /// <param name="error">The error from opening, locking or moving the file.</param>
        /// <returns>True when the file is held by somebody else.</returns>
        public static bool IsHeldByAnother(IOException error)
        {
            ArgumentNullException.ThrowIfNull(error);
            int code = error.HResult & 0xFFFF;
            if (OperatingSystem.IsWindows())
            {
                return code == WindowsSharingViolation || code == WindowsLockViolation;
            }
            return code == (OperatingSystem.IsMacOS() ? MacLockTaken : LinuxLockTaken);
        }
    }
}
