//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;



// All NORD-10/S instructions are contained in one single 16-bit word.
//
// The instruction set is divided into the following five subclasses:
// — Memory Reference Instructions
// — Operate Instructions
// — Input /Output Control Instructions
// — System Control Instructions
// — Customer Specified Instructions

namespace RetroCore.CPU.ND100
{
    public enum InstrType
    {
        /// <summary>
        /// Memory Reference Instructions
        /// </summary>
        /// Instruction Format
        ///  +----------+----+---+---+--------------+
        ///  | 15  - 11 | 10 | 9 | 8 | 7 -------- 0 |
        ///  +----------+----+---+---+--------------+
        ///  | OpCode   | ,X | I |,B | Displacement |
        ///  +----------+----+---+---+--------------+
        MemoryReferenceInstruction,
        ConditionalJump,
        ByteInstruction,
        ExtendedByteInstruction,
        ExtendedByteInstruction6,

        // 1433 disp(3) Type (3)
        PhysicalMemoryReferenceInstruction,

        /// <summary>
        /// Floating Point Conversion Instructions
        /// Two instructions are available: NLZ and DNZ
        /// </summary>
        ///  +----------+----------+
        ///  | 15 - 8   |   7 - 0  |
        ///  +----------+----------|
        ///  | OpCode   |  Scaling |
        ///  +----------+----------+
        FloatingPointConversion,

        /// <summary>
        /// Shift Instructions
        /// </summary>
        /// Instruction Format
        ///  +----------+----+---+---+----+---+-------+
        ///  | 15  - 11 | 10 | 9 | 8 | 7  | 6 | 5-- 0 |
        ///  +----------+----+---+---+----+---+-------+
        ///  | OpCode   |  type  |Register| - |Number |
        ///  +----------+--------+--------+---+-------+
        ///  5 bit high opcode is always 11011
        ///  Note that bit 6 in the instruction is ignored.
        ShiftInstruction, // 

        /// <summary>
        /// ROP and complex register operations
        /// </summary>
        /// +-----------+-----+---+---+-----+-----+-------+-------+
        /// |15  -   11 | 10  | 9 | 8 |  7  |  6  | 5-4-3 | 2-1-0 |
        /// +-----------+-----+---+---+-----+-----+-------+-------+
        /// | ROP opcode| rad | C | I | CM1 | CLD |  sr   |  dr   |
        /// +-----------+-----+---+---+-----+-----+-------+-------+
        RegisterOperationInstruction, // Mask = 6 bit
        RegisterOperationInstructionBinary, // Mask = 8 bit
        RegisterOperationInstructionExt, // Mask = 10 bit


        /// <summary>
        /// Skip instruction
        /// </summary>
        ///+-----------+------+-----+-------+-------+
        ///|15  -   11 |10 - 8| 7-6 | 5-4-3 | 2-1-0 |
        ///+-----------+------+-----+-------+-------+
        ///| SKP opcode| cond | 00  |  sr   |  dr   |
        ///+-----------+------+-----+-------+-------+

        SkipInstruction,

        /// <summary>
        ///  Argument Instruction
        /// </summary>
        /// +-----------+----------+---------+
        /// |15  -   11 |10 -9 - 8 |  7 - 0  |
        /// +-----------+----------+---------+
        /// |   ARG     | function |  number |
        /// +-----------+----------+---------+
        ArgumentInstruction,


        /// <summary>
        /// Bit Operation Instructions (BOP)
        /// </summary>
        /// +-----------+------------+-------+-------+
        /// |15  -   11 |10   -    7 | 6 - 3 | 2-1-0 |
        /// +-----------+------------+-------+-------+
        /// |   BOP     | sub-instr  |  bn   |  dr   |
        /// +-----------+------------+-------+-------+
        BitOperationInstruction,

        /// <summary>
        /// System Control Instructions
        /// </summary>
        /// 	
        /// +-----------+---------+
        /// |15  -   8  | 7  - 0  |
        /// +-----------+---------+
        /// |   MON     |  func   |
        /// +-----------+---------+
        SystemControlInstruction,
        // 16 bits mask
        SystemControlInstruction16,

        /// <summary>
        /// Register Block Instructions
        /// </summary>
        /// 
        /// +-----------+-------+---------+
        /// |15  -    7 | 6 - 3	| 2  -  0 | 
        /// +-----------+-------+---------+
        /// | LRB       | level |  0 0 0  |
        /// | SRB       | level |  0 1 0  |
        /// +-----------+-------+---------+
        RegisterBlockInstruction,

