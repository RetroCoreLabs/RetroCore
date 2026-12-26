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
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Generic68K
{
    /// <summary>
    /// Minimal Motorola MC68000 machine: flat 1 MB RAM on the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> plus a
    /// <see cref="MC68KCpu"/>. Intended as the test harness that lets us
    /// validate the complete NuGet stack — CPU + bus + machine + debugger
    /// attachment + DAP server — against a tiny hand-encoded program loaded
    /// into RAM, without pulling in any real peripheral chip.
    /// </summary>
    /// <remarks>
    /// <para><b>Reset vectors</b>. The 68000 reads <c>SSP</c> from
    /// <c>$000000-$000003</c> and <c>PC</c> from <c>$000004-$000007</c> on
    /// reset, both 32-bit big-endian. <see cref="MountProgram"/> writes the
    /// program bytes starting at <see cref="ProgramOrigin"/> (default
    /// <c>$00001000</c>), seeds the SSP vector with <see cref="ResetStackPointer"/>
    /// (default <c>$000FFFFC</c> — top of the 1 MB region, longword-aligned),
    /// patches the PC vector to <see cref="ProgramOrigin"/>, then resets the
    /// CPU so it picks the new vectors up.</para>
    ///
    /// <para><b>Run loop</b>. Retires up to <paramref><c>maxInstructions</c></paramref>
    /// in batches of 1024; bails early on <see cref="MachineBase.StopRequested"/>
    /// or when the CPU latches a non-NONE <see cref="StopMode"/> (the 68K
    /// <c>STOP</c> instruction sets <c>StopFlag</c>, which surfaces as the
    /// debugger's PAUSED mode when a breakpoint fires from inside
    /// <see cref="MC68KCpu.ExecuteOne"/>). Tests can also use <c>BRA *</c>
    /// (branch-to-self, encoded <c>$60FE</c>) as a defined idle marker.</para>
    /// </remarks>
    [Machine(
        FolderName = "Generic68K",
        WindowTitle = "Generic Motorola MC68000 machine",
        Description = "Minimal MC68000 machine for CPU + DAP-stack validation — flat 1 MB RAM, no peripherals, reset vectors at $000000 (SSP) / $000004 (PC), big-endian.",
        Id = "generic68k",
        DisplayName = "Generic MC68000",
        Family = "MC68000",
        Vendor = "Motorola",
        Tags = new[] { "mc68000", "68k", "harness", "cpu-validation", "minimal" })]
    public sealed class Generic68KMachine : MachineBase
    {
        // ── Memory map ────────────────────────────────────────────────────
        // 1 MB flat RAM. The 68000 has 24 address lines so it can see up to
        // 16 MB; we cap at 1 MB because:
        //  - all DAP harness test programs fit in ≪ 1 MB,
        //  - a flat byte[1 << 20] is cheap to allocate per test (vs 16 MB),
        //  - the vector table at $000000..$0003FF is comfortably inside it.
        private const uint RamStart = 0x00000000;
        private const uint RamEnd = 0x000FFFFF;

        /// <summary>Default load address for hand-encoded test programs. Comfortably above the 256-entry vector table at $000000-$0003FF.</summary>
        public const uint ProgramOrigin = 0x00001000;

        /// <summary>Default SSP seeded into the reset vector at $000000. Top of the 1 MB RAM region minus 4, longword-aligned.</summary>
        public const uint ResetStackPointer = 0x000FFFFC;

        /// <summary>Address of the SSP reset vector (32-bit big-endian).</summary>
        public const uint SspVectorAddress = 0x00000000;

        /// <summary>Address of the PC reset vector (32-bit big-endian).</summary>
        public const uint PcVectorAddress = 0x00000004;

        private readonly MC68KCpu _cpu;
        private readonly SystemBus.SystemBus _bus;

        /// <summary>Strongly-typed accessor for the MC68000 CPU.</summary>
        public MC68KCpu MC68K => _cpu;

        /// <summary>Direct bus accessor — test code reads / writes RAM via <c>machine.Bus</c>.</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>True parameterless constructor — required by the catalogue's reflective instantiation.</summary>
        public Generic68KMachine()
            : this(BuildComponents(CpuLevel.M68000))
        {
        }

        /// <summary>Construct with an explicit 68K family level (68000 / 68010 / 68020 / 68030 / 68040 / 68060).</summary>
        /// <param name="level">CPU level to emulate. Defaults to plain MC68000.</param>
        public Generic68KMachine(CpuLevel level)
            : this(BuildComponents(level))
        {
        }

        private Generic68KMachine((SystemBus.SystemBus bus, MC68KCpu cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            Reset();
        }

        /// <summary>
        /// Write <paramref name="program"/> into RAM starting at
        /// <paramref name="origin"/> (default <see cref="ProgramOrigin"/>),
        /// seed the SSP reset vector with <paramref name="ssp"/>
        /// (default <see cref="ResetStackPointer"/>), patch the PC reset
        /// vector to <paramref name="origin"/>, then reset the CPU so it
        /// loads SSP / PC from the freshly-written vectors.
        /// </summary>
        /// <param name="program">Raw MC68000 machine-code bytes.</param>
        /// <param name="origin">Load address. PC reset vector is patched to this.</param>
        /// <param name="ssp">SSP seeded into the reset vector at $000000.</param>
        public void MountProgram(byte[] program, uint origin = ProgramOrigin, uint ssp = ResetStackPointer)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            if ((origin & 1) != 0) throw new ArgumentException("MC68000 PC must be word-aligned (even address).", nameof(origin));
            if ((ssp & 1) != 0) throw new ArgumentException("MC68000 SSP must be word-aligned.", nameof(ssp));

            for (int i = 0; i < program.Length; i++)
            {
                _bus.WriteMemory((uint)(origin + i), program[i]);
            }

            // Reset vectors are 32-bit big-endian longs. SSP at $0..$3, PC at $4..$7.
            WriteLongBE(SspVectorAddress, ssp);
            WriteLongBE(PcVectorAddress, origin);

            _cpu.Reset();
            RunState = MachineRunState.Stopped;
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

            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // ExecuteOneSafe wraps ExecuteOne in the trap-vectoring
                        // catch. Without it, the first TRAP / A-line / divide-
                        // by-zero / illegal instruction tears the .NET process
                        // down instead of dispatching through the vector table
                        // (which is the whole point of a 68K).
                        _cpu.ExecuteOneSafe();
                        executed++;

                        // Stop sources on 68K:
                        //   • CpuBase.StopMode (BP / EnterStopMode via debugger)
                        //   • STOP instruction sets CpuState.StopFlag; the CPU
                        //     also raises stopMode WAIT to mirror other CPUs.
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

        // Helper: write a big-endian 32-bit longword via four byte writes so
        // we don't depend on the bus's endian-tagged 32-bit accessor (which
        // SystemBus may route through chip handlers). Vector seeding always
        // hits flat RAM in this machine.
        private void WriteLongBE(uint address, uint value)
        {
            _bus.WriteMemory(address + 0, (byte)((value >> 24) & 0xFF));
            _bus.WriteMemory(address + 1, (byte)((value >> 16) & 0xFF));
            _bus.WriteMemory(address + 2, (byte)((value >> 8) & 0xFF));
            _bus.WriteMemory(address + 3, (byte)(value & 0xFF));
        }

        private static (SystemBus.SystemBus bus, MC68KCpu cpu) BuildComponents(CpuLevel level)
        {
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(RamStart, RamEnd, "Flat_RAM_1MB")
                .Build();

            MC68KCpu cpu = new MC68KCpu(bus, level);
            return (bus, cpu);
        }
    }
}
