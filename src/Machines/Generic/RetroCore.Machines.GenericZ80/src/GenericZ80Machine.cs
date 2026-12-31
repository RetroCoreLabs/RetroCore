//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.GenericZ80
{
    /// <summary>
    /// Minimal Zilog Z80 machine: flat 64 KB RAM on the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> + a
    /// <see cref="CpuZ80"/>. Intended as the test harness that lets us
    /// validate the complete NuGet stack — CPU + bus + machine + debugger
    /// attachment + DAP server — against a tiny hand-encoded program loaded
    /// into RAM at <c>$0000</c>, without pulling in any peripheral.
    /// </summary>
    /// <remarks>
    /// <para><b>Reset behaviour</b>. The Z80 has no reset vector — PC is
    /// hardware-cleared to <c>$0000</c>. <see cref="MountProgram"/> writes
    /// program bytes starting at <see cref="ProgramOrigin"/> (<c>$0000</c>)
    /// and resets the CPU. Stack pointer is initialised to <c>$FFFF</c>
    /// after reset (Z80 silicon default).</para>
    ///
    /// <para><b>Run loop</b>. Retires up to <paramref><c>maxInstructions</c></paramref>
    /// in batches of 1024; bails early on <see cref="MachineBase.StopRequested"/>
    /// or when the CPU latches a non-NONE <see cref="StopMode"/> (HLT lands
    /// in WAIT). Tests typically end programs with HLT so the machine
    /// stops at a known PC.</para>
    /// </remarks>
    [Machine(
        FolderName = "GenericZ80",
        WindowTitle = "Generic Zilog Z80 machine",
        Description = "Minimal Z80 machine for CPU + DAP-stack validation — flat 64KB RAM, no peripherals, reset PC = $0000.",
        Id = "genericz80",
        DisplayName = "Generic Zilog Z80",
        Family = "Z80",
        Vendor = "Zilog",
        Tags = new[] { "z80", "harness", "cpu-validation", "minimal" })]
    public sealed class GenericZ80Machine : MachineBase
    {
        private const uint RamStart = 0x0000;
        private const uint RamEnd = 0xFFFF;

        /// <summary>Default program origin — Z80 starts at <c>$0000</c> on reset.</summary>
        public const ushort ProgramOrigin = 0x0000;

        private readonly CpuZ80 _cpu;
        private readonly SystemBus.SystemBus _bus;

        /// <summary>Strongly-typed accessor for the Z80 CPU.</summary>
        public CpuZ80 Z80 => _cpu;

        /// <summary>Direct bus accessor — test code reads / writes RAM via <c>machine.Bus</c>.</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>True parameterless constructor — required by the catalogue's reflective instantiation.</summary>
        public GenericZ80Machine()
            : this(BuildComponents())
        {
        }

        private GenericZ80Machine((SystemBus.SystemBus bus, CpuZ80 cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            Reset();
        }

        /// <summary>
        /// Write <paramref name="program"/> into RAM starting at
        /// <see cref="ProgramOrigin"/> (default <c>$0000</c>), then reset
        /// the CPU so PC = <paramref name="origin"/>.
        /// </summary>
        /// <param name="program">Raw Z80 machine code bytes.</param>
        /// <param name="origin">Load address. Z80 always resets to <c>$0000</c>; non-zero only makes sense for a JP at $0000 that jumps into the chosen origin.</param>
        public void MountProgram(byte[] program, ushort origin = ProgramOrigin)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            for (int i = 0; i < program.Length; i++)
            {
                _bus.WriteMemory((uint)(origin + i), program[i]);
            }
            _cpu.Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu)) return 0;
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
                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            // The debugger, as in MachineBase.RunScheduled.
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        executed++;

                        // HLT. The machine has no chip that could interrupt, so nothing on it would end the wait.
                        if (_cpu.Registers.stopMode.HasFlag(StopMode.WAIT))
                        {
                            EnterHalted("HLT");
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }

        private static (SystemBus.SystemBus bus, CpuZ80 cpu) BuildComponents()
        {
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Ram(RamStart, RamEnd, "Flat_RAM_64KB")
                .Build();

            CpuZ80 cpu = new CpuZ80(bus);
            return (bus, cpu);
        }
    }
}
