//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2, 2.1.5 "Addressing-Mode
//   Encoding of ModR/M and SIB Bytes" and 2.2.1 "REX Prefixes": the general registers numbered 0
//   to 15 (rax, rcx, rdx, rbx, rsp, rbp, rsi, rdi, r8 to r15); bit 3 of the number goes in REX.
//

namespace RetroCore.NativeCode
{
    /// <summary>
    /// A 64-bit general register, for <see cref="X64Assembler"/>.
    /// </summary>
    public readonly struct X64Reg64 : System.IEquatable<X64Reg64>
    {
        /// <summary>
        /// The register's number, 0 (rax) to 15 (r15), as x86 encodes it.
        /// </summary>
        public readonly byte Number;

        internal X64Reg64(int number)
        {
            Number = (byte)number;
        }

        /// <summary>The address <paramref name="register"/> plus <paramref name="displacement"/>.</summary>
        /// <param name="register">The base register.</param>
        /// <param name="displacement">The displacement.</param>
        /// <returns>The address, for a memory operand (<see cref="X64Registers.__qword_ptr"/>).</returns>
        public static X64Address operator +(X64Reg64 register, int displacement) => new X64Address(register.Number, displacement);

        /// <summary>The address <paramref name="register"/> minus <paramref name="displacement"/>.</summary>
        /// <param name="register">The base register.</param>
        /// <param name="displacement">The displacement.</param>
        /// <returns>The address, for a memory operand.</returns>
        public static X64Address operator -(X64Reg64 register, int displacement) => new X64Address(register.Number, -displacement);

        /// <summary>The address <paramref name="register"/> plus a scaled index register.</summary>
        /// <param name="register">The base register.</param>
        /// <param name="index">The index register times 1, 2, 4 or 8.</param>
        /// <returns>The address, for a memory operand.</returns>
        public static X64Address operator +(X64Reg64 register, X64Index index) => new X64Address(register.Number, 0, index);

        /// <summary>The register as an index, times <paramref name="scale"/>.</summary>
        /// <param name="register">The index register; not rsp, which the SIB byte cannot name.</param>
        /// <param name="scale">1, 2, 4 or 8.</param>
        /// <returns>The scaled index, to add to a base register.</returns>
        /// <exception cref="System.ArgumentException">The register or the scale cannot be encoded.</exception>
        public static X64Index operator *(X64Reg64 register, int scale) => new X64Index(register.Number, scale);

        /// <summary>True when both name the same register.</summary>
        /// <param name="a">One register.</param>
        /// <param name="b">The other.</param>
        /// <returns>True when equal.</returns>
        public static bool operator ==(X64Reg64 a, X64Reg64 b) => a.Number == b.Number;

        /// <summary>True when the two name different registers.</summary>
        /// <param name="a">One register.</param>
        /// <param name="b">The other.</param>
        /// <returns>True when different.</returns>
        public static bool operator !=(X64Reg64 a, X64Reg64 b) => a.Number != b.Number;

        /// <inheritdoc/>
        public bool Equals(X64Reg64 other) => Number == other.Number;

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is X64Reg64 other && Number == other.Number;

        /// <inheritdoc/>
        public override int GetHashCode() => Number;
    }

    /// <summary>
    /// A 32-bit general register (the low half of a 64-bit one), for <see cref="X64Assembler"/>.
    /// Writing one clears bits 63:32 of the 64-bit register.
    /// </summary>
    public readonly struct X64Reg32
    {
        /// <summary>
        /// The register's number, 0 (eax) to 15 (r15d).
        /// </summary>
        public readonly byte Number;

        internal X64Reg32(int number)
        {
            Number = (byte)number;
        }
    }

    /// <summary>
    /// A 16-bit general register, for <see cref="X64Assembler"/>.
    /// </summary>
    public readonly struct X64Reg16
    {
        /// <summary>
        /// The register's number, 0 (ax) to 15 (r15w).
        /// </summary>
        public readonly byte Number;

        internal X64Reg16(int number)
        {
            Number = (byte)number;
        }
    }

