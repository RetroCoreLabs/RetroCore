//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.MCS51.Tests.DapIntegration
{
    /// <summary>
    /// A bare machine for the DAP tests: an 8051 with 64 KB of program memory (RAM, so tests
    /// write programs into it) and 64 KB of external data memory, nothing else.
    /// </summary>
    /// <remarks>
    /// The 8051 has no halt instruction; programs end in "SJMP $" and the tests stop on a PC or
    /// a breakpoint. Idle is not a stop (the timers keep running in it); Power Down is.
    /// </remarks>
    public sealed class Mcs51TestMachine : MachineBase
    {
        private readonly Mcs51Cpu _cpu;
        private readonly byte[] _code;
        private readonly byte[] _xdata;

        /// <summary>
        /// Build the machine.
        /// </summary>
        public Mcs51TestMachine()
            : this(new byte[65536], new byte[65536])
        {
        }

        private Mcs51TestMachine(byte[] code, byte[] xdata)
            : this(code, xdata, Mcs51TestFixture.BuildBus(code, xdata))
        {
        }

        private Mcs51TestMachine(byte[] code, byte[] xdata, SystemBusType bus)
            : this(code, xdata, bus, new Mcs51Cpu(bus))
        {
        }

        private Mcs51TestMachine(byte[] code, byte[] xdata, SystemBusType bus, Mcs51Cpu cpu)
            : base(bus, cpu)
        {
            _code = code;
            _xdata = xdata;
            _cpu = cpu;
            _cpu.Reset();
        }

        /// <summary>
        /// The core, typed.
        /// </summary>
        public Mcs51Cpu Mcs51 => _cpu;

        /// <summary>
        /// Program memory.
        /// </summary>
        public byte[] Code => _code;

        /// <summary>
        /// External data memory.
        /// </summary>
        public byte[] Xdata => _xdata;

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        _cpu.ExecuteOne();
                        executed++;

                        // A breakpoint sets CpuBase.StopMode; Power Down sets the state's stop latch.
                        if (_cpu.StopMode != StopMode.NONE || _cpu.Registers.State.stopMode == StopMode.HALT)
                        {
                            EnterStoppedByCpu(_cpu.StopMode);
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
            }
            return executed;
        }

        /// <summary>
        /// Write a program at an address.
        /// </summary>
        /// <param name="address">
        /// Where.
        /// </param>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        public void Load(int address, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) _code[address + i] = bytes[i];
        }

        /// <summary>
        /// Step until PC reaches an address.
        /// </summary>
        /// <param name="pc">
        /// The address.
        /// </param>
        /// <param name="maxSteps">
        /// Give up after this many steps.
        /// </param>
        /// <returns>
        /// True when PC got there.
        /// </returns>
        public bool RunTo(ushort pc, int maxSteps = 500)
        {
            for (int i = 0; i < maxSteps; i++)
            {
                if (_cpu.Registers.State.PC == pc && _cpu.Registers.State.PendingVector == 0) return true;
                _cpu.ExecuteOne();
            }
            return _cpu.Registers.State.PC == pc;
        }
    }
}
