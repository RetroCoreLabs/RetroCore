//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Attribute to describe CPU characteristics and automatically configure CPU settings
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public class CpuDescriptionAttribute : Attribute
    {
        /// <summary>Endian-ness of the CPU as a human-readable string ("little", "big").</summary>
        public string Endian { get; }

        /// <summary>Number of address bits (16 / 20 / 24 / 32 / 64).</summary>
        public int AddressBits { get; }

        /// <summary>Preferred numeric presentation for this CPU ("hex", "cmbHex", "octal", etc.).</summary>
        public string NumericPresentation { get; }

        /// <summary>Call-stack convention used by this CPU ("stack", "linkRegister", "custom").</summary>
        public string CallStackConvention { get; }

        /// <summary>Canonical stack register name (e.g. "SP", "A7") when applicable.</summary>
        public string? StackRegister { get; }

        /// <summary>Canonical link register name (e.g. "LR", "R14") when applicable.</summary>
        public string? LinkRegister { get; }

        /// <summary>Create a CPU description attribute.</summary>
        public CpuDescriptionAttribute(
            string endian,
            int addressBits,
            string numericPresentation,
            string callStackConvention,
            string? stackRegister = null,
            string? linkRegister = null)
        {
            Endian = endian;
            AddressBits = addressBits;
            NumericPresentation = numericPresentation;
            CallStackConvention = callStackConvention;  // See MINIMAL_CALL_STACK_TRACKING.md
            StackRegister = stackRegister;
            LinkRegister = linkRegister;
        }
    }
}
