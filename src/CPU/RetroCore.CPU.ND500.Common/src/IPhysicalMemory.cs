//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Common
{
    /// <summary>
    /// The minimal physical-memory seam the shared <see cref="Nd500Mmu"/> uses to walk the page
    /// tables (PCB -&gt; PST -&gt; PTE, all in guest physical memory - the microcode-accurate model).
    ///
    /// This is the Option-A "abstract seam" from the shared-MMU design: it lets ONE translator serve
    /// both ND-500 CPUs even though they reach memory differently today -
    ///   - the microcode <c>CpuND5000UC</c> exposes an <c>IMicroMemory</c> (flat, big-endian), and
    ///   - the functional <c>CpuND500</c> exposes an <c>ISystemBus</c> / MPM router.
    /// Each provides a thin adapter over this interface. When the two CPUs consolidate in Nuget the
    /// walk converges onto <c>SystemBus.ReadPhysical*</c> per the retrocore-cpu-mmu pattern; until
    /// then the translator's ONLY dependency on memory is this two-method seam, so the public
    /// contract (<see cref="Abstractions.Cpu.IAddressTranslator"/>) is unchanged either way.
    ///
    /// All accesses are BIG-ENDIAN (ND-500/5000 byte order) and addressed by PHYSICAL byte address -
    /// there is no translation happening here; the MMU has already resolved (or is resolving) the
    /// address. Implementations MUST NOT route back through the virtual bus (that would recurse).
    /// </summary>
    public interface IPhysicalMemory
    {
        /// <summary>Reads a big-endian value of <paramref name="byteWidth"/> bytes at a physical byte address.</summary>
        uint Read(uint physicalByteAddress, int byteWidth);

        /// <summary>Writes a big-endian value of <paramref name="byteWidth"/> bytes at a physical byte address.</summary>
        void Write(uint physicalByteAddress, int byteWidth, uint value);
    }
}
