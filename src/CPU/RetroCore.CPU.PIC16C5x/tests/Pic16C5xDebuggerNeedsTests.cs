//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// The debugger's needs that come while this CPU runs.
    /// </summary>
    [TestFixture]
    public sealed class Pic16C5xDebuggerNeedsTests : Pic16C5xTestFixture
    {
        /// <summary>
        /// A breakpoint, a register watch, a trace and the recent addresses.
        /// </summary>
        [Test]
        public void WhatTheDebuggerWants_IsObeyedFromTheNextInstruction()
        {
            LoadProg(new ushort[20]);   // 0 is NOP
            DebuggerNeedsCheck.ObeyedFromTheNextInstruction(cpu, () => cpu.ExecuteOne());
        }
    }
}
