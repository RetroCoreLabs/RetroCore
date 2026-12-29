//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


// Status: Implemented and tested
// Note: Not all variants have testcode, so maybe that could be extended

namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Accumulator Transfer Instruction 

        /*

		Chapter 3.3.3, page 3-60 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+------+-----+-------+-------+
		|15  -   11 |10 - 8| 7-6 | 5-4-3 | 2-1-0 |
		+-----------+------+-----+-------+-------+
		|   OpCode  | 0000000000000000   |  dr   |
		+-----------+------+-----+-------+-------+
		
		The internal registers in ND-100 which cannot be reached by the register instructions are controlled by the following four privileged instructions:

			TRA transfer to A register
			TRR Transfer from A register
			MCL Masked clear -
			MST Masked set

		Registers:

																					(read to A)		(write from A)
			Register Name ND-100								Reg name ND110		Code (oct)		Transfer to		Transfer from		MCL/MST
			------------------------------------------			--------------		----------		-----------		-------------		-------
			PANS = Panel Status															0				X
			PANC = Panel Control														0								X
			STS = Status																1				X				X					X
			OPR = Qperator’s Panel Switch Register										2				X
			LMP = Operator’s Lamp Register												2								X
			PSR = Paging Status Register (named PGS in ND110)							3				X
			PCR = Paging Control Register												3								X
			PVL = Previous Program Level												4				X
			IIC = Internal Interrupt Code												5				X
			IIE = internal Interrupt Enable												5								X
			PID = Priority Interrupt Detect												6				X				X					X
			PIE = Priority Interrupt Enable												7				X				X					X
			CSR = Cache Status Register													10				X
			CCL = Cache Clear															10								X
			LCIL = Lower Cache Inhibit Limit Register									11								X
			ACTL = Active Level															11				X
			ALD = Automatic Load Descriptor												12				X
			UCILR = Upper Cache Inhibit Limit Register									12								X
			PES = Memory Error Status													13				X
																CILP					13								X
			PCR = Paging Control Register												14				X
			PEA = Memory Error Address													14				X
			ECCR = Error Correction Control						ECCR					15								X
			Not on ND100: Control Store							CS 
		*/



        #region Transfer to A register
        /// <summary>
        ///  TRA - Transfer to A register
        ///  Code: 150 000
        ///  Format: TRA&lt;register name&gt;
        ///
        /// The registers which may be transferred to the A register with the TRA instruction are shown in the table on top.
        /// 
        /// The contents of the register specified by the&lt;register name&gt; are copied into the A register.
        ///
        /// The operator’s panel and the paging systems are optional and without these options a TRA instruction,
        /// which tries to read a non-implemented register, will cause the A register to be cleared.
        ///
        /// The TRA instruction is privileged.
        /// </summary>
        public void TRA()
        {
            AccumulatorTransferToARegister r = (AccumulatorTransferToARegister)regs.fetched.atiRegister; // value set during fetch()			
            int tmpVal = regs.doTRA(r);
            if (tmpVal >= 0) // if register not found, dont update A
                regs.currentRegisters.A = (ushort)tmpVal;
        }



        #endregion Transfer to A register
        #region Transfer from A register - The transfer from the A register may be either an ordinary transfer of all 16 bits or a selective setting of zeros and ones.
        /// <summary>
        /// TRR - Transfer to register
        /// Code: 150 100
        /// Format: TRR &lt;register name&gt;
        ///
        /// The contents of the A register are copied in the register specfiied by &lt;register name&gt;
        /// The registers which TRR may operate on are shown in the table on top.
        ///
        /// The TRR instruction is privileged.
        /// </summary>
        public void TRR()
        {
            AccumulatorTransferFromARegister r = (AccumulatorTransferFromARegister)regs.fetched.atiRegister; // value set during fetch()
            regs.doTRR(r, (ushort)regs.currentRegisters.A);

            //if (r== AccumulatorTransferFromARegister.IIE) { cpu.CheckForInternalInterrupts(); }

            if (r == AccumulatorTransferFromARegister.PANC) { cpu.controlPanel.ProcessTerminalPanc(); }

            if (r == AccumulatorTransferFromARegister.LMP) { cpu.controlPanel.ProcessTerminalLamp(); }

        }

        /// <summary>
        /// MCL - Masked clear
        /// Code: 150 200
        /// Format: MCL&lt;register name&gt;
        ///
        /// For each bit which is a one in the A register the corresponding bit specified by &lt;register name&gt; will be set to zero.
        /// The registers which MCL may operate on are shown in the table on top.
        ///
        /// The MCL instruction is privileged.
        /// </summary>
        public void MCL()
        {
            AccumulatorTransferFromARegister r = (AccumulatorTransferFromARegister)regs.fetched.atiRegister; // value set during fetch()

            //Console.WriteLine($"MCL {r} A:0x{regs.currentRegisters.A:X2}");
            switch (r)
            {
                case AccumulatorTransferFromARegister.STS:
                    byte sts = regs.currentRegisters.STS.ReadBits();
                    sts = (byte)(sts & ~(regs.currentRegisters.A & 0xFF));
                    regs.currentRegisters.STS.WriteBits(sts);
                    cpu.CheckForInterruptSTS_Z();
                    regs.checkit = true;
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"TRA STS A=0x{regs.currentRegisters.A:X4} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);


                    break;
                case AccumulatorTransferFromARegister.PID:
                    regs.TRR_PID((ushort)(regs.PID & ~regs.currentRegisters.A));
                    regs.checkit = true;

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"MCL Clearing PID A=0x{regs.currentRegisters.A:X4} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);

                    break;

                case AccumulatorTransferFromARegister.PIE:
                    regs.TRR_PIE((ushort)(regs.PIE & ~regs.currentRegisters.A));

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //	Logger.Log($"MCL Clearing PIE A=0x{regs.currentRegisters.A:X4} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);

                    break;

                default:
                    Logger.Log($"Unexpected register in MCL: {r}", Logger.LogLevel.Warning);
                    break;
            }
        }


        /// <summary>
        /// Masked set
        /// Code: 150 300
        /// Format: MST&lt;register name&gt;
        ///
        /// For each bit which is a one in the A register the corresponding bit in the register specified by, &lt;register name&gt; will be set to one.
        /// The registers which MST may operate on are shown in the table on top.
        ///
        /// The MST instruction is privileged.
        /// </summary>
        public void MST()
        {
            AccumulatorTransferFromARegister r = (AccumulatorTransferFromARegister)regs.fetched.atiRegister; // value set during fetch()
                                                                                                             //Console.WriteLine($"MST {r} A:0x{regs.currentRegisters.A:X2}");

            switch (r)
            {
                case AccumulatorTransferFromARegister.STS:
                    byte sts = regs.currentRegisters.STS.ReadBits();
                    sts |= (byte)(regs.currentRegisters.A & 0xFF);
                    regs.currentRegisters.STS.WriteBits(sts);
                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"MST Setting STS A=0x{regs.currentRegisters.A:X4}  STS={regs.currentRegisters.STS.ReadString()} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);
                    break;

                case AccumulatorTransferFromARegister.PID:
                    regs.TRR_PID((ushort)(regs.PID | regs.currentRegisters.A));

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"MST Setting PID A=0x{regs.currentRegisters.A:X4} STS={regs.currentRegisters.STS.ReadString()} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);
                    break;

                case AccumulatorTransferFromARegister.PIE:
                    regs.TRR_PIE((ushort)(regs.PIE | regs.currentRegisters.A));

                    //if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    //Logger.Log($"MST Setting PIE A=0x{regs.currentRegisters.A:X4} STS={regs.currentRegisters.STS.ReadString()} PID={regs.PID:X4} PIE={regs.PIE:X4} P={Numeric.Num2Str(regs.currentRegisters.P)}", Logger.LogLevel.CPU);					
                    break;

                default:
                    Logger.Log($"Unexpected register in MST: {r}", Logger.LogLevel.Warning);
                    break;
            }

        }
        #endregion Transfer from A register

        #endregion Accumulator Transfer Instruction 
    }
}