        InterlevelRegisterInstruction,

        AccumulatorTransferInstruction,

        IOInstruction,
        IOInstruction16,

        /// <summary>
        /// 16 bit OpCode
        /// </summary>
        DecimalInstructions,


        /// <summary>
        /// 16 bit OpCode, where bit 3-6 is the displacement
        /// </summary>
        SintranIIIControlInstructionDisplacement




    }
    public enum AdressingMode
    {
        /// <summary>
        /// ,X=0 I=0 ,B=0
        /// </summary>
        RelativeAdressing = 0,


        /// <summary>
        /// ,X=0  I=0 B=1
        /// </summary>
        BrelativeAddressing,

        /// <summary>
        /// ,X=0  I=1 ,B =0
        /// </summary>
        IndirectPrelativeAddressing,

        /// <summary>
        /// ,X=0  I=1 ,B=1
        /// </summary>
        IndirectBrelativeAddressing,


        /// <summary>
        /// ,X=1  I=0 ,B=0
        /// </summary>
        XrelativeAddressing,

        /// <summary>
        /// ,X=1  I=0 ,B=1
        /// </summary>
        BrelativeIndexedAddressing,

        /// <summary>
        /// ,X=1  I=1 ,B=0
        /// </summary>
        IndirectPrelativeIndexedAddressing,

        /// <summary>
        /// ,X=1  I=1 ,B=1
        /// </summary>
        IndirectBrelativeIndexedAddressing,

        /// <summary>
        /// No adressing mode
        /// </summary>
        Undefined

    }

    /// <summary>
    /// For ShiftInstructions
    /// </summary>
    public enum ShiftType
    {
        /// <summary>
        /// Arithmetic shift
        /// 
        /// During right shifts, the sign bit (bit 15) is extended during the shifting, in left shifts zeros are fed into vacated bit positions.
        /// </summary>
        Arithmetic,

        /// <summary>
        /// Rotational shift.
        ///
        /// In single register shifts bit 0 is connected to bit 15, in double shifts bit 0 of the D register is connected to bit 15 of the A register.
        /// </summary>
        ROT,

        /// <summary>
        /// Zero end input
        /// </summary>
        ZIN,

        /// <summary>
        /// Link end input
        ///
        /// The contents of the M indicator will be shifted into the vacated bit(s).
        /// </summary>
        LIN
    }


    public enum ROPRegister
    {
        Invalid = 0,

        /// <summary>
        /// D Register
        /// </summary>
        D,
        /// <summary>
        /// Program Counter
        /// </summary>
        P,
        /// <summary>
        /// B Register
        /// </summary>
        B,
        /// <summary>
        /// L Register
        /// </summary>
        L,
        /// <summary>
        /// A register
        /// </summary>
        A,
        /// <summary>
        /// T register
        /// </summary>
        T,
        /// <summary>
        /// X register
        /// </summary>
        X
    }


    /// <summary>
    /// The SkipCondition field specifies one of sight conditions between the registers&lt;dr&gt; and&lt;sr&gt;.
    /// If the specified condition is true, the next instruction is skipped.If not, the next instruction is not skipped.
    /// 
    /// The registers &lt;dr&gt; (destination register) and &lt;sr&gt; (source register) are specified as for register operation registers.
    /// 
    /// The SKP conditions test the result of the arithmetic
    /// 
    ///		expression (dr) — (sr)
    /// 
    /// which sets the four indicators: :
    ///
    /// s — sign
    /// z — result zero
    /// c — carry
    /// o — overflow
    /// </summary>
    /// Chapter 3.2.2.4, page 3-47
    public enum SkipCondition
    {
        /// <summary>
        /// Equal
        /// The condition tests for equality between the source and destination registers. (dr) — (sr) = 0.
        ///
        /// True if: z=1
        /// </summary>
        EQL,

        /// <summary>
        /// Greater or equal to. (dr) — (sr) = 0. The contents of the source and destination registers are treated as signed numbers. Overflow is not taken care of.
        ///
        /// True if: s=0
        /// </summary>
        GEQ,

        /// <summary>
        /// Greater or equal to.
        /// (dr) — (sr) = 0. The contents of the source and destination registers are treated as signed numbers. Overflow is taken care of.
        ///
        /// True if: S V o = 0
        /// </summary>
        GRE,

