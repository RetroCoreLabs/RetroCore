//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// Shared base for every Tandy Color Computer machine in this package. Holds
    /// the resolved <see cref="CocoModelConfig"/> and the strongly-typed MC6809
    /// CPU; the concrete CoCo 1/2/3 subclasses compose their bus and wire the
    /// model-specific chips (VDG vs GIME) on top.
    /// </summary>
    /// <remarks>
    /// CoCo 1/2 and the Dragon are near-identical hardware, so the shared wiring
    /// here deliberately mirrors <c>Dragon32Machine</c> (SAM + 2× PIA + VDG +
    /// keyboard + cassette + sound). The CoCo 3 swaps SAM+VDG for the GIME but
    /// keeps the PIAs, cassette, sound and cartridge slot. The common pieces are
    /// pulled up here as the family grows (Phase 1+).
    /// </remarks>
    public abstract class CocoMachineBase : MachineBase
    {
        /// <summary>The immutable per-model hardware facts this machine was built from.</summary>
        protected CocoModelConfig ModelConfig { get; }

        /// <summary>Strongly-typed MC6809 CPU accessor (the base <see cref="MachineBase.Cpu"/> is the <c>CpuBase</c> upcast).</summary>
        public CpuMC6809 Cpu6809 { get; }

        /// <summary>
        /// Construct the shared base from an already-built bus + CPU and the
        /// resolved model configuration.
        /// </summary>
        /// <param name="bus">The composed system bus (built by the concrete machine via <c>MachineBuilder</c>).</param>
        /// <param name="cpu">The MC6809 CPU wired to <paramref name="bus"/>.</param>
        /// <param name="modelConfig">The per-model facts for this machine.</param>
        protected CocoMachineBase(ISystemBus bus, CpuMC6809 cpu, CocoModelConfig modelConfig)
            : base(bus, cpu)
        {
            Cpu6809 = cpu;
            ModelConfig = modelConfig;
        }
    }
}
