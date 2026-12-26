//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// Shared set-up: a core on a bus with 64 KB of program memory (as RAM, so tests can write
    /// programs into it) and 64 KB of external data memory.
    /// </summary>
    public abstract class Mcs51TestFixture
    {
        /// <summary>
        /// Program memory, shared with the bus.
        /// </summary>
        protected byte[] Code = new byte[65536];

        /// <summary>
        /// External data memory, shared with the bus.
        /// </summary>
        protected byte[] Xdata = new byte[65536];

        /// <summary>
        /// The bus.
        /// </summary>
        protected SystemBusType Bus = null!;

        /// <summary>
        /// The core under test.
        /// </summary>
        protected Mcs51Cpu Cpu = null!;

        /// <summary>
        /// The family member the fixture builds. Defaults to the 8051.
        /// </summary>
        protected virtual Mcs51Variant Variant => Mcs51Variant.I8051;

        /// <summary>
        /// The hot state.
        /// </summary>
        protected ref CpuStateMcs51 S => ref Cpu.Registers.State;

        /// <summary>
        /// Build the bus and the core and reset it.
        /// </summary>
        [SetUp]
        public void SetUpCore()
        {
            Code = new byte[65536];
            Xdata = new byte[65536];
            Bus = BuildBus(Code, Xdata);
            Cpu = new Mcs51Cpu(Bus, Variant);
            Cpu.Reset();
        }

        /// <summary>
        /// Build a two-space bus over the given arrays.
        /// </summary>
        /// <param name="code">
        /// Program memory.
        /// </param>
        /// <param name="xdata">
        /// External data memory.
        /// </param>
        /// <returns>
        /// The bus.
        /// </returns>
        public static SystemBusType BuildBus(byte[] code, byte[] xdata)
        {
            return new MachineBuilder()
                .Memory()
                .Space(Mcs51Cpu.CodeSpace, "CODE").Ram(0x0000, 0xFFFF, code, "program memory")
                .Space(Mcs51Cpu.ExternalDataSpace, "XDATA").Ram(0x0000, 0xFFFF, xdata, "external data memory")
                .Build();
        }

        /// <summary>
        /// Write a program at an address.
        /// </summary>
        /// <param name="address">
        /// Where.
        /// </param>
        /// <param name="program">
        /// The bytes.
        /// </param>
        protected void LoadAt(int address, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) Code[address + i] = program[i];
        }

        /// <summary>
        /// Write a program at 0000h.
        /// </summary>
        /// <param name="program">
        /// The bytes.
        /// </param>
        protected void Load(params byte[] program) => LoadAt(0, program);

        /// <summary>
        /// Run one step.
        /// </summary>
        /// <returns>
        /// Machine cycles used.
        /// </returns>
        protected int Step() => Cpu.ExecuteOne();

        /// <summary>
        /// Run n steps.
        /// </summary>
        /// <param name="n">
        /// How many.
        /// </param>
        protected void Steps(int n)
        {
            for (int i = 0; i < n; i++) Cpu.ExecuteOne();
        }

        /// <summary>
        /// A register of the current bank.
        /// </summary>
        /// <param name="n">
        /// 0 to 7.
        /// </param>
        /// <returns>
        /// A reference to it.
        /// </returns>
        protected ref byte R(int n) => ref Cpu.R(n);

        /// <summary>
        /// True when a PSW flag is set.
        /// </summary>
        /// <param name="mask">
        /// The flag.
        /// </param>
        /// <returns>
        /// The flag.
        /// </returns>
        protected bool Flag(byte mask) => (S.PSW & mask) != 0;
    }
}