        /// <summary>
        /// Magnitude greater or equal to.
        /// (dr) — (sr) >= 0.
        /// The contents of the source and destination registers are treated as unsigned magnitudes, where 000 000 is the lowest and 177 777 the highest number. Overflow is taken care of.
        ///
        /// True if: c = 1
        /// </summary>
        MGRE,

        /// <summary>
        /// Unequal to.
        /// The condition tests for equality between the source and destination registers.
        /// (dr) — (sr)  != 0.
        ///
        /// True if: z = 0
        /// </summary>
        UEQ,

        /// <summary>
        /// Less than.
        /// (dr) — (sr) &lt; 0.
        /// The contents of the source and destination registers are treated as signed numbers.
        /// Overflow is not taken care of.
        ///
        /// True if: s = 1
        /// </summary>
        LSS,

        /// <summary>
        /// Less than.
        /// (dr) — (sr) &lt; 0.
        /// The contents of the destination and source registers are treated as signed numbers.
        /// Overflow is taken care of.
        ///
        /// True if: s V o = 1
        /// </summary>
        LST,

        /// <summary>
        /// Magnitude less than.
        /// (dr) — (sr) &lt; 0.
        /// The contents of the source and destination registers are treated as unsigned magnitudes, where 000 000 is the lowest number and 177 777 is the highest number.
        /// Overflow is taken care of.
        ///
        /// True if: c = 0
        /// </summary>
        MLST
    }


    /// <summary>
    /// Bit Operations
    /// When the dr (destination register) is 0 (Invalid) the BOP logic will instead use the related STS flags
    /// </summary>
    public enum BOPStatusRegister
    {
        /// <summary>
        /// Page table mode (after defining SSPTM : O)
        /// </summary>
        SSPTM,

        /// <summary>
        /// Rounding indicator for floating point operations
        /// </summary>
        SSTG,

        /// <summary>
        /// One bit accumulator indicator
        /// </summary>
        SSK,

        /// <summary>
        /// Error indicator
        /// </summary>
        SSZ,

        /// <summary>
        /// Dynamic overflow indicator
        /// </summary>
        SSQ,

        /// <summary>
        /// Static overflow indicator
        /// </summary>
        SSO,

        /// <summary>
        /// Carry indicator
        /// </summary>
        SSC,

        /// <summary>
        /// Multi~shift link indicator
        /// </summary>
        SSM,

        // UNDOCUMENTED, HIGH BITS - maybe even Restricted access ?
        ND100 = 12,

        SEXI = 13,
        PONI = 14,
        IONI = 15
    }


    /// <summary>
    /// USed by TRA instruction
    /// </summary>
    public enum AccumulatorTransferToARegister
    {
        /// <summary>
        /// Operator's Panel Status Register
        /// </summary>
        PANS,

        /// <summary>
        /// Status
        /// </summary>
        STS,
        /// <summary>
        ///  Operator Panel Switch
        /// </summary>
        OPR,

        /// <summary>
        /// PGS - Paging Status
        /// Also known as PSR (Paging Status Register) in ND110 - In RegisterFile(10,13) "AB,PGS;COPY OF PGS FROM LAST PF/PV"
        /// </summary>
        PGS,

        /// <summary>
        /// PVL - Previous Program Level
        /// </summary>
        PVL,

        /// <summary>
        /// IIC - Internal Interrupt Control
        /// </summary>
        IIC,
        /// <summary>
        /// PID - Priority Interrupt Detect
        /// </summary>
        PID,

        /// <summary>
        /// PIE - Priority Interrupt Enable
        /// </summary>
        PIE,

        /// <summary>
        ///  CSR - Cache Status
        /// </summary>
        CSR,

        /// <summary>
        /// ACTL - Active Level
        /// Current level, decoded.4.2.3.3.1
        /// </summary>
        ACTL,

        /// <summary>
        /// ALD - Automatic Load Description
        /// (tells ND maachine what to do upon boot)
        /// </summary>
        ALD,

        /// <summary>
        /// PES - Parity Error Status
        /// </summary>
        PES,

        /// <summary>
        /// PGC - Paging Control Register. Level to read in bits 3-6 in A register.
        /// Accesses the same register as used in the "TRA PCR".
        /// </summary>
        PGC,

        /// <summary>
        /// Memory Error Address
        /// </summary>
        PEA,

        /// <summary>
        /// Not used
        /// </summary>
        NotUsed16,

        /// <summary>
        /// In ND-110 this is read-access to the Control Store
        /// Register X says address into the Control Store
        /// </summary>
        CS

    }


