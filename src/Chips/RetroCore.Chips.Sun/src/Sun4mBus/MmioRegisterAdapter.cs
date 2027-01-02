//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Base class for the per-chip <see cref="IMemoryDevice"/> adapters that
    /// install Sun-4m register windows on the canonical <see cref="RetroCore.SystemBus.SystemBus"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every Sun-4m chip we port (SRMMU, IOMMU, SLAVIO chipset, MK48T08)
    /// exposes 32-bit-register accessors keyed by byte offset within the
    /// register window. The bus, by contrast, talks to memory devices via
    /// the byte-only <see cref="IMemoryDevice.ReadByte"/> /
    /// <see cref="IMemoryDevice.WriteByte"/> surface — multi-byte access
    /// is composed by the bus into 4 byte calls in big-endian order.
    /// </para>
    /// <para>
    /// The adapter handles the byte ↔ word translation:
    /// </para>
    /// <list type="bullet">
    ///   <item><description><b>Reads</b>: <see cref="ReadByte"/>(addr) computes the word-aligned offset, calls <see cref="ReadRegister"/> on the chip <i>once</i>, caches the result for the remaining three byte reads in the same word. This ensures side-effect reads (clear-on-read, lower-IRQ-on-read) fire exactly once per 32-bit access. The cache invalidates on any address change outside the cached word.</description></item>
    ///   <item><description><b>Writes</b>: <see cref="WriteByte"/>(addr) buffers bytes per word. On the byte that completes a word, the adapter calls <see cref="WriteRegister"/> with the assembled 32-bit value and makes no read. A partial write (only some bytes of a word) is flushed when the next access moves to another word, merged with the side-effect-free <see cref="PeekRegister"/> value.</description></item>
    ///   <item><description><b>Peeks</b>: <see cref="PeekByte"/>(addr) calls <see cref="PeekRegister"/>, which each subclass implements without read side effects, for the debugger.</description></item>
    /// </list>
    /// <para>
    /// Subclasses implement <see cref="ReadRegister"/>, <see cref="PeekRegister"/> and
    /// <see cref="WriteRegister"/> in terms of the chip's accessors. The
    /// adapter's job is purely byte / word marshalling.
    /// </para>
    /// </remarks>
    public abstract class MmioRegisterAdapter : ChipBase, IMemoryDevice
    {
        private readonly uint _windowSize;
        private uint _baseAddress;

        // Read-cache: which word offset was last read into _readWord.
        private uint _cachedWordOffset = uint.MaxValue;
        private uint _cachedReadWord;

        // Write-buffer: bytes accumulated for the current word.
        private uint _writeWordOffset = uint.MaxValue;
        private uint _writeWordAccum;
        private byte _writeBytesPending;

        /// <summary>Construct an adapter at <paramref name="baseAddress"/> covering <paramref name="windowSize"/> bytes.</summary>
        protected MmioRegisterAdapter(uint baseAddress, uint windowSize)
        {
            _baseAddress = baseAddress;
            _windowSize = windowSize;
        }

        /// <summary>Total number of bytes mapped by this device.</summary>
        public uint Size => _windowSize;

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + _windowSize - 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _baseAddress && address < _baseAddress + _windowSize;

        /// <summary>Memory-type tag (architecture-specific). Default 0.</summary>
        public ushort MemoryType { get; set; }

        /// <summary>Adapter has no internal state to reset — chip ownership stays with the chip.</summary>
        public override void Reset() { }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _baseAddress;
            uint wordOffset = offset & ~3u;
            int byteIndex = (int)(offset & 3u);

            if (wordOffset != _cachedWordOffset)
            {
                _cachedReadWord = ReadRegister(wordOffset);
                _cachedWordOffset = wordOffset;
            }

            // Big-endian byte order: byte 0 is the most-significant byte.
            int shift = (3 - byteIndex) * 8;
            byte b = (byte)((_cachedReadWord >> shift) & 0xFFu);

            // Invalidate the cache once the full 4-byte burst is done so the
            // next bus access re-hits the chip. Without this, side-effect
            // reads (clear-on-read, lower-IRQ-on-read) only fire on the very
            // first access ever; every subsequent ReadMemory32 returns the
            // stale cached value. The 4-byte burst arrives in order
            // byte 0..byte 3, so byte 3 marks the burst boundary.
            if (byteIndex == 3) _cachedWordOffset = uint.MaxValue;

            return b;
        }

        /// <summary>
        /// Debug-safe read of one byte: the register value without any read side effect.
        /// </summary>
        /// <param name="address">
        /// Bus address of the byte.
        /// </param>
        /// <returns>
        /// The byte of <see cref="PeekRegister"/> at that position, big-endian.
        /// </returns>
        /// <remarks>
        /// Does not touch the read cache, so a peek in the middle of a CPU word read changes nothing.
        /// </remarks>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _baseAddress;
            uint word = PeekRegister(offset & ~3u);
            int shift = (3 - (int)(offset & 3u)) * 8;
            return (byte)((word >> shift) & 0xFFu);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _baseAddress;
            uint wordOffset = offset & ~3u;
            int byteIndex = (int)(offset & 3u);

            // Switching to a new word: flush whatever is pending (a partial write that never
            // finished), then start the new word empty.
            if (wordOffset != _writeWordOffset)
            {
                FlushPartialWrite();
                _writeWordOffset = wordOffset;
                _writeWordAccum = 0;
                _writeBytesPending = 0;
            }

            int shift = (3 - byteIndex) * 8;
            uint mask = 0xFFu << shift;
            _writeWordAccum = (_writeWordAccum & ~mask) | (((uint)value) << shift);
            _writeBytesPending |= (byte)(1u << byteIndex);

            // Commit when the full 4 bytes have been touched. A full word needs nothing from the
            // register: no read is made, so a write never fires a read side effect.
            if (_writeBytesPending == 0x0F)
            {
                // The buffer is emptied before the register sees the word: a register that
                // refuses the write by throwing must not leave these bytes behind, or the next
                // write to the word would be committed early with them.
                uint completedOffset = _writeWordOffset;
                uint completedValue = _writeWordAccum;
                _writeBytesPending = 0;
                _writeWordOffset = uint.MaxValue;
                // Invalidate the read cache — chip state may have changed.
                _cachedWordOffset = uint.MaxValue;
                WriteRegister(completedOffset, completedValue);
            }
        }

        /// <summary>Read a 32-bit register at <paramref name="wordOffset"/> (4-byte aligned within the window).</summary>
        protected abstract uint ReadRegister(uint wordOffset);

        /// <summary>Write a 32-bit register at <paramref name="wordOffset"/>.</summary>
        protected abstract void WriteRegister(uint wordOffset, uint value);

        /// <summary>
        /// Read a 32-bit register without its read side effects, for debuggers and for merging a partial write.
        /// </summary>
        /// <param name="wordOffset">
        /// The register's offset, 4-byte aligned within the window.
        /// </param>
        /// <returns>
        /// The value <see cref="ReadRegister"/> would return, with no flag cleared and no state changed.
        /// </returns>
        /// <remarks>
        /// Every subclass decides this for itself, so a register whose read clears something cannot
        /// be peeked through the side-effecting path by default. A register whose value cannot be
        /// worked out outside a real CPU access throws instead of returning a guess.
        /// </remarks>
        protected abstract uint PeekRegister(uint wordOffset);

        /// <summary>
        /// Writes out a word that got fewer than four bytes, keeping the bytes it did not get.
        /// </summary>
        private void FlushPartialWrite()
        {
            if (_writeBytesPending == 0)
            {
                return;
            }
            uint written = 0;
            for (int i = 0; i < 4; i++)
            {
                if ((_writeBytesPending & (1 << i)) != 0)
                {
                    written |= 0xFFu << ((3 - i) * 8);
                }
            }
            uint current = PeekRegister(_writeWordOffset);
            uint merged = (current & ~written) | (_writeWordAccum & written);
            // Emptied first, for the same reason as a full word in WriteByte.
            _writeBytesPending = 0;
            _cachedWordOffset = uint.MaxValue;
            WriteRegister(_writeWordOffset, merged);
        }
    }
}
