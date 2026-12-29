//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND100.CpuND100;
using static RetroCore.Common.Numeric;

namespace RetroCore.CPU.ND100
{

    /// <summary>
    /// Status register Indicators
    /// These 8 indicators are fully program controlled either by means of the BOP instructions or by the TRA or TRR instructions where all indicators may be transferred to and from the A register.
    /// </summary>
    public class StatusRegister
    {
        /// <summary>
        /// C - Carry Indicator
        /// </summary>
        [Register("C", Group = "Flags", DisplayOrder = 0, Description = "Carry indicator - Set when arithmetic generates carry")]
        public bool C { get; set; }

        /// <summary>
        /// Q - Dynamic overflow indicator.
        /// </summary>
        [Register("Q", Group = "Flags", DisplayOrder = 1, Description = "Dynamic overflow indicator - Cleared after tested")]
        public bool Q { get; set; }

        /// <summary>
        /// O - Static overflow indicator. This indicator remains set after an overflow condition until it is reset by program.
        /// </summary>
        [Register("O", Group = "Flags", DisplayOrder = 2, Description = "Static overflow indicator - Remains set until cleared")]
        public bool O { get; set; }

        /// <summary>
        /// Z - Error indicator. This indicator is static and remains set until it is reset by program.
        /// The Z indicator may be internally connected to an interrupt level such that an error message routine may be triggered.
        /// </summary>
        [Register("Z", Group = "Flags", DisplayOrder = 3, Description = "Error indicator - Static error flag")]
        public bool Z { get; set; }

        /// <summary>
        /// K - One bit accumulator. This indicator is used by the BOP bit operations, instructions operating on one-bit data.
        /// </summary>
        [Register("K", Group = "Flags", DisplayOrder = 4, Description = "One bit accumulator - Used for bit operations")]
        public bool K { get; set; }

        /// <summary>
        /// TG - Rounding indicator for floating point operations.
        /// </summary>
        [Register("TG", Group = "Flags", DisplayOrder = 5, Description = "Rounding indicator - For floating point operations")]
        public bool TG { get; set; }

        /// <summary>
        /// M - Multi-shift link indicator. This indicator is used as temporary storage for discarded bits in shift instructions in order to ease the shifting of multiple precision words.
        /// </summary>
        [Register("M", Group = "Flags", DisplayOrder = 6, Description = "Multi-shift link - Temporary storage for shift operations")]
        public bool M { get; set; }

        /// <summary>
        /// PTM - Page table modus. Enables use of the alternate page table.
        /// If PTM==1 then most mappings goes through the AlternativePageTable
        /// </summary>
        [Register("PTM", Group = "Flags", DisplayOrder = 7, Description = "Page table mode - Enables alternate page table")]
        public bool PTM { get; set; }


        /// <summary>
        /// Return the general registers as a 8 byte value
        /// </summary>
        /// <returns></returns>		
        public byte ReadBits()
        {
            byte bits = 0;
            if (PTM) bits |= 0x01; // Bit 0
            if (TG) bits |= 0x02; // Bit 1
            if (K) bits |= 0x04; // Bit 2
            if (Z) bits |= 0x08; // Bit 3
            if (Q) bits |= 0x10; // Bit 4
            if (O) bits |= 0x20; // Bit 5
            if (C) bits |= 0x40; // Bit 6
            if (M) bits |= 0x80; // Bit 7

            return bits;

        }

        /// <summary>
        /// Update the STS register from an 8 byte value
        /// </summary>
        /// <param name="b"></param>
        /// <returns></returns>
        public void WriteBits(byte bits)
        {

            PTM = (bits & 0x01) != 0;
            TG = (bits & 0x02) != 0;
            K = (bits & 0x04) != 0;
            Z = (bits & 0x08) != 0;
            Q = (bits & 0x10) != 0;
            O = (bits & 0x20) != 0;
            C = (bits & 0x40) != 0;
            M = (bits & 0x80) != 0;
        }


        internal string ReadString()
        {
            string bits = "";
            if (PTM) bits += "P"; else bits += "p";

            if (TG) bits += "T"; else bits += "t";
            if (K) bits += "K"; else bits += "k";
            if (Z) bits += "Z"; else bits += "z";
            if (Q) bits += "Q"; else bits += "q";
            if (O) bits += "O"; else bits += "o";
            if (C) bits += "C"; else bits += "c";
            if (M) bits += "M"; else bits += "m";

            return bits;

        }

        internal void WriteString(string flagsString)
        {
            PTM = TG = K = Z = Q = O = C = M = false;
            foreach (char c in flagsString)
            {
                switch (c)
                {
                    case 'P': PTM = true; break;
                    case 'T': TG = true; break;
                    case 'K': K = true; break;
                    case 'Z': Z = true; break;
                    case 'Q': Q = true; break;
                    case 'O': O = true; break;
                    case 'C': C = true; break;
                    case 'M': M = true; break;
                }
            }
        }


        public void Clear()
        {
            C = false;
            Q = false;
            O = false;
            Z = false;
            K = false;
            TG = false;
            M = false;
            PTM = false;
        }

    }

    /// <summary>
    /// The 8 general registers
    /// There is 16 sets of these, one for each Program Level
    /// 
    /// Two instructions, ROP and SKP, may specify a register whose content is always zero.
    /// </summary>
    public class GeneralRegisters
    {

        /// <summary>
        /// This register holds the 8 status indicators 
        /// </summary>
        public StatusRegister STS { get; internal set; }

        /// <summary>
        /// This is the main register for arithmetic and logical operations directly with operands in memory. This register is also used for input/output communication.
        /// </summary>
        public ushort A { get; set; }

        /// <summary>
        /// This register is an extension of the A register in double precision or floating point operations. It may be connected to the A register during double length shifts.
        /// </summary>
        public ushort D { get; set; }

        /// <summary>
        /// Temporary register. In floating point instructions it is used to hold the exponent part. It is also used with the IOXT instruction to hold the device address.
        /// </summary>
        public ushort T { get; set; }

        /// <summary>
        /// Link register. The return address after a subroutine jump is contained in this register.
        /// </summary>
        public ushort L { get; set; }

        /// <summary>
        /// Index register. In connection with indirect addressing it causes post-indexing.
        /// </summary>
        public ushort X { get; set; }

        /// <summary>
        /// Base register or second index register. In connection with indirect addressing, it causes pre-indexing.
        /// </summary>
        public ushort B { get; set; }