    /// <summary>
    /// An 8-bit general register, the low byte of a 64-bit one (al to r15b; ah to bh are not
    /// offered), for <see cref="X64Assembler"/>.
    /// </summary>
    public readonly struct X64Reg8
    {
        /// <summary>
        /// The register's number, 0 (al) to 15 (r15b). 4 to 7 are spl, bpl, sil and dil, which
        /// need a REX prefix (without one those numbers are ah, ch, dh and bh).
        /// </summary>
        public readonly byte Number;

        internal X64Reg8(int number)
        {
            Number = (byte)number;
        }
    }

    /// <summary>
    /// An index register times 1, 2, 4 or 8.
    /// </summary>
    public readonly struct X64Index
    {
        /// <summary>The index register's number.</summary>
        public readonly byte Number;

        /// <summary>The scale as the SIB byte holds it: 0 to 3 for 1, 2, 4 and 8.</summary>
        public readonly byte ScaleBits;

        internal X64Index(int number, int scale)
        {
            // Index 100 in the SIB byte means no index; with REX.X it is r12.
            if (number == 4) throw new System.ArgumentException("rsp cannot be an index register", nameof(number));
            if (scale != 1 && scale != 2 && scale != 4 && scale != 8) throw new System.ArgumentException("the scale must be 1, 2, 4 or 8", nameof(scale));
            Number = (byte)number;
            ScaleBits = (byte)System.Numerics.BitOperations.Log2((uint)scale);
        }
    }

    /// <summary>
    /// A base register plus a displacement, and a scaled index register when it has one.
    /// </summary>
    public readonly struct X64Address
    {
        /// <summary>The base register's number.</summary>
        public readonly byte Base;

        /// <summary>The displacement added to it.</summary>
        public readonly int Displacement;

        /// <summary>The scaled index added to it, when <see cref="HasIndex"/>.</summary>
        public readonly X64Index Index;

        /// <summary>True when the address has an index register.</summary>
        public readonly bool HasIndex;

        internal X64Address(int baseRegister, int displacement)
        {
            Base = (byte)baseRegister;
            Displacement = displacement;
        }

        internal X64Address(int baseRegister, int displacement, X64Index index)
        {
            Base = (byte)baseRegister;
            Displacement = displacement;
            Index = index;
            HasIndex = true;
        }

        /// <summary>This address plus <paramref name="displacement"/>.</summary>
        /// <param name="address">The address.</param>
        /// <param name="displacement">What to add.</param>
        /// <returns>The address, for a memory operand.</returns>
        public static X64Address operator +(X64Address address, int displacement)
            => address.HasIndex
                ? new X64Address(address.Base, address.Displacement + displacement, address.Index)
                : new X64Address(address.Base, address.Displacement + displacement);
    }

    /// <summary>
    /// A memory operand: an address and the size of the access.
    /// </summary>
    public readonly struct X64Memory
    {
        /// <summary>The base register's number.</summary>
        public readonly byte Base;

        /// <summary>The access size in bytes, 1, 2, 4 or 8; 0 for an address only (LEA).</summary>
        public readonly byte Size;

        /// <summary>The displacement added to the base.</summary>
        public readonly int Displacement;

        /// <summary>The index register's number, when <see cref="HasIndex"/>.</summary>
        public readonly byte Index;

        /// <summary>The scale of the index as the SIB byte holds it, 0 to 3.</summary>
        public readonly byte ScaleBits;

        /// <summary>True when the operand has an index register.</summary>
        public readonly bool HasIndex;

        internal X64Memory(X64Address address, int size)
        {
            Base = address.Base;
            Displacement = address.Displacement;
            Index = address.Index.Number;
            ScaleBits = address.Index.ScaleBits;
            HasIndex = address.HasIndex;
            Size = (byte)size;
        }
    }

    /// <summary>
    /// Makes memory operands of one size: <c>__qword_ptr[rax + 8]</c>.
    /// </summary>
    public readonly struct X64MemoryOfSize
    {
        private readonly byte _size;

        internal X64MemoryOfSize(int size)
        {
            _size = (byte)size;
        }

        /// <summary>The operand at <paramref name="address"/>.</summary>
        /// <param name="address">A base register, a scaled index if any, and a displacement.</param>
        /// <returns>The memory operand.</returns>
        public X64Memory this[X64Address address] => new X64Memory(address, _size);

        /// <summary>The operand at the address in <paramref name="register"/>.</summary>
        /// <param name="register">The base register.</param>
        /// <returns>The memory operand.</returns>
        public X64Memory this[X64Reg64 register] => new X64Memory(new X64Address(register.Number, 0), _size);
    }

