//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Deferred fast-memory range definition used by <see cref="MachineBuilder"/>.
    /// The builder tracks RAM/ROM declarations here during the fluent chain and
    /// installs them on the <see cref="SystemBus"/> in <see cref="MachineBuilder.Build"/>
    /// so the final install order and logging are deterministic.
    /// </summary>
    internal struct FastMemoryDef
    {
        /// <summary>First address (inclusive) of the region on the CPU bus.</summary>
        public uint StartAddress;

        /// <summary>Last address (inclusive) of the region on the CPU bus.</summary>
        public uint EndAddress;

        /// <summary>Backing byte array — may be shorter than <c>EndAddress - StartAddress + 1</c> (mirroring enabled via address mask).</summary>
        public byte[] Data;

        /// <summary>True for ROM regions — writes silently discarded by the bus.</summary>
        public bool IsReadOnly;

        /// <summary>Friendly identifier logged at install time and retained for device-name lookups.</summary>
        public string Name;
        /// <summary>The machine's own memory type code for the region (0 when the machine gives none); the bus answers it from <c>GetMemoryType</c>.</summary>
        public ushort MemoryType;
    }
}
