//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Real-mode 8086 / 8088 segmentation unit, exposed as the canonical
    /// Option-E <see cref="IAddressTranslator"/>. The 8086's segmented
    /// addressing computation — linear address = (seg shifted left 4) plus off,
    /// truncated to 20 bits — is the architecture's "MMU". Treating it as a
    /// plug-in translator (rather than computing inline in
    /// <see cref="MemoryAccess"/>) puts the package in a clean shape for a
    /// future 80286-protected-mode follow-up that swaps in a
    /// <c>ProtectedModeSegmenter</c> consulting LDT / GDT descriptors —
    /// without touching the CPU's memory-access path.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Real-mode never returns false.</b> The 8086 has no protection or
    /// page faults; addresses above 1 MB simply wrap (the "HMA" gate-A20
    /// quirk is a machine-level concern, not a CPU-level one). The
    /// <see cref="IAddressTranslator.Translate"/> contract therefore always
    /// succeeds; the fault out parameter is always
    /// <see cref="TranslationFault.None"/>.
    /// </para>
    /// <para>
    /// <b>Side-channel:</b> the 16-bit segment selector is passed as the
    /// <c>sideChannel</c> argument. Callers truncate the segment to 16 bits
    /// before passing — the translator masks defensively as well.
    /// </para>
    /// </remarks>
    public sealed class RealModeSegmenter : IAddressTranslator
    {
        /// <summary>
        /// Physical address-bus mask applied after (seg &lt;&lt; 4) + off.
        /// Defaults to the 8086's 20-bit wrap (<c>0x000FFFFF</c>);
        /// <see cref="Cpu8086"/> widens it to 24-bit on the 80286 and 32-bit on
        /// the 80386+ so real-mode addresses above 1 MB do not wrap.
        /// </summary>
        public uint AddressMask = 0x000FFFFFu;

        /// <summary>
        /// Phase 1b (2026-09-06) — the CPU whose shadow descriptors this
        /// segmenter reads on an 80386 or later. Null for a stand-alone
        /// segmenter (the smoke tests build one without a CPU) and for
        /// every pre-386 part, in which case every address is the classic
        /// <c>(selector &lt;&lt; 4) + offset</c>. Set by the
        /// <see cref="Cpu8086"/> constructor; see <see cref="Translate"/>.
        /// </summary>
        private Cpu8086? _cachedBaseOwner;

        /// <summary>Virtual-memory-watchpoint event. Real-mode never raises this in v1 — provided for symmetry with the SPARC / 68030 MMUs.</summary>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;

        /// <summary>
        /// Phase 1b (2026-09-06) — make an 80386+ CPU's hidden descriptors
        /// the source of real-mode segment bases. Called once by the
        /// <see cref="Cpu8086"/> constructor for parts at
        /// <see cref="CpuLevel.Intel80386"/> and above; pre-386 parts never
        /// call it, so their addressing (and corpus numbers) stay exactly
        /// as before.
        /// </summary>
        /// <param name="owner">The CPU whose <c>Registers.State</c> shadows to read.</param>
        public void UseCachedBases(Cpu8086 owner)
        {
            _cachedBaseOwner = owner;
        }

        /// <summary>
        /// Hot-path translation. Pre-386 (or no owning CPU):
        /// pa = (((sideChannel AND 0xFFFF) shifted left 4) plus (vaddr AND 0xFFFF))
        /// masked to the part's bus width. 80386+ (Phase 1b): pa = cached
        /// segment base plus the FULL offset — the base comes from the
        /// hidden descriptor the selector was last loaded with
        /// (<see cref="CpuState8086.RealModeBase"/>), so it survives a
        /// CR0.PE clear until the register is reloaded, exactly like real
        /// silicon, dosbox-x <c>Segs.phys[]</c> and MAME <c>m_sreg[].base</c>.
        /// The full 32-bit offset is used there because an "unreal mode"
        /// segment with a 4 GB limit legitimately addresses above 64 KB
        /// (the limit itself is enforced by the caller's guards, not here —
        /// real mode never faults in the segmenter). Always succeeds.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            uint seg = (uint)sideChannel & 0xFFFFu;
            Cpu8086? owner = _cachedBaseOwner;
            if (owner != null)
            {
                // 80386+ real mode: cached base + full offset (Phase 1b).
                physicalAddr = (CpuState8086.RealModeBase(ref owner.Registers.State, sideChannel) + virtualAddr) & AddressMask;
            }
            else
            {
                // Real-mode 8086: 16-bit offset, 16-bit segment, 20-bit linear.
                uint off = virtualAddr & 0xFFFFu;
                physicalAddr = ((seg << 4) + off) & AddressMask;
            }
            space = 0;
            fault = TranslationFault.None;
            // Suppress unused-parameter warning on the access-kind argument —
            // the real-mode segmenter doesn't discriminate Read / Write /
            // InstructionFetch (no PTE present / writable / executable bits).
            _ = kind;
            return true;
        }

        /// <summary>
        /// Cold-path inspection translation — for real-mode there is no
        /// per-context state, so this is identical to <see cref="Translate"/>
        /// and the <paramref name="contextOverride"/> argument is ignored.
        /// </summary>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            _ = contextOverride;
            return Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);
        }

        /// <summary>Dry-run translation for debugger / PTEST-equivalent. Same algorithm as <see cref="Translate"/>; no PTE-bit side effects to suppress.</summary>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        /// <summary>No software TLB to flush in real-mode — no-op.</summary>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            _ = scope; _ = context; _ = virtualAddr;
        }

        /// <summary>Power-on reset — no state to clear in the real-mode segmenter.</summary>
        public void Reset()
        {
            // No persistent state; keep the subscriber list intact across
            // resets so machine-level watchpoint plumbing survives.
            // Touch the event to suppress unused-warning on the auto-impl.
            _ = VirtualMemoryAccessed;
        }

    }
}
