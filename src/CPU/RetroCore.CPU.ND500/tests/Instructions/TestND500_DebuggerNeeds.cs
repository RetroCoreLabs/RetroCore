//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The debugger's needs that come while this CPU runs.
    /// </summary>
    [TestFixture]
    public sealed class TestND500_DebuggerNeeds : ND500InstructionTestBase
    {
        /// <summary>
        /// A breakpoint, a register watch, a trace and the recent addresses.
        /// </summary>
        [Test]
        public void WhatTheDebuggerWants_IsObeyedFromTheNextInstruction()
        {
            const byte Noop = 0x03;
            byte[] program = new byte[20];
            System.Array.Fill(program, Noop);
            WriteInstruction(TEST_CODE_ADDRESS, program);
            regs.PC = TEST_CODE_ADDRESS;
            DebuggerNeedsCheck.ObeyedFromTheNextInstruction(cpu, () => cpu.ExecuteOne());
        }
    }
}
