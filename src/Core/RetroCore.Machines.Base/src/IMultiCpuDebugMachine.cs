//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One named, debuggable CPU exposed by a machine through
    /// <see cref="IMultiCpuDebugMachine"/>. Pairs a stable short name (used on
    /// the CLI and the command line) with the concrete <see cref="CpuBase"/>
    /// instance the debugger should bind to, plus the clock rate so a caller
    /// can report it without knowing the machine internals.
    /// </summary>
    /// <remarks>
    /// This is a lightweight value type so enumerating a machine's CPUs never
    /// allocates a heap object per CPU. The <see cref="Cpu"/> reference is the
    /// live CPU — a DAP session binds to it, and register / PC reads go straight
    /// through it.
    /// </remarks>
    public readonly struct DebuggableCpu
    {
        /// <summary>Stable short name, e.g. <c>"8502"</c>, <c>"z80"</c>, <c>"drive8"</c>. Case-insensitive when matched.</summary>
        public string Name { get; }

        /// <summary>The live CPU instance to bind a debugger to.</summary>
        public CpuBase Cpu { get; }

        /// <summary>
        /// True for the machine's PRIMARY CPU — the one the default DAP session
        /// and the CLI <c>cpu.*</c> commands target unless the user switches.
        /// Exactly one entry in a machine's list is the primary.
        /// </summary>
        public bool IsPrimary { get; }

        /// <summary>
        /// Nominal clock rate in Hz for this CPU (0 when unknown). Reported by
        /// <c>cpu.info</c>. For variable-clock machines (the C128's 1/2 MHz
        /// 8502) this is the current nominal rate at the time the list is built.
        /// </summary>
        public double ClockHz { get; }

        /// <summary>Create a descriptor.</summary>
        /// <param name="name">Stable short name.</param>
        /// <param name="cpu">The live CPU instance.</param>
        /// <param name="isPrimary">True for the machine's primary CPU.</param>
        /// <param name="clockHz">Nominal clock rate in Hz, or 0 when unknown.</param>
        public DebuggableCpu(string name, CpuBase cpu, bool isPrimary, double clockHz)
        {
            Name = name;
            Cpu = cpu;
            IsPrimary = isPrimary;
            ClockHz = clockHz;
        }
    }

    /// <summary>
    /// Opt-in capability interface for machines that contain MORE THAN ONE
    /// debuggable CPU. The Commodore 128 has an 8502 plus a Z80; when an
    /// LLE-1571 floppy drive is attached, the drive's own 6502 joins the list.
    /// Each entry can be given its own DAP TCP port (per-CPU debugging) and can
    /// be selected as the target of the CLI <c>cpu.*</c> commands.
    /// </summary>
    /// <remarks>
    /// A single-CPU machine does not implement this interface — its one CPU is
    /// always <see cref="MachineBase.Cpu"/>. A multi-CPU machine returns every
    /// CPU it currently exposes, primary first. The list is dynamic: attaching
    /// or detaching a sub-device (an LLE drive) changes which CPUs appear, so
    /// callers should re-query rather than cache.
    /// </remarks>
    public interface IMultiCpuDebugMachine
    {
        /// <summary>
        /// Gets every debuggable CPU the machine currently exposes, primary
        /// first. Never empty; the first entry's <see cref="DebuggableCpu.IsPrimary"/>
        /// is true and its <see cref="DebuggableCpu.Cpu"/> equals
        /// <see cref="MachineBase.Cpu"/>.
        /// </summary>
        /// <returns>The ordered list of named CPUs.</returns>
        IReadOnlyList<DebuggableCpu> GetDebuggableCpus();

        /// <summary>
        /// Tells whether a processor is the one that uses its bus now. On a machine where several take turns on one
        /// bus, the bus reports an access without saying whose it is, so the debugger asks here.
        /// </summary>
        /// <param name="processor">
        /// One of <see cref="GetDebuggableCpus"/>.
        /// </param>
        /// <returns>
        /// False while another processor has the bus. Always true for one with a bus of its own.
        /// </returns>
        bool HasBus(CpuBase processor) => true;
    }
}
