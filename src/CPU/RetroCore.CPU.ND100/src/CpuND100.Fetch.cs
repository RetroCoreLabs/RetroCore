//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    public partial class CpuND100
    {

        #region Fetch opcode and decode instruction

        /// <summary>
        /// Fetch an ND instruction from the given address
        /// </summary>
        /// <param name="address">Virtual Memory address </param>
        /// <remarks>
        /// safeToCalcIndirectEA of <see cref="CreateInstruction"/>: Calculate Effective Address - Default YES for making dissasembling easier. When executing code, this must be false to avoid SINTRAN crash
        /// </remarks>
        /// <returns></returns>
        public FetchedInstruction FetchInstruction(uint address)
        {
            // Read opcode from memory
            ushort opcode = (ushort)FetchVirtualMemory(address, PageTable.StandardPageTable);

            return CreateInstruction(address, opcode, false);
        }


        /// <summary>
        /// Decode 16-bit opcode to an emulator friendly instruction objet.
        /// </summary>
        /// <param name="address">Virtual Memory address </param>
        /// <param name="opcode">16 bit opcode loaded from memory</param>
        /// <param name="safeToCalcIndirectEA">True if its safe to calculate the 'Effective Adress' for 'IndirectVirtalMemory' (Only during exec!)</param>
        /// <returns></returns>
        public FetchedInstruction CreateInstruction(uint address, ushort opcode, bool safeToCalcIndirectEA)
        {
            FetchedInstruction fi = new FetchedInstruction(address);


            // Set 16 bit opcode value to class property
            fi.OpCode = opcode;

            // Look up instruction metadata
            fi.instruction = instructions.FindInstruction(fi.OpCode);
            fi.InstructionSize = 1;

            // Prepare instruction data
            PrepareDecodedInstruction(fi, safeToCalcIndirectEA);

            // Return emulator friendly instruction object
            return fi;
        }



        /// <summary>
        /// Depending on instruction type, initialize different properties in the "instruction" object
        /// </summary>
        /// <param name="di">Emulator friendly instruction object</param>
        /// <param name="safeToCalcIndirectEA">True if its safe to calculate the 'Effective Adress' for 'IndirectVirtalMemory' (Only during exec!)</param>
        internal void PrepareDecodedInstruction(FetchedInstruction di, bool safeToCalcIndirectEA)
        {
            if (di.Instruction != null)
            {
                switch (di.Instruction.instrType)
                {
                    case InstrType.MemoryReferenceInstruction:
                        // Memory Reference Instructions

                        // The three addressing mode bits called "', X", 1" and ”',B” provide eight different addressing modes.
                        // Bit 10-8
                        di.Adressingmode = (AdressingMode)((di.OpCode >> 8) & 0x07);

                        // Displacement
                        // Bit 7-0
                        di.mriDisplacement = (sbyte)(di.OpCode & 0xFF);

                        break;
                    case InstrType.PhysicalMemoryReferenceInstruction:
                        di.mriDisplacement = (sbyte)(di.OpCode >> 3 & 0x07);
                        break;

                    case InstrType.ConditionalJump:
                        // Displacement
                        // Bit 7-0
                        di.mriDisplacement = (sbyte)(di.OpCode & 0xFF);
                        break;

                    case InstrType.ByteInstruction:
                        break;
                    case InstrType.ExtendedByteInstruction:
                        break;

                    case InstrType.ExtendedByteInstruction6:
                        di.mriDisplacement = (sbyte)(di.OpCode & 0x3F);
                        break;

                    case InstrType.FloatingPointConversion:

                        di.riScaling = (sbyte)(di.OpCode & 0xFF);
                        break;
                    case InstrType.ShiftInstruction:
                        di.siType = (ShiftType)((di.OpCode >> 9) & 0x03); // Bit 10-9
                        di.siRegister = (byte)((di.OpCode >> 7) & 0x07); // Bit 8-7
                        di.siIsNegative = ((di.OpCode >> 5) & 0x01) != 0; // if bit 5 is set, we have a negative number
                        if (di.siIsNegative)
                        {
                            // Right shift: the count is the two's complement of the sign-extended 6-bit
                            // field, 1 to 32. Field 040 octal is a 32-place shift. The ND-110 microcode
                            // (LDLC) loads the 6 low instruction bits into the loop counter with the top
                            // bit as sign and has no special case for 32; the ND-120 design run on
                            // Verilator shifts 32 places for SAD ZIN SHR 40 (A and D both end as 0). The
                            // earlier 5-bit mask came from the ND110Compile model (Cpu.cs LDLC,
                            // "tmplc &= 0x1F"), which has no hardware source. Not measured on a real
                            // ND-100 or ND-110 (nd-lang repository, docs/measurements/
                            // nd100-shift-32-proof-2026-10-20.md).
                            di.siNumber = (byte)((~((di.OpCode & 0x003F) | 0xC0) + 1) & 0x3F);
                        }
                        else
                        {
                            di.siNumber = ((byte)(di.OpCode & 0x1F)); // Lower 5 bits
                        }

                        break;
                    case InstrType.RegisterOperationInstruction:
                    case InstrType.RegisterOperationInstructionBinary:
                    case InstrType.RegisterOperationInstructionExt:
                        di.roRAD = (byte)((di.OpCode >> 10) & 0x01); // 10
                        di.roC = (byte)((di.OpCode >> 9) & 0x01); // 9
                        di.roI = (byte)((di.OpCode >> 8) & 0x01); // 8
                        di.roCM1 = (byte)((di.OpCode >> 7) & 0x01); // 7
                        di.roCLD = (byte)((di.OpCode >> 6) & 0x01); // 6



                        di.roSrc = (ROPRegister)((di.OpCode >> 3) & 0x07); // Bit 5-3
                        di.roDst = (ROPRegister)(di.OpCode & 0x07); // Bit 2-0
                        break;

                    case InstrType.SkipInstruction:
                        di.skpCondition = (SkipCondition)((di.OpCode >> 8) & 0x07); // Bit 10-9-8

                        // Reuse ro registers
                        di.roSrc = (ROPRegister)((di.OpCode >> 3) & 0x07); // Bit 5-3
                        di.roDst = (ROPRegister)(di.OpCode & 0x07); // Bit 2-0
                        break;

                    case InstrType.ArgumentInstruction:

                        // Displacement
                        // Bit 7-0
                        // Displacement
                        // Bit 7-0
                        di.mriDisplacement = (sbyte)(di.OpCode & 0xFF);

                        break;

                    case InstrType.BitOperationInstruction:
                        di.roDst = (ROPRegister)(di.OpCode & 0x07); // Bit 2-0 / Reuse roDst field
                        di.bopBN = (byte)((di.OpCode >> 3) & 0xF); // Fetch bit 6-3 and store them in BN field
                        if (di.roDst == ROPRegister.Invalid)
                        {
                            di.bopStatusRegister = (BOPStatusRegister)di.bopBN;
                        }
                        break;

                    case InstrType.SystemControlInstruction:
                        // Monitor "number" is in the lower 8 bits
                        di.mriDisplacement = (sbyte)(di.OpCode & 0xFF);
                        break;

                    case InstrType.SystemControlInstruction16:
                        // Do nothing
                        break;


                    case InstrType.RegisterBlockInstruction:
                        di.rLevel = (byte)((di.OpCode >> 3) & 0xF);
                        break;

                    case InstrType.InterlevelRegisterInstruction:
                        di.rLevel = (byte)((di.OpCode >> 3) & 0xF);
                        di.roDst = (ROPRegister)(di.OpCode & 0x07); // Bit 2-0 / Reuse roDst field
                        break;

                    case InstrType.AccumulatorTransferInstruction:
                        di.atiRegister = (byte)(di.OpCode & 0xF);
                        break;

                    case InstrType.IOInstruction:
                        di.IOAddress = (ushort)(di.OpCode & 0x7FF);
                        break;
                    case InstrType.IOInstruction16:
                        // Do Nothing
                        break;
                    case InstrType.DecimalInstructions:
                    // do nothing special
                    case InstrType.SintranIIIControlInstructionDisplacement:
                        di.mriDisplacement = (sbyte)((di.OpCode >> 3) & 0x07);
                        break;
                    default:
                        break;
                }
            }
            CalcEffectiveAddr(di, safeToCalcIndirectEA);
        }
        #endregion Fetch opcode and decode instruction

        #region Calculate Effective Address

        /// <summary>
        /// See Manual ND.06.014:
        ///		Page 2-34, 2.3.5.2 "Page Table Selection"
        ///		Page 3-9, 3.2.1 "Memory Reference Instructions"
        /// Calculate the effective address for memory operations based on AddressingMode
        ///
        /// When executing code, this needs to wait until PC has been updated.
        /// For dissasembling it can be done when the opcode is loaded.
        /// </summary>
        /// <param name="di"></param>
        /// <param name="safeToLoadIndirectEA">True to read the pointer of an indirect address now; false leaves it until PC has been updated.</param>
        internal void CalcEffectiveAddr(FetchedInstruction di, bool safeToLoadIndirectEA)
        {
            uint PC = di.StartAddress;


            switch (di.Adressingmode)
            {
                case AdressingMode.RelativeAdressing: /* (P) + disp */
                    di.EffectiveAddress = (int)((PC + di.mriDisplacement) & 0xFFFF);
                    di.pageTable = PageTable.StandardPageTable;
                    di.IsEffectiveAddressCalculated = true;
                    break;
                case AdressingMode.BrelativeAddressing:  /* (B) + disp */
                    di.EffectiveAddress = (regs.currentRegisters.B + di.mriDisplacement) & 0xFFFF;
                    di.pageTable = PageTable.AlternativePageTable;
                    di.IsEffectiveAddressCalculated = true;
                    break;
                case AdressingMode.IndirectPrelativeAddressing:  /* ((P) + disp) */
                    if ((safeToLoadIndirectEA) || (this.regs.PONI == false))
                    {
                        di.EffectiveAddress = (int)((PC + di.mriDisplacement) & 0xFFFF);
                        di.EffectiveAddress = ReadIndirectVirtualMemory((uint)di.EffectiveAddress, PageTable.StandardPageTable);
                        di.pageTable = PageTable.AlternativePageTable;
                        di.IsEffectiveAddressCalculated = true;
                    }
                    break;
                case AdressingMode.IndirectBrelativeAddressing:  /* ((B) + disp) */
                    if ((safeToLoadIndirectEA) || (this.regs.PONI == false))
                    {
                        di.EffectiveAddress = (regs.currentRegisters.B + di.mriDisplacement) & 0xFFFF;
                        di.EffectiveAddress = ReadIndirectVirtualMemory((uint)di.EffectiveAddress, PageTable.AlternativePageTable);
                        di.pageTable = PageTable.AlternativePageTable;
                        // B10 FIX: mark the EA resolved just like every sibling case (see the P-relative
                        // indirect case above). Without this flag the executor's "if (!IsEffectiveAddressCalculated)
                        // CalcEffectiveAddr(fi, true)" (CpuND100.cs) re-ran this case and READ THE INDIRECT
                        // POINTER A SECOND TIME - the ,B-indirect double-read the microcode-trace harness
                        // caught (microcode reads the pointer once; JPL I 3,B showed local RD @ptr twice vs
                        // remote once).
                        di.IsEffectiveAddressCalculated = true;
                    }
                    break;
                case AdressingMode.XrelativeAddressing: /* (X) + disp */
                    di.EffectiveAddress = (regs.currentRegisters.X + di.mriDisplacement) & 0xFFFF;
                    di.pageTable = PageTable.AlternativePageTable;
                    di.IsEffectiveAddressCalculated = true;
                    break;
                case AdressingMode.BrelativeIndexedAddressing: // (B) + disp + (X)  => Example: LDA ,B,X
                    di.EffectiveAddress = (regs.currentRegisters.B + regs.currentRegisters.X + di.mriDisplacement) & 0xFFFF;
                    di.pageTable = PageTable.AlternativePageTable;
                    di.IsEffectiveAddressCalculated = true;
                    break;
                case AdressingMode.IndirectPrelativeIndexedAddressing: /* ((P) + disp) + (X) */
                    if ((safeToLoadIndirectEA) || (this.regs.PONI == false))
                    {
                        di.EffectiveAddress = (int)((PC + di.mriDisplacement) & 0xFFFF);
                        di.EffectiveAddress = (regs.currentRegisters.X + ReadIndirectVirtualMemory((uint)di.EffectiveAddress, PageTable.StandardPageTable)) & 0xFFFF;
                        di.pageTable = PageTable.AlternativePageTable;
                        di.IsEffectiveAddressCalculated = true;
                    }
                    break;
                case AdressingMode.IndirectBrelativeIndexedAddressing:
                    if ((safeToLoadIndirectEA) || (this.regs.PONI == false))
                    {
                        di.EffectiveAddress = (regs.currentRegisters.B + di.mriDisplacement) & 0xFFFF;
                        di.EffectiveAddress = (regs.currentRegisters.X + ReadIndirectVirtualMemory((uint)di.EffectiveAddress, PageTable.AlternativePageTable)) & 0xFFFF;
                        di.pageTable = PageTable.AlternativePageTable;
                        di.IsEffectiveAddressCalculated = true;
                    }
                    break;
                case AdressingMode.Undefined:
                    di.EffectiveAddress = -1;
                    // Default to displacement ?
                    if (di.Instruction != null)
                    {
                        if (di.Instruction?.instrType == InstrType.ConditionalJump)
                        {
                            di.EffectiveAddress = (int)(PC + di.mriDisplacement);
                            di.IsEffectiveAddressCalculated = true;
                        }
                    }

                    break;
            }
        }


        #endregion Calculate Effective Address

    }
}
