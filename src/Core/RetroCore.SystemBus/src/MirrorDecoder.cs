//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Wraps an <see cref="IMemoryDevice"/> so it ALSO responds at every address
    /// that differs from its canonical window only in the bits set in the mirror
    /// mask — the generic equivalent of MAME's <c>.mirror(mask)</c> address-map
    /// decoration.
    /// </summary>
    /// <remarks>
    /// <para>Hardware address decoders frequently leave some address bits
    /// "don't care", so a device answers at many aliased windows. MAME models
    /// this with <c>map(...).mirror(mask)</c>: every bit set in <c>mask</c> is
    /// ignored during decode, replicating the device across <c>2^popcount(mask)</c>
    /// windows. This wrapper provides the same behaviour for any
    /// <see cref="IMemoryDevice"/> without each chip having to know about its
    /// aliasing.</para>
    ///
    /// <para><b>Example (Mac IIci I/O).</b> Every IIci I/O chip is mapped by MAME
    /// with <c>.mirror(0x00F00000)</c> (apple/maciici.cpp). Bits 20-23 are
    /// don't-care, so VIA1 (canonical window <c>0x50F00000-0x50F01FFF</c>) also
    /// answers at <c>0x50000000</c>, <c>0x50100000</c>, ... <c>0x50E00000</c>.
    /// Wrapping the VIA1 decoder in <c>new MirrorDecoder(via1, 0x00F00000)</c>
    /// reproduces all sixteen aliases generically.</para>
    ///
    /// <para><b>Dispatch.</b> <see cref="MemoryMapper"/> routes by
    /// <see cref="IsMappedAddress"/> (a first-wins linear scan), not by the
    /// <see cref="StartAddress"/>/<see cref="EndAddress"/> span, so the wide
    /// (overlapping) span this wrapper reports is harmless — only the precise
    /// <see cref="IsMappedAddress"/> match matters. Each access is folded back
    /// into the inner device's canonical window before being forwarded, so the
    /// wrapped chip only ever sees its real register addresses and its existing
    /// tests remain valid.</para>
    /// </remarks>
    public sealed class MirrorDecoder : IMemoryDevice
    {
        private readonly IMemoryDevice _inner;
        private readonly uint _mirrorMask;
        private readonly uint _innerStart;
        private readonly uint _innerEnd;
        private readonly uint _canonicalMaskBits;
        private ushort _memoryType;

        /// <summary>
        /// Wrap <paramref name="inner"/> so it additionally answers at every
        /// address whose only difference from the canonical window lies within
        /// <paramref name="mirrorMask"/>.
        /// </summary>
        /// <param name="inner">The device (or further decoder) at its canonical window.</param>
        /// <param name="mirrorMask">Address bits to treat as don't-care during decode (MAME's mirror mask).</param>
        public MirrorDecoder(IMemoryDevice inner, uint mirrorMask)
        {
            _inner = inner;
            _mirrorMask = mirrorMask;
            _innerStart = inner.StartAddress;
            _innerEnd = inner.EndAddress;
            // The canonical value of the mirrored bits (e.g. 0x00F00000 for a
            // device whose real window sits at 0x50F.....). Every incoming
            // address is forced back to this so the inner device sees its real
            // register window regardless of which mirror copy was accessed.
            _canonicalMaskBits = _innerStart & _mirrorMask;
        }

        /// <summary>Fold a (possibly mirrored) bus address back into the inner device's canonical window.</summary>
        private uint ToCanonical(uint address) => (address & ~_mirrorMask) | _canonicalMaskBits;

        /// <inheritdoc/>
        public string Name => $"Mirror({_inner.Name})";

        /// <inheritdoc/>
        public string ChipType => "MirrorDecoder";

        /// <inheritdoc/>
        public bool IsEnabled { get => _inner.IsEnabled; set => _inner.IsEnabled = value; }

        /// <inheritdoc/>
        public void Reset() => _inner.Reset();

        /// <inheritdoc/>
        public uint StartAddress => _innerStart & ~_mirrorMask;

        /// <inheritdoc/>
        public uint EndAddress => _innerEnd | _mirrorMask;

        /// <inheritdoc/>
        public uint Size => EndAddress - StartAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            uint canonical = ToCanonical(address);
            return canonical >= _innerStart && canonical <= _innerEnd;
        }

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _inner.ReadByte(ToCanonical(address));

        /// <inheritdoc/>
        public byte PeekByte(uint address) => _inner.PeekByte(ToCanonical(address));

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _inner.WriteByte(ToCanonical(address), value);
    }
}
