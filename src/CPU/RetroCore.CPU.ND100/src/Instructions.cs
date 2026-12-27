//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


//--
//#define OPCODE_CACHE
#define OPCODE_ARRAY
#define _FPP_

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;


/// <summary>
/// This class defines and loads all known instruction opcodes
/// </summary>
namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {
        // Cached typed references (zero overhead!)
        private CpuND100 cpu;
        private Registers regs;
        private ISystemBus bus;
        private IOPorts ports; // for IOX and IOXT

        //public Dictionary<ushort, Instruction> InstructionDictionary = new Dictionary<ushort, Instruction>();
        public Dictionary<ushort, Instruction> InstructionDictionary = new Dictionary<ushort, Instruction>();

#if OPCODE_CACHE
		public Dictionary<ushort, Instruction> OpCodeCache = new Dictionary<ushort, Instruction>();
#endif

#if OPCODE_ARRAY
        public Instruction[] OpCodeArray = new Instruction[64 * 1024];
#endif

        public Instructions(CpuContext context)
        {
            this.cpu = (CpuND100)context.Cpu;
            this.regs = (Registers)context.Registers;
            this.bus = context.SystemBus;
            this.ports = context.Cpu.IOPort;

            initializeInstructions();
#if OPCODE_ARRAY
            initializeCachedArray();
#endif
        }

#if OPCODE_ARRAY
        void initializeCachedArray()
        {
            for (int i = 0; i <= 65535; i++)
            {
                foreach (var instr in InstructionDictionary.Values)
                {
                    if ((i & instr.Mask) == instr.Signature)
                    {

                        OpCodeArray[i] = instr;
                        break;
                    }
                }
            }
        }
#endif

        internal void initializeInstructions()
        {
            bool isND110 = false;

            switch (cpu.cpuType)
            {
                case CpuND100.CpuType.ND10:
                    break;
                case CpuND100.CpuType.ND100:
                    break;
                case CpuND100.CpuType.ND100CX:
                    break;
                case CpuND100.CpuType.ND120CX: // ND-120 is instruction-set-identical to the ND-110/CX (plan §0.4);
                                               // without this case it fell through as a bare ND-100 (Gap 1) and lost
                                               // every CE/CX/ND-110 instruction (BFILL/MOVB/MOVBF/LBIT/... -> illegal,
                                               // confirmed by the INSTRUCTION verify: "Byte instructions" ERROR + L14).
                case CpuND100.CpuType.ND110CX:
                case CpuND100.CpuType.ND110:
                    isND110 = true;
                    break;
            }

            // Instruction-set capability gates (computed once from cpuType, per plan §4.1). ND-120/CX
            // carries the full ND-110/CX instruction set, so it is included everywhere ND110CX is gated.
            bool hasCX = cpu.cpuType == CpuND100.CpuType.ND100CX
                      || cpu.cpuType == CpuND100.CpuType.ND110CX
                      || cpu.cpuType == CpuND100.CpuType.ND120CX;
            bool hasND110Group = cpu.cpuType == CpuND100.CpuType.ND110CX
                              || cpu.cpuType == CpuND100.CpuType.ND120CX;



            // ND-1xx Instructions Sorted Numerically
            // https://www.ndwiki.org/wiki/ND-1xx_Instructions_Sorted_Numerically


            // ND-110 Specific instructions
            // https://www.ndwiki.org/wiki/ND-110_CPU


            // Instructions from 
            // https://github.com/tingox/nd100em/blob/master/cpu.c

            // Instructions are added to the collection in the order of biggest MASK - to avoid getting a random false hit to early in the decoding process

            // Opcodes are listed with Octal values. In the C# code its Hex, as C# doesnt support litteral Octal value

            // LOOK AT SIMH D:\Dev\Repos\Emulators\simh\PDP11  pdp11_sys.c


            // NoOperands (0 bits are not the opcode)

            #region Store Instructions
            AddToDictionary(new Instruction("STZ", STZ, "0000000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("STA", STA, "0004000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("STT", STT, "0010000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("STX", STX, "0014000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("STD", STD, "0020000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("STF", STF, "0030000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("MIN", MIN, "0040000", InstrType.MemoryReferenceInstruction));
            #endregion Store Instructions

            #region Load Instructions
            AddToDictionary(new Instruction("LDA", LDA, "0044000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("LDT", LDT, "0050000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("LDX", LDX, "0054000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("LDD", LDD, "0024000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("LDF", LDF, "0034000", InstrType.MemoryReferenceInstruction));
            #endregion Load Instructions

            #region Register Operation Instruction (ROP)
            AddToDictionary(new Instruction("RADD", RADD, "0146000", InstrType.RegisterOperationInstruction));
            //AddToDictionary(new Instruction("RSUB", RSUB, "0146600", InstrType.RegisterOperationInstruction)); // RSUB is really RADD AD1 CM1
            AddToDictionary(new Instruction("RAND", RAND, "0144400", InstrType.RegisterOperationInstructionBinary));
            AddToDictionary(new Instruction("RORA", RORA, "0145500", InstrType.RegisterOperationInstructionBinary));

            AddToDictionary(new Instruction("REXO", REXO, "0145000", InstrType.RegisterOperationInstructionBinary));
            AddToDictionary(new Instruction("SWAP", SWAP, "0144000", InstrType.RegisterOperationInstructionBinary));
            //AddToDictionary(new Instruction("COPY", COPY, "0146100", InstrType.RegisterOperationInstruction)); // COPY is really RADD CM1 CLD 
            #endregion Register Operation Instruction (ROP)

            #region Register Operation Instruction (EXT)
            AddToDictionary(new Instruction("RMPY", RMPY, "0141200", InstrType.RegisterOperationInstructionExt));
            AddToDictionary(new Instruction("RDIV", RDIV, "0141600", InstrType.RegisterOperationInstructionExt));
            AddToDictionary(new Instruction("EXR", EXR, "0140600", InstrType.RegisterOperationInstructionExt));
            AddToDictionary(new Instruction("MIX3", MIX3, "0143200", InstrType.RegisterOperationInstructionExt)); // Must be added before "LDATX" if not we will have a lookup fail
            #endregion Register Operation Instruction (EXT)


            #region Arithmetical and Logical Instructions
            AddToDictionary(new Instruction("ADD", ADD, "0060000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("SUB", SUB, "0064000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("AND", AND, "0070000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("ORA", ORA, "0074000", InstrType.MemoryReferenceInstruction));

#if _FPP_
            AddToDictionary(new Instruction("MPY", MPY, "0120000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("FAD", FAD, "0100000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("FSB", FSB, "0104000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("FMU", FMU, "0110000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("FDV", FDV, "0114000", InstrType.MemoryReferenceInstruction));
#endif

            #endregion Arithmetical and Logical Instructions


            #region Sequencing Instructions
            AddToDictionary(new Instruction("JMP", JMP, "0124000", InstrType.MemoryReferenceInstruction));
            AddToDictionary(new Instruction("JPL", JPL, "0134000", InstrType.MemoryReferenceInstruction));

            // Conditional Jump CJP
            //AddToDictionary(new Instruction("CJP", CJP, "nnnnnnn", InstrType.Relmode)); // Placeholder
            AddToDictionary(new Instruction("JAP", JAP, "0130000", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JAN", JAN, "0130400", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JAZ", JAZ, "0131000", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JAF", JAF, "0131400", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JXN", JXN, "0133400", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JXZ", JXZ, "0133000", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JPC", JPC, "0132000", InstrType.ConditionalJump));
            AddToDictionary(new Instruction("JNC", JNC, "0132400", InstrType.ConditionalJump));
            #endregion Sequencing Instructions

            #region Byte Instructions
            AddToDictionary(new Instruction("LBYT", LBYT, "0142200", InstrType.ByteInstruction));
            AddToDictionary(new Instruction("SBYT", SBYT, "0142600", InstrType.ByteInstruction));
            #endregion Byte Instructions			

            #region Undocumented instruction
            AddToDictionary(new Instruction("GECO", GECO, "0142700", InstrType.SystemControlInstruction16, priv: true));
            AddToDictionary(new Instruction("GECOX", GECOX, "0142100", InstrType.SystemControlInstruction16));
            #endregion Undocumented instruction

            #region Extended Byte Instructions
            if ((cpu.cpuType == CpuND100.CpuType.ND100CE) || hasCX)
            {
                AddToDictionary(new Instruction("BFILL", BFILL, "0140130", InstrType.ExtendedByteInstruction));
                AddToDictionary(new Instruction("MOVB", MOVB, "0140131", InstrType.ExtendedByteInstruction));
                AddToDictionary(new Instruction("MOVBF", MOVBF, "0140132", InstrType.ExtendedByteInstruction));
            }

            if (isND110)
            {
                AddToDictionary(new Instruction("VERSN", VERSN, "0140133", InstrType.SystemControlInstruction16));
            }

            #endregion Extended Byte Instructions			

            #region Floating Point Conversion Instructions
#if _FPP_
            AddToDictionary(new Instruction("NLZ", NLZ, "0151400", InstrType.FloatingPointConversion));
            AddToDictionary(new Instruction("DNZ", DNZ, "0152000", InstrType.FloatingPointConversion));
#endif
            #endregion Floating Point Conversion Instructions			


            #region Shift Instructions
            AddToDictionary(new Instruction("SHT", SHT, "0154000", InstrType.ShiftInstruction));
            AddToDictionary(new Instruction("SHD", SHD, "0154200", InstrType.ShiftInstruction));
            AddToDictionary(new Instruction("SHA", SHA, "0154400", InstrType.ShiftInstruction));
            AddToDictionary(new Instruction("SAD", SAD, "0154600", InstrType.ShiftInstruction));
            #endregion Shift Instructions

            // Skip instruction 3.2.2.4
            #region  Skip Instructions
            AddToDictionary(new Instruction("SKP", SKP, "0140000", InstrType.SkipInstruction));
            #endregion  Skip Instructions

            // Argument instruction 3.2.2.5
            #region  Argument Instructions
            AddToDictionary(new Instruction("SAA", SAA, "0170400", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("AAA", AAA, "0172400", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("SAX", SAX, "0171400", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("AAX", AAX, "0173400", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("SAT", SAT, "0171000", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("AAT", AAT, "0173000", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("SAB", SAB, "0170000", InstrType.ArgumentInstruction));
            AddToDictionary(new Instruction("AAB", AAB, "0172000", InstrType.ArgumentInstruction));

            #endregion  Argument Instructions

            // Bit Operation instruction 3.2.2.6
            #region  Bit Operation Instructions
            //AddToDictionary(new Instruction("BOP", ---, "0174000", InstrType.BitOperationInstruction));

            AddToDictionary(new Instruction("BSET ZRO", BSET_ZRO, "0174000", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSET ONE", BSET_ONE, "0174200", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSET BCM", BSET_BCM, "0174400", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSET BAC", BSET_BAC, "0174600", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSKP ZRO", BSKP_ZRO, "0175000", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSKP ONE", BSKP_ONE, "0175200", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSKP BCM", BSKP_BCM, "0175400", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSKP BAC", BSKP_BAC, "0175600", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSTC", BSTC, "0176000", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BSTA", BSTA, "0176200", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BLDC", BLDC, "0176400", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BLDA", BLDA, "0176600", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BANC", BANC, "0177000", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BAND", BAND, "0177200", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BORC", BORC, "0177400", InstrType.BitOperationInstruction));
            AddToDictionary(new Instruction("BORA", BORA, "0177600", InstrType.BitOperationInstruction));


            #endregion  Bit Operation Instructions

            // System Control instruction 3.2.3.1 + 3.3.6
            #region  System Control Instructions


            // IOT - the NORD-1/NORD-10 I/O-transfer instruction. Range 0160000-0163777 (top 5 bits = 11100).
            //
            // MUST be InstrType.IOInstruction, NOT SystemControlInstruction:
            //   * SystemControlInstruction gives an 8-bit mask (0xFF00), which only covers 0160000-0160377.
            //     Everything from 0160400 upwards then matched NO entry at all, LookupInstruction returned
            //     null, and CpuND100.Execute raised a bare ILLEGAL_INSTRUCTION. That is what made QED 4.3
            //     die with "ERROR 24 ... ILLEGAL INSTRUCTION" on its IOT 1042 (opcode 161042) when opening
            //     or writing a file.
            //   * IOInstruction gives the correct 5-bit mask (0xF800) AND makes the fetch decoder populate
            //     FetchedInstruction.IOAddress = OpCode & 0x07FF (CpuND100.Fetch.cs), which is exactly the
            //     device-register field IOT shares with IOX.
            //
            // priv:true routes it through the normal CheckPriv() gate (rings 2/3, or PONI off) just like IOX.
            // Matches nd100x: Instruction_Add_Mask(0160000, 0xF800, &ndfunc_iot) in src/cpu/cpu_instr.c.
            AddToDictionary(new Instruction("IOT", IOT, "0160000", InstrType.IOInstruction, priv: true)); // Range 0160000-0163777 (Old ND-1/ND-10 IO opcode)
            AddToDictionary(new Instruction("MON", MON, "0153000", InstrType.SystemControlInstruction)); // Range 0153000-0153377 
            AddToDictionary(new Instruction("ION", ION, "0150402", InstrType.SystemControlInstruction16));
            AddToDictionary(new Instruction("IOF", IOF, "0150401", InstrType.SystemControlInstruction16));// 
                                                                                                          //AddToDictionary(new Instruction("IDENT", IDENT, "0143600", InstrType.SystemControlInstruction)); //8?	 There is no "IDENT nnn" only the PL10-PL13
            AddToDictionary(new Instruction("IDENT PL10", IDENT_PL10, "0143604", InstrType.SystemControlInstruction16, priv: true)); // 16
            AddToDictionary(new Instruction("IDENT PL11", IDENT_PL11, "0143611", InstrType.SystemControlInstruction16, priv: true)); // 16
            AddToDictionary(new Instruction("IDENT PL12", IDENT_PL12, "0143622", InstrType.SystemControlInstruction16, priv: true));// 16
            AddToDictionary(new Instruction("IDENT PL13", IDENT_PL13, "0143643", InstrType.SystemControlInstruction16, priv: true));
            AddToDictionary(new Instruction("PON", PON, "0150410", InstrType.SystemControlInstruction16)); // 16
            AddToDictionary(new Instruction("POF", POF, "0150404", InstrType.SystemControlInstruction16, priv: true)); // 16
            AddToDictionary(new Instruction("PION", PION, "0150412", InstrType.SystemControlInstruction16)); // 16
            AddToDictionary(new Instruction("PIOF", PIOF, "0150405", InstrType.SystemControlInstruction16, priv: true));// 16
            AddToDictionary(new Instruction("SEX", SEX, "0150406", InstrType.SystemControlInstruction16, priv: true));// 16
            AddToDictionary(new Instruction("REX", REX, "0150407", InstrType.SystemControlInstruction16, priv: true));// 16
            AddToDictionary(new Instruction("OPCOM", OPCOM, "0150400", InstrType.SystemControlInstruction16, priv: true));// 16
            AddToDictionary(new Instruction("WAIT", WAIT, "0151000", InstrType.SystemControlInstruction, priv: true)); // Range 0151000-151377

            AddToDictionary(new Instruction("LWCS", LWCS, "143500", InstrType.SystemControlInstruction16, priv: true)); // Load Writeable Control Store 3.3.8

            #endregion  System Control Instructions

            // Privileged instruction 3.3
            #region Privileged Instructions


            #region  Register Block Instructions
            AddToDictionary(new Instruction("SRB", SRB, "0152402", InstrType.RegisterBlockInstruction, priv: true));
            AddToDictionary(new Instruction("LRB", LRB, "0152600", InstrType.RegisterBlockInstruction, priv: true));
            #endregion  Register Block Instructions


            #region Inter-level Register Instructions
            AddToDictionary(new Instruction("IRR", IRR, "0153600", InstrType.InterlevelRegisterInstruction, priv: true));
            AddToDictionary(new Instruction("IRW", IRW, "0153400", InstrType.InterlevelRegisterInstruction, priv: true));
            #endregion Inter-level Register Instructions
            // 
            #region Accumulator TransferInstructions
            AddToDictionary(new Instruction("TRA", TRA, "0150000", InstrType.AccumulatorTransferInstruction, priv: true));
            AddToDictionary(new Instruction("TRR", TRR, "0150100", InstrType.AccumulatorTransferInstruction, priv: true));
            AddToDictionary(new Instruction("MCL", MCL, "0150200", InstrType.AccumulatorTransferInstruction, priv: true));
            AddToDictionary(new Instruction("MST", MST, "0150300", InstrType.AccumulatorTransferInstruction, priv: true));
            #endregion Accumulator TransferInstructions			

            #region IOInstructions // Input/Output Control Instructions 3.3.5

            //AddToDictionary(new Instruction("IOT SKA", IOX, "0161000", InstrType.IOInstruction, priv: true)); // ND1 pre IOX instruction
            //AddToDictionary(new Instruction("IOT PIN", IOX, "0162000", InstrType.IOInstruction, priv: true)); // ND1 pre IOX instruction - Nord-1 instruksjon som tolkes som MON av ND-10x. Noen gamle programmer bruker IOT, bl.a. QED 

            AddToDictionary(new Instruction("IOX", IOX, "0164000", InstrType.IOInstruction, priv: true));
            AddToDictionary(new Instruction("IOXT", IOXT, "0150415", InstrType.IOInstruction16, priv: true));
            #endregion IOInstructions

            #region Physcial Memory access - Examine and Deposit Instructions 3.3.7
            AddToDictionary(new Instruction("EXAM", EXAM, "0150416", InstrType.SystemControlInstruction16, priv: true));
            AddToDictionary(new Instruction("DEPO", DEPO, "0150417", InstrType.SystemControlInstruction16, priv: true));
            #endregion Physcial Memory access



            // Customer Specified Instructions 3.3.9 (mention, no implementation)
            // AddToDictionary(new Instruction("CUST 1",CUST1, "1402XX", InstrType.IOInstruction, priv: true));
            //   ...
            // AddToDictionary(new Instruction("CUST 13",CUST13, "1425XX", InstrType.IOInstruction, priv: true));
            //
            // If these instructions are not implemented, they will cause an internal hardware status interrupt to level 14(illegai instruction).


            // Physical Memory Read/Write Instructions 3.3.10
            #region Physical Memory Read/Write Instructions			
            AddToDictionary(new Instruction("LDATX", LDATX, "0143300", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            AddToDictionary(new Instruction("LDXTX", LDXTX, "0143301", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            AddToDictionary(new Instruction("LDDTX", LDDTX, "0143302", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            AddToDictionary(new Instruction("LDBTX", LDBTX, "0143303", InstrType.PhysicalMemoryReferenceInstruction, priv: true));  // In computers with microprogram versions 015xx A-J (48-bit) or 026xx A-F (32-bit), the LDBTX-instruction must be followed by a word containing 177777.
            AddToDictionary(new Instruction("STATX", STATX, "0143304", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            AddToDictionary(new Instruction("STZTX", STZTX, "0143305", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            AddToDictionary(new Instruction("STDTX", STDTX, "0143306", InstrType.PhysicalMemoryReferenceInstruction, priv: true));
            #endregion Physical Memory Read/Write Instructions

            #endregion Privileged Instructions


            #region Decimal Instructions in the CE (Commercial Extended) option. Also included in the CX version.

            if ((cpu.cpuType == CpuND100.CpuType.ND100CE) || hasCX)
            {
                AddToDictionary(new Instruction("ADDD", ADDD, "140120", InstrType.DecimalInstructions));
                AddToDictionary(new Instruction("SUBD", SUBD, "140121", InstrType.DecimalInstructions));
                AddToDictionary(new Instruction("COMD", COMD, "140122", InstrType.DecimalInstructions));
                AddToDictionary(new Instruction("PACK", PACK, "140124", InstrType.DecimalInstructions));
                AddToDictionary(new Instruction("UPACK", UPACK, "140125", InstrType.DecimalInstructions));
                AddToDictionary(new Instruction("SHDE", SHDE, "140126", InstrType.DecimalInstructions));
            }
            #endregion Decimal Instructions



            #region Stack Handling Instructions - Stack Handling Instructions in the CE (Commercial Extended) option. Also included in the CX version.
            if ((cpu.cpuType == CpuND100.CpuType.ND100CE) || hasCX)
            {
                AddToDictionary(new Instruction("INIT", INIT, "0140134", InstrType.SystemControlInstruction16));
                AddToDictionary(new Instruction("ENTR", ENTR, "0140135", InstrType.SystemControlInstruction16));
                AddToDictionary(new Instruction("LEAVE", LEAVE, "0140136", InstrType.SystemControlInstruction16));
                AddToDictionary(new Instruction("ELEAV", ELEAV, "0140137", InstrType.SystemControlInstruction16));
            }
            #endregion Stack Handling Instructions - CE option

            #region Specific CX instructions. They are added in addition to the CE instructions
            // INSTRUCTIONS TO SPEED UP SINTRAN III SEGMENT HANDLING *  THE INSTRUCTION GROUP 'S3SEG‘ OPCODE 1403XX

            // PDF Page 101 (page number 99) in "MICROPROGRAMLISTNING FOR ND-110_32 BIT VERSION K-Gandalf-OCR.pdf"
            // PDF Page 133+ in "ND-06029-1-EN ND-110 Instruction Set.PDF"
            // CX instructions ref https://www.ndwiki.org/wiki/ND-1xx_Instructions

            /*			  
			    MOVEW			1431xx Move block of words (xx is in the range 00 through 08)
				TSET			140123 Test and set
				RDUS			140127 Read don’t use cache
				SETPT			140300 Set page tables
				CLEPT			140301 Clear page tables
				CLNREENT		140302 Clear non reentrant
				CHREENTPAGES	140303 Change not reentrant pages
				CLEPU			140304 Clear page tables, collect PGU information
			*/


            // SINTRAN-III Segment Change Instructions
            if (hasCX)
            {
                AddToDictionary(new Instruction("MOVEW", MOVEW, "0143100", InstrType.ExtendedByteInstruction6));  // 1431xx   TODO: Add priv check. xx=2,5,6,7 and 8 are privileged as they access Physical Memory: Todo: Only type=0 to 8 is a valid instruction
                AddToDictionary(new Instruction("TSET", TSET, "0140123", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("RDUS", RDUS, "0140127", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("SETPT", SETPT, "0140300", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CLEPT", CLEPT, "0140301", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CLNREENT", CLNREENT, "0140302", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CHREENTPAGES ", CHREENT_PAGES, "0140303", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CLEPU", CLEPU, "0140304", InstrType.SystemControlInstruction16, priv: true));

            }

            if (hasND110Group)
            {


                AddToDictionary(new Instruction("WGLOB", WGLOB, "0140500", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("RGLOB", RGLOB, "0140501", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("INSPL", INSPL, "0140502", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("REMPL", REMPL, "0140503", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CNREK", CNREK, "0140504", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("CLPT", CLPT, "0140505", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("ENPT", ENPT, "0140506", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("REPT", REPT, "0140507", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("LBIT", LBIT, "0140510", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("LBITP", LBITP, "0140511", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("SBIT", SBIT, "0140512", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("SBITP", SBITP, "0140513", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("LBYTP", LBYTP, "0140514", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("SBYTP", SBYTP, "0140515", InstrType.SystemControlInstruction16, priv: true));
                AddToDictionary(new Instruction("TSETP", TSETP, "0140516", InstrType.SystemControlInstruction16, priv: true)); // Test and set
                AddToDictionary(new Instruction("RDUSP", RDUSP, "0140517", InstrType.SystemControlInstruction16, priv: true)); // Read don't use cache																															   
                AddToDictionary(new Instruction("LASB", LASB, "0140700", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("SASB", SASB, "0140701", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("LACB", LACB, "0140702", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("SACB", SACB, "0140703", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("LXSB", LXSB, "0140704", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("LXCB", LXCB, "0140705", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("SZSB", SZSB, "0140706", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
                AddToDictionary(new Instruction("SZCB", SZCB, "0140707", InstrType.SintranIIIControlInstructionDisplacement, priv: true)); // 3 bit displacement in bit 3-5
            }

            #endregion Specific CX instructions - added in addition to the CE instructions
        }




        // Decode an opcode
        public Instruction FindInstruction(ushort opcode)
        {


#if OPCODE_ARRAY

            return OpCodeArray[opcode];
#endif


#if OPCODE_CACHE
if (OpCodeCache.ContainsKey(opcode))
{
	return OpCodeCache.GetValueOrDefault(opcode);
}
#endif

            foreach (var instr in InstructionDictionary.Values)
            {
                if ((opcode & instr.Mask) == instr.Signature)
                {
#if OPCODE_CACHE
		// Store this new opcode to the cache
		OpCodeCache.Add(opcode, instr);
#endif
                    return instr;
                }
            }
            return null;
        }

        ///// <summary>
        ///// If possible, return 
        ///// </summary>
        ///// <param name="opcode"></param>
        ///// <returns></returns>
        //public Instruction LookupInstruction(ushort opcode)
        //{
        //	Instruction instr = null;
        //	if (InstructionDictionary.TryGetValue(opcode, out instr))
        //	{
        //		return instr;
        //	}
        //	return null;
        //}

        /// <summary>
        /// Add instruction to Dictionary  
        /// </summary>
        /// <param name="instr"></param>
        void AddToDictionary(Instruction instr)
        {
            try
            {
                InstructionDictionary.Add((ushort)instr.OpCode, instr);
            }
            catch (Exception ex)
            {

                throw;
            }
        }


        public List<string> DumpOpCodes()
        {
            int totopcodes = 0;
            List<string> list = new List<string>();

            foreach (var instr in InstructionDictionary.Values)
            {

                string decoded = $"OpCode: {instr.OpCodeName.PadRight(5, ' ')} Mask: 0x{instr.Mask:X4}   Signature: 0x{instr.Signature:X4} Cycles:{instr.Cycles}";

                list.Add(decoded);
                totopcodes++;
            }
            list.Add($"Total number of implemented opcodes {totopcodes}");

            return list;
        }




    }
}
