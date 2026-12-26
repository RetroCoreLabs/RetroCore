//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction formats (GA22-6821-8 "Instruction Format"; GA22-7000-4 Appendix D).
    /// </summary>
    /// <remarks>
    /// The format fixes the length and where each field sits. Bits 0-1 of the operation code
    /// give the length: 00 = one halfword (RR), 01 and 10 = two halfwords (RX, RS, SI, S),
    /// 11 = three halfwords (SS).
    /// </remarks>
    public enum S370Format : byte
    {
        /// <summary>
        /// Register and register: OP R1 R2, 2 bytes.
        /// </summary>
        RR = 0,

        /// <summary>
        /// Register and indexed storage: OP R1 X2 B2 D2, 4 bytes.
        /// </summary>
        RX = 1,

        /// <summary>
        /// Register and storage: OP R1 R3 B2 D2, 4 bytes.
        /// </summary>
        RS = 2,

        /// <summary>
        /// Storage and immediate: OP I2 B1 D1, 4 bytes.
        /// </summary>
        SI = 3,

        /// <summary>
        /// Storage only, 16-bit operation code (System/370 B2xx): OP OP B2 D2, 4 bytes.
        /// </summary>
        S = 4,

        /// <summary>
        /// Storage and storage with one length: OP L B1 D1 B2 D2, 6 bytes.
        /// </summary>
        SS1 = 5,

        /// <summary>
        /// Storage and storage with two lengths: OP L1 L2 B1 D1 B2 D2, 6 bytes.
        /// </summary>
        SS2 = 6,

        /// <summary>
        /// Operation code only, 16 bits: OP OP, 2 bytes (E format, SA22-7832-13 page 5-5).
        /// </summary>
        E = 7,

        /// <summary>
        /// Register and 16-bit immediate, 12-bit operation code: OP R1 OP I2, 4 bytes (RI).
        /// </summary>
        RI = 8,

        /// <summary>
        /// Register and 32-bit immediate, 12-bit operation code: OP R1 OP I2, 6 bytes (RIL).
        /// </summary>
        RIL = 9,

        /// <summary>
        /// Register and register, 16-bit operation code: OP OP // R1 R2, 4 bytes (RRE).
        /// </summary>
        RRE = 10,

        /// <summary>
        /// Three registers (or two and a mask), 16-bit operation code: OP OP R3/M3 // R1 R2, 4 bytes (RRF).
        /// </summary>
        RRF = 11,

        /// <summary>
        /// Register and indexed storage with a 20-bit signed displacement: OP R1 X2 B2 DL2 DH2 OP, 6 bytes (RXY).
        /// </summary>
        RXY = 12,

        /// <summary>
        /// Register and storage with a 20-bit signed displacement: OP R1 R3 B2 DL2 DH2 OP, 6 bytes (RSY).
        /// </summary>
        RSY = 13,

        /// <summary>
        /// Storage and 8-bit immediate with a 20-bit signed displacement: OP I2 B1 DL1 DH1 OP, 6 bytes (SIY).
        /// </summary>
        SIY = 14,

        /// <summary>
        /// Storage and 16-bit immediate, 16-bit operation code: OP OP B1 D1 I2, 6 bytes (SIL).
        /// </summary>
        SIL = 15,

        /// <summary>
        /// Register, register or immediate, relative or immediate fields, operation code split
        /// over bits 0-7 and 40-47: 6 bytes (RIE, RRS, RIS).
        /// </summary>
        RIE = 16,

        /// <summary>
        /// Register, register and 16-bit relative immediate: OP R1 R3 RI2, 4 bytes (RSI).
        /// </summary>
        RSI = 17,

        /// <summary>
        /// Register and indexed storage, 16-bit operation code split over bits 0-7 and 40-47, 12-bit displacement: 6 bytes (RXE).
        /// </summary>
        RXE = 18,
    }

    /// <summary>
    /// How the operands are written in assembler form, for the disassembler.
    /// </summary>
    /// <remarks>
    /// The same format is written differently by different instructions: <c>BCR</c> has a
    /// mask where <c>LR</c> has a register, a shift has no R3, <c>SVC</c> has one 8-bit number.
    /// Names follow the operand columns of GA22-7000-4 Appendix C and GX20-1850-3.
    /// </remarks>
    public enum S370Operands : byte
    {
        /// <summary>
        /// <c>R1,R2</c>.
        /// </summary>
        R1R2 = 0,

        /// <summary>
        /// <c>M1,R2</c> (BCR).
        /// </summary>
        M1R2,

        /// <summary>
        /// <c>R1</c> alone (SPM).
        /// </summary>
        R1,

        /// <summary>
        /// <c>I</c>, the 8-bit second byte (SVC).
        /// </summary>
        I,

        /// <summary>
        /// <c>R1,D2(X2,B2)</c>.
        /// </summary>
        R1D2X2B2,

        /// <summary>
        /// <c>M1,D2(X2,B2)</c> (BC).
        /// </summary>
        M1D2X2B2,

        /// <summary>
        /// <c>R1,R3,D2(B2)</c>.
        /// </summary>
        R1R3D2B2,

        /// <summary>
        /// <c>R1,D2(B2)</c> (shifts: the R3 field is ignored).
        /// </summary>
        R1D2B2,

        /// <summary>
        /// <c>R1,M3,D2(B2)</c> (CLM, STCM, ICM).
        /// </summary>
        R1M3D2B2,

        /// <summary>
        /// <c>D1(B1),I2</c>.
        /// </summary>
        D1B1I2,

        /// <summary>
        /// <c>D1(B1)</c>: SI format whose I2 byte is ignored (SSM, LPSW, TS, SIO, ...).
        /// </summary>
        D1B1,

        /// <summary>
        /// <c>D2(B2)</c>: S format.
        /// </summary>
        D2B2,

        /// <summary>
        /// <c>D1(L,B1),D2(B2)</c>.
        /// </summary>
        D1LB1D2B2,

        /// <summary>
        /// <c>D1(L1,B1),D2(L2,B2)</c>.
        /// </summary>
        D1L1B1D2L2B2,

        /// <summary>
        /// <c>D1(L1,B1),D2(B2),I3</c> (SRP).
        /// </summary>
        D1L1B1D2B2I3,

        /// <summary>
        /// No operands (E format).
        /// </summary>
        None,

        /// <summary>
        /// <c>R1,I2</c> with a 16-bit signed immediate (LHI, AHI, CHI, MHI).
        /// </summary>
        R1I16,

        /// <summary>
        /// <c>R1,I2</c> with a 16-bit unsigned immediate (TMLH, NILH, IILL, ...).
        /// </summary>
        R1U16,

        /// <summary>
        /// <c>R1,I2</c> with a 32-bit immediate (AFI, NILF, ...).
        /// </summary>
        R1I32,

        /// <summary>
        /// <c>M1,*+n</c>: mask and 16-bit relative offset (BRC).
        /// </summary>
        M1Rel16,

        /// <summary>
        /// <c>R1,*+n</c>: register and 16-bit relative offset (BRAS, BRCT).
        /// </summary>
        R1Rel16,

        /// <summary>
        /// <c>M1,*+n</c>: mask and 32-bit relative offset (BRCL, PFDRL).
        /// </summary>
        M1Rel32,

        /// <summary>
        /// <c>R1,*+n</c>: register and 32-bit relative offset (LARL, BRASL, LRL, EXRL).
        /// </summary>
        R1Rel32,

        /// <summary>
        /// <c>R1,R3,*+n</c>: two registers and 16-bit relative offset (BRXH, BRXLE).
        /// </summary>
        R1R3Rel16,

        /// <summary>
        /// <c>R1,R2</c> in the RRE positions (bits 24-31).
        /// </summary>
        RreR1R2,

        /// <summary>
        /// <c>R1,R2,R3</c> in the RRF positions (ARK, NRK, ...).
        /// </summary>
        RrfR1R2R3,

        /// <summary>
        /// <c>R1,R2,M3</c> in the RRF positions (LOCR).
        /// </summary>
        RrfR1R2M3,

        /// <summary>
        /// <c>R1,D2(X2,B2)</c> with a 20-bit displacement (RXY).
        /// </summary>
        R1D2X2B2Long,

        /// <summary>
        /// <c>M1,D2(X2,B2)</c> with a 20-bit displacement (PFD).
        /// </summary>
        M1D2X2B2Long,

        /// <summary>
        /// <c>R1,R3,D2(B2)</c> with a 20-bit displacement (RSY: RLL, LAA, SLAK, ...).
        /// </summary>
        R1R3D2B2Long,

        /// <summary>
        /// <c>R1,D2(B2),M3</c> with a 20-bit displacement (LOC, STOC).
        /// </summary>
        R1D2B2M3Long,

        /// <summary>
        /// <c>D1(B1),I2</c> with a 20-bit displacement and an 8-bit signed immediate (ASI).
        /// </summary>
        D1B1I8Long,

        /// <summary>
        /// <c>D1(B1),I2</c> with a 16-bit immediate (MVHI, CHSI).
        /// </summary>
        D1B1I16,

        /// <summary>
        /// <c>R1,R3,I2</c>: 16-bit signed immediate (AHIK, ALHSIK).
        /// </summary>
        R1R3I16,

        /// <summary>
        /// <c>R1,R2,M3,*+n</c> (CRJ, CLRJ).
        /// </summary>
        R1R2M3Rel16,

        /// <summary>
        /// <c>R1,I2,M3,*+n</c> (CIJ, CLIJ).
        /// </summary>
        R1I8M3Rel16,

        /// <summary>
        /// <c>R1,R2,M3,D4(B4)</c> (CRB, CLRB).
        /// </summary>
        R1R2M3D4B4,

        /// <summary>
        /// <c>R1,I2,M3,D4(B4)</c> (CIB, CLIB).
        /// </summary>
        R1I8M3D4B4,

        /// <summary>
        /// Operands not decoded by the disassembler yet: the mnemonic is followed by the
        /// instruction bytes in hexadecimal (rows of the later passes).
        /// </summary>
        Raw,
    }

    /// <summary>
    /// One entry of the instruction table: what an operation code is and who runs it.
    /// </summary>
    /// <remarks>
    /// Built once per model. The fields are read-only after construction; the hot path reads
    /// <see cref="Handler"/>, <see cref="Length"/> and <see cref="InstructionLengthCode"/>.
    /// </remarks>
    public sealed class S370Instruction : InstructionBase
    {
        /// <summary>
        /// The instruction format.
        /// </summary>
        public readonly S370Format Format;

        /// <summary>
        /// How the disassembler writes the operands.
        /// </summary>
        public readonly S370Operands Operands;

        /// <summary>
        /// Length in bytes: 2, 4 or 6.
        /// </summary>
        public readonly byte Length;

        /// <summary>
        /// Length in halfwords (1, 2 or 3), the value an interruption stores as the ILC.
        /// </summary>
        public readonly byte InstructionLengthCode;

        /// <summary>
        /// The instruction group the model must have.
        /// </summary>
        public readonly S370Facility Facility;

        /// <summary>
        /// True when the instruction is privileged ("M" in GA22-7000-4 Appendix C).
        /// </summary>
        public readonly bool Privileged;

        /// <summary>
        /// The code that runs the instruction.
        /// </summary>
        public readonly S370OpHandler Handler;

        /// <summary>
        /// Describe one instruction.
        /// </summary>
        /// <param name="opcode">
        /// Operation code: one byte, or 16 bits for the B2xx group.
        /// </param>
        /// <param name="mnemonic">
        /// Assembler mnemonic.
        /// </param>
        /// <param name="format">
        /// Instruction format.
        /// </param>
        /// <param name="operands">
        /// Operand form for the disassembler.
        /// </param>
        /// <param name="facility">
        /// The group the model must have.
        /// </param>
        /// <param name="privileged">
        /// True for a privileged instruction.
        /// </param>
        /// <param name="flags">
        /// Debugger flags (sets the condition code, branch, call, reads or writes storage).
        /// </param>
        /// <param name="handler">
        /// The code that runs it.
        /// </param>
        public S370Instruction(uint opcode, string mnemonic, S370Format format, S370Operands operands,
            S370Facility facility, bool privileged, InstructionFlags flags, S370OpHandler handler)
        {
            OpCode = opcode;
            OpCodeName = mnemonic;
            Format = format;
            Operands = operands;
            Facility = facility;
            Privileged = privileged;
            Flags = flags;
            Handler = handler;
            Length = LengthOf(format);
            InstructionLengthCode = (byte)(Length >> 1);
        }

        /// <summary>
        /// Instruction length in bytes from the first byte of the operation code.
        /// </summary>
        /// <param name="firstByte">
        /// The first byte of the instruction.
        /// </param>
        /// <returns>
        /// 2, 4 or 6: bits 0-1 of the operation code are 00, 01 or 10, or 11 (GA22-6821-8,
        /// "Instruction Format").
        /// </returns>
        public static int LengthFromOpcode(byte firstByte)
        {
            int top = firstByte >> 6;
            return top == 0 ? 2 : top == 3 ? 6 : 4;
        }

        /// <summary>
        /// Length in bytes for a format.
        /// </summary>
        /// <param name="format">
        /// The format.
        /// </param>
        /// <returns>
        /// 2, 4 or 6.
        /// </returns>
        private static byte LengthOf(S370Format format)
        {
            switch (format)
            {
                case S370Format.RR:
                case S370Format.E: return 2;
                case S370Format.SS1:
                case S370Format.SS2:
                case S370Format.RIL:
                case S370Format.RXY:
                case S370Format.RSY:
                case S370Format.SIY:
                case S370Format.SIL:
                case S370Format.RIE:
                case S370Format.RXE: return 6;
                default: return 4;
            }
        }
    }

    /// <summary>
    /// Runs one instruction.
    /// </summary>
    /// <param name="cpu">
    /// The CPU.
    /// </param>
    /// <param name="instruction">
    /// The instruction bytes, the first byte at bits 47-40 whatever the length (see
    /// <see cref="S370Fields"/>). The PSW instruction address already points past it.
    /// </param>
    public delegate void S370OpHandler(S370Cpu cpu, ulong instruction);
}
