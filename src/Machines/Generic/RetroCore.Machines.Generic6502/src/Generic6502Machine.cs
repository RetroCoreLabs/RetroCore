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
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Generic6502
{
    /// <summary>
    /// Minimal MOS 6502 machine: flat 64 KB RAM on the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> + a
    /// <see cref="CpuMOS6502"/>. Intended as the test harness that lets us
    /// validate the complete NuGet stack — CPU + bus + machine + debugger
    /// attachment + DAP server — against a tiny hand-encoded program loaded
    /// into RAM, without pulling in cartridge slots, video, or any real
    /// peripheral.
    /// </summary>
    /// <remarks>
    /// <para><b>Reset vector handling</b>. The MOS 6502 reads PC from
    /// <c>$FFFC/$FFFD</c> (little-endian) on reset. <see cref="MountProgram"/>
    /// writes the program bytes starting at <see cref="ProgramOrigin"/>
    /// (default <c>$F000</c>) and patches the reset vector to point there;
    /// the subsequent <see cref="CpuBase.Reset"/> picks the new PC up.</para>
    ///
    /// <para><b>Stack pointer</b>. After power-on the 6502's S register is
    /// hardware-reset to <c>$FF</c> (top-of-page-one). The test programs
    /// can rely on a clean stack starting at <c>$01FF</c> without any
    /// preamble in the loaded program.</para>
    ///
    /// <para><b>Run loop shape</b>. <see cref="Run"/> retires up to
    /// <paramref><c>maxInstructions</c></paramref> in batches of 1024;
    /// bails early when <see cref="MachineBase.StopRequested"/> trips
    /// or when the CPU latches a non-NONE <see cref="StopMode"/> (a
    /// <c>BRK</c> in the test program is the canonical "stop here" marker —
    /// the breakpoint handler should be wired or the BRK left to land the
    /// CPU in a defined stop state).</para>
    /// </remarks>
    [Machine(
        FolderName = "Generic6502",
        WindowTitle = "Generic MOS 6502 machine",
        Description = "Minimal 6502 machine for CPU + DAP-stack validation — flat 64KB RAM, no peripherals, reset vector at $FFFC.",
        Id = "generic6502",
        DisplayName = "Generic MOS 6502",
        Family = "6502",
        Vendor = "MOS Technology",
        Tags = new[] { "6502", "harness", "cpu-validation", "minimal" })]
    public sealed class Generic6502Machine : MachineBase
    {
        // ── Constants ──────────────────────────────────────────────────────
        private const uint RamStart = 0x0000;
        private const uint RamEnd = 0xFFFF;

        /// <summary>Default ROM / test-program load address. Reset vector is patched to this on <see cref="MountProgram"/>.</summary>
        public const ushort ProgramOrigin = 0xF000;

        /// <summary>Reset-vector low byte address — silicon-defined on the 6502.</summary>
        public const ushort ResetVectorLow = 0xFFFC;

        /// <summary>Reset-vector high byte address — silicon-defined on the 6502.</summary>
        public const ushort ResetVectorHigh = 0xFFFD;

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly CpuMOS6502 _cpu;
        private readonly SystemBus.SystemBus _bus;

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>Strongly-typed accessor for the 6502 CPU — test code reads registers via <c>machine.MOS6502.Registers.PC</c> without casting.</summary>
        public CpuMOS6502 MOS6502 => _cpu;

        /// <summary>Direct bus accessor — test code loads bytes via <c>machine.Bus.WriteMemory(addr, b)</c>.</summary>
        public new SystemBus.SystemBus Bus => _bus;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>True parameterless constructor — required by the catalogue's reflective <c>Activator.CreateInstance</c> path.</summary>
        public Generic6502Machine()
            : this(BuildComponents())
        {
        }

        private Generic6502Machine((SystemBus.SystemBus bus, CpuMOS6502 cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            // Initial reset so the CPU latches PC from the vector. The
            // vector points at $F000 by default — overwrite via MountProgram
            // (the first thing a test does) to land PC at the loaded code.
            Reset();
        }

        // ── Machine-level program loading ──────────────────────────────────
        /// <summary>
        /// Write <paramref name="program"/> into RAM starting at
        /// <see cref="ProgramOrigin"/>, patch the reset vector at
        /// <see cref="ResetVectorLow"/>/<see cref="ResetVectorHigh"/> to
        /// point at the program's start, then reset the CPU so it picks the
        /// new PC up.
        /// </summary>
        /// <param name="program">Raw 6502 machine code bytes, loaded contiguously starting at <see cref="ProgramOrigin"/>.</param>
        /// <param name="origin">Optional override for the load address. Reset vector is patched to this.</param>
        public void MountProgram(byte[] program, ushort origin = ProgramOrigin)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            for (int i = 0; i < program.Length; i++)
            {
                _bus.WriteMemory((uint)(origin + i), program[i]);
            }
            _bus.WriteMemory(ResetVectorLow, (byte)(origin & 0xFF));
            _bus.WriteMemory(ResetVectorHigh, (byte)((origin >> 8) & 0xFF));
            // Reset + eagerly fetch the vector so PC reflects the load
            // address before any ExecuteOne runs. The 6502's own reset
            // sequence is lazy — it services the vector via the IRQ-RESET
            // path on the first ExecuteOne, which is correct silicon
            // behaviour but confusing in tests / debugger UIs. Mirroring
            // MC6809's eager-PC contract keeps Generic6502 honest from a
            // user's perspective ("after reset, PC = vector").
            DoEagerReset();
        }

        // ── MachineBase overrides ──────────────────────────────────────────
        /// <inheritdoc/>
        public override void Reset()
        {
            DoEagerReset();
            RunState = MachineRunState.Stopped;
        }

        /// <summary>
        /// Reset the 6502 and pre-load PC from the reset vector. The 6502
        /// silicon services the reset interrupt on the next executed
        /// instruction (lazy vector fetch); to match the user-visible
        /// contract "after Reset, PC = vector" — and to align with
        /// <c>Generic6809Machine</c>'s eager behaviour — we re-read the
        /// vector here and set PC directly.
        /// </summary>
        private void DoEagerReset()
        {
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            byte lo = _bus.ReadMemory(ResetVectorLow);
            byte hi = _bus.ReadMemory(ResetVectorHigh);
            ushort pc = (ushort)(lo | (hi << 8));
            _cpu.Registers.PC = pc;
            // Clear the latched RESET flag — we've serviced it ourselves.
            _cpu.ClearInterrupt(IrqType.RESET);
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

        // ── Bus construction ───────────────────────────────────────────────
        private static (SystemBus.SystemBus bus, CpuMOS6502 cpu) BuildComponents()
        {
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(RamStart, RamEnd, "Flat_RAM_64KB")
                .Build();

            CpuMOS6502 cpu = new CpuMOS6502(bus);
            return (bus, cpu);
        }
    }
}