        /// <summary>
        /// Program counter, address of current instruction. This register is controlled automatically in the normal sequencing or branching mode.
        /// But it is also fully program controlled and its contents may be transferred to or from other registers.
        /// </summary>
        public ushort P { get; set; }


        /// <summary>
        /// Clear the general registers
        /// </summary>
        public void Clear()
        {
            STS.Clear();
            A = D = T = L = X = B = P = 0;
        }


        /// <summary>
        /// Constructor. Allocate and clear
        /// </summary>
        public GeneralRegisters()
        {
            STS = new StatusRegister();
            Clear();
        }

    }

    /// <summary>
    /// ND100 CPU Registers with group-based organization for display
    /// Groups are ordered by GroupOrder (1=Control, 2=Main, 3=Index, 4=Flags)
    /// Registers within each group are ordered by DisplayOrder starting from 0
    /// </summary>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Flags", "== Status Flags ==", 2)]
    [RegisterGroup("Main", "== Main Registers ==", 3)]
    [RegisterGroup("Index", "== Index Registers ==", 4)]
    [RegisterGroup("Control", "== Control Registers ==", 5)]
    public partial class Registers : RegistersBase
    {


        public FetchedInstruction fetched { get { return this.fetchedInstructionRef as FetchedInstruction; } }

        /// <summary>
        /// What CPU type is this ? ND10 ? ND100 ? ND110 ?
        /// </summary>
        public readonly CpuType cpuType = CpuType.ND100;
        public readonly MMSType mmsType = MMSType.MMS1;
        public readonly FPPType fppType = FPPType.FPP32;
        public enum STATE
        {
            /// <summary>
            /// OpComMode flag to tell if we are in OPCOM mode or not
            /// Set by instruction OPCOM (or console interaction)
            /// 
            /// Reset by console terminal when receiving ESC keypress in MOPC module
            /// 
            /// </summary>
            OPCOM,

            /// <summary>
            /// Normal run mode
            /// </summary>
            RUN,


            /// <summary>
            /// Stopped by OPCOM/TERMINAL PANEL
            /// </summary>
            STOP,

            /// <summary>
            /// CPU Halted, back to command line in debugger
            /// </summary>
            HALT
        }

        /// <summary>
        /// Current CPU runstate
        /// </summary>
        public STATE runState { get; set; } = STATE.HALT;


        // There are 16 register sets in NORD-10/S, one for each of 16 program levels.
        // Each of the register sets consists of 8 general programmable registers.
        // There is a total of 128 general registers, referred to as the register block.

        // Array holding the 16 general registers sets
        public GeneralRegisters[] generalRegisters;

        #region Helper functions for transfering data inn and out of registers
        internal ushort ReadInternalRegister(ROPRegister register, byte level)
        {
            switch (register)
            {
                case ROPRegister.Invalid:
                    return 0;
                case ROPRegister.D:
                    return (ushort)generalRegisters[level].D;
                case ROPRegister.P:
                    return (ushort)generalRegisters[level].P;
                case ROPRegister.B:
                    return (ushort)generalRegisters[level].B;
                case ROPRegister.L:
                    return (ushort)generalRegisters[level].L;
                case ROPRegister.A:
                    return (ushort)generalRegisters[level].A;
                case ROPRegister.T:
                    return (ushort)generalRegisters[level].T;
                case ROPRegister.X:
                    return (ushort)generalRegisters[level].X;
                default:
                    Debug.Assert(false); // usage of high bits not documented
                    break;
            }

            return 0;
        }

        internal void WriteInternalRegister(ROPRegister register, byte level, ushort value)
        {
            switch (register)
            {
                case ROPRegister.D:
                    generalRegisters[level].D = value;
                    break;

                case ROPRegister.P:
                    generalRegisters[level].P = value;
                    break;

                case ROPRegister.B:
                    generalRegisters[level].B = value;
                    break;

                case ROPRegister.L:
                    generalRegisters[level].L = value;
                    break;

                case ROPRegister.A:
                    generalRegisters[level].A = value;
                    break;

                case ROPRegister.T:
                    generalRegisters[level].T = value;
                    break;

                case ROPRegister.X:
                    generalRegisters[level].X = value;
                    break;
                default:
                    Debug.Assert(false); // usage of high bits not ducymented
                    break;
            }
        }