    /// <summary>
    /// Used by TRR instruction (and MCL/MST)
    /// </summary>
    public enum AccumulatorTransferFromARegister
    {
        /// <summary>
        /// Operator's Panel Control
        /// </summary>
        PANC,
        /// <summary>
        /// Status
        /// </summary>
        STS,
        /// <summary>
        /// Operator's Lamp Register
        /// </summary>
        LMP,

        /// <summary>
        /// Paging status register (Level in A)
        /// </summary>
        PCR,

        /// <summary>
        /// Not used
        /// </summary>
        NotUSed4,

        /// <summary>
        /// Internal Interrupt Enable
        /// </summary>
        IIE,

        /// <summary>
        /// Priority Interrupt Detect
        /// </summary>
        PID,

        /// <summary>
        /// Priority Interrupt Enable
        /// </summary>
        PIE,

        /// <summary>
        /// Cache clear (NOP in emulator)
        /// oct 010
        /// </summary>
        CCL,

        /// <summary>
        /// Lower cache inhibit register  (NOP in emulator)
        /// oct o011
        /// </summary>
        LCIL,
        /// <summary>
        /// oct 012
        /// ACTL = Active Level (ND100)
        /// UCIL - Upper cache inhibit register (ND110)
        /// (NOP in emulator)
        /// </summary>
        UCIL, // Change from ND100 to ND110 : pos 12 = UCIL (renamed),

        /// <summary>
        /// PES = Memory Error Status (ND100)
        /// CILP = Cache Inhibit page (ND110)
        /// (NOP in emulator)
        /// oct o013
        /// </summary>
        CILP,

        /// <summary>
        /// Not used 14
        /// oct 014
        /// </summary>
        NotUsed14,

        /// <summary>
        /// ECCR - Error Correction Control
        /// oct 015
        /// </summary>
        ECCR,

        /// <summary>
        /// oct 016
        /// (NOP in emulator)
        /// </summary>
        NotUsed16,

        /// <summary>
        /// CS - Control Store. New in ND110
        /// Writes to ControlStore. X register is offset into microcode RAM
        /// oct 017
        /// </summary>
        CS
    }

    public class Instruction : InstructionBase
    {

        // fields to decode the instruction
        public InstrType instrType;
        public ushort Mask;
        public ushort Signature;



        /// <summary>
        /// Is this a priveleged instruction
        /// </summary>
        public bool Priv;



