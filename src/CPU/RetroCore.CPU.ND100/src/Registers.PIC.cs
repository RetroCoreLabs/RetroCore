//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND100
{
    public partial class Registers : RegistersBase
    {

        #region Simulate ND PIC (Am2914 x2)
#if _MICROCODE_
		ushort pic_mask;
		ushort pic_status;


		private ushort ReadStatus()
		{
			return pic_mask;
		}

		private void LoadStatus(ushort status)
		{
			Logger.Dbg($"Load status: {status:X4}");
			pic_mask = status;
		}

		private ushort ReadMask()
		{
			return pic_mask;
		}

		private void LoadMask(ushort mask)
		{
			Logger.Dbg($"Load mask: {mask:X4}");
			pic_mask = mask;
		}
#endif
        #endregion Simulate ND PIC (Am2914 x2)

        public void TRR_IIE(ushort A)
        {
#if _MICROCODE_

			// Based upon  microcode "000756  RIIE1"

			// according to manual it can only set bit 1-10, not 0 or 11-15
			//ushort iie_mask = 0b0000_0111_1111_1110;
			//IIE = (IIE & ~(iie_mask)) | (val & iie_mask);

			// 003705
			ushort Q = (ushort)(A << 1);

			// 756
			Q &= 0b1111_1111_1100; // Filter away bits not allowed 
			ushort F = (ushort)(Q | (1 << 12)); // Set bit 12 in Q, that will be bit 14 later
			ushort R1 = (ushort)(F << 1); // shift left 1 and store to R1

			// 760
			F = (ushort)~ReadMask(); // Read MASK from PIC
			ushort R2 = F;

			Q = F = (ushort)PIE;
			F = (ushort)(F & (1 << 14));
			// 763

			Q = (ushort)(R1 << 1); // R1+R1 is the same as *2 which is the same as left shift 1

			if (F != 0) // If Bit 14 in PIE is set, update MASK register
			{
				// 764
				ushort R6 = 0x800F;  // Bit "0-3 + 15" <in hardware, this is the physical interrupt pins in the Am2914's for int10 - 13 + int15 (0100017)
				R2 = (ushort)(R6 & R2);
				R2 |= Q;
				//767
				LoadMask((ushort)~R2);
			}

			// 770
			IIE = Q;
#else
            IIE = A;
            checkit = true;
            return;

#endif
        }

        public ushort TRA_PID()
        {
#if _MICROCODE_
			return 0;
#else
            return (ushort)PID;
#endif
        }

        public void TRR_PID(ushort A)
        {

#if _MICROCODE_
			//
#else
            PID = A;
            return;


            checkit = true;
            return;
#endif

            // according to manual it can only set bit 15,13-12-11



            // Trigger change level check
        }

        ushort TRA_PIE()
        {
#if _MICROCODE_
			return 0;
#else
            return (ushort)PIE;
#endif
        }

        /// <summary>
        /// Opcode 150107
        /// </summary>
        /// <param name="A"></param>
        public void TRR_PIE(ushort A)
        {

#if _MICROCODE_
			// 3707
			PIE = A;


			// Calculate new MASK register to send to PIC subsystem 
			// Bit 14-15 is not sent to the PIC. Only 10,11,12,13

			// 771
			ushort scratch = PicFM(Swap(A));

			//772
			// ALU.STS = Scratch

			//773
			ushort R1 = (ushort)(scratch & 0b1000_0000_0000_1111);


			// 774
			// Q = alu.sts

			// 775
			R1 = (ushort)(R1 | IIE); // 'Or' in the "internal interrupts"

			// 777
			LoadMask((ushort)~R1);

			// jmp CheckIT!

#else

            PIE = A;
            checkit = true;
            return;
#endif



            // according to manual it can only set bit 15,13-12-11


            // Trigger change level check
        }

        #region IIC

        /// <summary>
        /// TRA IIC
        /// Opcode 
        /// </summary>
        /// <returns></returns>
        ushort TRA_IIC()
        {
#if _MICROCODE_

			// 3665
			ushort R5 = ReadStatus();  // Read status from PIC's

			// 676
			ushort R6 = ReadMask();

			// 677
			ushort Q = (ushort)IIE;

			// 701
			Q = (ushort)(Q & 0b0011_1111_1111_0000); // oct 37760 - Only care about internal interrupts ??
			LoadMask((ushort)~Q);  // Disable all interrupts except internals

			// 702
			Q = 0x15; // Oct 25  (STATUS =5, Bit3=0,Bit4=1 (Enable 21A, which is HIGH 8 interrupts, Disable 23A, low 7 interrupts). Scan from internal interrupts POWFAIL to..

			// 703
			// Enable Interrupts
			//pic.ION;			
			ushort F= 11; // oct 13 // R3=013 = 0b01_011 (Status = 3, Bit3=1,Bit4=0 (Dis-able 21A, which is HIGH 8 interrupts, Enable 23A, low 7 interrupts). Scan internal interrupts while status > 3 (Monitor Call)
			ushort R3 = F;

			F = (ushort)(R3 - Q);
			LoadStatus(Q);

			while  (F != 0) // Loop while Q = 0x15-0x0B   // 
			{						
				// 706
				// COMM.CLIRQ(F)

				Q = (ushort)(Q - 1);

				LoadStatus(Q);

				bool IRQ = true;
				if (IRQ ) break; // Exit if we found an interrupt

				F = (ushort)(R3 - Q);
			}

			// 707
			Q = 0;

			// 713
			LoadStatus(R5); // Restore status
			CLR14(); // Clear internal interrupts

			// 714

			//F = STS;

			// 715
			LoadMask(R6); // Restore MASK

			//716 - If interrupts are disabled, disable interrupts in PIC
			if (!PONI)
			{
				// Pic.IOF();
			}

			// 716: APIE1

			ushort A = Q;
			return A;
#else


            ushort retval = (ushort)IIC;


            // Norsk Data ND-06.026.1 EN ND-110 Functional Description, page 48
            // "When the Internal Interrupt Code is read, the IID register bit is reset"

            //// Clear interrupt that vector points to
            //if (IIC > 0)
            //{
            //	IID = IID & (ushort)~(1 << IIC);
            //}
            IIC = 0;
            IID = 0;

            checkit = true;

            return retval;
#endif
        }

        #endregion IIC


        #region Microcode helper routines

        /// <summary>
        /// SUBROUTINE USED BY TRR PID AND TRR PIE TO TRANSLATE TO PIC-FORMAT
        /// </summary>
        /// <param name="v"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        private ushort PicFM(ushort q)
        {
            // 1133 PICFM
            ushort scratch = (ushort)((q & 0b0011_1100) >> 1);

            // 1135
            ushort F1 = (ushort)(q & 1 << 7);  // Check for bit 15

            //
            ushort F2 = (ushort)(q & 1 << 6); // Check for bit 14

            if (F1 != 0)
            {
                // 1136
                scratch = (ushort)(scratch | 1); // ?DEBUG
            }

            // 1137: PICF2
            // Rotate rigth
            scratch = (ushort)((scratch >> 1) | ((scratch & 1) << 15));

            if (F2 == 0)
            {
                return scratch;
            }

            // 1140
            scratch = (ushort)(scratch | 0b0001_0010_1111_1100_0000);  // oct 77760

            // 1141
            return scratch;
        }

        /// <summary>
        ///  Clear internal interrupts
        /// </summary>
        private void CLR14()
        {
            //1131
            ushort R1 = 0b0011_1111_1111_0000;

            // 1132
            //  PIC.CLRMB(R1)
        }

        #endregion Microcode helper routines

        #region Helper
        ushort Swap(ushort A)
        {
            return (ushort)(((A >> 8) & 0xFF) | ((A & 0xFF) << 8));
        }

        #endregion
    }
}
