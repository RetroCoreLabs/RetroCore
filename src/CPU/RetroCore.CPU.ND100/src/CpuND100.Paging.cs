//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    public partial class CpuND100
    {
        /// <summary>
        /// The paging part of this CPU (the ND-100 memory management system). It is made in the
        /// constructor and belongs to the CPU: on the real machine the paging is on the CPU's
        /// own cards.
        /// </summary>
        private readonly Nd100Mmu mmu;

        /// <summary>
        /// The paging part, for the machine and the debugger. Its cold calls
        /// (<see cref="Nd100Mmu.TranslateAtContext"/>, <see cref="Nd100Mmu.TestAddress"/>) map an
        /// address without changing anything in the CPU or the page tables.
        /// </summary>
        public Nd100Mmu Translator => mmu;

        /// <summary>
        /// The concrete bus the machine has built, set by the machine once at construction. The
        /// paging part asks it whether memory is present at a physical address. Null when the CPU
        /// was given a plain bus: memory is then taken as present everywhere.
        /// </summary>
        public RetroCore.SystemBus.SystemBus? PhysicalBus { get; set; }
    }
}
