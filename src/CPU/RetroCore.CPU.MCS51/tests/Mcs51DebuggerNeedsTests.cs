//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// The debugger's needs that come while this CPU runs.
    /// </summary>
    [TestFixture]
    public sealed class Mcs51DebuggerNeedsTests : Mcs51TestFixture
    {
        /// <summary>
        /// A breakpoint, a register watch, a trace and the recent addresses.
        /// </summary>
        [Test]
        public void WhatTheDebuggerWants_IsObeyedFromTheNextInstruction()
        {
            // Program memory is all zeros, which is NOP.
            DebuggerNeedsCheck.ObeyedFromTheNextInstruction(Cpu, () => Cpu.ExecuteOne());
        }
    }
}
