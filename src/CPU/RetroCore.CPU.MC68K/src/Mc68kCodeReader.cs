// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Tiny read-only view the disassembler / instruction formatter use to fetch
    /// opcode and extension words. It exposes only what disassembly needs —
    /// <see cref="ReadMemory16"/> and <see cref="ReadMemory32"/> — so the formatter
    /// is decoupled from the full <see cref="ISystemBus"/> surface.
    /// </summary>
    /// <remarks>
    /// <para>Two modes:</para>
    /// <list type="bullet">
    ///   <item><description><b>Flat</b> — constructed from (or implicitly converted from)
    ///   an <see cref="ISystemBus"/>. Reads go straight to the bus. This is what
    ///   standalone callers and the unit tests use, and it is byte-for-byte the old
    ///   behaviour.</description></item>
    ///   <item><description><b>Translator-aware</b> — constructed from a live
    ///   <see cref="MC68KCpu"/>. Each read is translated through the CPU's active
    ///   address translator (Option-E MMU machines set
    ///   <see cref="CpuState.Translator"/> + <see cref="CpuState.PhysicalBus"/>), exactly
    ///   like an instruction fetch, so disassembly sees the same LOGICAL memory view the
    ///   CPU executes from. A machine whose RAM/ROM lives in a physical memory space
    ///   (e.g. the Atari ST) is therefore disassemblable, where a flat read would see an
    ///   empty bus and decode <c>0xFFFF</c> (ILLEGAL).</description></item>
    /// </list>
    /// <para>The translator is read LIVE from the CPU on every access (not captured at
    /// construction) because machines install <see cref="CpuState.Translator"/> AFTER the
    /// CPU — and hence its disassembler — is constructed.</para>
    /// <para>Fetches use program-space function code (supervisor 6 / user 2) with
    /// <see cref="AccessKind.InstructionFetch"/>, matching the execution fetch path. When
    /// no translator is installed, or a word fails to translate, the read falls back to the
    /// flat bus (an unmapped word reads as open bus → ILLEGAL, which is the right thing to
    /// render for unmapped code).</para>
    /// <para>With no translator installed the CPU's own MMU translates, as it does for the program
    /// (<see cref="MmuTranslator.TryLook"/>); a word no page maps reads as ones.</para>
    /// <para>This is a <c>readonly struct</c> passed by value: zero heap allocation, no
    /// virtual dispatch, and the disassembler is a cold path so the copies are free.</para>
    /// </remarks>
    public readonly struct Mc68kCodeReader
    {
        private readonly ISystemBus _bus;
        private readonly MC68KCpu? _cpu;

        /// <summary>
        /// Flat reader: every read goes straight to <paramref name="bus"/> with no
        /// translation. Used by standalone / test disassembly.
        /// </summary>
        /// <param name="bus">The system bus to read instruction words from.</param>
        public Mc68kCodeReader(ISystemBus bus)
        {
            _bus = bus;
            _cpu = null;
        }

        /// <summary>
        /// Translator-aware reader bound to a live CPU: reads are translated through the
        /// CPU's active address translator, falling back to the flat bus when none is
        /// installed or a word does not translate.
        /// </summary>
        /// <param name="cpu">The owning CPU whose translator + physical bus are consulted live.</param>
        public Mc68kCodeReader(MC68KCpu cpu)
        {
            _cpu = cpu;
            _bus = cpu.State.Bus;
        }

        /// <summary>Read a 16-bit instruction word at <paramref name="address"/>.</summary>
        /// <param name="address">Logical address of the word.</param>
        /// <returns>The 16-bit word (big-endian via the bus), or the flat-bus value when unmapped.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort ReadMemory16(uint address)
        {
            MC68KCpu? cpu = _cpu;
            if (cpu != null)
            {
                ref CpuState s = ref cpu.State;
                IAddressTranslator? t = LogicalAccessWatch.Without(s.Translator);
                // The COLD verb and a peek: disassembling must not fill the ATC, set a
                // referenced bit, call the unmapped handler or read a device register. The
                // hot Translate and ReadPhysical16 did all four.
                if (t != null && t.TranslateAtContext(address, AccessKind.InstructionFetch,
                                                      s.SupervisorFlag != 0 ? 6 : 2, -1,
                                                      out uint pa, out int space, out _))
                {
                    return s.PhysicalBus!.PeekPhysical16(pa, space);
                }
                if (t == null)
                {
                    // The CPU's own MMU (68030 and later; the Mac IIci), or the address itself with it off.
                    return MmuTranslator.TryLook(ref s, address, isProgram: true, out uint own)
                        ? _bus.ReadMemory16(own, ReadFlags.Debugger)
                        : (ushort)0xFFFF;
                }
            }
            return _bus.ReadMemory16(address, ReadFlags.Debugger);
        }

        /// <summary>Read a 32-bit instruction long at <paramref name="address"/>.</summary>
        /// <param name="address">Logical address of the long.</param>
        /// <returns>The 32-bit long (big-endian via the bus), or the flat-bus value when unmapped.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ReadMemory32(uint address)
        {
            MC68KCpu? cpu = _cpu;
            if (cpu != null)
            {
                ref CpuState s = ref cpu.State;
                if (s.Translator != null || s.MmuEnabled != 0)
                {
                    // Two words, each translated: the long may straddle a page boundary, and the
                    // MMU can map the two pages anywhere (see MemoryAccess.LongNeedsTwoCycles).
                    return ((uint)ReadMemory16(address) << 16) | ReadMemory16(address + 2);
                }
            }
            return _bus.ReadMemory32(address, ReadFlags.Debugger);
        }
    }
}
