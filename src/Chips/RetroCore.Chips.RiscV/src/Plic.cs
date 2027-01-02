//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// Raised when a PLIC context's interrupt output changes level.
    /// </summary>
    /// <param name="context">
    /// The context (on QEMU virt: 2 x hart for M-mode, 2 x hart + 1 for S-mode).
    /// </param>
    /// <param name="asserted">
    /// True when the line is now high.
    /// </param>
    public delegate void PlicInterruptChanged(int context, bool asserted);

    /// <summary>
    /// The RISC-V platform-level interrupt controller: level-triggered sources with priorities,
    /// per-context enables and thresholds, and claim/complete.
    /// </summary>
    /// <remarks>
    /// Follows the RISC-V PLIC Specification 1.0.0. Register layout:
    ///  - 0x000000 + 4 x source: priority, the low <see cref="PriorityBits"/> bits writable.
    ///  - 0x001000: pending bits, 32 sources per word, read-only.
    ///  - 0x002000 + 0x80 x context: enable bits, 32 sources per word.
    ///  - 0x200000 + 0x1000 x context: priority threshold.
    ///  - 0x200004 + 0x1000 x context: claim (read) and complete (write).
    /// <para>
    /// Each source has a gateway: while its line is high and it is not being served, its pending
    /// bit is set. A claim returns the pending, enabled source with the highest priority above the
    /// context's threshold (lowest ID on a tie), clears its pending bit and marks it served; the
    /// matching complete ends the service, and a line still high sets the pending bit again.
    /// A complete for a source not enabled in that context is ignored, as the spec says. Source 0
    /// does not exist: its priority reads 0 and its bits stay clear.
    /// </para>
    /// <para>
    /// A context's output is high while some pending, enabled source has a priority above its
    /// threshold. Priority 0 means "never interrupt".
    /// </para>
    /// <para>
    /// Every access is one byte, as the bus delivers them. Writes act when the top byte of a
    /// 32-bit register arrives, so a 32-bit store is one register write (the bus sends the bytes
    /// lowest address first). Offsets that hold no register read 0 and ignore writes.
    /// </para>
    /// </remarks>
    // The RISC-V PLIC Specification 1.0.0, which this chip follows, was ratified on
    // 11 March 2023.
    [Chip(Name = "PLIC",
        Description = "RISC-V platform-level interrupt controller",
        Manufacturer = "SiFive",
        PartNumber = "plic-1.0.0",
        Year = 2023)]
    [ChipRegisterMap(typeof(PlicRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    public sealed class Plic : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Size of the register window: 0x210000, the size QEMU virt's device tree gives its PLIC.
        /// </summary>
        public const uint WindowSize = 0x210000;

        /// <summary>
        /// Writable priority bits: 3, priorities 0 to 7, as on QEMU's virt board.
        /// </summary>
        public const int PriorityBits = 3;

        private const uint PendingBase = 0x001000;
        private const uint EnableBase = 0x002000;
        private const uint EnableStride = 0x80;
        private const uint ContextBase = 0x200000;
        private const uint ContextStride = 0x1000;
        private const uint PriorityMask = (1u << PriorityBits) - 1;

        private readonly uint _start;
        private readonly int _sources;
        private readonly int _contexts;
        private readonly int _words;
        private readonly uint[] _priority;
        private readonly uint[] _pending;
        private readonly uint[] _served;
        private readonly uint[] _line;
        private readonly uint[] _enable;
        private readonly uint[] _threshold;
        private readonly bool[] _output;
        private uint _writeLatch;
        private uint _readLatch;
        private ushort _memoryType;

        /// <summary>
        /// Raised when a context's output changes.
        /// </summary>
        public event PlicInterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Builds a PLIC at <paramref name="start"/>.
        /// </summary>
        /// <param name="start">
        /// Base address of the register window.
        /// </param>
        /// <param name="sources">
        /// Highest source ID (riscv,ndev in the device tree), 1 to 1023.
        /// </param>
        /// <param name="contexts">
        /// Number of contexts, 1 to 15872.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="sources"/> or <paramref name="contexts"/> is out of range.
        /// </exception>
        public Plic(uint start, int sources, int contexts)
        {
            if (sources < 1 || sources > 1023)
            {
                throw new ArgumentOutOfRangeException(nameof(sources), sources, "A PLIC has 1 to 1023 sources.");
            }
            if (contexts < 1 || contexts > 15872)
            {
                throw new ArgumentOutOfRangeException(nameof(contexts), contexts, "A PLIC has 1 to 15872 contexts.");
            }
            Name = "PLIC";
            _start = start;
            _sources = sources;
            _contexts = contexts;
            _words = (sources >> 5) + 1;   // bit 0 of word 0 is source 0
            _priority = new uint[sources + 1];
            _pending = new uint[_words];
            _served = new uint[_words];
            _line = new uint[_words];
            _enable = new uint[_words * contexts];
            _threshold = new uint[contexts];
            _output = new bool[contexts];
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The level of a context's output.
        /// </summary>
        /// <param name="context">
        /// The context.
        /// </param>
        /// <returns>
        /// True when the line is high.
        /// </returns>
        public bool IsAsserted(int context) => _output[context];

        /// <summary>
        /// Drives a source's interrupt line, as a device does.
        /// </summary>
        /// <param name="source">
        /// Source ID, 1 to the number of sources.
        /// </param>
        /// <param name="level">
        /// True for high.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="source"/> does not exist.
        /// </exception>
        public void SetLine(int source, bool level)
        {
            if (source < 1 || source > _sources)
            {
                throw new ArgumentOutOfRangeException(nameof(source), source, "No such PLIC source.");
            }
            int word = source >> 5;
            uint bit = 1u << (source & 31);
            if (level)
            {
                _line[word] |= bit;
                if ((_served[word] & bit) == 0) _pending[word] |= bit;
            }
            else
            {
                // Level-triggered: a request that goes away before it is claimed is withdrawn.
                _line[word] &= ~bit;
                _pending[word] &= ~bit;
            }
            UpdateOutputs();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, false);

        /// <inheritdoc/>
        /// <remarks>
        /// A claim register gives the source a read would claim, without claiming it.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address, true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            int shift = (int)((offset & 3) * 8);
            _writeLatch = (_writeLatch & ~(0xFFu << shift)) | ((uint)value << shift);
            if ((offset & 3) != 3) return;   // act once the whole register has arrived
            uint register = offset & ~3u;
            uint data = _writeLatch;

            if (register >= ContextBase)
            {
                uint context = (register - ContextBase) / ContextStride;
                uint field = (register - ContextBase) % ContextStride;
                if (context >= (uint)_contexts) return;
                if (field == 0)
                {
                    _threshold[context] = data & PriorityMask;
                }
                else if (field == 4)
                {
                    Complete((int)context, data);
                }
            }
            else if (register >= EnableBase)
            {
                uint context = (register - EnableBase) / EnableStride;
                uint word = ((register - EnableBase) % EnableStride) >> 2;
                if (context >= (uint)_contexts || word >= (uint)_words) return;
                uint valid = ValidBits(word);
                _enable[context * _words + word] = data & valid;
            }
            else if (register >= PendingBase)
            {
                return;   // pending bits are read-only
            }
            else
            {
                uint source = register >> 2;
                if (source == 0 || source > (uint)_sources) return;
                _priority[source] = data & PriorityMask;
            }
            UpdateOutputs();
        }

        /// <summary>
        /// Clears every priority, enable, threshold, pending and served bit; lines keep their level.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_priority);
            Array.Clear(_enable);
            Array.Clear(_threshold);
            Array.Clear(_served);
            for (int i = 0; i < _words; i++) _pending[i] = _line[i];
            _writeLatch = 0;
            _readLatch = 0;
            UpdateOutputs();
        }

        // One byte of a register. With peek set, a claim register gives the source that would be
        // claimed (or the latched ID for its upper bytes) and claims nothing.
        private byte Read(uint address, bool peek)
        {
            uint offset = address - _start;
            uint register = offset & ~3u;
            int shift = (int)((offset & 3) * 8);
            uint value;
            if (register >= ContextBase)
            {
                uint context = (register - ContextBase) / ContextStride;
                uint field = (register - ContextBase) % ContextStride;
                if (context >= (uint)_contexts || field > 4) return 0;
                if (field == 0)
                {
                    value = _threshold[context];
                }
                else
                {
                    // The claim happens on the first byte read; the other three bytes of the same
                    // 32-bit load read the latched ID.
                    if (peek)
                    {
                        value = (offset & 3) == 0 ? (uint)Best((int)context) : _readLatch;
                    }
                    else
                    {
                        if ((offset & 3) == 0) _readLatch = Claim((int)context);
                        value = _readLatch;
                    }
                }
            }
            else if (register >= EnableBase)
            {
                uint context = (register - EnableBase) / EnableStride;
                uint word = ((register - EnableBase) % EnableStride) >> 2;
                value = context < (uint)_contexts && word < (uint)_words ? _enable[context * _words + word] : 0;
            }
            else if (register >= PendingBase)
            {
                uint word = (register - PendingBase) >> 2;
                value = word < (uint)_words ? _pending[word] : 0;
            }
            else
            {
                uint source = register >> 2;
                value = source <= (uint)_sources ? _priority[source] : 0;
            }
            return (byte)(value >> shift);
        }

        // Source IDs that exist in one 32-bit word: never source 0, never past the last source.
        private uint ValidBits(uint word)
        {
            uint bits = 0xFFFFFFFFu;
            if (word == 0) bits &= ~1u;
            int last = _sources - (int)(word << 5);
            if (last < 31) bits &= (2u << last) - 1;
            return bits;
        }

        // The pending, enabled source with the highest priority above the threshold, or 0.
        private int Best(int context)
        {
            int best = 0;
            uint bestPriority = _threshold[context];
            int enableBase = context * _words;
            for (int word = 0; word < _words; word++)
            {
                uint candidates = _pending[word] & _enable[enableBase + word];
                while (candidates != 0)
                {
                    int bit = System.Numerics.BitOperations.TrailingZeroCount(candidates);
                    candidates &= candidates - 1;
                    int source = (word << 5) | bit;
                    if (_priority[source] > bestPriority)
                    {
                        best = source;
                        bestPriority = _priority[source];
                    }
                }
            }
            return best;
        }

        private uint Claim(int context)
        {
            int source = Best(context);
            if (source != 0)
            {
                uint bit = 1u << (source & 31);
                _pending[source >> 5] &= ~bit;
                _served[source >> 5] |= bit;
                UpdateOutputs();
            }
            return (uint)source;
        }

        private void Complete(int context, uint id)
        {
            if (id == 0 || id > (uint)_sources) return;
            int word = (int)(id >> 5);
            uint bit = 1u << (int)(id & 31);
            if ((_enable[context * _words + word] & bit) == 0) return;
            _served[word] &= ~bit;
            if ((_line[word] & bit) != 0) _pending[word] |= bit;
        }

        private void UpdateOutputs()
        {
            for (int context = 0; context < _contexts; context++)
            {
                bool level = Best(context) != 0;
                if (level != _output[context])
                {
                    _output[context] = level;
                    OnInterruptChanged?.Invoke(context, level);
                }
            }
        }
    }
}
