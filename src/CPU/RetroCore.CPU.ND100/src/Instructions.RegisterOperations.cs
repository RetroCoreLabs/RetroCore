//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using Microsoft.VisualBasic;


// Status:
//	Implemented: Register Operation Instruction (ROP)
//  Implemented: Register Operation Instruction (EXT, RDIV,RMPY)

// Missing:
// * Test code for Register Operation Instruction (EXT)
// * Test code for Register Operation Instruction (RDIV), also test negative numbers
// * Test code for Register Operation Instruction (RMPY)



namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Detailed description

        /*

		The register operation instructions specify operations between any two general registers; a source register {sr) and a destination register (dr).
		Instructions may consist of the parts:

			<register operation> <sub-instruction> <sr> <dr>

		There are eleven basic register operations belonging to the two groups:

			ROP register operations (see Section 3.2.2.3.1)
			EXTended register operation instructions (see Section 3.2.2.3.2)

		In addition, there are two instructions for accessing single registers outside current program level {see Section 3.3.3) and two instructions
		for accessing a whole register block outside current program level (see Section 3.3.2).

		Only the ROP instructions have sub-instructions.


		The ROP register instructions are:
			RADD		Register addition, dr <- +sr						Code: 146 000
			RSUB		Register subtraction, dr <- —dr — sr				Code: 146 600
			RAND		Register logical AND, dr <- dr sr					Code: 144 400
			RORA		Register logical OR, dr <- dr V sr					Code: 145 500
			REXO		Register logical exclusive OR, dr < dr V sr
						[V REXO]											Code: 145000
			SWAP		Register exchange,‘sr <— dr and dr <- sr			Code: 144 000
			COPY		Register transfer, dr + sr							Code: 146 100


		The EXTended register instructions are:
			RMPY		Integer inter-register multiply, AD <- dr * sr		Code: 141 200
			RDIV		Integer inter-register divide
						AD/<sr> —> A <- (Quotient) and D <- (Remainder)		Code: 141 600
			EXR			Execute register, Instruction register <- sr		Code: 140 600
			MIX3		Multiply index by 3, X <- ((A) — 1) *3				Code: 143 200


		The source registers <sr> are specified as follows:
			SD	D register as source			Code: 10
			SP	Program counter as source		Code: 20
			SB	B register as source			Code: 30
			SL	L register % as source			Code: 40
			SA	A register as source			Code: 50
			ST	T register as source			Code: 60
			SX	X register as source			Code: 70

			If no source register is specified, zero will be taken as the source register.


		The destination registers <dr> are specified as follows:

			DD	D register as destination		Code: 1
			DP	Program counter as destination	Code: 2
			DB	B register as destination		Code: 3
			DL	L register as destination		Code: 4
			DA	A register as destination		Code: 5
			DT	T register as destination		Code: 6
			DX	X register as destination		Code: 7



		+-----------+-----+---+---+-----+-----+-------+-------+
		|15  -   11 | 10  | 9 | 8 |  7  |  6  | 5-4-3 | 2-1-0 |
		+-----------+-----+---+---+-----+-----+-------+-------+
		|   rop     | rad | C | I | CM1 | CLD |  sr   |  dr   |
		+-----------+-----+---+---+-----+-----+-------+-------+

		The instruction decodes bits 0-10 as:
			Source and Destination Register (bits 0-5):

			Bits 0-2 specify one out of seven registers to be the destination register. The destination register will be loaded with the result of the ROP instruction.

			dr = 0: Normally, a no operation instruction, except that the carry indicator will be reset if RAD = 1.

			Bits 3-5 specify one out of seven registers containing the value to be used as the source register operand.

			sr=0: Produces a source value equal to zero.


		Subinstructions (bits 6-10):
			CLD = 1: Clear destination register before operation. If the source and the destination register are the same, the register as source is not cleared.
			CM1 = 1: Use complement (one's complement) of source register as operand. The source register remains unchanged.


		Bits 8 and 9 are decoded in two different ways, depending on whether the RAD bit is zero or one.

			RAD = 1: Add source to destination.
			-----------------------------------

			When RAD = 1, bits C and I are decoded as follows:

				C=1, I=0: Also add old carry to destination, ADC.
				C=0, 1=1: Also add 1 to destination, AD1.

			It is not possible to both add previous carry and to add 1 in the same ROP instruction. (If this is attempted, 1 will be added regardless of the status of the carry indicator.)

			RAD = 0: Binary register operations.
			------------------------------------

			The C and I bits are decoded as follows:

				C=0, I=0: Register swap, destination and source exchanged, SWAP
				C=0, 1=1: Logical and, RAND
				C=1, I=0: Logical Exclusivce or, REX0
				C=1, 1=1: Logical inclusive or, RORA


		If RAD = 1, the overflow and carry indicators are set according to the same rules as apply for ADD: if RAD = 0, the overflow and carry indicators remain unchanged.


		Exclusive ROP Mnemonics
		-----------------------

		The following groups of ROP mnemonics are mutually exclusive, i.e., only one may be used in a ROP instruction.
			(SD, SP, SB, SL, SA, ST, SX)

		Only one source register must be specified.
			(DD, DP, DB, DL, DA, DT, DX)

		Only one destination register must be specifed.
			(ADC, AD1)


		Both 1 and old carry cannot be added in the same instruction.
			(RADD, RSUB, SWAP, RAND, REXQO, RORA, COPY)

		Add 1 or add carry may not be used together with the binary register operations.
			(RSUB, CM1, ADC, AD1)

		RSUB uses CM1 and AD1.

		Specifying ROP Instructions
		---------------------------

		The recommended way to specify ROP instructions is to use the following mnemonics which will be correctly translated by the assembly language.

			RADD, dr+<dr + sr Register addition
			RSUB, dr<dr —sr Register subtraction
			RAND, dr<dr sr Register logical AND
			RORA, dr«—drVsr Register logical OR
			REXO, dr<drVsr Register logical exclusive OR
			SWAP, dr <—sr Register logical exclusive OR
			COPY, dr < sr Register transfer

		Note that all of the ROP instruction is included in all of the above mentioned mnemonics.

		The assembly language will also permit use of the following combined mnemonics:

			CM2 = CM1 AD1		Two’s complement
			EXIT = COPY SL DP	Return from subroutine
			RCLR = COPYO		Register clear
			RINC = RADD AD1		Registerincrement
			RDCR = RADD CM1		Register decrement

		The mnemonics RCLR, RINC and RDCR shouid be followed only by the destination register specifications.


		During Fetch, the decoded opcode sets these values to be used here

		di.roRAD = (byte)((di.opcode >> 10) & 0x01); // 10
		di.roC = (byte)((di.opcode >> 9) & 0x01); // 9
		di.roI = (byte)((di.opcode >> 8) & 0x01); // 8
		di.roCM1 = (byte)((di.opcode >> 7) & 0x01); // 7
		di.roCLD = (byte)((di.opcode >> 6) & 0x01); // 6

		di.roSrc = (ROPRegister)((di.opcode >> 3) & 0x07); // Bit 5-3
		di.roDst = (ROPRegister)(di.opcode & 0x07); // Bit 2-0

		*/

        #endregion Detailed description


        #region Register Operation Instruction (ROP)

        /// <summary>
        /// RADD - Register addition
        /// 
        /// dr &lt;- +sr
        /// 
        /// Code: 146 000
        /// </summary>
        void RADD()
        {
            doROP();
        }

        /// <summary>
        /// RSUB - Register subtraction,
        ///
        /// dr &lt;- —dr — sr
        /// 
        /// Code: 146 600
        /// </summary>
        void RSUB()
        {
            doROP();
        }

        /// <summary>
        /// RAND - Register logical AND
        ///
        /// dr &lt;- dr sr
        /// 
        /// Code: 144 400
        /// </summary>
        void RAND()
        {
            doROP();
        }

        /// <summary>
        /// RORA
        /// Register logical OR, dr &lt;- dr V sr
        /// Code: 145 500
        /// </summary>
        void RORA()
        {
            doROP();
        }

        /// <summary>
        /// REXO - Register logical exclusive OR
        /// 
        /// dr &lt; dr V sr
        /// [V REXO]
        /// 
        /// Code: 145000
        /// </summary>
        void REXO()
        {
            doROP();
        }

        /// <summary>
        /// SWAP - Register exchange
        /// 
        /// sr &lt;— dr and dr &lt;- sr
        /// 
        /// Code: 144 000
        /// </summary>
        void SWAP()
        {
            doROP();
        }

        /// <summary>
        /// COPY - Register transfer
        /// 
        /// dr + sr
        /// 
        /// Code: 146 100
        /// </summary>
        void COPY()
        {
            doROP();
        }


        #region Actual ROP calculations
        private void doROP()
        {
            // The L register put into P by the add and copy family (EXIT = COPY SL DP) is a return
            // from a subroutine: tell the debugger's call stack, as JMP does for a jump to L.
            if ((cpu.CallStack != null) && (regs.fetched.roRAD != 0) && (regs.fetched.roSrc == ROPRegister.L) && (regs.fetched.roDst == ROPRegister.P))
                cpu.CallStackRules.ReportReturnThroughLink();
            if (regs.fetched.roRAD == 0)
            {
                doBinaryRegisterOperations();

            }
            else
            {
                doAddSourceToDestination();
            }

        }



        private void doAddSourceToDestination()
        {

            // NO `roDst != Invalid` guard: the RASK RADD/RSUB microcode is a flat 16-entry jump table
            // (CS 007460-007473) with NO dr==0 special case. Every entry runs the SAME ALU add and
            // `STS,EA` (CRY->C, OVF->Q, OVF\/O->O) regardless of dr; a dr=0 only discards the register
            // write (SetRopRegister(Invalid) is a no-op). The ND-100 manual's "dr=0 -> reset carry, else
            // no operation" is WRONG for the ND-110 silicon: oracle-confirmed, RADD dr=0 KEEPS C from the
            // ALU carry-out and sets O/Q from the REAL overflow - e.g. AD1 sr=A(0x7FFF) dr=0 computes
            // 0x7FFF+1 = 0x8000, a genuine signed overflow, so O=Q=1. RetroCore used to force C:=0 and skip
            // the add entirely, which diverged from the oracle on all 12 dr=0 register-class cases. Running
            // the add and discarding the write reproduces the oracle (its extra dr=0 memory read is an
            // implementation artifact not present in the microcode, and is trace-subsequence-compatible).
            {
                ushort source_value = (ushort)GetRopRegister(regs.fetched.roSrc);
                ushort dest_value = (ushort)GetRopRegister(regs.fetched.roDst);
                ushort carry_value = 0;
                int result = 0;

#if false // (_NEW_)

				if (regs.currentRegisters.STS.C)
					carry_value = 1;

				

				byte ropCommand = (byte)(regs.decodedOpCode.roC << 3 | regs.decodedOpCode.roI << 2 | regs.decodedOpCode.roCM1 << 1 | regs.decodedOpCode.roCLD);



				switch (ropCommand)
				{
					case 0: // RADD
						result = doAdd((ushort)dest_value, (ushort)source_value, 0);
						break;
					case 1: // RADD CLD
						result = source_value;						
						break;

					case 2: // RADD CM1
						result = doAdd((ushort)dest_value, (ushort)~source_value, 0);
						break;

					case 3: // RADD CM1 CLD
						result = (ushort)~source_value;
						break;

					case 4: // RADD AD1
						result = doAdd((ushort)dest_value, (ushort)source_value, 1);
						break;
					case 5: // RADD AD1 CLD
						result = doAdd(0, (ushort)source_value, 1);
						break;

					case 6: // RADD AD1 CM1
						result = doAdd((ushort)dest_value, (ushort)~source_value, 1);
						break;
					case 7: // RADD AD1 CM1 CLD
						result = doAdd(0, (ushort)~source_value, 1);
						break;

					case 8: // RADD ADC 
						result = doAdd((ushort)dest_value, (ushort)source_value, carry_value);
						break;
					case 9: // RADD ADC CLD
						result = doAdd(0, (ushort)source_value, (ushort)carry_value);						
						break;

					case 10: // RADD ADC CM1 
						result = doAdd((ushort)dest_value, (ushort)~source_value, carry_value);
						break;
					case 11: // RADD ADC CM1 CLD
						result = doAdd(0, (ushort)~source_value, carry_value);
						break;
				}

				SetRopRegister(regs.decodedOpCode.roDst, (ushort)result); ;
#else

                // Use complement (one's complement) of source register as operand. The source register remains unchanged.
                if (regs.fetched.roCM1 == 1)
                {

                    source_value = (ushort)~source_value; // SIIH CRASHES IF THIS IS CAST TO SHORT // TODO: Verify why + ADD TEST CODE


                }

                // CLD=1 Zero is used instead of destination register
                if (regs.fetched.roCLD == 1)
                {
                    dest_value = 0;
                }

                // Special handling of C and I registers
                if ((regs.fetched.roC == 1) && (regs.fetched.roI == 0))
                {
                    // Also add old carry to destination, ADC
                    if (regs.currentRegisters.STS.C)
                        carry_value = 1;

                }
                else if ((regs.fetched.roC == 0) && (regs.fetched.roI == 1))
                {
                    // Also add 1 to destination, AD1.
                    carry_value = 1;
                }

                result = source_value + dest_value + carry_value;


                // Store the new value
                SetRopRegister(regs.fetched.roDst, (ushort)result);

                // check for carry (ie, value is bigger than 16 bits)
                regs.currentRegisters.STS.C = ((result & 0xFFFF0000) != 0);

                // Check for overflow

                // Check if bit 15 in the source and destination register differs
                int bit15differs_1 = (source_value & (1 << 15)) ^ (dest_value & (1 << 15));

                // Check if bit 15 in the dest_value differs from new result
                int bit15differs_2 = (dest_value & (1 << 15)) ^ (result & (1 << 15));

                if ((bit15differs_1 == 0) && (bit15differs_2 != 0))
                {
                    regs.currentRegisters.STS.O = true; // Static overflow
                    regs.currentRegisters.STS.Q = true; // Dynamic overflow
                }
                else
                {
                    //regs.currentRegisters.STS.O = false; // Static overflow (DONT CLEAR)
                    regs.currentRegisters.STS.Q = false;
                }

#endif
            }
        }


        private void doBinaryRegisterOperations()
        {
            // NOTE: no `roDst != Invalid` guard here. A zero destination field is NOT special-cased away -
            // it is handled uniformly by SetRopRegister discarding writes to register 0 (the hardware
            // write-disable). This matters for SWAP, which writes BOTH registers: with dr=0 the exchange
            // still has to write the SOURCE register (oracle: `SWAP sr, 0` sets the source reg to dr's
            // value, which reads 0). For RAND/REXO/RORA (they only write dr) a dr=0 write is simply
            // discarded, i.e. the manual's "dr=0 -> no operation", exactly as the old guard produced.
            byte ropCommand = (byte)(regs.fetched.roC << 1 | regs.fetched.roI);

            ushort source_value = GetRopRegister(regs.fetched.roSrc);
            ushort dest_value = GetRopRegister(regs.fetched.roDst);


            // Use complement (one's complement) of source register as operand. The source register remains unchanged.
            if (regs.fetched.roCM1 == 1)
            {

                source_value = (ushort)~source_value;
            }

            // CLD=1 Zero is used instead of destination regiser
            if (regs.fetched.roCLD == 1)
            {
                dest_value = 0;
            }

            switch (ropCommand)
            {
                case 0: // SWAP - exchange: dr <- source, sr <- dest. A write to register 0 is discarded.
                    SetRopRegister(regs.fetched.roDst, source_value);
                    SetRopRegister(regs.fetched.roSrc, dest_value);
                    break;

                case 1: // RAND - Register AND
                    dest_value &= source_value;
                    SetRopRegister(regs.fetched.roDst, dest_value);
                    break;

                case 2: // REXO - Register XOR ... EXCEPT when CM1 is set.
                    // RASK microcode surprise (CS 007450-007453): REXO's four (CM1,CLD) sub-variants use
                    // DIFFERENT ALU functions, not one XOR with transformed operands.
                    //   CM1=0,CLD=0 -> XORAB  = dst ^ src   (plain REXO)
                    //   CM1=1,CLD=0 -> REX02 (CS 000225) ALUF,ORAB = dst | ~src   <-- OR, not XOR!
                    // i.e. REXO;CM1 is OR-of-complement (the SAME combine RORA;CM1 uses), NOT dst ^ ~src.
                    // Confirmed against the live oracle for both sr=0 (-> 0xFFFF) and a valid source
                    // (A=0x00FF,D=0x0F0F -> dst|~src = 0xFF0F, where XOR would give 0xF00F) - see
                    // REXO_CM1_Combine_MatchMicrocode. source_value already holds ~src when CM1 is set
                    // (complemented above), and CLD (dest_value forced to 0) then gives the ~src / src
                    // degenerate variants for free.
                    if (regs.fetched.roCM1 == 1)
                        dest_value |= source_value;   // dst | ~src  (ORAB via REX02)
                    else
                        dest_value ^= source_value;   // dst ^ src   (XORAB)
                    SetRopRegister(regs.fetched.roDst, dest_value);
                    break;

                case 3: // RORA
                    dest_value |= source_value;
                    SetRopRegister(regs.fetched.roDst, dest_value);
                    break;

            }
        }

        #endregion Actual ROP calculations


        #endregion Register Operation Instruction (ROP)


        #region Register Operation Instruction (EXT)

        /// <summary>
        /// RMPY - Integer inter-register multiply
        /// AD &lt;- dr * sr
        ///
        /// Format: RMPY&lt;sr&gt;&lt;dr&gt;
        /// 
        /// Code: 141 200
        ///
        /// The &lt;sr&gt; and &lt;dr&gt; fields are used to specify the two operands to be mutiplied (represented as two’s complement integers), the codes are the same as for ROP.
        /// The result is a 32 bit signed integer which will be placed in the A and D registers with the 16 most significant bits in the A register and the 16 least significant bits in the D register.
        ///
        /// Multiply source with destination.Result in double accumulator
        /// AD: = (sr)*(dr)
        /// 
        /// Affected: (A),(D), C,O,Q
        /// </summary>
        void RMPY()
        {
            int minusCnt = 0;
            short source_value = (short)GetRopRegister(regs.fetched.roSrc);
            short dest_value = (short)GetRopRegister(regs.fetched.roDst);

            // Use int for absolute values to avoid overflow when negating -32768
            int abs_src = (int)source_value;
            int abs_dst = (int)dest_value;

            if (abs_src < 0)
            {
                abs_src = -abs_src;
                minusCnt++;
            }

            if (abs_dst < 0)
            {
                abs_dst = -abs_dst;
                minusCnt++;
            }

            int result = abs_src * abs_dst; // magnitude of the product (always non-negative here)

            // STATUS FLAGS - derived from the RASK microcode, NOT from "product > 16 bits" (which was a
            // guess and is provably wrong: 0x1234*0x1234 exceeds 16 bits yet the microcode leaves C alone).
            //
            // RMPY dispatches to its OWN routine RMPY4 (CS 004350-004363), which never enters the memory
            // MPY5 path. After the 16-step multiply it tests sign(SRCE) XOR sign(DEST) at CS 004357
            // (COND,F15):
            //   * SAME SIGN (0 or 2 negative operands) -> the positive branch CS 004361 carries NO STS
            //     token, so C, O, Q and M are ALL LEFT UNCHANGED.
            //   * OPPOSITE SIGN (exactly 1 negative operand) -> RMPY3 (CS 004362) negates the 32-bit
            //     product and `STS,EA` latches the flags of the LOW-word two's-complement negation:
            //       C := carry-out of that negate (set iff the low product word == 0),
            //       Q := signed overflow of that negate (low word == 0x8000),
            //       O := O OR that overflow (sticky).
            // Verified against the live RASK oracle: 0x8000*0 -> C=1 (low word 0); 0x1234*0x1234 (same
            // sign) -> C untouched; 0*0 (same sign) -> C untouched. (opcode-generator category 5.)
            if (minusCnt == 1)
            {
                int lowWord = result & 0xFFFF;      // low word of the POSITIVE magnitude (what -Q negates)
                bool ovf = (lowWord == 0x8000);     // only 0x8000 overflows a 16-bit two's-complement negate
                regs.currentRegisters.STS.C = (lowWord == 0);           // carry-out of -Q is set iff Q == 0
                regs.currentRegisters.STS.Q = ovf;                      // dynamic overflow := this negate's OVF
                regs.currentRegisters.STS.O = regs.currentRegisters.STS.O || ovf; // static overflow is sticky
                result = -result;                   // sign-correct the product (two's complement of AD)
            }
            // else (minusCnt 0 or 2): same-sign result -> the microcode writes NO status bits; leave
            // C/O/Q/M exactly as they were.

            // set A and D registers (A = high 16 bits, D = low 16 bits of the signed 32-bit product)
            regs.currentRegisters.A = (ushort)((result >> 16) & 0xFFFF);
            regs.currentRegisters.D = (ushort)(result & 0xFFFF);
        }

        /// <summary>
        /// RDIV - Integer inter-register divide
        /// AD/&lt;sr&gt; —&gt; A&lt;- (Quotient) and D&lt;- (Remainder)
        ///
        /// Format: RDIV&lt;sr&gt;
        /// 
        /// Code: 141 600
        ///
        /// The 32 bit signed integer contained in the double accumulator AD is divided by the contents of the register in the&lt;sr&gt; fieid, with the quotient in the A register
        /// and the remainder in the D register, i.e., AD/sr = A&lt; (quotient) and D&lt;(remainder).
        /// The sign of the remainder is always equal to the sign of the dividend (AD). The destination field of the instruction is not used.
        ///
        /// If the division causes overflow, the error indicator Z is set to one.
        /// The numbers are considered as fixed point integers with the fixed point after the rightmost position.
        ///
        /// Divide double accumulator with source register.Quotient in A, remainder in D (AD= A*(sr)+ D)
        /// A:= AD/(sr)
        ///
        ///
        /// Affected: (A), (D), Z,C, O, Q
        /// </summary>
        void RDIV()
        {
            // FAITHFUL to the RASK microcode routine RDIV6 (CS 000430-000463); the C-side comment quotes
            // are from ND-110-RASK.LISTING.TXT + ...DETAILS.TXT and reconcile byte-for-byte with the live
            // RASK oracle (opcode->microcode generator RDIV cases). The successful "loop path" results are
            // UNCHANGED from before (they are what SINTRAN and ROP_Test_RDIV depend on); only the ERROR
            // paths and the negative-dividend C/O/Q flags are corrected to match the silicon.
            //
            // IMPORTANT vs the ND-06029 manual: the manual's "divide-by-zero -> A/D unchanged" is an
            // architectural ABSTRACTION. The real microcode leaves the dividend's two's-complement
            // MAGNITUDE (minus |divisor| in the A high word from the overflow pre-check) in A/D on the
            // error path. For a POSITIVE dividend the magnitude equals the original value, so "unchanged"
            // and "magnitude" coincide there - which is why the old code passed for positive dividends and
            // only diverged for negative ones. We now reproduce the microcode for BOTH signs.

            int dividend = (regs.currentRegisters.A << 16) | regs.currentRegisters.D; // signed 32-bit AD
            short divisor = (short)GetRopRegister(regs.fetched.roSrc);

            bool dividendNegative = dividend < 0;
            ushort origLow = regs.currentRegisters.D;   // low word the microcode negates (CS 000434 `-B`)

            // CS 000434 (NEGATIVE DIVIDEND branch): the routine negates the 32-bit dividend to its
            // magnitude, and `STS,EA` latches the flags of the LOW-word (D) two's-complement negation:
            //   C := carry-out of -Dlow  (set iff Dlow == 0),
            //   Q := signed overflow of that negate (Dlow == 0x8000),
            //   O := O OR that overflow (sticky).
            // This precedes the STS save (CS 000441) that brackets the divide loop, so these flags PERSIST
            // to the result on BOTH the loop and error paths. A POSITIVE dividend skips 000434 entirely, so
            // C/O/Q are left UNCHANGED (the old "RDIV never touches C" note was based on an incomplete read
            // that assumed the save/restore shielded the negate - it does not, the negate happens first).
            if (dividendNegative)
            {
                bool negOvf = (origLow == 0x8000);            // only 0x8000 overflows a 16-bit negate
                regs.currentRegisters.STS.C = (origLow == 0); // carry-out of -Dlow is set iff Dlow == 0
                regs.currentRegisters.STS.Q = negOvf;
                regs.currentRegisters.STS.O = regs.currentRegisters.STS.O || negOvf;
            }

            // Operand magnitudes. |dividend| fits in uint even for 0x80000000 (widen through long).
            uint dividendMag = (uint)(dividendNegative ? -(long)dividend : dividend);
            ushort divisorMag = (ushort)(divisor < 0 ? -divisor : divisor);
            ushort dividendMagHigh = (ushort)(dividendMag >> 16);

            // CS 000436 RDIV2 overflow PRE-CHECK: computes |dividend|_high - |divisor| and writes it back
            // into the A register (`ALUD,B`). If |dividend|_high >= |divisor| (unsigned, i.e. no borrow) OR
            // the divisor is zero, the quotient cannot fit 16 bits, so the routine branches to RDIVZ BEFORE
            // the divide loop: it only OR-sets Z (CS 000461-000462) and leaves A = (that subtract result)
            // and D = |dividend| low word. The quotient/remainder are NEVER computed on this path.
            if (divisorMag == 0 || dividendMagHigh >= divisorMag)
            {
                regs.currentRegisters.A = (ushort)(dividendMagHigh - divisorMag); // the CS 000436 ALUD,B write
                regs.currentRegisters.D = (ushort)(dividendMag & 0xFFFF);         // |dividend| low word
                regs.currentRegisters.STS.Z = true;                              // RDIVZ ORs Z (bit 3)
                cpu.CheckForInterruptSTS_Z();
                return;
            }

            // LOOP PATH (|dividend|_high < |divisor|), so the quotient magnitude fits in 16 bits. The
            // 16-step non-restoring divide computes |dividend| / |divisor|; sign fix-ups follow.
            uint quotientMag = dividendMag / divisorMag;
            uint remainderMag = dividendMag % divisorMag;

            // Quotient sign = sign(AD) XOR sign(SRCE) (CS 000433/000452); remainder sign = dividend sign
            // (CS 000456, "the sign of the remainder is always equal to the sign of the dividend").
            bool quotientNegative = dividendNegative ^ (divisor < 0);
            regs.currentRegisters.A = quotientNegative ? (ushort)(-(int)quotientMag) : (ushort)quotientMag;
            regs.currentRegisters.D = dividendNegative ? (ushort)(-(int)remainderMag) : (ushort)remainderMag;

            // CS 000457 RDIV5 SIGN CHECK sets Z on SIGNED overflow of the quotient: a positive quotient
            // must be <= 32767, a negative quotient must be >= -32768. So -32768 (magnitude 0x8000) is a
            // VALID result and does NOT set Z - unlike a naive |quotient| >= 32768 test, which is why the
            // old Math.Abs(quotient) >= 32768 was subtly wrong for the -32768 case.
            bool signedOverflow = quotientNegative ? (quotientMag > 0x8000u) : (quotientMag > 0x7FFFu);
            if (signedOverflow)
            {
                regs.currentRegisters.STS.Z = true;
                cpu.CheckForInterruptSTS_Z();
            }
        }

        /// <summary>
        /// EXR - Execute register
        ///
        /// Instruction register &lt;- sr
        /// Format: EXR&lt;sr&gt;
        /// 
        /// Code: 140 600
        /// The contents of the register specified in the &lt;sr&gt; field of the instruction are transferred to the instruction register, and the contents are then executed as an instruction.
        /// Note: If the instruction specified by the contents of &lt;sr&gt; is a memory reference instruction with relative addressing, the address will be relative to the EXR &lt;sr&gt; instruction.
        /// If the instruction specified by the contents of &lt;sr&gt;is a JPL instruction, the L register will point to the instruction after the EXR&lt;sr&gt;.
        /// Note also that it is illegal to have an EXR&lt;sr&gt; where the contents of&lt;sr&gt; is a new EXR&lt;sr&gt;.
        /// If this is attempted, the error indicator Z is set to one.
        ///
        /// Affected: (IR), registers changed by the specified instruction.
        /// </summary>
        void EXR()
        {
            ushort opCode = 0;

            if (regs.fetched.roSrc != ROPRegister.Invalid)
            {
                opCode = GetRopRegister(regs.fetched.roSrc);
            }

            FetchedInstruction fi = cpu.CreateInstruction(regs.fetched.StartAddress, opCode, true);


            if ((fi != null) && (fi.instruction != null))
            {
                if (fi.instruction.OpCode == 0xC180) // oct 140 600 (EXR)
                {
                    // Invalid to run EXR in EXR
                    regs.currentRegisters.STS.Z = true;

                    // When Z is set, trigger IRQ 14, subevel 5
                    cpu.CheckForInterruptSTS_Z();
                    return;
                }
            }
            var saveDecoded = regs.fetched;

            regs.fetchedInstructionRef = fi;
            cpu.ExecuteDecodedInstruction(fi, true);

            regs.fetchedInstructionRef = saveDecoded;

        }

        /// <summary>
        /// MIX3 - Multiply index by 3
        /// 
        /// X &lt;- ((A) — 1) *3
        /// 
        /// Format: MIX3
        /// 
        /// Code: 143 200
        ///
        /// Multiply index by 3
        /// The X register is set equal to the contents of the A register minus one multiplied by three, i.e., (X) &lt;- [(A) - 1] *3
        ///
        /// Affected: (X)
        /// </summary>
        void MIX3()
        {
            regs.currentRegisters.X = (ushort)((regs.currentRegisters.A - 1) * 3);
        }
        #endregion Register Operation Instruction (EXT)


        #region Helper functions for reading and writing ROPRegister's

        internal ushort GetRopRegister(ROPRegister register)
        {
            switch (register)
            {
                case ROPRegister.Invalid:
                    return 0;
                case ROPRegister.D:
                    return (ushort)regs.currentRegisters.D;
                case ROPRegister.P:
                    return (ushort)regs.currentRegisters.P;
                case ROPRegister.B:
                    return (ushort)regs.currentRegisters.B;
                case ROPRegister.L:
                    return (ushort)regs.currentRegisters.L;
                case ROPRegister.A:
                    return (ushort)regs.currentRegisters.A;
                case ROPRegister.T:
                    return (ushort)regs.currentRegisters.T;
                case ROPRegister.X:
                    return (ushort)regs.currentRegisters.X;
                default:
                    Debug.Assert(false);
                    break;
            }

            return 0;
        }

        internal void SetRopRegister(ROPRegister register, ushort value)
        {
            switch (register)
            {
                case ROPRegister.Invalid:
                    // Register field 0 selects NO register. On the ND-100 the write-enable for the null
                    // register is simply off, so a write to it is DISCARDED (not an error). This is the
                    // degenerate side of the ROP encoding - e.g. `SWAP` with sr=0 or dr=0 writes one half
                    // of the exchange into register 0, which the hardware drops. RetroCore used to hit the
                    // `default` Debug.Assert here and crash the SWAP; matching the oracle, it is now a no-op.
                    // (Reading register 0 still yields 0 - see GetRopRegister - so `sr=0` is a zero source.)
                    break;

                case ROPRegister.D:
                    regs.currentRegisters.D = value;
                    break;

                case ROPRegister.P:
                    regs.currentRegisters.P = value;

                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        // Symbols are with the CPU's symbol provider in this repository. As before: only a symbol
                        // that sits exactly on the address, and only a code symbol (a function or a label).
                        string sym = "";
                        if ((cpu.SymbolProvider != null) && cpu.SymbolProvider.TryResolveExactAddress(regs.currentRegisters.P, out RetroCore.Debugger.Abstractions.Symbols.SymbolEntry symbolEntry)
                            && ((symbolEntry.Kind == RetroCore.Debugger.Abstractions.Symbols.SymbolKind.Function) || (symbolEntry.Kind == RetroCore.Debugger.Abstractions.Symbols.SymbolKind.Label)))
                        {
                            sym = symbolEntry.Name;
                        }
                        if (!String.IsNullOrEmpty(sym))
                        {
                            Logger.Log($"COPY P={Numeric.Num2Str(regs.currentRegisters.P)} = {sym}  [PIL={regs.PIL} PVL={regs.PVL}]", Logger.LogLevel.CPU);
                        }
                    }

                    break;

                case ROPRegister.B:
                    regs.currentRegisters.B = value;
                    break;

                case ROPRegister.L:
                    regs.currentRegisters.L = value;
                    break;

                case ROPRegister.A:
                    regs.currentRegisters.A = value;
                    break;

                case ROPRegister.T:
                    regs.currentRegisters.T = value;
                    break;

                case ROPRegister.X:
                    regs.currentRegisters.X = value;
                    break;

                default:
                    Debug.Assert(false);
                    break;
            }
        }

        #endregion
    }
}