        public void doTRR(AccumulatorTransferFromARegister r, ushort val)
        {

            //Debug.WriteLine($"TRR {r} {Numeric.Num2Str(val)}");

            switch (r)
            {
                case AccumulatorTransferFromARegister.PANC:
                    PANC = val;

                    break;
                case AccumulatorTransferFromARegister.STS:
                    currentRegisters.STS.WriteBits((byte)(val & 0xFF));
                    break;

                case AccumulatorTransferFromARegister.LMP:
                    LMP = val;

                    break;
                case AccumulatorTransferFromARegister.PCR:
                    int level = (val >> 3) & 0x0F;


                    if ((mmsType == MMSType.MMS1) && ((val & (1 << 2)) != 0))
                    {
                        val = (ushort)(val & ~(1 << 2)); // Clear bit 2 thats used by MMS2
                    }

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        if (PCR[level] != (ushort)(val))
                        {
                            // Detailed
                            string detail = "";
                            int ring = val & 0b11;
                            int pt = 0;
                            int apt = 0;

                            detail += $"[Ring {ring}] ";

                            if (((val & (1 << 2)) != 0) && (mmsType == MMSType.MMS2))
                            {
                                // 16 pt mode
                                detail += "[16pt ]";
                                apt = (val >> 7) & 0b1111;
                                pt = (val >> 11) & 0b1111;

                            }
                            else
                            {
                                // 4 pt mode
                                detail += "[4pt ]";
                                apt = (val >> 7) & 0b11;
                                pt = (val >> 9) & 0b11;
                            }

                            detail += $"[PT {pt}] [APT {apt}]";

                            Logger.Log($"Setting PCR on Level {level} = 0x{val:X2} {detail}", Logger.LogLevel.CPU);
                            // hex
                            //Logger.Log($"Setting PCR on Level {level} = 0x{val:X2}", Logger.LogLevel.CPU);
                        }
                    }

                    // A bits 3-6 are the LEVEL SELECTOR (which PCR this TRR targets), NOT PCR
                    // content, so mask them out before storing. Otherwise a TRA PCR read-back
                    // returns value | (level<<3), which TPE PAGING-C02 test 2 (PAGING CONTROL
                    // REGISTERS on all levels) flags as "Failing data bits" under MMS1. Real PCR
                    // content: ring (0-1), MMS2 enable (2), PT/APT (7-14). Mirrors the nd100x fix
                    // (cpu_instr.c, TRR PCR case 03).
                    PCR[level] = (ushort)(val & ~(0x0F << 3));
                    break;
                case AccumulatorTransferFromARegister.IIE:
                    TRR_IIE(val);

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Setting IIE=0x{IIE:X4}  P={Numeric.Num2Str(currentRegisters.P)} A={val:X4} IID={IID:X4} PID={PID:X4} Z={currentRegisters.STS.Z}", Logger.LogLevel.CPU);

                    break;
                case AccumulatorTransferFromARegister.PID:

                    TRR_PID(val);

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Setting PID=0x{PID:X4} P={Numeric.Num2Str(currentRegisters.P)} A={val:X4} IID={IID:X4} IIE={IIE:X4} Z={currentRegisters.STS.Z}", Logger.LogLevel.CPU);

                    break;
                case AccumulatorTransferFromARegister.PIE:
                    TRR_PIE(val);

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Setting PIE=0x{PIE:X4}  P={Numeric.Num2Str(currentRegisters.P)} A={val:X4} IID={IID:X4} IIE={IIE:X4} Z={currentRegisters.STS.Z}", Logger.LogLevel.CPU);
                    break;

                case AccumulatorTransferFromARegister.CCL:
                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Setting CCL= 0x{val:X4}", Logger.LogLevel.CPU);

                    CacheClear();
                    // NOP in Emulator
                    break;
                case AccumulatorTransferFromARegister.LCIL:
                    LCIL = val;
                    break;
                case AccumulatorTransferFromARegister.UCIL:
                    UCIL = val;
                    break;
                case AccumulatorTransferFromARegister.CILP:
                    // Cache Inhibit Page - ND110 only
                    // NOP 
                    break;
                case AccumulatorTransferFromARegister.ECCR:
                    SetECCR(val);
                    break;

                case AccumulatorTransferFromARegister.CS:
                    // ND110 specific
                    WriteControlStore(currentRegisters.X, val);

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Setting CS= 0x{val:X4} X={Numeric.Num2Str(currentRegisters.X)}, #write={csWrites}", Logger.LogLevel.CPU);

                    // ND 110!
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Return the value of the internal register
        /// </summary>
        /// <param name="r"></param>
        /// <returns></returns>
        internal int doTRA(AccumulatorTransferToARegister r)
        {
            int retval = 0;
            switch (r)
            {
                case AccumulatorTransferToARegister.PANS:
                    retval = PANS;
                    break;
                case AccumulatorTransferToARegister.STS:
                    retval = ReadHiBits() | currentRegisters.STS.ReadBits();

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Fetching STS={retval}, P={Numeric.Num2Str(currentRegisters.P)} PIL={PIL} PVL={PVL} PIE=0x{PIE:X4}", Logger.LogLevel.CPU);
                    break;
                case AccumulatorTransferToARegister.OPR:
                    retval = OPR;
                    // ND CPU: RegisterFile level 14 register 9; "OPR - SCRATCH WORD HOLDING THE 'OPR' REGISTER VALUE"
                    break;

                case AccumulatorTransferToARegister.PGS: // Also known as PCR, both "TRA PGS" and "TRA PCR" hits this code.
                    retval = PGS;  // Reads special memory management register PGS that is set after a memory violation.
                                   // In the ND CPU this is stored in RegisterFile, level 10 register 13 (decimal), named "PGS - COPY OF PGS FROM LAST PF/PV"

                    // DELIBERATELY NOT APPLIED: RASK microcode APGS1 (ND-110-RASK.LISTING.TXT 2244-2260,
                    // and identically ND-120 DELILAH-L 001001) XORs 01400 into the TRA PGS result when
                    // PCR bit 2 (16-page-table mode) is set - commented "16 PT MODUS / INVERT 2 BITS".
                    // 01400 inverts PGS bits 8-9, i.e. the TOP TWO bits of the MMS-2 4-bit PT field (the
                    // two bits MMS-1 did not have). That XOR compensates for the polarity of the real
                    // hardware's two EXTRA page-table select lines, which the PGS latch samples directly.
                    // RetroCore does not model those lines: UpdatePGS (CpuND100.MMS.cs) SYNTHESISES PGS
                    // from the logical page-table number, which is already the post-XOR value software
                    // expects, so applying the XOR here would invert it a second time.
                    // MEASURED (2026-07-20, ledger B26): applying it makes the ND110CX SINTRAN III SMD
                    // boot FAIL (no banner in 600 s) where the unmodified code reaches
                    // "SINTRAN III RUNNING -" in 23 s. nd100x behaves the same way (cpu_instr.c:2913
                    // returns gPGS raw) and needs no change either.

                    //Unlock the register
                    PGS_Locked = false;
                    PGS = 0; // Clear the register or not ? Tested with clearing in TPA-MON and PAGING:TEST successfull
                    break;
                case AccumulatorTransferToARegister.PVL:
                    // Se ND-06.015.02 100 - Functional Description- 2.9.2.5.4
                    // Create a OPCODE  in A => IRR 'PVL' DP
                    retval = (PVL & 0x0F) << 3 | 0b110101111_0000_010; // IRR_nnnn_DP
                    break;
                case AccumulatorTransferToARegister.IIC:

                    retval = TRA_IIC();

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //	Logger.Log($"Fetching IIC = 0x{retval:X2} IID={IID:X4} IIE={IIE:X4} Z={currentRegisters.STS.Z}", Logger.LogLevel.CPU);



                    break;
                case AccumulatorTransferToARegister.PID:
                    retval = TRA_PID();

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Fetching PID={retval}, P={Numeric.Num2Str(currentRegisters.P)} PIL={PIL} PVL={PVL} PIE=0x{PIE:X4}", Logger.LogLevel.CPU);
                    break;
                case AccumulatorTransferToARegister.PIE:
                    retval = TRA_PIE();

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"Fetching PIE={retval}, P={Numeric.Num2Str(currentRegisters.P)} PIL={PIL} PVL={PVL} PIE=0x{PIE:X4}", Logger.LogLevel.CPU);
                    break;
                case AccumulatorTransferToARegister.CSR:
                    retval = (1 << 2) | (1 << 3); // Always report bit 2 and 3 as 1. Bit 2="MAN DIS" (Cache disabled manually as Emulator doesnt need caching. Bit 3=Cache Clear Finished
                    break;
                case AccumulatorTransferToARegister.ACTL: //or PIM as its called in the micro-code listing, returns register IDBS.BMG
                                                          //retval = ACTL;

                    retval = (ushort)(1 << PIL);

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Fetching ACTL={retval}, P={Numeric.Num2Str(currentRegisters.P)} PIL={PIL} PVL={PVL} PIE=0x{PIE:X4}", Logger.LogLevel.CPU);

                    break;
                case AccumulatorTransferToARegister.ALD:
                    retval = ALD;
                    break;
                case AccumulatorTransferToARegister.PES:
                    retval = PES;
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Reading PES={retval:X2}", Logger.LogLevel.CPU);
                    break;
                case AccumulatorTransferToARegister.PGC: //PCR
                    int level = (currentRegisters.A >> 3) & 0x0F;

                    retval = PCR[level]; //Can be type 0 (four page table mode) or 1 (16 page table mode)


                    if ((mmsType == MMSType.MMS1) && ((retval & (1 << 2)) != 0))
                    {
                        retval = (ushort)(retval & ~(1 << 2)); // Clear bit 2 thats used by MMS2
                    }

                    // Always clear bit 15, as thats the way of the ND110 microcode
                    retval = retval & ~(1 << 15);

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Fetching PCR on Level {level}, PCR = 0x{retval:X2}", Logger.LogLevel.CPU);

                    break;
                case AccumulatorTransferToARegister.PEA:
                    retval = PEA;

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Reading PEA={retval:X4}", Logger.LogLevel.CPU);

                    // Reading the PEA register unlucks both PEA and PES
                    UnlockPEA();
                    UnlockPES();
                    break;

                case AccumulatorTransferToARegister.CS:
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"Reading CS X={Numeric.Num2Str(currentRegisters.X)}", Logger.LogLevel.CPU);

                    retval = ReadControlStore(currentRegisters.X);
                    break;
            }