        public Instruction(string opcodeName, InstructionExecute operationsLogic, string octalOpCode, InstrType type, byte cycles = 1, bool priv = false)
        {
            OpCodeName = opcodeName;
            Execute = operationsLogic;
            OpCode = (ushort)(Convert.ToInt16(octalOpCode, 8));
            instrType = type;
            Cycles = cycles;
            Priv = priv;




            switch (instrType)
            {
                case InstrType.MemoryReferenceInstruction:
                    Mask = 0b1111_1000_0000_0000; // top 5 bit are the opcode
                    break;

                case InstrType.PhysicalMemoryReferenceInstruction:
                    Mask = 0b1111_1111_1100_0111; // bit 5-3 define displacement
                    break;

                case InstrType.ConditionalJump:
                    Mask = 0b1111_1111_0000_0000; // top 8 bit are the opcode  
                    break;

                case InstrType.ByteInstruction:
                    //Mask = 0b1111_1111_1111_1111; // 16 bits are the opcode
                    Mask = 0b1111_1111_1100_0000; // top 9 bit are opcode, lower 6 are tparameter
                    break;

                case InstrType.ExtendedByteInstruction:
                    Mask = 0b1111_1111_1111_1111; // 16 bits are the opcode
                    break;

                case InstrType.ExtendedByteInstruction6:
                    Mask = 0b1111_1111_1100_0000; // top 9 bit are opcode, lower 6 are tparameter
                    break;

                case InstrType.FloatingPointConversion:
                    Mask = 0b1111_1111_0000_0000; // top 8 bit are the opcode
                    break;


                case InstrType.ShiftInstruction:
                    Mask = 0b1111_1001_1000_0000; // top 5 bit are the opcode and bit 8-7 are register, part of decoding
                    break;

                case InstrType.RegisterOperationInstruction:
                    Mask = 0b1111_1100_0000_0000; // top 6 bit are the opcode
                    break;
                case InstrType.RegisterOperationInstructionBinary:
                    Mask = 0b1111_1111_0000_0000; // top 8 bits are the opcode
                    break;
                case InstrType.RegisterOperationInstructionExt:

                    Mask = 0b1111_1111_1100_0000; // top 10 bits are the opcode

                    switch (OpCode)
                    {
                        case 0xC680: // MIX3
                            Mask = 0b1111_1111_1111_1111; // All 16 bits are the opcode
                            break;
                    }


                    break;

                case InstrType.SkipInstruction:
                    Mask = 0b1111_1000_1100_0000; // top 5 + 7-6 (must be 00) bit are the opcode
                                                  //Mask = 0b1111_1000_0000_0000; // top 5 + 7-6 (must be 00) bit are the opcode => SIII L has opodes where 6+7 is set to 11..?
                    break;

                case InstrType.ArgumentInstruction:
                    Mask = 0b1111_1111_0000_0000; // top 8 bit are the opcode
                    break;

                case InstrType.BitOperationInstruction:
                    Mask = 0b1111_1111_1000_0000; // top 9 bit are the opcode
                    break;

                case InstrType.SystemControlInstruction:
                    Mask = 0b1111_1111_0000_0000; // top 8 bit are the opcode // IOT is 0xF800
                    break;

                case InstrType.SystemControlInstruction16:
                    Mask = 0b1111_1111_1111_1111; // All 16 bits are the opcode
                    break;

                case InstrType.RegisterBlockInstruction:
                    Mask = 0b1111_1111_0000_0111; // top 8 bit + bottom 3 are the opcode
                    break;
                case InstrType.InterlevelRegisterInstruction:
                    Mask = 0b1111_1111_1000_0000; // top 9 bit
                    break;

                case InstrType.IOInstruction:
                    Mask = 0b1111_1000_0000_0000; // top 5 bit are opcode
                    break;
                case InstrType.IOInstruction16:
                    Mask = 0b1111_1111_1111_1111; // All 16 bits are the opcode
                    break;
                case InstrType.AccumulatorTransferInstruction:
                    Mask = 0b1111_1111_1111_0000; // All 12 bits are the opcode
                    break;
                case InstrType.DecimalInstructions:
                    Mask = 0b1111_1111_1111_1111; // All 16 bits are the opcode
                    break;
                case InstrType.SintranIIIControlInstructionDisplacement:
                    Mask = 0b1111_1111_1100_0111; // Bit 3-5 is the displacement
                    break;

                default:
                    Debug.Assert(false);
                    break;
            }

            Signature = (ushort)(OpCode & Mask);
        }


        // Source and Destination register used in multiple instructions
        public static readonly string[] SourceRegText = { "0", "SD", "SP", "SB", "SL", "SA", "ST", "SX" };
        public static readonly string[] DestinationRegText = { "0", "DD", "DP", "DB", "DL", "DA", "DT", "DX" };



        // Adrdressing modes for Memory Reference instructions
        public static readonly string[] AdressingModeText = { "*###", "###,B ", "I *### ", "I ###,B ", "###,X ", "###,B ,X ", ",X I *### ", ",X I ,B *###" };

        // Shift
        public static readonly string[] ShiftTypeText = { "", "ROT ", "ZIN ", "LIN " };

        // Skip
        public static readonly string[] SkipConditionText = { "EQL", "GEQ", "GRE", "MGRE", "UEQ", "LSS", "LST", "MLST" };

        // In BIt Operation Instructions (BOP) these are the names of status registers when dr = 0 (INVALID)
        public static readonly string[] BOPStatusRegText = { "SSPTM", "SSTG", "SSK", "SSZ", "SSQ", "SSO", "SSC", "SSM" };


        public static readonly string[] AccumulatorTransferToA = { "PANS", "STS", "OPR", "PGS", "PVL", "IIC", "PID", "PIE", "CSR", "ACTL", "ALD", "PES", "PGC", "PEA", "(16)", "CS" };      // TRA Change from ND100 to ND110 : pos 17 = CS/Control Store (CS regisyer is not available on ND100)
        public static readonly string[] AccumulatorTransferFromA = { "PANC", "STS", "LMP", "PCR", "(4)", "IIE", "PID", "PIE", "CCL", "LCIL", "UCIL", "CILP", "(14)", "ECCR", "(16)", "CS" }; // TRR Change from ND100 to ND110 : pos 12 = UCIL (renamed), pos 13 = CILP, ECCR pos 15, pos 17 = CS/Control Store (CS register is not available on ND100)


        public static readonly string[] regn = { "S", "D", "P", "B", "L", "A", "T", "X", "U0", "U1" };
        public static readonly string[] regn_w = { "DS", "DD", "DP", "DB", "DL", "DA", "DT", "DX" };


    }
}
