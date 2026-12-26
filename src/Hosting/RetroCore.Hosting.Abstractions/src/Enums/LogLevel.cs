//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Severity level for an <see cref="ILogBridge"/> entry: the same ten levels, in the same order,
    /// as the emulator logger, so a log window can show and filter exactly what the code logged.
    /// </summary>
    /// <remarks>
    /// Ordered so numeric comparisons filter correctly: an entry passes when its level is at least
    /// the minimum. Opcodes is the most detailed, Fatal the most severe.
    /// </remarks>
    public enum LogLevel
    {
        /// <summary>
        /// One line per executed CPU instruction. Very heavy; slows the machine down.
        /// </summary>
        Opcodes = 0,

        /// <summary>
        /// CPU activity.
        /// </summary>
        CPU = 1,

        /// <summary>
        /// Hardware device activity.
        /// </summary>
        Device = 2,

        /// <summary>
        /// Machine activity.
        /// </summary>
        Machine = 3,

        /// <summary>
        /// The most detailed general messages.
        /// </summary>
        Trace = 4,

        /// <summary>
        /// Messages for investigating a problem during development.
        /// </summary>
        Debug = 5,

        /// <summary>
        /// The general flow of the program.
        /// </summary>
        Information = 6,

        /// <summary>
        /// Something unusual that does not stop the program.
        /// </summary>
        Warning = 7,

        /// <summary>
        /// An error that stopped an operation from completing.
        /// </summary>
        Error = 8,

        /// <summary>
        /// An unrecoverable failure that needs attention at once.
        /// </summary>
        Fatal = 9,
    }
}
