//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND100;
using RetroCore.SystemBus;
using RetroCore.Testing;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The debugger's needs that come while this CPU runs.
    /// </summary>
    [TestFixture]
    public sealed class ND100DebuggerNeedsTests
    {
        /// <summary>
        /// A breakpoint, a register watch, a trace and the recent addresses.
        /// </summary>
        [Test]
        public void WhatTheDebuggerWants_IsObeyedFromTheNextInstruction()
        {
            const ushort Start = 0x1000;
            const ushort LoadAWithZero = 0xF100;   // SAA 0
            byte[] memory = new byte[0x20000];
            for (int i = 0; i < 20; i++) memory[(Start + i) * 2] = LoadAWithZero >> 8;
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Memory().Ram(0, (uint)memory.Length - 1, memory, "RAM").Build();
            CpuND100 cpu = new CpuND100(bus);
            ((Registers)cpu.CpuRegisters!).PC = Start;
            DebuggerNeedsCheck.ObeyedFromTheNextInstruction(cpu, () => cpu.ExecuteOne());
        }
    }
}
