//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// Makes memory for generated code.
    /// </summary>
    /// <param name="bytes">
    /// How much of it.
    /// </param>
    /// <returns>
    /// The memory.
    /// </returns>
    public delegate ExecutableMemory CodeMemoryMaker(int bytes);

    /// <summary>
    /// Asks the computer for memory for generated code, and takes no for an answer: a processor that gets none runs
    /// its program with its own routines.
    /// </summary>
    public static class CodeMemory
    {
        /// <summary>
        /// Asks for the memory.
        /// </summary>
        /// <param name="processor">
        /// The name of the processor, for <paramref name="problem"/>.
        /// </param>
        /// <param name="bytes">
        /// How much of it.
        /// </param>
        /// <param name="maker">
        /// What makes it, or null for the usual way. A test gives one that refuses. It is not called on a computer
        /// that cannot run generated code.
        /// </param>
        /// <param name="problem">
        /// Receives one line that tells the user why there is none, or null when there is.
        /// </param>
        /// <returns>
        /// The memory, or null.
        /// </returns>
        public static ExecutableMemory? TryCreate(string processor, int bytes, CodeMemoryMaker? maker, out string? problem)
        {
            string reason;
            if (!ExecutableMemory.IsSupported)
            {
                reason = "it needs Windows or Linux on an x86-64 processor, and this is " + RuntimeInformation.OSDescription + " on " + RuntimeInformation.ProcessArchitecture;
            }
            else
            {
                try
                {
                    problem = null;
                    return maker != null ? maker(bytes) : new ExecutableMemory(bytes);
                }
                catch (Exception refused) when (refused is InvalidOperationException or PlatformNotSupportedException or OutOfMemoryException
                    or IOException or Win32Exception or DllNotFoundException or EntryPointNotFoundException)
                {
                    reason = "the system gives no memory for it: " + refused.Message;
                }
            }
            problem = processor + ": this computer cannot run generated code (" + reason + "). The machine runs without it, only slower.";
            return null;
        }
    }
}
