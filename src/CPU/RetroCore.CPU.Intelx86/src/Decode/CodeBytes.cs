//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Intelx86.Translation;

namespace RetroCore.CPU.Intelx86.Decode
{
    /// <summary>
    /// Where <see cref="Cpu8086Decoder"/> reads the bytes of an instruction from: a bus read
    /// at the address as given, or, when a paging unit is supplied, a read at the address the
    /// page tables map a LINEAR address to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The debugger names x86 code by its linear address (segment base plus EIP, before
    /// paging; see <see cref="Cpu8086.BreakpointAddress"/>). With CR0.PG = 1 the bytes of the
    /// instruction at a linear address sit at the physical address the page tables give, and
    /// consecutive bytes may cross into another page. Each byte is therefore looked up on its
    /// own through <see cref="ProtectedModeSegmenter.PeekLinearByteForDebugger"/>, which walks the
    /// tables without setting accessed or dirty bits, without touching the TLB and without
    /// writing CR2, so a disassembly never changes what the program sees.
    /// </para>
    /// <para>
    /// A byte on a page that is not present reads as 0xFF (nothing on the bus answers there).
    /// </para>
    /// </remarks>
    internal readonly struct CodeBytes
    {
        /// <summary>The bus the bytes are read from (physical when <see cref="_pager"/> is set).</summary>
        private readonly ISystemBus _bus;

        /// <summary>The paging unit that turns a linear address into a physical one, or null to read the bus at the address as given.</summary>
        private readonly ProtectedModeSegmenter? _pager;

        /// <summary>Create a reader over <paramref name="bus"/>, optionally through the paging unit <paramref name="pager"/>.</summary>
        /// <param name="bus">The bus the instruction bytes are read from.</param>
        /// <param name="pager">The paging unit for linear addresses, or null to read the bus directly.</param>
        internal CodeBytes(ISystemBus bus, ProtectedModeSegmenter? pager)
        {
            _bus = bus;
            _pager = pager;
        }

        /// <summary>Read the instruction byte at <paramref name="address"/>.</summary>
        /// <param name="address">The address of the byte (linear when a paging unit is set).</param>
        /// <returns>The byte.</returns>
        internal byte ReadMemory(uint address)
        {
            if (_pager == null)
            {
                return _bus.ReadMemory(address);
            }
            return _pager.PeekLinearByteForDebugger(address);
        }
    }
}
