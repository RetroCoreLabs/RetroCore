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
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Generic6809
{
    /// <summary>
    /// Minimal Motorola MC6809 machine: flat 64 KB RAM on the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> + a
    /// <see cref="CpuMC6809"/>. Intended as the test harness that lets us
    /// validate the complete NuGet stack — CPU + bus + machine + debugger
    /// attachment + DAP server — against a tiny hand-encoded program loaded
    /// into RAM, without pulling in PIAs, SAM, VDG, or any real peripheral.
    /// </summary>
    /// <remarks>
    /// <para><b>Reset vector handling</b>. The MC6809 reads PC from
    /// <c>$FFFE/$FFFF</c> (big-endian: hi byte first, lo byte second) on
    /// reset. <see cref="MountProgram"/> writes the program bytes starting
    /// at <see cref="ProgramOrigin"/> (default <c>$F000</c>) and patches
    /// the reset vector to point there; the subsequent CPU reset picks the
    /// new PC up.</para>
    ///
    /// <para><b>Run loop</b>. Retires up to <paramref><c>maxInstructions</c></paramref>
    /// in batches of 1024; bails early on <see cref="MachineBase.StopRequested"/>
    /// or when the CPU latches a non-NONE <see cref="StopMode"/> (the MC6809
    /// <c>SYNC</c> instruction lands in WAIT). Tests can also use <c>BRA *</c>
    /// (branch-to-self) as a defined idle marker — the CPU stays at the
    /// same PC every iteration which is easy to assert on.</para>
    /// </remarks>
    [Machine(
        FolderName = "Generic6809",
        WindowTitle = "Generic Motorola MC6809 machine",
        Description = "Minimal MC6809 machine for CPU + DAP-stack validation — flat 64KB RAM, no peripherals, reset vector at $FFFE.",
        Id = "generic6809",
        DisplayName = "Generic MC6809",
        Family = "MC6809",
        Vendor = "Motorola",
        Tags = new[] { "mc6809", "6809", "harness", "cpu-validation", "minimal" })]
    public sealed class Generic6809Machine : MachineBase
    {
        private const uint RamStart = 0x0000;
        private const uint RamEnd = 0xFFFF;

        /// <summary>Default ROM / test-program load address.</summary>
        public const ushort ProgramOrigin = 0xF000;

        /// <summary>Reset-vector high-byte address — MC6809 silicon-defined, big-endian.</summary>
        public const ushort ResetVectorHigh = 0xFFFE;

        /// <summary>Reset-vector low-byte address.</summary>
        public const ushort ResetVectorLow = 0xFFFF;

        private readonly CpuMC6809 _cpu;
        private readonly SystemBus.SystemBus _bus;

        /// <summary>Strongly-typed accessor for the MC6809 CPU.</summary>
        public CpuMC6809 MC6809 => _cpu;

        /// <summary>Direct bus accessor — test code reads / writes RAM via <c>machine.Bus</c>.</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>True parameterless constructor — required by the catalogue's reflective instantiation.</summary>
        public Generic6809Machine()
            : this(BuildComponents())
        {
        }

        private Generic6809Machine((SystemBus.SystemBus bus, CpuMC6809 cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            Reset();
        }

        /// <summary>
        /// Write <paramref name="program"/> into RAM starting at
        /// <paramref name="origin"/> (default <see cref="ProgramOrigin"/>),
        /// patch the big-endian reset vector at <see cref="ResetVectorHigh"/>/
        /// <see cref="ResetVectorLow"/> to point there, then reset the CPU
        /// so PC = <paramref name="origin"/>.
        /// </summary>
        /// <param name="program">Raw MC6809 machine code bytes.</param>
        /// <param name="origin">Load address. Reset vector is patched to this.</param>
        public void MountProgram(byte[] program, ushort origin = ProgramOrigin)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            for (int i = 0; i < program.Length; i++)
            {
                _bus.WriteMemory((uint)(origin + i), program[i]);
            }
            // Big-endian: high byte at $FFFE, low byte at $FFFF.
            _bus.WriteMemory(ResetVectorHigh, (byte)((origin >> 8) & 0xFF));
            _bus.WriteMemory(ResetVectorLow, (byte)(origin & 0xFF));
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.RaiseInterrupt(IrqType.RESET);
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

                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(_cpu.StopMode);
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

        private static (SystemBus.SystemBus bus, CpuMC6809 cpu) BuildComponents()
        {
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC6809)
                .Memory()
                    .Ram(RamStart, RamEnd, "Flat_RAM_64KB")
                .Build();

            CpuMC6809 cpu = new CpuMC6809(bus);
            return (bus, cpu);
        }
    }
}
