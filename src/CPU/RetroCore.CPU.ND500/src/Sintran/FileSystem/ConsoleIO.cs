//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// Interface for console I/O operations.
    /// Used by INBT/OUTBT/DVINST for character devices and terminals.
    ///
    /// Implementations:
    /// - BlockingConsoleIO: For GUI/interactive mode with queued input and Monitor.Wait/Pulse
    /// - QueuedConsoleIO: For unit tests with pre-queued input
    ///
    /// The machine must set SintranEmulation.ConsoleIO before any terminal I/O MON calls.
    /// Accessing ConsoleIO without setting it throws InvalidOperationException.
    /// </summary>
    public interface IConsoleIO
    {
        /// <summary>
        /// Read a single character from the console.
        /// Returns -1 on EOF or timeout.
        /// </summary>
        int ReadChar();

        /// <summary>
        /// Write a single character to the console.
        /// </summary>
        void WriteChar(int ch);

        /// <summary>
        /// Check if input is available without blocking.
        /// </summary>
        bool IsInputAvailable();

        /// <summary>
        /// Check if the console has been shut down.
        /// When true, ReadChar returning -1 indicates real EOF, not timeout.
        /// </summary>
        bool IsShutdown { get; }

        /// <summary>
        /// Check if the console is interactive (can receive input from user).
        /// When true, DVINST will yield and wait for input if none available.
        /// When false (e.g., unit tests), DVINST returns 0 bytes immediately.
        /// </summary>
        bool IsInteractive { get; }

        /// <summary>
        /// Number of input bytes currently queued and not yet read.
        /// </summary>
        /// <remarks>
        /// This is the "terminal input ring" MON 313B IBRISZ reports as NoInBuffer. The default
        /// is 0 - "nothing pending" - which is the honest answer for a console that cannot see
        /// ahead of the next ReadChar.
        /// </remarks>
        int InputRemaining => 0;

        /// <summary>
        /// Number of input bytes before the next break character, or 0 when the queued input holds
        /// no break character yet.
        /// </summary>
        /// <remarks>
        /// MON 313B IBRISZ's NoUntilBreak. Per the manual contract (ND-860228 lines 14054-14056)
        /// this is NOT the same as <see cref="InputRemaining"/>: a buffer with no CR yet must
        /// report 0.
        /// </remarks>
        int InputUntilBreak => 0;
    }
}

#endif
