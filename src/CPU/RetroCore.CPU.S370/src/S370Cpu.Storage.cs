//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Operand addresses and storage access for the instruction handlers.
    /// </summary>
    /// <remarks>
    /// <para><b>Address arithmetic</b> (GA22-6821-8 "Address Generation"): base register,
    /// index register and the 12-bit displacement are added as unsigned numbers and the sum
    /// is taken modulo 2^24. Register 0 as base or index means "no register", not the
    /// contents of register 0.</para>
    /// <para><b>Checks before access.</b> Every handler asks <see cref="CheckOperand"/> for
    /// each storage operand before it reads or writes anything. A failed check raises the
    /// program interruption and returns false; the handler then returns without changing
    /// anything, so the operation is suppressed. Whether a particular instruction is
    /// suppressed or terminated on an access exception (GA22-6821-8 lists a few that are
    /// terminated) is not visible yet, because a program interruption stops the CPU; it
    /// becomes visible with the interrupt system and is checked then.</para>
    /// <para><b>Alignment.</b> System/360 without the byte-oriented-operand feature requires
    /// halfword, word and doubleword operands on integral boundaries (GA22-6821-8 "Information
    /// Positioning"; the feature is optional there). On System/370 the feature is standard
    /// (GA22-7000-4 page 23, "Byte-Oriented-Operand Feature"), so unprivileged operands may sit
    /// on any byte. The System/360 profile here has no byte-oriented-operand feature.</para>
    /// <para><b>Protection.</b> Key-controlled protection against <see cref="StorageKeys"/>
    /// (GA22-7000-4 "Protection", page 37), checked for the whole operand before any byte
    /// moves, so a protected operation is suppressed. The same check records the reference and
    /// change bits. Instruction fetch is protected too: it is a fetch with the PSW key.</para>
    /// <para><b>Prefixing.</b> Every address here is real once translation is done, and goes
    /// through <see cref="RealToAbsolute"/> before storage and the keys see it (GA22-7000-4
    /// page 96). Real block 0 and the prefix block are not next to each other in absolute
    /// storage, so with a nonzero prefix an access that crosses a 4K boundary is split there.
    /// With prefix 0 the fast paths are as before plus one compare.</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>
        /// Address of an RX second operand: D2 + X2 + B2, modulo 2^24.
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// The 24-bit address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressRX(ulong instruction)
        {
            uint a = S370Fields.D1(instruction);
            int x = S370Fields.R2(instruction);
            int b = S370Fields.B1(instruction);
            if (x != 0) a += _regs.GetGeneral(x);
            if (b != 0) a += _regs.GetGeneral(b);
            return a & AddressMask24;
        }

        /// <summary>
        /// Address from the first base-displacement pair (bits 16-31): D + B, modulo 2^24.
        /// Used by RS, SI, S and the first SS operand.
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// The 24-bit address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressBD1(ulong instruction)
        {
            uint a = S370Fields.D1(instruction);
            int b = S370Fields.B1(instruction);
            if (b != 0) a += _regs.GetGeneral(b);
            return a & AddressMask24;
        }

        /// <summary>
        /// Address from the second SS base-displacement pair (bits 32-47).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// The 24-bit address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressBD2(ulong instruction)
        {
            uint a = S370Fields.SsD2(instruction);
            int b = S370Fields.SsB2(instruction);
            if (b != 0) a += _regs.GetGeneral(b);
            return a & AddressMask24;
        }

        /// <summary>
        /// Address of an RXY second operand: the 20-bit signed displacement plus X2 plus B2,
        /// modulo 2^24 (SA22-7832-13 page 5-11, the 24-bit addressing mode).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>The 24-bit address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressRXY(ulong instruction)
        {
            uint a = (uint)S370Fields.LongDisplacement(instruction);
            int x = S370Fields.R2(instruction);
            int b = S370Fields.B1(instruction);
            if (x != 0) a += _regs.GetGeneral(x);
            if (b != 0) a += _regs.GetGeneral(b);
            return a & AddressMask24;
        }

        /// <summary>
        /// Address of an RSY or SIY storage operand: the 20-bit signed displacement plus the base
        /// in bits 16-19, modulo 2^24 (SA22-7832-13 page 5-11).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>The 24-bit address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressLongBD(ulong instruction)
        {
            uint a = (uint)S370Fields.LongDisplacement(instruction);
            int b = S370Fields.B1(instruction);
            if (b != 0) a += _regs.GetGeneral(b);
            return a & AddressMask24;
        }

        /// <summary>
        /// A relative operand address: <paramref name="halfwords"/> halfwords from the current
        /// instruction, or from the execute-type instruction when this one is its subject
        /// (SA22-7832-13 page 5-11), modulo 2^24.
        /// </summary>
        /// <param name="halfwords">The signed RI2 field.</param>
        /// <returns>The 24-bit address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint AddressRelative(int halfwords)
        {
            return (_regs.State.CurrentInstructionAddress + ((uint)halfwords << 1)) & AddressMask24;
        }

        /// <summary>
        /// A relative branch address: <paramref name="halfwords"/> halfwords from the branch
        /// instruction, or from the subject's own address when EXECUTE runs it (SA22-7832-13
        /// page 5-12), modulo 2^24.
        /// </summary>
        /// <param name="halfwords">The signed RI field.</param>
        /// <returns>The 24-bit address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint BranchRelative(int halfwords)
        {
            return (_branchBase + ((uint)halfwords << 1)) & AddressMask24;
        }

        /// <summary>
        /// Check one storage operand before it is used.
        /// </summary>
        /// <param name="address">
        /// First byte, 24 bits.
        /// </param>
        /// <param name="length">
        /// Bytes, 1 or more. An operand may wrap from the top of storage to address 0.
        /// </param>
        /// <param name="alignment">
        /// The integral boundary the operand needs on a model without the byte-oriented-operand
        /// feature: 1 (none), 2, 4 or 8.
        /// </param>
        /// <param name="store">
        /// True when the operand is written.
        /// </param>
        /// <returns>
        /// True when the access may go ahead; false after a program interruption or a stop.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckOperand(uint address, uint length, uint alignment, bool store)
        {
            if (alignment > 1 && (address & (alignment - 1)) != 0 && !_byteOriented)
            {
                ProgramInterruption(S370ProgramInterruption.Specification);
                return false;
            }

            if (TryOperand(address, length, store, out _)) return true;
            if (TranslationActive) return CheckOperandChunked(address, length, store, true);
            if (_regs.State.Prefix != 0) return CheckOperandChunked(address, length, store, false);

            uint last = (address + length - 1) & AddressMask24;
            if (address >= _storageSize || last >= _storageSize || (last < address && _storageSize <= AddressMask24))
            {
                ProgramInterruption(S370ProgramInterruption.Addressing);
                return false;
            }

            if (!_keys.CheckAndRecord(address, length, _regs.State.ProtectionKey, store))
            {
                ProgramInterruption(S370ProgramInterruption.Protection);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Read one byte; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte Read8(uint address)
        {
            byte[]? ram = _ram;
            if (ram != null && TryTranslate(address, out uint absolute)) return Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute);
            return ReadOther8(address);
        }

        /// <summary>A byte read over the bus.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The byte.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private byte ReadOther8(uint address)
        {
            byte value = _bus.ReadMemory(AbsoluteOfChecked(address));
            if (_dataWatcher != null) TellData(address, value, 1, false);
            return value;
        }

        /// <summary>
        /// Write one byte; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write8(uint address, byte value)
        {
            // Program-event recording: a store for an instruction (GA22-7000-4 page 42).
            if (_perRecording) PerStored(address, 1);
            byte[]? ram = _ram;
            if (ram != null && TryTranslate(address, out uint absolute))
            {
                Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute) = value;
                return;
            }

            WriteOther8(address, value);
        }

        /// <summary>A byte written over the bus.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteOther8(uint address, byte value)
        {
            _bus.WriteMemory(AbsoluteOfChecked(address), value);
            if (_dataWatcher != null) TellData(address, value, 1, true);
        }

        /// <summary>
        /// Read a big-endian halfword; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits; any byte boundary.
        /// </param>
        /// <returns>
        /// The halfword.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort Read16(uint address)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & BlockMask) <= 0x7FEu && TryTranslate(address, out uint absolute))
            {
                return BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute)));
            }

            return ReadOther16(address);
        }

        /// <summary><see cref="Read16"/> across a block boundary, or through the bus.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The value.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private ushort ReadOther16(uint address)
        {
            if (TranslationActive) return ReadTranslated16(address);

            // Inside one 4K block: one absolute address (the prefix exchanges whole 4K blocks).
            if (address < AddressMask24 && (address & 0xFFFu) != 0xFFFu)
            {
                ushort value = _bus.ReadMemory16(RealToAbsolute(address));
                if (_dataWatcher != null) TellData(address, value, 2, false);
                return value;
            }

            return (ushort)((Read8(address) << 8) | Read8((address + 1) & AddressMask24));
        }

        /// <summary>
        /// Write a big-endian halfword; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits.
        /// </param>
        /// <param name="value">
        /// The halfword.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write16(uint address, ushort value)
        {
            if (_perRecording) PerStored(address, 2);
            byte[]? ram = _ram;
            if (ram != null && (address & BlockMask) <= 0x7FEu && TryTranslate(address, out uint absolute))
            {
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute), BinaryPrimitives.ReverseEndianness(value));
                return;
            }

            WriteOther16(address, value);
        }

        /// <summary><see cref="Write16"/> across a block boundary, or through the bus; program-event recording has been told.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The value.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteOther16(uint address, ushort value)
        {
            if (TranslationActive)
            {
                WriteTranslated16(address, value);
                return;
            }

            if (address < AddressMask24 && (address & 0xFFFu) != 0xFFFu)
            {
                _bus.WriteMemory16(RealToAbsolute(address), value);
                if (_dataWatcher != null) TellData(address, value, 2, true);
                return;
            }

            Write8(address, (byte)(value >> 8));
            Write8((address + 1) & AddressMask24, (byte)value);
        }

        /// <summary>
        /// Read a big-endian fullword; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Read32(uint address)
        {
            byte[]? ram = _ram;
            if (ram != null && (address & BlockMask) <= 0x7FCu && TryTranslate(address, out uint absolute))
            {
                return BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute)));
            }

            return ReadOther32(address);
        }

        /// <summary><see cref="Read32"/> across a block boundary, or through the bus.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The value.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private uint ReadOther32(uint address)
        {
            if (TranslationActive) return ReadTranslated32(address);
            if (address <= AddressMask24 - 3 && (address & 0xFFFu) <= 0xFFCu)
            {
                uint value = _bus.ReadMemory32(RealToAbsolute(address));
                if (_dataWatcher != null) TellData(address, value, 4, false);
                return value;
            }

            return ((uint)Read16(address) << 16) | Read16((address + 2) & AddressMask24);
        }

        /// <summary>
        /// Write a big-endian fullword; the operand has been checked.
        /// </summary>
        /// <param name="address">
        /// The address, 24 bits.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write32(uint address, uint value)
        {
            if (_perRecording) PerStored(address, 4);
            byte[]? ram = _ram;
            if (ram != null && (address & BlockMask) <= 0x7FCu && TryTranslate(address, out uint absolute))
            {
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), (nint)absolute), BinaryPrimitives.ReverseEndianness(value));
                return;
            }

            WriteOther32(address, value);
        }

        /// <summary><see cref="Write32"/> across a block boundary, or through the bus; program-event recording has been told.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The value.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteOther32(uint address, uint value)
        {
            if (TranslationActive)
            {
                WriteTranslated32(address, value);
                return;
            }

            if (address <= AddressMask24 - 3 && (address & 0xFFFu) <= 0xFFCu)
            {
                _bus.WriteMemory32(RealToAbsolute(address), value);
                if (_dataWatcher != null) TellData(address, value, 4, true);
                return;
            }

            Write16(address, (ushort)(value >> 16));
            Write16((address + 2) & AddressMask24, (ushort)value);
        }

        /// <summary>
        /// Read a halfword through translation: one table walk when it lies in one 2K block (the
        /// smallest page), one per byte when it crosses.
        /// </summary>
        /// <param name="address">The logical address, checked.</param>
        /// <returns>The halfword.</returns>
        private ushort ReadTranslated16(uint address)
        {
            address &= AddressMask24;
            if ((address & 0x7FFu) <= 0x7FEu)
            {
                ushort value = _bus.ReadMemory16(AbsoluteOfChecked(address));
                if (_dataWatcher != null) TellData(address, value, 2, false);
                return value;
            }

            return (ushort)((Read8(address) << 8) | Read8((address + 1) & AddressMask24));
        }

        /// <summary>Read a fullword through translation, as <see cref="ReadTranslated16"/>.</summary>
        /// <param name="address">The logical address, checked.</param>
        /// <returns>The word.</returns>
        private uint ReadTranslated32(uint address)
        {
            address &= AddressMask24;
            if ((address & 0x7FFu) <= 0x7FCu)
            {
                uint value = _bus.ReadMemory32(AbsoluteOfChecked(address));
                if (_dataWatcher != null) TellData(address, value, 4, false);
                return value;
            }

            return ((uint)ReadTranslated16(address) << 16) | ReadTranslated16((address + 2) & AddressMask24);
        }

        /// <summary>Write a halfword through translation, as <see cref="ReadTranslated16"/>.</summary>
        /// <param name="address">The logical address, checked.</param>
        /// <param name="value">The halfword.</param>
        private void WriteTranslated16(uint address, ushort value)
        {
            address &= AddressMask24;
            if ((address & 0x7FFu) <= 0x7FEu)
            {
                _bus.WriteMemory16(AbsoluteOfChecked(address), value);
                if (_dataWatcher != null) TellData(address, value, 2, true);
                return;
            }

            Write8(address, (byte)(value >> 8));
            Write8((address + 1) & AddressMask24, (byte)value);
        }

        /// <summary>Write a fullword through translation, as <see cref="ReadTranslated16"/>.</summary>
        /// <param name="address">The logical address, checked.</param>
        /// <param name="value">The word.</param>
        private void WriteTranslated32(uint address, uint value)
        {
            address &= AddressMask24;
            if ((address & 0x7FFu) <= 0x7FCu)
            {
                _bus.WriteMemory32(AbsoluteOfChecked(address), value);
                if (_dataWatcher != null) TellData(address, value, 4, true);
                return;
            }

            WriteTranslated16(address, (ushort)(value >> 16));
            WriteTranslated16((address + 2) & AddressMask24, (ushort)value);
        }

        /// <summary>
        /// Store a halfword at an assigned storage location (a real address below 4,096, so
        /// never translated but prefixed), not subject to protection but recorded as a change
        /// (GA22-7000-4 pages 38, 65 and 96).
        /// </summary>
        /// <param name="real">The real address, on a halfword boundary below 4,096.</param>
        /// <param name="value">The halfword.</param>
        internal void WriteAssigned16(uint real, ushort value)
        {
            uint absolute = RealToAbsolute(real);
            _bus.WriteMemory16(absolute, value);
            _keys.Record(absolute, true);
        }

        /// <summary>
        /// Store a word at an assigned storage location; see <see cref="WriteAssigned16"/>.
        /// </summary>
        /// <param name="real">The real address, on a word boundary below 4,096.</param>
        /// <param name="value">The word.</param>
        internal void WriteAssigned32(uint real, uint value)
        {
            uint absolute = RealToAbsolute(real);
            _bus.WriteMemory32(absolute, value);
            _keys.Record(absolute, true);
        }
    }
}
