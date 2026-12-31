//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The errors for a microword that uses something that is not built.
    /// </summary>
    /// <remarks>
    /// The texts are made here and not where the error is found. A text that is put together from parts makes a lot of machine code, and that code
    /// would stand in the middle of the methods that run for every microword.
    /// </remarks>
    internal static class NotBuilt
    {
        /// <summary>
        /// An error with the address of the microword in it.
        /// </summary>
        /// <param name="before">
        /// The text before the address.
        /// </param>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="after">
        /// The text after the address.
        /// </param>
        /// <returns>
        /// The error, to throw.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static NotImplementedException At(string before, int address, string after)
        {
            return new NotImplementedException($"{before}{Convert.ToString(address, 8)}B{after}");
        }

        /// <summary>
        /// An error about a code, with the address of the microword in it.
        /// </summary>
        /// <param name="what">
        /// What the code is.
        /// </param>
        /// <param name="code">
        /// The code.
        /// </param>
        /// <param name="middle">
        /// The text between the code and the address.
        /// </param>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="after">
        /// The text after the address.
        /// </param>
        /// <returns>
        /// The error, to throw.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static NotImplementedException Code(string what, int code, string middle, int address, string after)
        {
            return new NotImplementedException($"{what}{Convert.ToString(code, 8)}B{middle}{Convert.ToString(address, 8)}B{after}");
        }

        /// <summary>
        /// A word uses a result of the arithmetic boards that is not there.
        /// </summary>
        /// <param name="w">
        /// The word.
        /// </param>
        /// <param name="address">
        /// Its address.
        /// </param>
        /// <param name="overlay">
        /// True when the function field holds the second function of C,ALU.
        /// </param>
        /// <returns>
        /// The error, to throw.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static NotImplementedException Result(in Microword w, int address, bool overlay)
        {
            string what = overlay ? "XRES with C,ALU overlay"
                : $"XRES external-unit function {Convert.ToString(w.ExFunc, 8)}B (EXUNIT {w.ExUnit})";
            return new NotImplementedException(
                $"{what} consumed by a destination at CS {Convert.ToString(address, 8)}B "
                + $"(ORD={w.OrD} ORMEM={w.OrMem} MEMWR={w.MemWr} DSEL={Convert.ToString(w.DSelect, 8)}B): not modeled yet"
                + (overlay ? "" : ", there is no result"));
        }
    }
}
