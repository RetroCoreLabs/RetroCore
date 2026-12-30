//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>
    /// The debugger's needs that come while this CPU runs.
    /// </summary>
    [TestFixture]
    public sealed class Ibm3705DebuggerNeedsTests
    {
        /// <summary>
        /// A breakpoint, a register watch, a trace and the recent addresses.
        /// </summary>
        [Test]
        public void WhatTheDebuggerWants_IsObeyedFromTheNextInstruction()
        {
            const int LoadRegister1WithZero = 0x8100;
            Ibm3705TestFixture fixture = Ibm3705TestFixture.Create();
            for (uint i = 0; i < 20; i++) fixture.Load(Ibm3705TestFixture.Start + 2 * i, LoadRegister1WithZero);
            DebuggerNeedsCheck.ObeyedFromTheNextInstruction(fixture.Cpu, () => fixture.Cpu.ExecuteOne());
        }
    }
}
