//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.Decode;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Which segment register a memory access goes through, and the helpers that pick that
    /// register's own cached descriptor (base, limit, access rights).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The numbering is the processor's own segment-register encoding, the one the ModR/M
    /// <c>reg</c> field of <c>MOV Sreg</c> and the override prefixes use: 0 = ES, 1 = CS,
    /// 2 = SS, 3 = DS, 4 = FS, 5 = GS (80386 Programmer's Reference Manual, MOV and the
    /// segment-override prefixes 26h / 2Eh / 36h / 3Eh / 64h / 65h). It is also the encoding
    /// of <see cref="CpuState8086.SegmentOverride"/>.
    /// </para>
    /// <para>
    /// Why the REGISTER and not the selector value: every segment register has its own hidden
    /// descriptor cache (80386 PRM §5.1.4, "segment registers ... the processor loads the
    /// descriptor into the invisible part"). Two registers can hold the same selector VALUE
    /// with different cached descriptors: one was loaded before the descriptor table entry was
    /// changed and the other after, or one was loaded in protected mode with a 4 GB limit and
    /// the other in real mode with the same number ("unreal mode"). The hardware always uses the
    /// cache of the register the instruction names. Matching the selector value against CS, DS,
    /// SS, ES, FS, GS in that order picked the first register that happened to hold the same
    /// number, which is the wrong descriptor in those cases.
    /// </para>
    /// <para>
    /// <see cref="CpuState8086.ActiveSegmentReg"/> is set together with
    /// <see cref="CpuState8086.ActiveSegment"/> by <see cref="Use(ref CpuState8086, byte)"/>.
    /// Code that writes <see cref="CpuState8086.ActiveSegment"/> on its own (unit tests that
    /// set up an access by hand, a debugger) names only a selector; <see cref="Active"/> then
    /// returns <see cref="None"/> and the translators fall back to finding a register that holds
    /// that selector.
    /// </para>
    /// </remarks>
    internal static class SegmentRegisterIndex
    {
        /// <summary>ES — segment register number 0.</summary>
        public const byte Es = 0;

        /// <summary>CS — segment register number 1.</summary>
        public const byte Cs = 1;

        /// <summary>SS — segment register number 2.</summary>
        public const byte Ss = 2;

        /// <summary>DS — segment register number 3.</summary>
        public const byte Ds = 3;

        /// <summary>FS — segment register number 4 (80386 and later).</summary>
        public const byte Fs = 4;

        /// <summary>GS — segment register number 5 (80386 and later).</summary>
        public const byte Gs = 5;

        /// <summary>No register known: the access names only a selector value.</summary>
        public const byte None = 0xFF;

        /// <summary>
        /// The side-channel value <see cref="Use(ref CpuState8086, byte)"/>'s register is passed
        /// to an address translator with: the selector in bits 0-15 and the register number plus
        /// one in bits 16-23. Bits 16-23 = 0 means "selector only".
        /// </summary>
        public const int RegisterTagShift = 16;

        /// <summary>The selector currently held by segment register <paramref name="index"/>.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="index">Segment register number (0 = ES ... 5 = GS).</param>
        /// <returns>The selector in that register.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort SelectorOf(ref CpuState8086 s, byte index)
        {
            // The six lie side by side in CpuState8086 as CS, DS, ES, SS, FS, GS. Four bits hold the place of
            // each number, that of ES lowest, so that no jump depends on the register.
            return Unsafe.Add(ref s.CS, (nint)((0x55541302u >> (index * 4)) & 7));
        }

        /// <summary>
        /// Make segment register <paramref name="index"/> the one the next memory access goes
        /// through: sets both <see cref="CpuState8086.ActiveSegmentReg"/> and
        /// <see cref="CpuState8086.ActiveSegment"/>.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="index">Segment register number (0 = ES ... 5 = GS).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Use(ref CpuState8086 s, byte index)
        {
            s.ActiveSegmentReg = index;
            s.ActiveSegment = SelectorOf(ref s, index);
        }

        /// <summary>
        /// Make the segment a decoded memory operand names (its default segment, or the override
        /// prefix) the one the next memory access goes through.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="m">The decoded ModR/M operand.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Use(ref CpuState8086 s, in DecodedModRm m)
        {
            s.ActiveSegmentReg = m.SegmentReg;
            s.ActiveSegment = m.Segment;
        }

        /// <summary>
        /// The segment register named by the override prefix, or <paramref name="defaultIndex"/>
        /// when the instruction has none.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="defaultIndex">The instruction's default segment register.</param>
        /// <returns>The segment register number.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Resolve(in CpuState8086 s, byte defaultIndex)
        {
            sbyte ov = s.SegmentOverride;
            return ov < 0 ? defaultIndex : (ov > Gs ? Gs : (byte)ov);
        }

        /// <summary>
        /// The register the current access goes through: <see cref="CpuState8086.ActiveSegmentReg"/>
        /// while that register still holds <see cref="CpuState8086.ActiveSegment"/>, otherwise
        /// <see cref="None"/> (the selector was written on its own, by a test or a debugger).
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <returns>The segment register number, or <see cref="None"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Active(ref CpuState8086 s)
        {
            byte index = s.ActiveSegmentReg;
            if (index > Gs || SelectorOf(ref s, index) != s.ActiveSegment)
            {
                return None;
            }
            return index;
        }

        /// <summary>
        /// The segment register the current access goes through: the one named by the last
        /// <see cref="Use(ref CpuState8086, byte)"/>, or, when only a selector was set, the first register
        /// that holds it. The register <see cref="FromSideChannel"/> finds for
        /// <see cref="ActiveSideChannel"/>, without the way through the side channel.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <returns>The register, or <see cref="None"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ActiveRegister(ref CpuState8086 s)
        {
            byte index = Active(ref s);
            return index != None ? index : FromSideChannel(ref s, s.ActiveSegment);
        }

        /// <summary>
        /// The side-channel value for the current data access: the selector, tagged with the
        /// register number when it is known (see <see cref="RegisterTagShift"/>).
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <returns>The value to pass as <c>sideChannel</c> to an address translator.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ActiveSideChannel(ref CpuState8086 s)
        {
            byte index = Active(ref s);
            return index == None ? s.ActiveSegment : Tag(s.ActiveSegment, index);
        }

        /// <summary>A side-channel value naming segment register <paramref name="index"/> holding <paramref name="selector"/>.</summary>
        /// <param name="selector">The selector in the register.</param>
        /// <param name="index">Segment register number (0 = ES ... 5 = GS).</param>
        /// <returns>The tagged side-channel value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Tag(ushort selector, byte index) => selector | ((index + 1) << RegisterTagShift);

        /// <summary>
        /// The segment register a side-channel value names: the tag in bits 16-23 when present,
        /// otherwise the first register holding the selector in bits 0-15 (CS, DS, SS, ES, FS, GS
        /// order, for callers that only know a selector), otherwise <see cref="None"/>.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="sideChannel">The side-channel value.</param>
        /// <returns>The segment register number, or <see cref="None"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte FromSideChannel(ref CpuState8086 s, int sideChannel)
        {
            int tag = (sideChannel >> RegisterTagShift) & 0xFF;
            if (tag != 0)
            {
                return (byte)(tag - 1);
            }
            ushort selector = (ushort)sideChannel;
            if (selector == s.CS) return Cs;
            if (selector == s.DS) return Ds;
            if (selector == s.SS) return Ss;
            if (selector == s.ES) return Es;
            if (selector == s.FS) return Fs;
            if (selector == s.GS) return Gs;
            return None;
        }

        /// <summary>The cached (shadow) descriptor of segment register <paramref name="index"/>.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="index">Segment register number (0 = ES ... 5 = GS).</param>
        /// <param name="baseAddr">The cached linear base.</param>
        /// <param name="limit">The cached byte limit (granularity already applied).</param>
        /// <param name="access">The cached access-rights word.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Shadow(ref CpuState8086 s, byte index, out uint baseAddr, out uint limit, out ushort access)
        {
            switch (index)
            {
                case Es: baseAddr = s.EsBase; limit = s.EsLimit; access = s.EsAccess; return;
                case Cs: baseAddr = s.CsBase; limit = s.CsLimit; access = s.CsAccess; return;
                case Ss: baseAddr = s.SsBase; limit = s.SsLimit; access = s.SsAccess; return;
                case Ds: baseAddr = s.DsBase; limit = s.DsLimit; access = s.DsAccess; return;
                case Fs: baseAddr = s.FsBase; limit = s.FsLimit; access = s.FsAccess; return;
                default: baseAddr = s.GsBase; limit = s.GsLimit; access = s.GsAccess; return;
            }
        }

        /// <summary>The selector segment register <paramref name="index"/>'s shadow descriptor was loaded from.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="index">Segment register number (0 = ES ... 5 = GS).</param>
        /// <returns>The shadow's selector tag.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ShadowSelectorOf(ref CpuState8086 s, byte index)
        {
            switch (index)
            {
                case Es: return s.EsShadowSelector;
                case Cs: return s.CsShadowSelector;
                case Ss: return s.SsShadowSelector;
                case Ds: return s.DsShadowSelector;
                case Fs: return s.FsShadowSelector;
                default: return s.GsShadowSelector;
            }
        }
    }
}
