//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Phase C-3 (2026-05-18) — parser for the 8-byte segment / system
    /// descriptor format documented in Intel SDM Vol 3A §3.4.5 (data /
    /// code segments) and §3.5 (LDT / TSS / gate descriptors). Pure data,
    /// no CPU state — consumed by the GDT / LDT walk (Phase C-4) and by
    /// the <c>ProtectedModeSegmenter</c> (Phase C-5) when populating the
    /// shadow descriptor cache (<c>CpuState8086.CsBase</c> / <c>CsLimit</c>
    /// / <c>CsAccess</c> family).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Descriptor byte layout</b> (little-endian, as stored in the GDT
    /// / LDT in memory):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>byte 0..1</c> — Limit bits 0..15.</description></item>
    ///   <item><description><c>byte 2..3</c> — Base bits 0..15.</description></item>
    ///   <item><description><c>byte 4</c> — Base bits 16..23.</description></item>
    ///   <item><description><c>byte 5</c> — Access byte: <c>P | DPL(2) | S | Type(4)</c>. P = present; DPL = descriptor privilege level; S = 0 → system descriptor (LDT/TSS/gate), 1 → code or data; Type = 4-bit type field whose meaning depends on S.</description></item>
    ///   <item><description><c>byte 6</c> — Low nibble = Limit bits 16..19; high nibble = <c>G | D/B | L | AVL</c>. G = granularity (0 → byte limit, 1 → 4 KB-page limit); D/B = default operand-size (code segments) / big stack flag (SS); L = 64-bit code segment (x86-64 only — we accept and ignore); AVL = available for system software.</description></item>
    ///   <item><description><c>byte 7</c> — Base bits 24..31.</description></item>
    /// </list>
    /// <para>
    /// On 80286 silicon byte 6's high nibble and byte 7 are reserved and
    /// must be zero — the 286 only sources 24 bits of base and 16 bits of
    /// limit. We parse the full 80386+ format unconditionally because
    /// well-formed 80286 descriptors have zeros in those bytes by
    /// construction, so the 80386 parse yields the 80286 values.
    /// </para>
    /// </remarks>
    public readonly struct SegmentDescriptor
    {
        /// <summary>Linear base address (full 32 bits on 80386+; high byte zero on 80286).</summary>
        public uint Base { get; }

        /// <summary>
        /// Effective byte limit. When the descriptor's G bit is 0 this is
        /// the raw 20-bit limit; when G is 1 the raw limit is in 4 KB
        /// pages and this value is (raw shifted left 12) OR 0xFFF, per
        /// Intel SDM Vol 3A §3.4.5.
        /// </summary>
        public uint Limit { get; }

        /// <summary>Access rights byte (byte 5 of the descriptor) — P/DPL/S/Type.</summary>
        public byte AccessByte { get; }

        /// <summary>Flags nibble (high nibble of byte 6) — G/D-B/L/AVL.</summary>
        public byte Flags { get; }

        /// <summary>True if descriptor is present (P bit of AccessByte set).</summary>
        public bool Present => (AccessByte & 0x80) != 0;

        /// <summary>Descriptor Privilege Level (bits 5..6 of AccessByte).</summary>
        public byte Dpl => (byte)((AccessByte >> 5) & 0x03);

        /// <summary>System bit (bit 4 of AccessByte). 0 = LDT / TSS / call / interrupt / trap / task gate; 1 = code or data segment.</summary>
        public bool IsCodeOrData => (AccessByte & 0x10) != 0;

        /// <summary>Type field (bits 0..3 of AccessByte). Interpretation depends on <see cref="IsCodeOrData"/>.</summary>
        public byte Type => (byte)(AccessByte & 0x0F);

        /// <summary>True when bit 3 of <see cref="Type"/> is set AND <see cref="IsCodeOrData"/>. Code segments only; data segments have bit 3 = 0.</summary>
        public bool IsCode => IsCodeOrData && (AccessByte & 0x08) != 0;

        /// <summary>True for any data segment (Code/Data S=1 AND Type bit 3 = 0). Stack segments are data segments with the writable bit set.</summary>
        public bool IsData => IsCodeOrData && (AccessByte & 0x08) == 0;

        /// <summary>For data segments: writable bit (bit 1 of Type). For code segments: readable bit (bit 1 of Type). For system descriptors: indeterminate — caller must consult <see cref="Type"/>.</summary>
        public bool Writable => IsData && (AccessByte & 0x02) != 0;

        /// <summary>For code segments: readable bit (bit 1 of Type). For data segments: indeterminate — they are always readable.</summary>
        public bool Readable => IsCode ? (AccessByte & 0x02) != 0 : IsData;

        /// <summary>Granularity bit (bit 3 of <see cref="Flags"/>). 0 = byte-granular limit; 1 = page-granular (4 KB) limit.</summary>
        public bool Granular => (Flags & 0x08) != 0;

        /// <summary>D/B bit (bit 2 of <see cref="Flags"/>). Code: 0 = 16-bit default operand-size, 1 = 32-bit. Data stack: 0 = SP, 1 = ESP (big stack).</summary>
        public bool DefaultIs32Bit => (Flags & 0x04) != 0;

        /// <summary>
        /// Conforming bit for code segments (bit 2 of <see cref="Type"/>,
        /// i.e. AccessByte AND 0x04 when <see cref="IsCode"/>).
        /// A conforming code segment may be entered from numerically-
        /// greater (less-privileged) CPLs without a privilege change —
        /// the CPL is preserved across the transfer (Intel SDM Vol 3A
        /// §5.8.1.1). For data segments and non-code descriptors this
        /// bit has no meaning and the property returns <c>false</c>.
        /// </summary>
        public bool IsConforming => IsCode && (AccessByte & 0x04) != 0;

        private SegmentDescriptor(uint baseAddr, uint limit, byte accessByte, byte flags)
        {
            Base = baseAddr;
            Limit = limit;
            AccessByte = accessByte;
            Flags = flags;
        }

        /// <summary>
        /// Parse an 8-byte descriptor blob. The caller (<c>GdtLdtWalker</c>)
        /// is responsible for reading the raw bytes from physical memory at
        /// the descriptor-table base + selector index.
        /// </summary>
        /// <param name="raw">Exactly 8 bytes, descriptor order (byte 0 first).</param>
        /// <exception cref="ArgumentException">If <paramref name="raw"/> is shorter than 8 bytes.</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SegmentDescriptor Parse(ReadOnlySpan<byte> raw)
        {
            if (raw.Length < 8)
            {
                throw new ArgumentException("Descriptor must be 8 bytes", nameof(raw));
            }

            uint baseAddr =
                  ((uint)raw[2])
                | ((uint)raw[3] << 8)
                | ((uint)raw[4] << 16)
                | ((uint)raw[7] << 24);

            // Raw 20-bit limit: low 16 from bytes 0..1, high 4 from byte 6 low nibble.
            uint rawLimit =
                  ((uint)raw[0])
                | ((uint)raw[1] << 8)
                | (((uint)raw[6] & 0x0Fu) << 16);

            byte accessByte = raw[5];
            byte flags = (byte)((raw[6] >> 4) & 0x0F);

            // G bit (Flags bit 3) selects byte vs 4 KB-page granularity.
            uint effectiveLimit = (flags & 0x08) != 0
                ? (rawLimit << 12) | 0xFFFu
                : rawLimit;

            return new SegmentDescriptor(baseAddr, effectiveLimit, accessByte, flags);
        }

        /// <summary>
        /// Convenience overload that reads from a 16-element span (the
        /// natural raw stride when caching the full descriptor blob) and
        /// parses the first 8 bytes.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SegmentDescriptor Parse(byte[] raw, int offset)
        {
            if (raw is null) throw new ArgumentNullException(nameof(raw));
            return Parse(raw.AsSpan(offset, 8));
        }

        /// <summary>
        /// Pack the parsed Base / Limit / AccessByte / Flags into the
        /// <c>CpuState8086</c> shadow-descriptor encoding used by the
        /// segment-shadow cache. The cache stores Access as a 16-bit
        /// field — low byte = the AccessByte, high byte = the Flags
        /// nibble — so the segmenter can reconstruct both with a single
        /// 16-bit read in the hot path.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort PackAccess() => (ushort)((Flags << 8) | AccessByte);

        /// <summary>
        /// Inverse of <see cref="PackAccess"/> — split the cached 16-bit
        /// access field back into AccessByte (low) and Flags (high)
        /// without re-parsing the original descriptor bytes.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UnpackAccess(ushort packed, out byte accessByte, out byte flags)
        {
            accessByte = (byte)(packed & 0xFF);
            flags = (byte)((packed >> 8) & 0x0F);
        }
    }
}
