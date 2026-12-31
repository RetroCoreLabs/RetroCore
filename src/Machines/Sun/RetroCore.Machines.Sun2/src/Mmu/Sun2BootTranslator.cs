//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// Sun-2 boot-aware address translator. Wraps <see cref="Sun2MMU"/> and adds the two
    /// architecture-level dispatch rules the legacy memory layer applied before the MMU.
    /// </summary>
    /// <remarks>
    /// <para>Directly modelled on the Sun-3 boot translator
    /// (<c>Machines.Sun3/src/Mmu/Sun3BootTranslator.cs</c>), which solves the identical
    /// problem for a machine that reaches <c>login:</c>.</para>
    ///
    /// <para><b>Why the machine needs this at all.</b> Before this existed
    /// <c>Sun2Machine</c> set <c>cpu.State.Translator = null</c>, so the CPU used a flat
    /// bus and the function code was ignored entirely. Two consequences, both fatal:
    /// every <c>MOVES</c> the boot PROM issued to a control register landed on ordinary
    /// RAM, so no register was ever reachable; and boot-mode PROM redirection had to be
    /// faked with an eight-byte overlay of the reset vector at address 0.</para>
    ///
    /// <para>Rules, in precedence order:</para>
    /// <list type="number">
    ///   <item><description><b>FC=3 control space</b> — physical = virtual, space = the
    ///   control-space bucket, MMU bypassed. That bucket is where the register
    ///   wrappers live. Note this must OVERRIDE <see cref="Sun2MMU"/>, whose own walk
    ///   returns OBIO for FC=3.</description></item>
    ///   <item><description><b>FC=6 supervisor program while in boot state</b> —
    ///   physical = <c>promBase | (va &amp; promMask)</c>, space OBIO. The legacy gate
    ///   (<c>MachineSun2Memory.cs:891-897</c>) makes <b>no</b> instruction/data
    ///   distinction, and that matters: the PROM walks its own image with <c>MOVES</c>
    ///   under FC=6 as DATA, so redirecting only instruction fetches would bus-error.
    ///   This is also what makes the reset vector read work, exactly as the hardware
    ///   does it.</description></item>
    ///   <item><description>Otherwise the normal <see cref="Sun2MMU"/> translation.</description></item>
    /// </list>
    ///
    /// <para>Boot state is owned by <see cref="Sun2SystemEnableRegister"/>: the PROM
    /// leaves it by setting the NOTBOOT bit early in POST, and from that instruction on
    /// rule 2 stops firing. The translator is installed permanently and never swapped —
    /// the transition is a bit, not a change of object.</para>
    /// </remarks>
    public sealed class Sun2BootTranslator : IAddressTranslator, IProgramNumberSource
    {
        /// <summary>68000 function code 3 — control space (<c>MOVES</c> with SFC/DFC = 3).</summary>
        private const int FcControlSpace = 3;

        /// <summary>68000 function code 6 — supervisor program space, including the reset vector fetch.</summary>
        private const int FcSupervisorProgram = 6;

        private readonly Sun2MMU _mmu;
        private readonly Sun2SystemEnableRegister _enable;
        private readonly uint _promBase;
        private readonly uint _promMask;
        private readonly int _controlSpace;
        private readonly int _obioSpace;

        /// <summary>Wire a boot translator in front of the MMU.</summary>
        /// <param name="mmu">The Sun-2 MMU to defer to once boot state is left.</param>
        /// <param name="enable">System-enable register owning the boot-state bit.</param>
        /// <param name="promBase">Physical base of the boot PROM within <paramref name="obioSpace"/>.</param>
        /// <param name="promSize">PROM length in bytes; must be a power of two so the mask wraps as the hardware does.</param>
        /// <param name="controlSpace">Memory-space index used for FC=3 registers.</param>
        /// <param name="obioSpace">Memory-space index holding on-board I/O and the PROM.</param>
        public Sun2BootTranslator(
            Sun2MMU mmu,
            Sun2SystemEnableRegister enable,
            uint promBase,
            uint promSize,
            int controlSpace,
            int obioSpace)
        {
            _mmu = mmu;
            _enable = enable;
            _promBase = promBase;

            // Wrap like the hardware: the PROM repeats through supervisor program space.
            // A zero-length PROM would make this mask 0xFFFFFFFF and alias everything, so
            // guard it — a machine with no PROM must fail visibly elsewhere, not here.
            _promMask = promSize > 0 ? promSize - 1 : 0;

            _controlSpace = controlSpace;
            _obioSpace = obioSpace;
        }

        /// <summary>The system-enable register this translator reads its boot state from.</summary>
        public Sun2SystemEnableRegister Enable => _enable;

        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { _mmu.VirtualMemoryAccessed += value; }
            remove { _mmu.VirtualMemoryAccessed -= value; }
        }

        /// <inheritdoc/>
        public uint HighestProgramNumber => _mmu.HighestProgramNumber;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number) => _mmu.TryGetProgramNumber(out number);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // Rule 1 — FC=3 control space. Bypass the MMU entirely.
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = _controlSpace;
                fault = TranslationFault.None;
                return true;
            }

            // Rule 2 — supervisor program space while still in boot state goes to the PROM.
            // No instruction/data distinction, matching the legacy gate.
            if (sideChannel == FcSupervisorProgram && _enable.BootState)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = _obioSpace;
                fault = TranslationFault.None;
                return true;
            }

            // Rule 3 — ordinary MMU translation, then the OBIO frame-0 PROM alias.
            bool ok = _mmu.Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);
            if (ok) ApplyObioPromAlias(virtualAddr, ref physicalAddr, space);
            return ok;
        }

        /// <summary>
        /// On a Sun-2, OBIO page frame 0 IS the boot PROM. Redirect a translation that lands
        /// there to the PROM, addressed by the full low 16 bits of the virtual address.
        /// </summary>
        /// <param name="virtualAddr">The address being translated.</param>
        /// <param name="physicalAddr">Physical address from the MMU walk; rewritten when the alias applies.</param>
        /// <param name="space">Memory space the walk selected.</param>
        /// <remarks>
        /// <para><b>Why this exists, and why the obvious forms of it are wrong.</b> POST maps the
        /// low 32 KB of virtual space onto OBIO frame 0 and then verifies the PROM image through
        /// that mapping — it reads a byte with <c>MOVES</c> under SFC=6 (which reaches the PROM)
        /// and compares it against an ordinary data read of the SAME virtual address. Unless that
        /// data read also reaches the PROM at the same offset, the compare can never succeed and
        /// the PROM spins for ever.</para>
        /// <para>The offset is the whole difficulty, and it was measured rather than assumed. For
        /// VA <c>0x7FFF</c> the PROM read yields <c>promData[0x7FFF] = 0xFC</c>. Two plausible
        /// redirects both give the wrong byte: keeping only the page offset gives
        /// <c>promData[0x07FF] = 0x79</c>, and the legacy's <c>promBase | (va &amp; 0xF800)</c>
        /// gives <c>promData[0x7800] = 0x00</c>. Only the full low-16-bit alias matches.</para>
        /// <para>The legacy has this redirect at
        /// <c>Emulated.HW/Sun/MMU/Sun2/Sun2MMU.cs:548-551</c> but behind <c>#if _map_rom_</c>, and
        /// that symbol is defined nowhere in the solution — so it is dead code there, and in the
        /// buggy form above. That is a plausible reason the legacy Sun-2 was never seen to boot.</para>
        /// <para>Frame 0 is detected as <c>pa &lt; 2048</c>: the MMU forms
        /// <c>pa = (pfn &lt;&lt; 11) | (va &amp; 0x7FF)</c>, so a physical address below one page means
        /// the page frame number was zero.</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ApplyObioPromAlias(uint virtualAddr, ref uint physicalAddr, int space)
        {
            const uint Sun2PageSize = 2048;

            if (space != _obioSpace) return;
            if (physicalAddr >= Sun2PageSize) return;
            if (_promMask == 0) return;

            physicalAddr = _promBase | (virtualAddr & _promMask);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Same precedence as <see cref="Translate"/>. A debugger inspecting an address must see
        /// what the running program would see, or single-stepping the PROM would show a different
        /// machine from the one executing.
        /// </remarks>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = _controlSpace;
                fault = TranslationFault.None;
                return true;
            }

            if (sideChannel == FcSupervisorProgram && _enable.BootState)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = _obioSpace;
                fault = TranslationFault.None;
                return true;
            }

            bool okCtx = _mmu.TranslateAtContext(virtualAddr, kind, sideChannel, contextOverride,
                out physicalAddr, out space, out fault);
            if (okCtx) ApplyObioPromAlias(virtualAddr, ref physicalAddr, space);
            return okCtx;
        }

        /// <inheritdoc/>
        /// <remarks>Non-mutating probe; same precedence again, for the same reason.</remarks>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = _controlSpace;
                fault = TranslationFault.None;
                return true;
            }

            if (sideChannel == FcSupervisorProgram && _enable.BootState)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = _obioSpace;
                fault = TranslationFault.None;
                return true;
            }

            bool okTest = _mmu.TestAddress(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);
            if (okTest) ApplyObioPromAlias(virtualAddr, ref physicalAddr, space);
            return okTest;
        }

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
            => _mmu.Flush(scope, context, virtualAddr);

        /// <inheritdoc/>
        public void Reset() => _mmu.Reset();
    }
}
