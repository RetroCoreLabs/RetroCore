//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Wraps an <see cref="IMemoryDevice"/> and translates bus addresses
    /// through a shifted-mask decode before forwarding to the inner chip's
    /// canonical contiguous register window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mac SE/Plus/IIci wires the 6522 VIA with each register at a +0x200
    /// byte stride (register-select on address bits 9-12). The chip's
    /// canonical IMemoryDevice contract assumes consecutive byte offsets
    /// (<c>(addr - start) bitand 0xF</c> picks the register). This wrapper bridges
    /// the two: the bus calls the wrapper with the gap-spaced Mac address,
    /// the wrapper applies <c>((addr - start) shift-right shift) bitand mask</c> to
    /// derive the register index, then calls the inner chip at
    /// <c>innerStart + index</c>.
    /// </para>
    /// <para>
    /// The chip itself stays clean — it sees a 16-byte window with
    /// consecutive register offsets, exactly as its tests expect.
    /// </para>
    /// <para>
    /// The IIci also uses the same pattern for its on-board NCR5380 SCSI
    /// (stride 0x10 / shift 4, mask 7 — see legacy
    /// <c>Emulated.Machines/Apple/Machintosh/IO/MacSCSI.cs:206</c>
    /// "Mac IIci SCSI register decode: stride 0x10").
    /// </para>
    /// <para>
    /// Known users and their decode parameters:
    /// <list type="bullet">
    ///   <item><description>Mac Classic / SE / Plus 6522 VIA — <c>shift: 9, mask: 0xF</c></description></item>
    ///   <item><description>Mac Classic / IIci NCR5380 SCSI — <c>shift: 4, mask: 0x7</c></description></item>
    ///   <item><description>Mac IIci VIA1 (and its alternate window) — <c>shift: 9, mask: 0xF</c></description></item>
    /// </list>
    /// </para>
    /// <para>
    /// This type was originally duplicated in <c>Machines.MacIIci</c> and inline in
    /// <c>MacClassicMachine</c>; both copies were behaviourally identical and were
    /// consolidated here so new machines can reuse one implementation.
    /// </para>
    /// <para>
    /// NOTE: only the byte-wide accessors are implemented, because every current
    /// user is an 8-bit peripheral on a strided bus. A word access split by the
    /// bus into two byte calls would fold an even/odd pair onto the SAME register
    /// index whenever <c>shift</c> discards the low address bit — correct for these
    /// chips, but do not assume word-access fidelity without checking the target.
    /// </para>
    /// </remarks>
    public sealed class GappedAddressDecoder : IMemoryDevice
    {
        readonly IMemoryDevice _inner;
        readonly uint _start;
        readonly uint _end;
        readonly int _shift;
        readonly uint _mask;

        // Cached copy of _inner.StartAddress. The original inline versions of this
        // class re-read that INTERFACE PROPERTY on every ReadByte/WriteByte, which
        // costs an interface dispatch per bus access on a path the Mac ROM hits
        // hundreds of millions of times during boot. Hoisting it into a field was
        // worth ~18% on the MacIIci ADB boot test — enough to matter, because that
        // test carries [Timeout(300_000)] and NUnit's timeout kills the whole test
        // host rather than failing one test.
        //
        // Safe because every IMemoryDevice used with this wrapper reports a
        // construction-fixed StartAddress (MOS6522VIA, NCR5380, SCN2681): the chip
        // is given its canonical window when it is built and never relocates. If a
        // future device needs a movable base, it must not be wrapped by this type.
        readonly uint _innerBase;

        ushort _memoryType;

        /// <summary>
        /// Initialises a new decoder over <paramref name="inner"/>.
        /// </summary>
        /// <param name="inner">The chip to forward translated accesses to. Its own
        /// <see cref="IMemoryDevice.StartAddress"/> is used as the base of the canonical window.</param>
        /// <param name="start">First bus address this decoder answers for (inclusive).</param>
        /// <param name="end">Last bus address this decoder answers for (inclusive).</param>
        /// <param name="shift">Right-shift applied to the offset to drop the inter-register gap bits.</param>
        /// <param name="mask">Mask applied after the shift to produce the register index.</param>
        public GappedAddressDecoder(IMemoryDevice inner, uint start, uint end, int shift, uint mask)
        {
            _inner = inner;
            _start = start;
            _end = end;
            _shift = shift;
            _mask = mask;
            _innerBase = inner.StartAddress;   // see the field comment: fixed for the lifetime of the wrapper
        }

        /// <summary>Gets the display name, derived from the wrapped chip.</summary>
        public string Name => $"GappedDecode({_inner.Name})";

        /// <summary>Gets the chip-type tag used by diagnostics.</summary>
        public string ChipType => "GappedAddressDecoder";

        /// <summary>Gets or sets whether the wrapped chip is enabled. Delegated to the inner chip.</summary>
        public bool IsEnabled { get => _inner.IsEnabled; set => _inner.IsEnabled = value; }

        /// <summary>Resets the wrapped chip.</summary>
        public void Reset() => _inner.Reset();

        /// <summary>Gets the first bus address this decoder answers for.</summary>
        public uint StartAddress => _start;

        /// <summary>Gets the last bus address this decoder answers for.</summary>
        public uint EndAddress => _end;

        /// <summary>Gets the size in bytes of the decoded window.</summary>
        public uint Size => _end - _start + 1;

        /// <summary>Determines whether <paramref name="address"/> falls inside the decoded window.</summary>
        /// <param name="address">Bus address to test.</param>
        /// <returns><see langword="true"/> when the address is within the window.</returns>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>Gets or sets the memory-type tag carried by this device.</summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Reads a byte, translating the gap-spaced address to a register index.</summary>
        /// <param name="address">Gap-spaced bus address.</param>
        /// <returns>The byte returned by the wrapped chip.</returns>
        /// <remarks>
        /// AggressiveInlining is REQUIRED, not cosmetic. While this type lived inside
        /// Machines.MacIIci / MacClassicMachine the JIT inlined this trivial body freely
        /// because caller and callee shared an assembly. Moving it to SystemBus made every
        /// VIA1 / SCSI register access a cross-assembly call on a path the Mac boot hits
        /// hundreds of millions of times; without this attribute the MacIIci
        /// AdbPicFirmware_InPlaceSwap_ClearsAdbStall test (450M single-stepped instructions)
        /// slows past its 5-minute NUnit timeout and takes the test host down with it.
        /// Measured, not assumed - see the consolidation notes in the ACCP handoff.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadByte(uint address)
        {
            uint reg = ((address - _start) >> _shift) & _mask;
            return _inner.ReadByte(_innerBase + reg);
        }

        /// <summary>
        /// Reads a byte for a debugger: the wrapped chip is asked for its own peek, so a look takes no
        /// received byte and clears no status flag.
        /// </summary>
        /// <param name="address">
        /// Gap-spaced bus address.
        /// </param>
        /// <returns>
        /// The byte the wrapped chip shows to a peek.
        /// </returns>
        public byte PeekByte(uint address) => _inner.PeekByte(_innerBase + (((address - _start) >> _shift) & _mask));

        /// <summary>Writes a byte, translating the gap-spaced address to a register index.</summary>
        /// <param name="address">Gap-spaced bus address.</param>
        /// <param name="value">Value to write.</param>
        /// <remarks>See <see cref="ReadByte"/> for why AggressiveInlining is required here.</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteByte(uint address, byte value)
        {
            uint reg = ((address - _start) >> _shift) & _mask;
            _inner.WriteByte(_innerBase + reg, value);
        }
    }
}
