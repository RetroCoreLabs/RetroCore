//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.SystemBus;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The translation-lookaside buffer, and the direct way to main storage behind it.
    /// </summary>
    /// <remarks>
    /// <para><b>What the manual allows</b> (GA22-7000-4 "Translation-Lookaside Buffer", pages
    /// 64-67). A copy of a table entry may be kept and used while the segment-table address and
    /// length (control register 1) and the page and segment size (control register 0) it was
    /// formed with select it. Only valid entries are copied, so an entry made valid in storage
    /// takes effect at once. Every copy is cleared by PURGE TLB, by SET PREFIX and by a CPU reset;
    /// clearing more often is always allowed. LOAD REAL ADDRESS translates without the buffer
    /// (<see cref="Walk(uint, out uint, out uint)"/>), and so do exceptions: a lookup that fails
    /// is repeated from the tables.</para>
    /// <para><b>How it is kept.</b> One entry holds a 2,048-byte block, the smallest page and the
    /// unit of the storage keys, and gives its absolute address, so prefixing is done too. The
    /// entry's tag is the block number together with the number of the space it belongs to. A
    /// space is one value of the translation fields of control registers 0 and 1; without
    /// translation it is the prefix. Clearing the buffer gives every space a new number. The
    /// space in use follows the PSW and the control registers (<see cref="SelectSpace"/>), at
    /// the points the program can change them and before each separately started step, so a
    /// register changed in the debugger counts too.</para>
    /// <para><b>Storage keys are not copied.</b> Each access looks at the key of its block, so SET
    /// STORAGE KEY, RESET REFERENCE BIT and the operator's keys need no clearing, and the reference
    /// and change bits are recorded on every access.</para>
    /// <para><b>The direct way</b> to storage is open while nothing on the bus has to see the
    /// accesses (<see cref="DirectMemoryWindow"/>): no watch, no panel sample, nothing laid over
    /// main storage. Otherwise the same accesses go through the bus.</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>Entries in the buffer, a power of two: 1,024 blocks are 2 MB.</summary>
        private const int TlbEntries = 1024;

        /// <summary>The step between two space numbers: they sit above the 13 bits of a block number.</summary>
        private const uint SpaceStep = 1u << 13;

        /// <summary>How many spaces are remembered at once.</summary>
        private const int KnownSpaces = 32;

        /// <summary>The fields translation depends on, control register 0 bits 8-12 below and control register 1 above.</summary>
        private const ulong TranslationControls = 0xFFFFFFFF00F80000ul;

        /// <summary>The bytes of a block.</summary>
        private const uint BlockMask = S370StorageKeys.BlockSize - 1;

        /// <summary>The buffer. A tag of zero is an empty entry: space numbers start at one step.</summary>
        private readonly TlbEntry[] _tlb = new TlbEntry[TlbEntries];

        /// <summary>The control-register values of the spaces remembered.</summary>
        private readonly ulong[] _spaceControls = new ulong[KnownSpaces];

        /// <summary>The numbers of the spaces remembered; zero for none.</summary>
        private readonly uint[] _spaceNumbers = new uint[KnownSpaces];

        /// <summary>Where the next space is remembered.</summary>
        private int _nextKnownSpace;

        /// <summary>The last space number given out.</summary>
        private uint _lastSpace;

        /// <summary>The space in use.</summary>
        private uint _space;

        /// <summary>The space of real addresses.</summary>
        private uint _realSpace;

        /// <summary>The space of the control registers last selected.</summary>
        private uint _translatedSpace;

        /// <summary>The control-register values of <see cref="_translatedSpace"/>.</summary>
        private ulong _translatedControls;

        /// <summary>Main storage on the bus, or null when the bus has no plain memory at address 0.</summary>
        private DirectMemoryWindow? _window;

        // The direct way the bus gave, also while a debugger watches the data and _window is closed.
        private DirectMemoryWindow? _storageWindow;

        /// <summary>Main storage while the direct way is open, else null.</summary>
        private byte[]? _ram;

        /// <summary>The tag of the block instructions are fetched from; zero for none.</summary>
        private uint _fetchTag;

        /// <summary>The absolute address of that block.</summary>
        private uint _fetchBase;

        /// <summary>One block's translation.</summary>
        private struct TlbEntry
        {
            /// <summary>The block number and the space.</summary>
            public uint Tag;

            /// <summary>The absolute address of the block.</summary>
            public uint Absolute;
        }

        /// <summary>
        /// Clear the translation-lookaside buffer: PURGE TLB, SET PREFIX, a CPU reset
        /// (GA22-7000-4 pages 51, 65 and 107-109), and a change of the installed storage.
        /// </summary>
        internal void PurgeTlb()
        {
            if (_lastSpace > uint.MaxValue - (4 * SpaceStep))
            {
                Array.Clear(_tlb);
                _lastSpace = 0;
            }

            Array.Clear(_spaceNumbers);
            _fetchTag = 0;
            _realSpace = _lastSpace += SpaceStep;
            _translatedSpace = 0;
            SelectSpace();
        }

        /// <summary>
        /// Select the space the PSW and the control registers name now.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SelectSpace()
        {
            if (!TranslationActive)
            {
                _space = _realSpace;
                return;
            }

            ulong controls = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<uint, byte>(ref _regs.State.CR0)) & TranslationControls;
            if (controls != _translatedControls || _translatedSpace == 0) FindSpace(controls);
            _space = _translatedSpace;
        }

        /// <summary>Find the space of some control-register values, or give it a number.</summary>
        /// <param name="controls">The values.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void FindSpace(ulong controls)
        {
            _translatedControls = controls;
            for (int n = 0; n < KnownSpaces; n++)
            {
                if (_spaceNumbers[n] != 0 && _spaceControls[n] == controls)
                {
                    _translatedSpace = _spaceNumbers[n];
                    return;
                }
            }

            if (_lastSpace > uint.MaxValue - (2 * SpaceStep))
            {
                // The numbers are used up: start again with an empty buffer.
                PurgeTlb();
                return;
            }

            _translatedSpace = _lastSpace += SpaceStep;
            _spaceControls[_nextKnownSpace] = controls;
            _spaceNumbers[_nextKnownSpace] = _translatedSpace;
            _nextKnownSpace = (_nextKnownSpace + 1) % KnownSpaces;
        }

        /// <summary>Open the direct way to main storage, when the bus has plain memory for all of it.</summary>
        private void OpenDirectStorage()
        {
            _storageWindow = _bus.TryOpenDirectWindow(0, _storageSize);
            UseStorageWindow();
            BeginSteps();
        }

        // BeginSteps takes _window up at the next instruction.
        private void UseStorageWindow() => _window = _dataWatcher == null ? _storageWindow : null;

        /// <summary>What may have changed from outside since the last instruction: the direct way, the registers.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BeginSteps()
        {
            DirectMemoryWindow? window = _window;
            byte[]? ram = window != null ? window.Data : null;
            if (!ReferenceEquals(ram, _ram))
            {
                _ram = ram;
                _fetchTag = 0;
            }

            SelectSpace();
        }

        /// <summary>
        /// The absolute address of a logical (or real) address, from the buffer or the tables.
        /// </summary>
        /// <param name="address">The address; only bits 8-31 count.</param>
        /// <param name="absolute">The absolute address.</param>
        /// <returns>False when the address cannot be used: the caller finds the exception in the tables.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryTranslate(uint address, out uint absolute)
        {
            uint block = (address & AddressMask24) >> S370StorageKeys.BlockShift;
            ref TlbEntry entry = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_tlb), (nint)(block & (TlbEntries - 1)));
            if (entry.Tag == (block | _space))
            {
                absolute = entry.Absolute | (address & BlockMask);
                return true;
            }

            return TlbMiss(address & AddressMask24, out absolute);
        }

        /// <summary>Translate from the tables and keep the result.</summary>
        /// <param name="address">The address, 24 bits.</param>
        /// <param name="absolute">The absolute address.</param>
        /// <returns>False when the address cannot be used; nothing is kept then.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TlbMiss(uint address, out uint absolute)
        {
            uint real = address;
            absolute = 0;
            if (_space != _realSpace && Walk(address, out real, out _) != S370ProgramInterruption.None) return false;
            absolute = RealToAbsolute(real);
            if (!IsInStorage(absolute, 1)) return false;
            uint block = address >> S370StorageKeys.BlockShift;
            ref TlbEntry entry = ref _tlb[block & (TlbEntries - 1)];
            entry.Tag = block | _space;
            entry.Absolute = absolute & ~BlockMask;
            return true;
        }

        /// <summary>
        /// The absolute address of an operand that lies in one block, with its storage key checked
        /// and the reference (and change) recorded.
        /// </summary>
        /// <param name="address">First byte.</param>
        /// <param name="length">Length in bytes, 1 or more.</param>
        /// <param name="store">True for a store.</param>
        /// <param name="absolute">The absolute address.</param>
        /// <returns>False when the operand crosses a block or any check fails: nothing was recorded.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryOperand(uint address, uint length, bool store, out uint absolute)
        {
            if (length > S370StorageKeys.BlockSize - (address & BlockMask))
            {
                absolute = 0;
                return false;
            }

            return TryTranslate(address, out absolute) && _keys.CheckAndRecordBlock(absolute, _regs.State.ProtectionKey, store);
        }

        /// <summary>
        /// Main storage under an operand that lies in one block, after the same checks, for a loop
        /// over its bytes. Null when the checked way has to be taken.
        /// </summary>
        /// <param name="address">First byte.</param>
        /// <param name="length">Length in bytes, 1 or more.</param>
        /// <param name="store">True for a store.</param>
        /// <returns>The first byte, or a null reference.</returns>
        internal ref byte OperandBytes(uint address, uint length, bool store)
        {
            byte[]? ram = _ram;
            if (ram == null || (store && _perRecording) || !TryOperand(address, length, store, out uint absolute))
            {
                return ref Unsafe.NullRef<byte>();
            }

            return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute);
        }

        /// <summary>Fetch a word operand: the checks of <see cref="CheckOperand"/>, then the read.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The word.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Fetch32(uint address, out uint value)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & 3) == 0 && TryOperand(address, 4, false, out uint absolute))
            {
                value = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute)));
                return true;
            }

            return FetchChecked32(address, out value);
        }

        /// <summary>Fetch a halfword operand.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The halfword.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Fetch16(uint address, out ushort value)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & 1) == 0 && TryOperand(address, 2, false, out uint absolute))
            {
                value = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute)));
                return true;
            }

            return FetchChecked16(address, out value);
        }

        /// <summary>Fetch a byte operand.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The byte.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Fetch8(uint address, out byte value)
        {
            byte[]? ram = _ram;
            if (ram != null && TryOperand(address, 1, false, out uint absolute))
            {
                value = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute);
                return true;
            }

            return FetchChecked8(address, out value);
        }

        /// <summary>Store a word operand: the checks of <see cref="CheckOperand"/>, then the write.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The word.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store32(uint address, uint value)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & 3) == 0 && !_perRecording && TryOperand(address, 4, true, out uint absolute))
            {
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute), BinaryPrimitives.ReverseEndianness(value));
                return;
            }

            StoreChecked32(address, value);
        }

        /// <summary>Store a halfword operand.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The halfword.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store16(uint address, ushort value)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & 1) == 0 && !_perRecording && TryOperand(address, 2, true, out uint absolute))
            {
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute), BinaryPrimitives.ReverseEndianness(value));
                return;
            }

            StoreChecked16(address, value);
        }

        /// <summary>Store a byte operand.</summary>
        /// <param name="address">Its address, 24 bits.</param>
        /// <param name="value">The byte.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store8(uint address, byte value)
        {
            byte[]? ram = _ram;
            if (ram != null && !_perRecording && TryOperand(address, 1, true, out uint absolute))
            {
                Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute) = value;
                return;
            }

            StoreChecked8(address, value);
        }

        /// <summary><see cref="Fetch32"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The word.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool FetchChecked32(uint address, out uint value)
        {
            value = 0;
            if (!CheckOperand(address, 4, 4, false)) return false;
            value = Read32(address);
            return true;
        }

        /// <summary><see cref="Fetch16"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The halfword.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool FetchChecked16(uint address, out ushort value)
        {
            value = 0;
            if (!CheckOperand(address, 2, 2, false)) return false;
            value = Read16(address);
            return true;
        }

        /// <summary><see cref="Fetch8"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The byte.</param>
        /// <returns>False when a program interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool FetchChecked8(uint address, out byte value)
        {
            value = 0;
            if (!CheckOperand(address, 1, 1, false)) return false;
            value = Read8(address);
            return true;
        }

        /// <summary><see cref="Store32"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The word.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StoreChecked32(uint address, uint value)
        {
            if (CheckOperand(address, 4, 4, true)) Write32(address, value);
        }

        /// <summary><see cref="Store16"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The halfword.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StoreChecked16(uint address, ushort value)
        {
            if (CheckOperand(address, 2, 2, true)) Write16(address, value);
        }

        /// <summary><see cref="Store8"/> with the full checks.</summary>
        /// <param name="address">Its address.</param>
        /// <param name="value">The byte.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StoreChecked8(uint address, byte value)
        {
            if (CheckOperand(address, 1, 1, true)) Write8(address, value);
        }
    }
}