    /// <summary>
    /// The registers and memory operand makers <see cref="X64Assembler"/> takes, named as x86
    /// names them; <c>using static RetroCore.NativeCode.X64Registers;</c> brings them in.
    /// </summary>
    public static class X64Registers
    {
#pragma warning disable IDE1006 // lower case, as x86 names them
#pragma warning disable CS1591 // each is the register its name says
        public static readonly X64Reg64 rax = new(0), rcx = new(1), rdx = new(2), rbx = new(3), rsp = new(4), rbp = new(5), rsi = new(6), rdi = new(7);
        public static readonly X64Reg64 r8 = new(8), r9 = new(9), r10 = new(10), r11 = new(11), r12 = new(12), r13 = new(13), r14 = new(14), r15 = new(15);
        public static readonly X64Reg32 eax = new(0), ecx = new(1), edx = new(2), ebx = new(3), esp = new(4), ebp = new(5), esi = new(6), edi = new(7);
        public static readonly X64Reg32 r8d = new(8), r9d = new(9), r10d = new(10), r11d = new(11), r12d = new(12), r13d = new(13), r14d = new(14), r15d = new(15);
        public static readonly X64Reg16 ax = new(0), cx = new(1), dx = new(2), bx = new(3), sp = new(4), bp = new(5), si = new(6), di = new(7);
        public static readonly X64Reg16 r8w = new(8), r9w = new(9), r10w = new(10), r11w = new(11), r12w = new(12), r13w = new(13), r14w = new(14), r15w = new(15);
        public static readonly X64Reg8 al = new(0), cl = new(1), dl = new(2), bl = new(3), spl = new(4), bpl = new(5), sil = new(6), dil = new(7);
        public static readonly X64Reg8 r8b = new(8), r9b = new(9), r10b = new(10), r11b = new(11), r12b = new(12), r13b = new(13), r14b = new(14), r15b = new(15);

        /// <summary>Byte memory operands.</summary>
        public static readonly X64MemoryOfSize __byte_ptr = new(1);

        /// <summary>Word (2-byte) memory operands.</summary>
        public static readonly X64MemoryOfSize __word_ptr = new(2);

        /// <summary>Doubleword (4-byte) memory operands.</summary>
        public static readonly X64MemoryOfSize __dword_ptr = new(4);

        /// <summary>Quadword (8-byte) memory operands.</summary>
        public static readonly X64MemoryOfSize __qword_ptr = new(8);

        /// <summary>Addresses with no access size, for LEA.</summary>
        public static readonly X64MemoryOfSize __ = new(0);
#pragma warning restore CS1591
#pragma warning restore IDE1006

        /// <summary>The 64-bit register numbered <paramref name="number"/>.</summary>
        /// <param name="number">0 to 15.</param>
        /// <returns>The register.</returns>
        public static X64Reg64 Reg64(int number) => new X64Reg64(number & 15);

        /// <summary>The 32-bit register numbered <paramref name="number"/>.</summary>
        /// <param name="number">0 to 15.</param>
        /// <returns>The register.</returns>
        public static X64Reg32 Reg32(int number) => new X64Reg32(number & 15);

        /// <summary>The 16-bit register numbered <paramref name="number"/>.</summary>
        /// <param name="number">0 to 15.</param>
        /// <returns>The register.</returns>
        public static X64Reg16 Reg16(int number) => new X64Reg16(number & 15);

        /// <summary>The 8-bit register numbered <paramref name="number"/>.</summary>
        /// <param name="number">0 to 15.</param>
        /// <returns>The register.</returns>
        public static X64Reg8 Reg8(int number) => new X64Reg8(number & 15);
    }

    /// <summary>
    /// A place in the code a jump can go to: made by <see cref="X64Assembler.CreateLabel"/>, placed
    /// by <see cref="X64Assembler.Label"/>.
    /// </summary>
    public struct X64Label
    {
        // 1 and up; 0 is a label never made.
        internal int Id;

        internal X64Label(int id)
        {
            Id = id;
        }
    }
}
