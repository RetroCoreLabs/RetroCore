//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Represents a string descriptor for ND-500 packed BCD and ASCII operations
    /// 
    /// Descriptor format (8 bytes):
    /// - Bytes 0-3: Number of elements (N)
    /// - Bytes 4-7: Address of element 0 (A)
    /// 
    /// For BCD/ASCII operations, the descriptor also contains:
    /// - Sign representation (SGN): 3 bits (26-24)
    /// - Scaling factor (SC): 6 bits (23-18), range -32..+31
    /// - Field width (FW): 5 bits (17-13), range 0..31
    /// </summary>
    public class StringDescriptor
    {
        /// <summary>Number of elements in the string/array</summary>
        public uint ElementCount { get; set; }

        /// <summary>Address of element 0</summary>
        public uint BaseAddress { get; set; }

        /// <summary>True when the elements are in the alternative domain: the operand has the ALT prefix</summary>
        public bool InAlternativeDomain { get; set; }

        /// <summary>Sign representation for BCD/ASCII operations</summary>
        public SignRepresentation SignRepresentation { get; set; }

        /// <summary>Scaling factor (position of decimal point), range -32..+31</summary>
        public int ScalingFactor { get; set; }

        /// <summary>Field width in nibbles (BCD) or bytes (ASCII), range 0..31</summary>
        public int FieldWidth { get; set; }

        /// <summary>True if this is a BCD packed descriptor</summary>
        public bool IsBcdPacked { get; set; }

        /// <summary>True if this is an ASCII descriptor</summary>
        public bool IsAscii { get; set; }

        /// <summary>
        /// Load descriptor from memory at the specified address
        /// </summary>
        /// <param name="cpu">CPU instance for memory access</param>
        /// <param name="descriptorAddress">Address where descriptor is stored</param>
        /// <param name="isBcdPacked">True if this is for BCD packed operations</param>
        /// <param name="isAscii">True if this is for ASCII operations</param>
        public static StringDescriptor LoadFromMemory(CpuND500 cpu, uint descriptorAddress, bool isBcdPacked = false, bool isAscii = false)
        {
            var descriptor = new StringDescriptor
            {
                IsBcdPacked = isBcdPacked,
                IsAscii = isAscii
            };

            // Read the 8-byte descriptor from memory (uses SystemBus endianness)
            descriptor.ElementCount = cpu.ReadVirtualMemory32(descriptorAddress);
            // Stop at the first fault: if reading the ElementCount word page-faulted, the handler
            // has been dispatched (trap state cleared, handler PC installed). Reading BaseAddress
            // now would run from inside the handler. The descriptor load re-runs after pagein.
            // Mirrors nd500x nd_split_faulted. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted) return descriptor;
            descriptor.BaseAddress = cpu.ReadVirtualMemory32(descriptorAddress + 4);

            // For BCD/ASCII operations, parse additional fields from the descriptor
            if (isBcdPacked || isAscii)
            {
                // The descriptor contains additional information in the upper bits
                uint descriptorFlags = descriptor.ElementCount;

                // ND-05.009.4 pages 339-340, DESCRIPTOR FORMAT FOR ASCII AND BCD:
                // SGN bits 26-24, SC bits 23-16 as a two's complement BYTE, FW bits 15-0 with a
                // range of 0 to 31 - the B30 microcode reads FW as the low five bits (001022B
                // AND 37B). The fields were decoded as SC bits 23-18 and FW bits 17-13, which
                // misreads every decimal operand: the scale came out of the wrong six bits and
                // the width out of five bits that belong to the count.
                descriptor.SignRepresentation = (SignRepresentation)((descriptorFlags >> 24) & 0x07);
                descriptor.ScalingFactor = (int)(sbyte)((descriptorFlags >> 16) & 0xFF);
                descriptor.FieldWidth = (int)(descriptorFlags & 0x1F);
            }

            return descriptor;
        }

        /// <summary>
        /// Calculate the effective address for an element at the given index
        /// </summary>
        /// <param name="index">Element index</param>
        /// <returns>Effective address</returns>
        public uint GetElementAddress(int index)
        {
            if (index < 0 || index >= ElementCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index),
                    $"Index {index} is out of range [0, {ElementCount})");
            }

            if (IsBcdPacked)
            {
                // For BCD packed, calculate address based on field width
                int bytesPerElement = (FieldWidth + 1) / 2; // Round up to next byte
                return BaseAddress + (uint)(index * bytesPerElement);
            }
            else if (IsAscii)
            {
                // For ASCII, each element is typically 1 byte
                return BaseAddress + (uint)index;
            }
            else
            {
                // Standard descriptor addressing
                return BaseAddress + (uint)index;
            }
        }

        /// <summary>
        /// Address of element <paramref name="index"/>, stepping by the ELEMENT SIZE of
        /// <paramref name="dataType"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this overload exists</b></para>
        /// The parameterless <see cref="GetElementAddress(int)"/> steps by ONE BYTE whatever the data
        /// type, so a W (4-byte) string wrote its elements one byte apart and they overwrote each
        /// other. Filling four words with 0xDEADBEEF produced <c>DE DE DE DE AD BE EF</c> instead of
        /// four separate words.
        /// <para><b>Ground truth</b></para>
        /// The real B30 microcode scales the index by the element width. The SFILLW fill loop at
        /// control-store 0o7024 computes the element address as <c>AA,EA2 + AB,IX2</c> with
        /// <c>SCAL=2</c> - EA2 is the descriptor's base, IX2 is the element index, and SCAL=2 is a
        /// left-shift of 2, i.e. index * 4 for a 32-bit element. The BI/BY variants use SCAL=0.
        /// Corrected 2026-07-26; the old behaviour was baked into the STRING_* golden vectors, which
        /// were re-recorded with this fix.
        /// </remarks>
        /// <param name="index">Zero-based element index.</param>
        /// <param name="dataType">Element data type, which fixes the stride.</param>
        /// <returns>Byte address of the element, or for <c>BI</c> the bit index.</returns>
        public uint GetElementAddress(int index, DataType dataType)
        {
            if (index < 0 || index >= ElementCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index),
                    $"Index {index} is out of range [0, {ElementCount})");
            }

            // BCD/ASCII keep their existing packed/byte addressing - the stride there comes from the
            // descriptor's own field width, not the data type.
            if (IsBcdPacked || IsAscii)
            {
                return GetElementAddress(index);
            }

            // BI addresses BITS, not bytes, so its stride stays 1 in bit units - the caller hands the
            // result to ReadBitValue/WriteBitValue, which do the bit addressing.
            uint stride = dataType switch
            {
                DataType.BI => 1,
                DataType.BY => 1,
                DataType.H => 2,
                DataType.W => 4,
                DataType.F => 4,
                DataType.D => 8,
                _ => 1,
            };

            return BaseAddress + (uint)index * stride;
        }

        /// <summary>
        /// Validate that the descriptor is properly formed
        /// </summary>
        /// <returns>True if valid, false otherwise</returns>
        public bool IsValid()
        {
            // Basic validation
            if (BaseAddress == 0) return false;

            // Field width validation
            if (FieldWidth < 0 || FieldWidth > 31) return false;

            // Empty operands cause descriptor range trap
            if (FieldWidth == 0) return false;

            // No range check on the scaling factor: SC is a two's complement BYTE, so every
            // value from -128 to 127 is a legal descriptor. The old -32..31 test rejected
            // legitimate descriptors once SC was read from the right bits.
            return true;
        }

        public override string ToString()
        {
            if (IsBcdPacked || IsAscii)
            {
                return $"StringDescriptor{{Addr=0x{BaseAddress:X8}, Count={ElementCount}, " +
                       $"SGN={SignRepresentation}, SC={ScalingFactor}, FW={FieldWidth}, " +
                       $"Type={(IsBcdPacked ? "BCD" : "ASCII")}}}";
            }
            else
            {
                return $"StringDescriptor{{Addr=0x{BaseAddress:X8}, Count={ElementCount}}}";
            }
        }
    }

    /// <summary>
    /// Sign representation for BCD/ASCII operations
    /// </summary>
    public enum SignRepresentation : uint
    {
        /// <summary>Embedded trailing sign</summary>
        EmbeddedTrailing = 0,

        /// <summary>Separate trailing sign</summary>
        SeparateTrailing = 1,

        /// <summary>Embedded leading sign</summary>
        EmbeddedLeading = 2,

        /// <summary>Separate leading sign</summary>
        SeparateLeading = 3,

        /// <summary>Unsigned</summary>
        Unsigned = 4
    }
}
