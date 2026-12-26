//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>Executes one instruction.</summary>
    /// <param name="cpu">The processor.</param>
    /// <param name="instruction">The first halfword.</param>
    public delegate void Ibm3705OpHandler(Ibm3705Cpu cpu, uint instruction);

    /// <summary>The instruction formats (GC30-3004-6 page 4-3), split by operand syntax.</summary>
    public enum Ibm3705Format : byte
    {
        /// <summary>Not an instruction.</summary>
        Invalid = 0,

        /// <summary>Branch to T.</summary>
        RT,

        /// <summary>Branch on bit: R(N,M),T.</summary>
        RTBit,

        /// <summary>Branch on count: R(N),T.</summary>
        RTCount,

        /// <summary>Register byte and immediate: R(N),I.</summary>
        RI,

        /// <summary>Two register bytes: R1(N1),R2(N2).</summary>
        RRByte,

        /// <summary>Two registers: R1,R2.</summary>
        RR,

        /// <summary>Register byte and storage byte: R(N),D(B).</summary>
        RSByte,

        /// <summary>Register and storage: R,D(B).</summary>
        RS,

        /// <summary>Register byte and counted address: R(N),B.</summary>
        RSA,

        /// <summary>Register and address, 32 bits: R,A.</summary>
        RA,

        /// <summary>Register and external register: R,E.</summary>
        RE,

        /// <summary>EXIT, no operands.</summary>
        Exit,
    }

    /// <summary>One of the 51 instructions.</summary>
    public sealed class Ibm3705Instruction : InstructionBase
    {
        /// <summary>The format.</summary>
        public readonly Ibm3705Format Format;

        /// <summary>Bytes: 2, or 4 for the RA format.</summary>
        public readonly byte Length;

        /// <summary>Machine cycles on this model (GC30-3004-6 figure 4-1, page 4-2).</summary>
        public readonly int MachineCycles;

        /// <summary>What executes it.</summary>
        public readonly Ibm3705OpHandler Handler;

        internal Ibm3705Instruction(uint opcode, string mnemonic, Ibm3705Format format, int cycles, InstructionFlags flags, Ibm3705OpHandler handler)
        {
            OpCode = opcode;
            OpCodeName = mnemonic;
            Format = format;
            Length = (byte)(format == Ibm3705Format.RA ? 4 : 2);
            MachineCycles = cycles;
            Flags = flags;
            Handler = handler;
        }
    }
}
