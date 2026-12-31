//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Intel8080;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Generic8080
{
    /// <summary>
    /// Minimal Intel 8080 machine: a <see cref="FlatRamBus"/> plus a
    /// <see cref="Cpu8080"/>, composed on top of <see cref="MachineBase"/>.
    /// Intended as the thin smoke-test harness that lets us validate the
    /// complete NuGet stack — CPU + registers + bus + machine + debugger
    /// attachment — without pulling in CP/M, disks, keyboards, or video.
    ///
    /// <para><b>Composition pattern (§6.9 + §6.12)</b>. The machine holds a
    /// strongly-typed <see cref="Cpu8080"/> field so its <see cref="Run"/> loop
    /// calls <c>Cpu8080.ExecuteOne</c> non-virtually (inlinable). The base
    /// <c>Cpu</c> property still resolves up to <see cref="Cpu8080"/> via
    /// implicit upcast — cross-CPU tooling keeps working.</para>
    ///
    /// <para><b>Run loop shape</b>. Retires up to <c>maxInstructions</c>
    /// instructions in batches of 1024. Between batches the loop checks
    /// <see cref="MachineBase.StopRequested"/> so <see cref="MachineBase.Stop"/>
    /// from another thread interrupts execution promptly without costing a
    /// volatile read per instruction. Bails early when the CPU latches
    /// <c>StopMode.WAIT</c> (HLT instruction) since nothing else on this
    /// machine will clear it.</para>
    /// </summary>
    // Hidden from the catalogue: a bare CPU-validation harness with no display AND no console,
    // so picking it from a machine list could only ever show a black window — which is exactly
    // how it was reported ("generic 8080 is not starting - black screen", 2026-09-05). It was
    // never "not starting"; its suite is green. It stays fully usable from code and tests.
    [Machine(
        Hidden = true,
        FolderName = "Generic8080",
        WindowTitle = "Generic Intel 8080 machine",
        Description = "Minimal 8080 machine for CPU-stack validation — flat 64KB RAM, 256 IO ports, no peripherals.",
        Id = "generic8080",
        DisplayName = "Generic Intel 8080",
        Family = "8080",
        Vendor = "Intel",
        Tags = new[] { "8080", "harness", "cpu-validation", "minimal" })]
    public sealed class Generic8080Machine : MachineBase
    {
        private readonly Cpu8080 _cpu;

        // The machine's REAL bus: the canonical SystemBus, composed by MachineBuilder.
        // (Every NuGet machine must do this — see the retrocore-csharp standard. This one
        // used to hand FlatRamBus straight to MachineBase, which made it the only machine
        // besides CPM80 running on a hand-rolled ISystemBus.)
        private readonly SystemBus.SystemBus _bus;

        // The 64 KB RAM holder. Its byte[] IS the array the canonical bus was given as fast
        // memory, so a poke through Ram.Memory[...] and a CPU read of the same address see
        // the same byte — which is why the harness API below did not have to change.
        private readonly FlatRamBus _ram;

        /// <summary>Strongly-typed accessor for the 8080 CPU — test code reads registers via <c>machine.Intel8080.Registers.A</c> without casting.</summary>
        public Cpu8080 Intel8080 => _cpu;

        /// <summary>Strongly-typed accessor for the flat RAM — test code loads programs via <c>machine.Ram.Memory[...]</c>.</summary>
        public FlatRamBus Ram => _ram;

        /// <summary>
        /// True parameterless constructor — required by the catalogue's
        /// <c>Activator.CreateInstance(Type)</c> reflective instantiation
        /// path (which does not honour C# default parameter values).
        /// Delegates to the <c>(CpuType)</c> overload with the default
        /// Intel 8080 variant.
        /// </summary>
        public Generic8080Machine()
            : this(new FlatRamBus(), Cpu8080.CpuType.Cpu8080)
        {
        }

        /// <summary>
        /// Construct a new Generic8080 machine with a freshly-zeroed 64 KB RAM bus
        /// and an Intel 8080 CPU bound to it. The CPU variant defaults to the
        /// plain 8080; pass <paramref name="cpuType"/> to emulate the 8085 flag
        /// / cycle differences.
        /// </summary>
        /// <param name="cpuType">Silicon variant to emulate. Defaults to Intel 8080.</param>
        public Generic8080Machine(Cpu8080.CpuType cpuType = Cpu8080.CpuType.Cpu8080)
            : this(new FlatRamBus(), cpuType)
        {
        }

        /// <summary>
        /// Construct the machine with a pre-built <paramref name="bus"/> so the caller
        /// can pre-load memory or wire IO callbacks before the CPU runs.
        /// </summary>
        /// <param name="bus">Flat RAM bus to use. Ownership transfers to the machine.</param>
        /// <param name="cpuType">Silicon variant to emulate. Defaults to Intel 8080.</param>
        public Generic8080Machine(FlatRamBus bus, Cpu8080.CpuType cpuType = Cpu8080.CpuType.Cpu8080)
            : this(bus, BuildBus(bus), cpuType)
        {
        }

        /// <summary>
        /// Compose the canonical <see cref="SystemBus"/> over the RAM holder's existing array.
        /// </summary>
        /// <param name="ram">
        /// The RAM holder whose 64 KB array becomes the bus's fast memory.
        /// </param>
        /// <returns>
        /// The composed bus.
        /// </returns>
        /// <remarks>
        /// <c>Ram(start, end, existingData, name)</c> is the overload that adopts an array
        /// rather than allocating one. That is what lets the harness keep poking
        /// <c>Ram.Memory[...]</c> directly while the CPU runs on the canonical bus — one array,
        /// two views of it, no copying and nothing to keep in sync.
        /// </remarks>
        private static SystemBus.SystemBus BuildBus(FlatRamBus ram)
        {
            if (ram == null) throw new ArgumentNullException(nameof(ram));

            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.I8080)
                .Memory()
                    .Ram(0x0000, 0xFFFF, ram.Memory, "Flat_RAM_64KB")
                .IO()
                    // Forward the whole 256-port space back to the RAM holder, so the harness
                    // keeps working: test code sets Ram.OnIORead / Ram.OnIOWrite and expects an
                    // IN / OUT to reach it. Without this the canonical bus has no I/O device at
                    // all and every IN reads 0xFF — which is exactly what happened when this
                    // machine was first moved onto MachineBuilder.
                    // The bus hands a uint port; FlatRamBus takes a ushort — two small adapters,
                    // built once here at construction, not per access.
                    .LambdaHandler(0x00, 0xFF,
                        port => ram.ReadIO((ushort)port),
                        (port, value) => ram.WriteIO((ushort)port, value),
                        "Flat_IO_256")
                .Build();
        }

        private Generic8080Machine(FlatRamBus ram, SystemBus.SystemBus bus, Cpu8080.CpuType cpuType)
            : this(ram, bus, new Cpu8080(bus, cpuType))
        {
        }

        /// <summary>
        /// Construct the machine with a pre-built bus and CPU — test-oriented
        /// constructor for scenarios where the caller wants a specific CPU
        /// instance (e.g., with a pre-attached tracer).
        /// </summary>
        /// <param name="bus">Flat RAM bus.</param>
        /// <param name="cpu">CPU instance wired to <paramref name="bus"/>.</param>
        public Generic8080Machine(FlatRamBus bus, Cpu8080 cpu)
            : this(bus, BuildBus(bus), cpu)
        {
        }

        private Generic8080Machine(FlatRamBus ram, SystemBus.SystemBus bus, Cpu8080 cpu)
            : base(bus, cpu)
        {
            _ram = ram ?? throw new ArgumentNullException(nameof(ram));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

            // The 8080 has no single canonical clock — this is a bare CPU harness, not a
            // product — so no CpuClockHz is declared and nothing throttles it.
        }

        /// <summary>
        /// Reset the machine — clears the RAM bus and the CPU (which cascades to
        /// the registers). <see cref="MachineBase.RunState"/> transitions back
        /// to <see cref="MachineRunState.Stopped"/>.
        /// </summary>
        public override void Reset()
        {
            // Clear the RAM through the holder, not the bus: SystemBus.Reset resets DEVICES,
            // it does not blank fast memory, and this harness's documented behaviour is that
            // Reset zeroes the 64 KB. FlatRamBus.Reset clears the very array the bus is using.
            _ram.Reset();
            _bus.Reset();
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <summary>
        /// Run up to <paramref name="maxInstructions"/> 8080 instructions. Bails
        /// early when <see cref="MachineBase.Stop"/> is requested or when the
        /// CPU raises <c>StopMode.WAIT</c> (HLT instruction) — nothing else on
        /// the Generic8080 machine will wake the CPU back up.
        /// </summary>
        /// <param name="maxInstructions">Upper bound on retired instructions this invocation.</param>
        /// <returns>Number of instructions actually retired.</returns>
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
                        if (_cpu.StopMode != RetroCore.CPU.Base.StopMode.NONE)
                        {
                            // The debugger, as in MachineBase.RunScheduled.
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        executed++;

                        // HLT. The machine has no chip that could interrupt, so nothing on it would end the wait.
                        if (_cpu.Registers.stopMode.HasFlag(RetroCore.CPU.Base.StopMode.WAIT))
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
    }
}