            //Debug.WriteLine($"TRA {r} <= {Numeric.Num2Str(retval)}");
            return retval;
        }

        ushort[] controlStore = new ushort[64 * 1024];
        int csReads = 0;
        int csWrites = 0;

        private void WriteControlStore(int x, ushort val)
        {
            controlStore[x] = val;

            //Debug.WriteLine($"CS: X:{x:X4} V:{val:X4}");

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"CS: X:{x:X4} V:{val:X4}", Logger.LogLevel.CPU);

            csWrites++;


            AppendControlStoreToTxtFile(@"f:\nd100cs.txt", x, val);
            //SaveControlStoreToFile("f:\nd110cs.bin");
        }


        public bool AppendControlStoreToTxtFile(string fileName, int address, ushort cs)
        {
            try
            {
                using (var fileStream = new FileStream(fileName, FileMode.Append, FileAccess.Write))
                using (var streamWriter = new StreamWriter(fileStream))
                {
                    streamWriter.Write("A:");
                    streamWriter.Write(address.ToString("X4")); // Write address in hexadecimal format

                    streamWriter.Write("CS:");
                    streamWriter.Write(cs.ToString("X4"));

                    streamWriter.WriteLine(); // Write newline character after each record
                }
                Logger.Log($"Saved Control Store to file {fileName}", Logger.LogLevel.CPU);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"Error saving Control Store to file {fileName}: {ex.Message}", Logger.LogLevel.CPU);
                return false;
            }
        }


        public bool SaveControlStoreToFile(string fileName)
        {
            try
            {
                using (var fileStream = new FileStream(fileName, FileMode.Create))
                {
                    for (ushort i = 0; i < controlStore.Length; i++)
                    {

                        // First 2 bytes is the 16 bits address
                        fileStream.WriteByte((byte)(i & 0xFF));
                        fileStream.WriteByte((byte)((i >> 8) & 0xFF));

                        ulong uC = controlStore[i];


                        // Write microcode
                        for (int j = 0; j < 8; i++)
                        {

                            byte byteval = (byte)(uC & 0xFF);
                            uC = uC >> 8;

                            fileStream.WriteByte(byteval);
                        }
                    }
                }
                Logger.Log($"Saved Control Store to file {fileName}", Logger.LogLevel.CPU);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"Error saving Control Store to file {fileName}: {ex.Message}", Logger.LogLevel.CPU);
                return false;
            }
        }

        private ushort ReadControlStore(int x)
        {


            ushort retval = 0;
            switch (x)
            {

                case 0x0f: // RNGDW trap ? from microcode 3, low byte ?
                    retval = 0x31;
                    break;

                case 64: // Reading oct 100 => MICVER <= Micro program version
                    if (controlStore[x] == 0)
                    {
                        // MICVER is the control-store (writable microcode) version word that SINTRAN's
                        // LOCOSTORE reads via TRA CS with X=octal 100 (PH-P2-RESTART.NPL:035463-035465,
                        // "*150017" = TRA CS). Before SINTRAN itself loads any microcode this control-store
                        // location is empty in the emulator (controlStore[64]==0), so we synthesise the
                        // version the running microcode WOULD report.
                        //
                        // Low bits = revision letter. octal 023 (=0x13) has always been reported here and
                        // satisfies LOCOSTORE's "IF A<<13 THEN CPU rev too low" floor (035467; the 13 is
                        // OCTAL = 11 decimal), so it is kept unchanged.
                        //
                        // BIT 15 is the ND-120 IDENTITY BIT and it is CRITICAL. LOCOSTORE next reads the
                        // microcode SEGMENT's own version word (CONVER, segment offset octal 100) and, at
                        // PH-P2-RESTART.NPL:035537-035551, aborts with "Mismatch CPU / micro-code-segm" the
                        // instant CONVER and MICVER disagree on bit 15:
                        //     035542  IF A BIT 17 AND D NBIT 17 THEN ...ERRFATAL   (segment=ND-120, CPU=not)
                        //     035551  IF A NBIT 17 AND D BIT 17 THEN ...ERRFATAL   (CPU=ND-120, segment=not)
                        // (NPL "BIT 17" is octal bit 17 = bit 15.) The ND-120 microcode segment on the
                        // SINTRAN pack declares CONVER = octal 100013 (bit 15 SET + revision 013), so an
                        // ND-120 CPU MUST report bit 15 here too, exactly as VERSN's T register does
                        // (Instructions.SystemControlInstructions.cs VERSN(): T |= 0x8000 for ND120CX).
                        // Without it the ND-120 board identity (VERSN A print number 5 = board 3202) makes
                        // SINTRAN reach this compare and halt in ERRFATAL. Verified by real boot: with bit 15
                        // set here the ND-120/CX reaches "SINTRAN III RUNNING -".
                        retval = 0x13;
                        if (cpuType == CpuType.ND120CX)
                            retval |= 0x8000; // ND-120 identity bit, matches the ND-120 microcode segment
                    }
                    else
                        retval = controlStore[x];

                    break;
                default:
                    retval = controlStore[x];
                    break;
            }
            csReads++;


            Logger.Log($"Read ControlStore Position:0x{x:X8}: Value:0x{retval:X4}", Logger.LogLevel.Machine);
            return retval;
        }


        #endregion Helper functions for transfering data inn and out of registers

        #region Status Register Assignment		

        #region High level 8 bits of Status Register
        /// <summary>
        /// Interrupt system ON indicator.
        /// Bit 15
        /// </summary>
        [Register("IONI", Group = "Status", DisplayOrder = 44, Description = "Interrupt system ON (STS bit 15)")]
        public bool IONI { get; set; }

        /// <summary>
        /// Memory management ON indicator.
        /// Bit 14
        /// </summary>
        [Register("PONI", Group = "Status", DisplayOrder = 45, Description = "Memory management ON (STS bit 14)")]
        public bool PONI { get; set; }

        /// <summary>
        /// Extended indicator to show that MMS is in 24 bits extended addressing mode instead of the usual 19 bits addressing mode.
        /// Bit 13
        /// </summary>
        [Register("SEXI", Group = "Status", DisplayOrder = 46, Description = "Extended addressing - 24-bit MMS mode instead of 19-bit (STS bit 13)")]
        public bool SEXI { get; set; }

        /// <summary>
        /// N100 indicator to tell the operating system that this is a ND-100 machine.
        /// Bit 12
        /// </summary>
        [Register("N100", Group = "Status", DisplayOrder = 47, Description = "ND-100 machine indicator (STS bit 12)")]
        public bool N100 { get; set; }

        /// <summary>
        /// Current program level Indicator, bit 11-8 in the Status register asignment (Valid values: 0-15)
        /// </summary>
        /// <remarks>
        /// MUST carry [Register]: without it PIL is invisible to EVERY generic consumer -
        /// the "Regs" command, the DAP Registers scope, and the generic CPU trace ring all
        /// enumerate GetRegisterLayout(). Its absence is why none of the three could answer
        /// "which level is this?" (2026-07-30). The C port nd100x publishes PIL and PVL in a
        /// dedicated "Interrupt levels" DAP scope (src/debugger/debugger.c add_level_variables).
        /// </remarks>
        [Register("PIL", Group = "Status", DisplayOrder = 40, Description = "Current program level (STS bits 11-8, 0-15)", BitWidth = 4)]
        public byte PIL { get; set; }


        #endregion High level 8 bits of Status Register

        /// <summary>
        /// Pointer to the current register set (including the low 8-bit of the Status Register assignment, STS
        /// </summary>
        public GeneralRegisters currentRegisters;


        /// <summary>
        /// PC - Program counter PC is used by the RetroCore framework, but points to the current active P register
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter", IsPC = true, BitWidth = 24, IsAddressRegister = true)]
        public override uint PC { get => currentRegisters.P; set => currentRegisters.P = (ushort)value; }

        #endregion Status Register Assignment

        #region Current Level Register Properties for RegisterAttribute

        [Register("A", Group = "Main", DisplayOrder = 10, Description = "Accumulator - Primary arithmetic register", BitWidth = 16)]
        public ushort A_Current { get => currentRegisters.A; set => currentRegisters.A = value; }

        [Register("D", Group = "Main", DisplayOrder = 11, Description = "D register - Extension of A for double precision operations", BitWidth = 16)]
        public ushort D_Current { get => currentRegisters.D; set => currentRegisters.D = value; }

        [Register("T", Group = "Main", DisplayOrder = 12, Description = "Temporary register - Used for floating point exponent", BitWidth = 16)]
        public ushort T_Current { get => currentRegisters.T; set => currentRegisters.T = value; }

        [Register("L", Group = "Main", DisplayOrder = 13, Description = "Link register - Subroutine return address", BitWidth = 16)]
        public ushort L_Current { get => currentRegisters.L; set => currentRegisters.L = value; }

        [Register("X", Group = "Index", DisplayOrder = 20, Description = "Index register - Post-indexing for indirect addressing", BitWidth = 16)]
        public ushort X_Current { get => currentRegisters.X; set => currentRegisters.X = value; }

        [Register("B", Group = "Index", DisplayOrder = 21, Description = "Base register - Pre-indexing for indirect addressing", BitWidth = 16)]
        public ushort B_Current { get => currentRegisters.B; set => currentRegisters.B = value; }

        #region Core Register Properties for RegisterAttribute

        /// <summary>
        /// FLAGS register - Complete ND100 Status Register (8-bit)
        /// Contains all CPU status flags from Status Register
        /// </summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "Status Register Flags", IsFlagsRegister = true, BitWidth = 8)]
        public override uint FLAGS
        {
            get => GetStatusRegisterByte();
            set => SetStatusRegisterByte((byte)value);
        }

        public override string GetFlagsAsString()
        {
            return currentRegisters.STS.ReadString();
        }

        public override void SetFlagsFromString(string flagsString)
        {
            currentRegisters.STS.WriteString(flagsString);
        }

        /// <summary>
        /// Get ND100 status register as byte from individual flags
        /// Bit 7=PTM, Bit 6=M, Bit 5=TG, Bit 4=K, Bit 3=Z, Bit 2=O, Bit 1=Q, Bit 0=C
        /// </summary>
        private byte GetStatusRegisterByte()
        {

            byte sr = 0;
            if (generalRegisters[PIL].STS.PTM) sr |= 0x80;  // Bit 7 - Page table mode
            if (generalRegisters[PIL].STS.M) sr |= 0x40;    // Bit 6 - Multi-shift link
            if (generalRegisters[PIL].STS.TG) sr |= 0x20;   // Bit 5 - Rounding indicator
            if (generalRegisters[PIL].STS.K) sr |= 0x10;    // Bit 4 - One bit accumulator
            if (generalRegisters[PIL].STS.Z) sr |= 0x08;    // Bit 3 - Error indicator
            if (generalRegisters[PIL].STS.O) sr |= 0x04;    // Bit 2 - Static overflow
            if (generalRegisters[PIL].STS.Q) sr |= 0x02;    // Bit 1 - Dynamic overflow
            if (generalRegisters[PIL].STS.C) sr |= 0x01;    // Bit 0 - Carry
            return sr;
        }

        /// <summary>
        /// The FULL 16-bit Status register: the low 8 flag bits PLUS the high half
        /// (PIL, N100, SEXI, PONI, IONI).
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS SEPARATELY FROM "FLAGS": the FLAGS register is declared
        /// BitWidth = 8 and only ever carries the low half, so PIL (bits 11-8) and the
        /// four system bits were invisible in "Regs", in the DAP variables and in the
        /// generic trace ring. Real ND-100 hardware reads all 16 bits of STS - the C port
        /// nd100x notes exactly this in cpu_regs.c ("Undocumented, but all 16 STS bits are
        /// read") and returns its gSTSr accordingly.
        ///
        /// Bit layout (ND-100 STS):
        ///   15 IONI  14 PONI  13 SEXI  12 N100  11-8 PIL  7 PTM  6 M  5 TG  4 K  3 Z  2 O  1 Q  0 C
        ///
        /// Read-only on purpose: writing STS has side effects per level (see
        /// SetStatusRegisterByte and setbit_STS_MSB) and must go through those paths, not
        /// through a debugger convenience property.
        /// </remarks>
        [Register("STS", Group = "Status", DisplayOrder = 39, Description = "Full 16-bit status register (IONI/PONI/SEXI/N100/PIL + flags)", BitWidth = 16)]
        public ushort STS16
        {
            get
            {
                // Low half reuses the existing assembler - do NOT re-derive the flag bits here,
                // or the two copies will drift.
                ushort sts = GetStatusRegisterByte();
                sts |= (ushort)((PIL & 0x0F) << 8);   // bits 11-8
                if (N100) sts |= 0x1000;              // bit 12
                if (SEXI) sts |= 0x2000;              // bit 13
                if (PONI) sts |= 0x4000;              // bit 14
                if (IONI) sts |= 0x8000;              // bit 15
                return sts;
            }
        }

        /// <summary>
        /// Set individual flags from ND100 status register byte
        /// </summary>
        private void SetStatusRegisterByte(byte sr)
        {
            generalRegisters[PIL].STS.PTM = (sr & 0x80) != 0;  // Bit 7 - Page table mode
            generalRegisters[PIL].STS.M = (sr & 0x40) != 0;    // Bit 6 - Multi-shift link
            generalRegisters[PIL].STS.TG = (sr & 0x20) != 0;   // Bit 5 - Rounding indicator
            generalRegisters[PIL].STS.K = (sr & 0x10) != 0;    // Bit 4 - One bit accumulator
            generalRegisters[PIL].STS.Z = (sr & 0x08) != 0;    // Bit 3 - Error indicator
            generalRegisters[PIL].STS.O = (sr & 0x04) != 0;    // Bit 2 - Static overflow
            generalRegisters[PIL].STS.Q = (sr & 0x02) != 0;    // Bit 1 - Dynamic overflow
            generalRegisters[PIL].STS.C = (sr & 0x01) != 0;    // Bit 0 - Carry
        }

        #endregion

        [Register("P", Group = "Control", DisplayOrder = 1, Description = "Program counter - Current instruction address")]
        public ushort P_Current { get => currentRegisters.P; set => currentRegisters.P = value; }

        [Register("C", Group = "Flags", DisplayOrder = 30, Description = "Carry indicator - Set when arithmetic generates carry")]
        public bool C_Current { get => currentRegisters.STS.C; set => currentRegisters.STS.C = value; }

        [Register("Q", Group = "Flags", DisplayOrder = 31, Description = "Dynamic overflow indicator - Cleared after tested")]
        public bool Q_Current { get => currentRegisters.STS.Q; set => currentRegisters.STS.Q = value; }

        [Register("O", Group = "Flags", DisplayOrder = 32, Description = "Static overflow indicator - Remains set until cleared")]
        public bool O_Current { get => currentRegisters.STS.O; set => currentRegisters.STS.O = value; }

        [Register("Z", Group = "Flags", DisplayOrder = 33, Description = "Error indicator - Static error flag")]
        public bool Z_Current { get => currentRegisters.STS.Z; set => currentRegisters.STS.Z = value; }

        [Register("K", Group = "Flags", DisplayOrder = 34, Description = "One bit accumulator - Used for bit operations")]
        public bool K_Current { get => currentRegisters.STS.K; set => currentRegisters.STS.K = value; }

        [Register("TG", Group = "Flags", DisplayOrder = 35, Description = "Rounding indicator - For floating point operations")]
        public bool TG_Current { get => currentRegisters.STS.TG; set => currentRegisters.STS.TG = value; }

        [Register("M", Group = "Flags", DisplayOrder = 36, Description = "Multi-shift link - Temporary storage for shift operations")]
        public bool M_Current { get => currentRegisters.STS.M; set => currentRegisters.STS.M = value; }

        [Register("PTM", Group = "Flags", DisplayOrder = 37, Description = "Page table mode - Enables alternate page table")]
        public bool PTM_Current { get => currentRegisters.STS.PTM; set => currentRegisters.STS.PTM = value; }

        #endregion






        #region Operator Panel

        /// <summary>
        /// Operator's Panel Status Register - Read only by TRA
        /// </summary>
        public int PANS { get; set; }

        /// <summary>
        /// Operator's Panel Control Register  - Write only by TRR
        /// </summary>
        public int PANC { get; set; }

        /// <summary>
        /// Operator's Lamp Register - Write only by TRR
        /// </summary>
        public int LMP { get; set; }

        /// <summary>
        ///  OPR - OPerator's Panel Switch register - Read only by TRA
        /// </summary>
        public int OPR { get; set; }

        #endregion Operator Panel

        #region Internal registers

        /// <summary>
        /// ALD - Automatic Load Descriptor
        /// </summary>
        /*
		 ND-06-015.02 100-Functional Description 1985, page D-47

		The ND-100 has a thumbwheel switch called the Automatic Load Descriptor (ALD) on the CPU card.
		This switch selects a 16 bit value to use when the LOAD button is pushed or when a single $ or & is typed on the console.
		(is this the iL2 register?)

		The 16 bit value has the following meaning:
		+--+--+--+--+-----------+
		|15|14|13|12| 11 ---- 0 |
		+--+--+--+--+-----------+
		|0 | 0| M|0 |   Address |
		+--+--+--+--+-----------+

		M = Mass Storage Load

			If bit 13 is 1, mass storage load is taken from the device whose (lowest) address is found in bits 0-10 {unit 01.
			If bit 13 is 0, binary load is taken from the device whose (lowest) address is found in bits 0-10.




		 ALD	i12		LOCK and				LOCK and				UNLOCK
						Standby Power OK		Standby Power not OK	and Load
		  ----  ------  ---------------------	---------------------	---------------------
			15	0		Start in address 20		Stop					Nothing
			14	1560	Start in address 20		Binary load from 1560	Binary load from 1560
			13	20500	Start in address 20		Mass load from 500		Mass load from 500
			12	21540	Start in address 20		Mass load form 1540		Mass load from 1540
			11	400		Start in address 20		Binary load from 400	Binary load from 400
			10	1600	Start in address 20		Binary load from 1600	Binary load form 1600
			9			Start in address 20
			8			Start in address 20
			7	100000	Stop					Stop					Nothing
			6	101560	Binary load from 1560	Binary load from 1560	Binary load from 1560
			5	120600	Mass load from 500		Mass load from 500		Mass load from 500
			4	121540	Mass load from 1540		Mass load from 1540		Mass load from 1540
			3	100400	Binary load from 400	Binary load from 400	Binary load from 400
			2	101600	Binary load from 1600	Binary load from 1600	Binary load from 1600

		* The "Binary load" format is compatible with the BPUN format. 
			See details in 4.2.5.1 Binary Format Load page 4-22

		* The "Mass Storage Load" will load 1K words from mass storage address 0 into main memory starting in address 0. After successful load, the CPU will start in main memory address 0
			See details in 4.2.5.2 Mass Storage Load page 4-23


		*/

        public int ALD { get; set; } = 0x370;// oct 1560 (ALD position 4, Binary load from 1560) // Floppy


        /// <summary>
        /// Previous program level Indicator
        /// </summary>
        /// <remarks>
        /// Same reasoning as PIL above - see that remark. PVL is what tells you WHERE an
        /// interrupt came from, so it is the other half of reading a level switch.
        /// </remarks>
        [Register("PVL", Group = "Status", DisplayOrder = 41, Description = "Previous program level - the level interrupted FROM", BitWidth = 4)]
        public byte PVL { get; set; }





        /// <summary>
        /// ACTL - Active Level  (1&lt;&lt;PIL)
        /// </summary>
        public int ACTL { get; set; }

        #endregion Internal registers


        #region Paging and Cache registers


        /// <summary>
        /// CSR - Cache Status Register
        /// </summary>
        public int CSR { get; set; }

        /// <summary>
        /// Lower Cache Inhibit Limit
        /// </summary>
        public int LCIL { get; set; }

        /// <summary>
        /// Upper Cache Inhibit Limit
        /// </summary>
        public int UCIL { get; set; }


        #endregion Paging and Cache registers


        #region External Interrupt registers

        /// <summary>
        /// PID - Priority Interrupt Detect
        /// 16 bit DETECT register, where each of the 16 interrupt levels are assigned a bit position
        /// </summary>
        public int PID { get; set; }

        /// <summary>
        /// PIE - Priority Interrupt Enable
        /// 16 bit MASK register, where each of the 16 interrupt levels are assigned a bit position
        /// </summary>
        public int PIE { get; set; }



        /*

		The implementation of the ND-100 interrupt system is based on two registers:
			- Detect register (regs.PID)
			- Mask register. (regs.PIE)
		In both the detect and mask registers each interrupt level is assigned a bit position.

		When an interrupt comes, these two registers are ANDed together via an AND gate and the priority encoder gives a level value corresponding to the highest bit set in both the detect and mask registers.		
		*/



        /// <summary>
        /// Set to TRUE to check for level shift
        /// After:
        /// * ION
        /// * TRR PIE
        /// * TRR PID
        /// * MCL PID/PIE
        /// * MST PID/PIE
        /// * WAIT
        /// </summary>
        internal bool checkit { get; set; }

        /// <summary>
        /// PK (Interrupt code) always contains the number of the highest program level which has its corresponding bits set in both PIE and PID.
        /// Whenever PK is unlike PIL, an automatic change of context block will take place through a short microprogram sequence.
        /// </summary>
        ///
        public byte PK { get { return CalcInterruptCode(); } }


        /// <summary>
        /// When an interrupt comes, the PID and PIE are ANDed together, and the priority encoder gives a level value corresponding to the highest bit set in both the detect and mask registers.
        /// This is used to recalulate the PK register when PID or PIE changes
        /// </summary>
        /// <returns></returns>

        public byte CalcInterruptCode()
        {
            byte pk = 0;
            ushort priorityCode = (ushort)(PID & PIE);

            // Do we have interrupts pending ?
            if (priorityCode != 0)
            {
                for (int i = 15; i >= 0; i--)
                {
                    if ((priorityCode & (1 << i)) != 0)
                    {
                        return (byte)i;
                    }
                }
            }
            return 0;
        }

        #endregion External Interrupt registers

        #region Internal Interrupt Registers

        /// <summary>
        /// IED - Internal Interrupt Detect
        /// </summary>
        //public int IED { get; set; } // Use IID instead

        /// <summary>
        /// the internal interrupt system is connected to level 14.
        /// Any internal interrupt condition will force the CPU to level 14. On this level the operating system will read the IIC — Internal Interrupt Code register.
        /// This register will hold a code between 0 - 12, which will identify the internal source for the interrupt.
        /// </summary>
        /// <returns></returns>
        private byte CalcInternalInterruptLevel()
        {

            ushort priorityCode = (ushort)(IID & IIE);
            if (priorityCode == 0) return 0;

            for (int i = 10; i >= 0; i--)
            {
                if ((priorityCode & (1 << i)) != 0)
                {
                    return (byte)i;
                }
            }
            return 0;
        }


        /// <summary>
        /// IIC - Internal Interrupt Code
        /// 
        /// This register will hold a code between 0 - 12 (oct), which will identify the internal source for the interrupt.
        /// Priority encoded IID | IIE
        /// </summary>
        ///
        ///                   (oct)
        ///      | IED bit  | IIC code |
        ///  ----+----------+----------+------------------------------------------------------------------------
        ///  n/a |   0      |    0     | Not assigned
        ///  MC  |   1      |    1     | Monitor Call
        ///  PV  |   2      |    2     | Protect Violation. Page number is found in the Paging Status Register.
        ///  PF  |   3      |    3     | Page fault. Page not in memory.
        ///  II  |   4      |    4     | lllegal instruction. Not implemented instruction.	
        ///  Z   |   5      |    5     | Error indicator. The Z indicator is set.
        ///  PI  |   6      |    6     | Privileged instruction. 
        ///  IOX |   7      |    7     | IOX error. No answer from external device.
        ///  PTY |   8      |    10    | Memory parity error
        ///  MOR |   9      |    11    | Memory out of range Addressing non-existent memory.
        ///  POW |   10     |    12    | Power fail interrupt
        ///  ----+----------+----------+------------------------------------------------------------------------

        public int IIC { get; set; }

        public void RecalculateIIC()
        {
            IIC = CalcInternalInterruptLevel();
            if (IIC != 1) // Dont log monitor, just to much logging..
                Logger.Log($"IIC Recalculated to {IIC}. IID={IID:X4} and IIE={IIE:X4}", Logger.LogLevel.CPU);
        }


        /// <summary>
        /// IIE - Internal Interrupt Enable
        /// Internal hardware status interrupts are individually enabled by an 11 bit (10-0) register called IIE, Internal Interrupt Enable.
        /// IIE is set by the "TRR IIE" instruction.
        /// </summary>
        ///
        ///IIE Format
        ///+---+---+---+---+---+---+---+---+---+---+---+
        ///|10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
        ///+---+---+---+---+---+---+---+---+---+---+---+
        ///|POW|MOR|PTY|IOX| PI| Z | II| PF|MPV|MC | NA|
        ///+---+---+---+---+---+---+---+---+---+---+---+
        public int IIE { get; set; }


        /// <summary>
        /// IID - Internal Interrupt Detect
        /// (Actual Detected Interrupts)
        /// </summary>
        public uint IID { get; set; }
        #endregion


        /// <summary>
        /// Set the current program level (PIL), and switch to the correct register set
        /// </summary>
        /// <param name="newLevel"></param>
        /// <returns></returns>
        /// All program levels may be activated by software. In addition, each of the levels 10, 11, 12 and 13 may be activated by 512 vectored I/O interrupts.
        /// An IDENT instruction is used to identify the interrupting device.
        /// Program level 14 is used by the Internal Interrupt System, which monitors error conditions or traps in the CPU.
        /// Program level 15 may only have one 1/O interrupt source.
        /// Program level 15 is not used by standard NORD equipment or software, but is available for users who need immediate access to the CPU.
        public bool SetProgramlevel(byte newLevel)
        {
            if (newLevel < 0) return false;
            if (newLevel >= 16) return false;

            if (newLevel == PIL) return true; // Already there

            currentRegisters = generalRegisters[newLevel]; // Map general registers

            PVL = PIL; // Store current level into Previous Level
            PIL = newLevel; // Update current level

            return true;
        }


        /// <summary>
        /// Clear all registers to default values.
        /// </summary>
        internal void ResetRegs()
        {

            for (int i = 0; i < generalRegisters.Length; i++)
            {
                generalRegisters[i].Clear();
            }

            PIL = PVL = 0;
            currentRegisters = generalRegisters[0];


            IONI = PONI = SEXI = false;

            N100 = (cpuType != CpuType.ND10);

            runState = STATE.RUN;  //TODO: Maybe default should be OPCOM mode ?

            ResetRegsMMS();

        }

        /// <summary>
        /// Clear halted state and contine code
        /// </summary>
        public override void ClearHalt()
        {
            // The stop mode is on the CPU class in this repository (CpuBase.ClearStopMode), not in
            // the registers. What is cleared here is the run state, which the registers hold.
            runState = STATE.RUN;
        }

        /// <summary>
        /// Allocate and clear registers
        /// </summary>
        public Registers(CpuType cputype = CpuType.ND100, MMSType mmstype = MMSType.MMS1, FPPType fpptype = FPPType.FPP32)
        {

            if ((cputype == CpuType.ND110) || (cputype == CpuType.ND110CX) || (cputype == CpuType.ND120CX))
                mmsType = MMSType.MMS2;

            cpuType = cputype;
            mmsType = mmstype;
            fppType = fpptype;

            // Allocate
            generalRegisters = new GeneralRegisters[16];
            for (int i = 0; i < generalRegisters.Length; i++)
            {
                generalRegisters[i] = new GeneralRegisters();
            }

            // Clear
            ResetRegs();
        }


        string calcPCR()
        {
            int val = PCR[PIL];
            // Detailed
            string detail = "";
            int ring = val & 0b11;
            int pt = 0;
            int apt = 0;

            detail += $"R:{ring} ";

            //
            if ((val & (1 << 2)) != 0)
            {
                // 16 pt mode
                detail += "16pt ";
                apt = (val >> 7) & 0b1111;
                pt = (val >> 11) & 0b1111;

            }
            else
            {
                // 4 pt mode
                detail += "4pt ";
                apt = (val >> 7) & 0b11;
                pt = (val >> 9) & 0b11;
            }


            detail += $"PT:{pt} APT:{apt}";

            return detail;
        }

        /// <summary>
        /// Override GetRegisterInfo to provide ND100-specific FLAGS display
        /// </summary>
        public override RegisterInfo GetRegisterInfo()
        {
            var ri = base.GetRegisterInfo();
            // ND100 flags: C(arry), Q(dynamic overflow), O(static overflow), Z(error), K(one-bit accumulator), TG(rounding), M(multi-shift), PTM(page table mode)
            string flags = "";
            flags += generalRegisters[PIL].STS.C ? "C" : "c";      // Carry
            flags += generalRegisters[PIL].STS.Q ? "Q" : "q";      // Dynamic overflow
            flags += generalRegisters[PIL].STS.O ? "O" : "o";      // Static overflow
            flags += generalRegisters[PIL].STS.Z ? "Z" : "z";      // Error
            flags += generalRegisters[PIL].STS.K ? "K" : "k";      // One-bit accumulator
            flags += generalRegisters[PIL].STS.TG ? "T" : "t";     // Rounding (TG)
            flags += generalRegisters[PIL].STS.M ? "M" : "m";      // Multi-shift link
            flags += generalRegisters[PIL].STS.PTM ? "P" : "p";    // Page table mode
            ri.Flags = flags;
            return ri;
        }
    }
}
