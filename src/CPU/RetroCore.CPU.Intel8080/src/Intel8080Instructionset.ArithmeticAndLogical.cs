//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intel8080
{

    public partial class Intel8080Instructionset
    {

        #region ADD
        /*
			ADD* A 87
			 B 80
			 C 81
			 D 82
			 E 83
			 H 84
			 L 85
			 M 86
		*/

        /// <summary>
        /// 87
        /// </summary>
        private void ADD_A()
        {
            doAdd(_regs.A);
        }

        /// <summary>
        ///  80
        /// </summary>
        private void ADD_B()
        {
            doAdd(_regs.B);
        }

        /// <summary>
        ///  81
        /// </summary>
        private void ADD_C()
        {
            doAdd(_regs.C);
        }

        /// <summary>
        ///  82
        /// </summary>
        private void ADD_D()
        {
            doAdd(_regs.D);
        }


        /// <summary>
        ///  83
        /// </summary>
        private void ADD_E()
        {
            doAdd(_regs.E);
        }

        /// <summary>
        ///  84
        /// </summary>
        private void ADD_H()
        {
            doAdd(_regs.H);
        }

        /// <summary>
        ///  85
        /// </summary>
        private void ADD_L()
        {
            doAdd(_regs.L);
        }


        /// <summary>
        ///  86
        /// </summary>
        private void ADD_M()
        {
            uint addr = (uint)(_regs.H << 8 | _regs.L);
            byte mem = _bus.ReadMemory(addr);

            doAdd(mem);
        }

        private void doAdd(byte n)
        {
            doAddWithCarry(n, false);
        }

        #endregion ADD

        #region ADC

        /*
			ADC* A 8F
				 B 88
				 C 89
				 D 8A
				 E 8B
				 H 8C
				 L 8D
				 M 8E
		*/

        /// <summary>
        ///  8F
        /// </summary>
        private void ADC_A()
        {
            doAddWithCarry(_regs.A, _regs.CF);
        }

        /// <summary>
        ///  88
        /// </summary>
        private void ADC_B()
        {
            doAddWithCarry(_regs.B, _regs.CF);
        }

        /// <summary>
        ///  89
        /// </summary>
        private void ADC_C()
        {
            doAddWithCarry(_regs.C, _regs.CF);
        }

        /// <summary>
        ///  8A
        /// </summary>
        private void ADC_D()
        {
            doAddWithCarry(_regs.D, _regs.CF);
        }
        /// <summary>
        ///  8B
        /// </summary>
        private void ADC_E()
        {
            doAddWithCarry(_regs.E, _regs.CF);
        }

        /// <summary>
        ///  8C
        /// </summary>
        private void ADC_H()
        {
            doAddWithCarry(_regs.H, _regs.CF);
        }

        /// <summary>
        ///  8D
        /// </summary>
        private void ADC_L()
        {
            doAddWithCarry(_regs.L, _regs.CF);
        }

        /// <summary>
        /// 8E
        /// </summary>
        private void ADC_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            doAddWithCarry(mem, _regs.CF);
        }
        private void doAddWithCarry(byte n, bool carryFlag)
        {
            int carry = 0;
            if (carryFlag) carry = 1;

            _regs.A = AluAdd(n, carry);
        }


        /// <summary>
        /// ALU ADD is used by ADD and SUB instructions. Also those using carry flag
        /// </summary>
        /// <param name="n"></param>
        /// <param name="carry"></param>
        /// <returns></returns>
        byte AluAdd(int n, int carry)
        {
            int sum = _regs.A + n + carry;

            _regs.CF = (sum & 0x100) != 0;
            _regs.AC = (((_regs.A & 0xF) + (n & 0xF) + carry) & 0x10) != 0;

            if (_is8085)
            {
                // A subtraction comes here with its operand turned round, as the rule wants it.
                SetOverflowAndIndicator(_regs.A, n, sum);
            }

            SetZSP(sum);
            return (byte)sum;
        }

        /// <summary>
        /// Sets V and UI, the two flags of the 8085 Intel does not describe, after an 8-bit addition or
        /// subtraction.
        /// </summary>
        /// <remarks>
        /// Source: Newbridge Microsystems, CA80C85B data sheet, 1989, figure 8 on page 9-14 (the same in
        /// Tundra, 8000 Series Components Manual, 1996, figure 2-9 on page 2-15):
        ///  - V is the two's complement overflow of 8 and 16-bit arithmetic.
        ///  - UI is 01*02 + 01*R + 02*R, the signs of the two operands and the result. For subtraction and comparison the sign of operand 2 is turned round.
        /// Whether the logical and rotate instructions change the two is unknown; they are left alone.
        /// </remarks>
        /// <param name="first">
        /// The first operand.
        /// </param>
        /// <param name="second">
        /// The second operand, with all bits turned round for a subtraction.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        private void SetOverflowAndIndicator(int first, int second, int result)
        {
            _regs.VF = (~(first ^ second) & (first ^ result) & 0x80) != 0;
            _regs.UIF = (((first & second) | (first & result) | (second & result)) & 0x80) != 0;
        }

        #endregion

        #region SUB

        // Notes: //TODO: Verify that subtraction is correct.

        // Subtraction is performed in 2’s complement form.
        // If the result is negative, it is stored in 2’s complement form.

        /*	
			SUB* A 97
				 B 90
				 C 91
				 D 92
				 E 93
				 H 94
				 L 95
				 M 96
		*/

        /// <summary>
        /// 97
        /// </summary>
        private void SUB_A()
        {
            _regs.A = doSubWithCarry(_regs.A);
        }

        /// <summary>
        ///  90
        /// </summary>
        private void SUB_B()
        {
            _regs.A = doSubWithCarry(_regs.B);
        }

        /// <summary>
        ///  91
        /// </summary>
        private void SUB_C()
        {
            _regs.A = doSubWithCarry(_regs.C);
        }

        /// <summary>
        ///  92
        /// </summary>
        private void SUB_D()
        {
            _regs.A = doSubWithCarry(_regs.D);
        }


        /// <summary>
        ///  93
        /// </summary>
        private void SUB_E()
        {
            _regs.A = doSubWithCarry(_regs.E);
        }

        /// <summary>
        ///  94
        /// </summary>
        private void SUB_H()
        {
            _regs.A = doSubWithCarry(_regs.H);
        }

        /// <summary>
        ///  95
        /// </summary>
        private void SUB_L()
        {
            _regs.A = doSubWithCarry(_regs.L);
        }


        /// <summary>
        ///  96
        /// </summary>
        private void SUB_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            _regs.A = doSubWithCarry(mem);
        }
        #endregion SUB

        #region SBB

        /*	
			SBB* A 9F
				 B 98
				 C 99
				 D 9A
				 E 9B
				 H 9C
				 L 9D
				 M 9E
		*/

        /// <summary>
        ///  9F
        /// </summary>
        private void SBB_A()
        {
            _regs.A = doSubWithCarry(_regs.A, _regs.CF);
        }

        /// <summary>
        ///  98
        /// </summary>
        private void SBB_B()
        {
            _regs.A = doSubWithCarry(_regs.B, _regs.CF);
        }

        /// <summary>
        ///  99
        /// </summary>
        private void SBB_C()
        {
            _regs.A = doSubWithCarry(_regs.C, _regs.CF);
        }

        /// <summary>
        ///  9A
        /// </summary>
        private void SBB_D()
        {
            _regs.A = doSubWithCarry(_regs.D, _regs.CF);
        }
        /// <summary>
        ///  9B
        /// </summary>
        private void SBB_E()
        {
            _regs.A = doSubWithCarry(_regs.E, _regs.CF);
        }

        /// <summary>
        ///  9C
        /// </summary>
        private void SBB_H()
        {
            _regs.A = doSubWithCarry(_regs.H, _regs.CF);
        }

        /// <summary>
        ///  9D
        /// </summary>
        private void SBB_L()
        {
            _regs.A = doSubWithCarry(_regs.L, _regs.CF);
        }

        /// <summary>
        /// 9E
        /// </summary>
        private void SBB_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            _regs.A = doSubWithCarry(mem, _regs.CF);
        }

        private byte doSubWithCarry(byte n, bool borrowFlag = false)
        {
            int borrow = 1;
            if (borrowFlag) borrow = 0;

            // Convert n to one's complement
            ushort complement = (ushort)(~n);

            // Subtract is really an ADD using one's complement
            return AluAdd(complement, borrow);
        }

        #endregion

        #region INR - Increment Register

        /*	
		INR  A 3C
			 B 04
			 C 0C
			 D 14
			 E 1C
			 H 24
			 L 2C
			 M 34
		*/

        /// <summary>
        ///  3C
        /// </summary>
        private void INR_A()
        {
            setINRFlags(_regs.A);
            _regs.A++;
            SetZSP(_regs.A);
        }

        /// <summary>
        ///  04
        /// </summary>
        private void INR_B()
        {
            setINRFlags(_regs.B);
            _regs.B++;
            SetZSP(_regs.B);
        }

        /// <summary>
        ///  0C
        /// </summary>
        private void INR_C()
        {
            setINRFlags(_regs.C);
            _regs.C++;
            SetZSP(_regs.C);
        }

        /// <summary>
        ///  14
        /// </summary>
        private void INR_D()
        {
            setINRFlags(_regs.D);
            _regs.D++;
            SetZSP(_regs.D);
        }
        /// <summary>
        ///  1C
        /// </summary>
        private void INR_E()
        {
            setINRFlags(_regs.E);
            _regs.E++;
            SetZSP(_regs.E);
        }

        /// <summary>
        ///  24
        /// </summary>
        private void INR_H()
        {
            setINRFlags(_regs.H);
            _regs.H++;
            SetZSP(_regs.H);
        }

        /// <summary>
        ///  2C
        /// </summary>
        private void INR_L()
        {
            setINRFlags(_regs.L);
            _regs.L++;
            SetZSP(_regs.L);
        }

        /// <summary>
        /// 34
        /// </summary>
        private void INR_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);
            setINRFlags(mem);

            mem++;
            _bus.WriteMemory((uint)addr, mem);
            SetZSP(mem);
        }

        private void setINRFlags(byte n)
        {
            _regs.AC = ((n & 0x0F) == 0x0F);
            if (_is8085)
            {
                // (r) + 1: Intel, MCS-80/85 Family User's Manual, January 1983, page 5-8.
                SetOverflowAndIndicator(n, 1, n + 1);
            }
        }
        #endregion INR

        #region DCR - Decrement Register

        /*	
		DCR‡ A 3D
			 B 05
			 C 0D
			 D 15
			 E 1D
			 H 25
			 L 2D
			 M 35
		*/

        /// <summary>
        ///  3D
        /// </summary>
        private void DCR_A()
        {
            setDCRFlags(_regs.A);
            _regs.A--;
            SetZSP(_regs.A);
        }

        /// <summary>
        ///  05
        /// </summary>
        private void DCR_B()
        {
            setDCRFlags(_regs.B);
            _regs.B--;
            SetZSP(_regs.B);

        }

        /// <summary>
        ///  0D
        /// </summary>
        private void DCR_C()
        {
            setDCRFlags(_regs.C);
            _regs.C--;
            SetZSP(_regs.C);
        }

        /// <summary>
        ///  15
        /// </summary>
        private void DCR_D()
        {
            setDCRFlags(_regs.D);
            _regs.D--;
            SetZSP(_regs.D);
        }
        /// <summary>
        ///  1D
        /// </summary>
        private void DCR_E()
        {
            setDCRFlags(_regs.E);
            _regs.E--;
            SetZSP(_regs.E);
        }

        /// <summary>
        ///  25
        /// </summary>
        private void DCR_H()
        {
            setDCRFlags(_regs.H);
            _regs.H--;
            SetZSP(_regs.H);
        }

        /// <summary>
        ///  2D
        /// </summary>
        private void DCR_L()
        {
            setDCRFlags(_regs.L);
            _regs.L--;
            SetZSP(_regs.L);
        }

        /// <summary>
        /// 35
        /// </summary>
        private void DCR_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);
            setDCRFlags(mem);
            mem--;
            SetZSP(mem);
            _bus.WriteMemory((uint)addr, mem);


        }

        private void setDCRFlags(byte n)
        {
            _regs.AC = ((n & 0x0F) != 0x00);
            if (_is8085)
            {
                // (r) - 1, the 1 turned round as for every subtraction: Intel, the same page.
                SetOverflowAndIndicator(n, ~1, n - 1);
            }
        }
        #endregion DCR

        #region ANA
        /*
		ANA* A A7
			 B A0
			 C A1
			 D A2
			 E A3
			 H A4
			 L A5
			 M A6
		*/

        /// <summary>
        /// A7
        /// </summary>
        private void ANA_A()
        {
            doANA(_regs.A);
        }

        /// <summary>
        ///  A0
        /// </summary>
        private void ANA_B()
        {
            doANA(_regs.B);
        }

        /// <summary>
        ///  A1
        /// </summary>
        private void ANA_C()
        {
            doANA(_regs.C);
        }

        /// <summary>
        ///  A2
        /// </summary>
        private void ANA_D()
        {
            doANA(_regs.D);
        }


        /// <summary>
        ///  A3
        /// </summary>
        private void ANA_E()
        {
            doANA(_regs.E);
        }

        /// <summary>
        ///  A4
        /// </summary>
        private void ANA_H()
        {
            doANA(_regs.H);
        }

        /// <summary>
        ///  A5
        /// </summary>
        private void ANA_L()
        {
            doANA(_regs.L);
        }


        /// <summary>
        ///  A6
        /// </summary>
        private void ANA_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            doANA(mem);
        }

        /// <summary>
        /// The AND of ANA r, ANA M and ANI: A becomes A AND <paramref name="n"/>, CY is cleared, and AC
        /// is set as the processor at hand does it.
        /// </summary>
        /// <remarks>
        /// Source: Intel, MCS-80/85 Family User's Manual, January 1983, pages 5-9 (ANA r) and 5-10
        /// (ANA M, ANI), the same sentence for all three: "The CY flag is cleared and AC is set (8085).
        /// The CY flag is cleared and AC is set to the OR'ing of bits 3 of the operands (8080)."
        /// <para><b>The 8080 and the older manual</b></para>
        /// Intel's 8080 Microcomputer Systems User's Manual of September 1975, page 4-9, says of ANI: "The
        /// CY and AC flags are cleared." The 1983 sentence is the one that holds for the 8080: the instruction
        /// exerciser 8080EXM, whose sums were taken from a real 8080, passes its group "aluop nn" (ANI among
        /// them, with the flags in the sum) with the OR of bits 3, in the test
        /// Cpu8080Exerciser_AllInstructionGroups_Pass.
        /// </remarks>
        /// <param name="n">
        /// The value that is ANDed with the accumulator.
        /// </param>
        private void doANA(byte n)
        {
            int sum = _regs.A & n;
            SetZSP(sum);
            _regs.AC = _is8085 || ((n | _regs.A) & 0x08) != 0;

            // Update accumulator
            _regs.A = (byte)sum;

            // clear Carry			
            _regs.CF = false;
        }

        #endregion ANA

        #region XRA
        /*

		XRA* A AF
			 B A8
			 C A9
			 D AA
			 E AB
			 H AC
			 L AD
			 M AE	
		*/

        /// <summary>
        /// AF
        /// </summary>
        private void XRA_A()
        {
            doXRA(_regs.A);
        }

        /// <summary>
        ///  A8
        /// </summary>
        private void XRA_B()
        {
            doXRA(_regs.B);
        }

        /// <summary>
        ///  A9
        /// </summary>
        private void XRA_C()
        {
            doXRA(_regs.C);
        }

        /// <summary>
        ///  AA
        /// </summary>
        private void XRA_D()
        {
            doXRA(_regs.D);
        }


        /// <summary>
        ///  AB
        /// </summary>
        private void XRA_E()
        {
            doXRA(_regs.E);
        }

        /// <summary>
        ///  AC
        /// </summary>
        private void XRA_H()
        {
            doXRA(_regs.H);
        }

        /// <summary>
        ///  AD
        /// </summary>
        private void XRA_L()
        {
            doXRA(_regs.L);
        }


        /// <summary>
        ///  AE
        /// </summary>
        private void XRA_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            doXRA(mem);
        }

        private void doXRA(byte n)
        {
            int sum = _regs.A ^ n;
            SetZSP(sum);

            _regs.A = (byte)sum;

            // Clear AC and Carry
            _regs.AC = false;
            _regs.CF = false;
        }

        #endregion XRA

        #region ORA
        /*
		 * 
		ORA* A B7
			 B B0
			 C B1
			 D B2
			 E B3
			 H B4
			 L B5
			 M B6
		*/

        /// <summary>
        /// B7
        /// </summary>
        private void ORA_A()
        {
            doORA(_regs.A);
        }

        /// <summary>
        ///  B0
        /// </summary>
        private void ORA_B()
        {
            doORA(_regs.B);
        }

        /// <summary>
        ///  B1
        /// </summary>
        private void ORA_C()
        {
            doORA(_regs.C);
        }

        /// <summary>
        ///  B2
        /// </summary>
        private void ORA_D()
        {
            doORA(_regs.D);
        }


        /// <summary>
        ///  B3
        /// </summary>
        private void ORA_E()
        {
            doORA(_regs.E);
        }

        /// <summary>
        ///  B4
        /// </summary>
        private void ORA_H()
        {
            doORA(_regs.H);
        }

        /// <summary>
        ///  B5
        /// </summary>
        private void ORA_L()
        {
            doORA(_regs.L);
        }


        /// <summary>
        ///  B6
        /// </summary>
        private void ORA_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            doORA(mem);
        }

        private void doORA(byte n)
        {
            int sum = _regs.A | n;
            SetZSP(sum);

            _regs.A = (byte)sum;

            // Clear AC and Carry
            _regs.AC = false;
            _regs.CF = false;
        }

        #endregion ORA

        #region CMP

        /*	
		CMP* A BF
			 B B8
			 C B9
			 D BA
			 E BB
			 H BC
			 L BD
			 M BE
		*/

        /// <summary>
        ///  BF
        /// </summary>
        private void CMP_A()
        {
            doCMP(_regs.A);
        }

        /// <summary>
        ///  B8
        /// </summary>
        private void CMP_B()
        {
            doCMP(_regs.B);
        }

        /// <summary>
        ///  B9
        /// </summary>
        private void CMP_C()
        {
            doCMP(_regs.C);
        }

        /// <summary>
        ///  BA
        /// </summary>
        private void CMP_D()
        {
            doCMP(_regs.D);
        }
        /// <summary>
        ///  BB
        /// </summary>
        private void CMP_E()
        {
            doCMP(_regs.E);
        }

        /// <summary>
        ///  BC
        /// </summary>
        private void CMP_H()
        {
            doCMP(_regs.H);
        }

        /// <summary>
        ///  BD
        /// </summary>
        private void CMP_L()
        {
            doCMP(_regs.L);
        }

        /// <summary>
        ///  BE
        /// </summary>
        private void CMP_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            byte mem = _bus.ReadMemory((uint)addr);

            doCMP(mem);
        }

        private void doCMP(byte n)
        {
            // Do the subtract math, but dont update A register
            doSubWithCarry(n, false);
        }
        #endregion

        ///////////////////
        // 16 Bit
        ///////////////////

        #region DAD - Double Add
        /*		
		DAD† B 09
			 D 19
			 H 29
			 SP 39
		*/

        /// <summary>
        /// 09
        /// </summary>
        void DAD_B()
        {
            AddToHl(_regs.B << 8 | _regs.C);
        }

        /// <summary>
        /// 19
        /// </summary>
        void DAD_D()
        {
            AddToHl(_regs.D << 8 | _regs.E);
        }

        /// <summary>
        /// 29
        /// </summary>
        void DAD_H()
        {
            AddToHl(_regs.H << 8 | _regs.L);
        }

        /// <summary>
        /// 39
        /// </summary>
        void DAD_SP()
        {
            AddToHl(_regs.SP);
        }

        /// <summary>
        /// Adds a register pair to HL. On the 8085 V is set too, as for all 16-bit arithmetic (see
        /// <see cref="SetOverflowAndIndicator"/>). What DAD does to UI is unknown, and it is left alone.
        /// </summary>
        /// <param name="pair">
        /// The value of the register pair.
        /// </param>
        private void AddToHl(int pair)
        {
            int hl = _regs.H << 8 | _regs.L;
            int sum = hl + pair;

            _regs.H = (byte)(sum >> 8);
            _regs.L = (byte)sum;
            _regs.CF = sum > 0xffff;
            if (_is8085)
            {
                _regs.VF = (~(hl ^ pair) & (hl ^ sum) & 0x8000) != 0;
            }
        }

        #endregion

        #region INX - Increment Index Register Pair
        /*
		INX B 03
			D 13
			H 23
			SP 33
		*/


        /// <summary>
        /// 03
        /// </summary>
        void INX_B()
        {
            int sum = (_regs.B << 8) | (_regs.C);
            sum++;

            _regs.B = (byte)(sum >> 8);
            _regs.C = (byte)sum;
            SetIndicatorOfPair(sum);
        }

        /// <summary>
        /// 13
        /// </summary>
        void INX_D()
        {
            int sum = (_regs.D << 8) | (_regs.E);
            sum++;

            _regs.D = (byte)(sum >> 8);
            _regs.E = (byte)sum;
            SetIndicatorOfPair(sum);
        }

        /// <summary>
        /// 23
        /// </summary>
        void INX_H()
        {
            int sum = (_regs.H << 8) | (_regs.L);
            sum++;

            _regs.H = (byte)(sum >> 8);
            _regs.L = (byte)sum;
            SetIndicatorOfPair(sum);

        }

        /// <summary>
        /// 33
        /// INX SP (Increment Stack Pointer) is a one-byte instruction in the 8080 and 8085 microprocessors that increments the value of the stack pointer (SP) by one. 
        /// </summary>
        void INX_SP()
        {
            int sum = _regs.SP + 1;
            _regs.SP = (ushort)sum;
            SetIndicatorOfPair(sum);
        }

        #endregion INX

        #region DCX - Decrement Index Register Pair
        /*
		DCX B 0B
			D 1B
			H 2B
			SP 3B
		*/

        /// <summary>
        /// 0B
        /// </summary>
        void DCX_B()
        {
            int sum = (_regs.B << 8) | (_regs.C);
            sum--;

            _regs.B = (byte)(sum >> 8);
            _regs.C = (byte)sum;
            SetIndicatorOfPair(sum);
        }

        /// <summary>
        /// 1B
        /// </summary>
        void DCX_D()
        {
            int sum = (_regs.D << 8) | (_regs.E);
            sum--;

            _regs.D = (byte)(sum >> 8);
            _regs.E = (byte)sum;
            SetIndicatorOfPair(sum);
        }

        /// <summary>
        /// 2B
        /// </summary>
        void DCX_H()
        {
            int sum = (_regs.H << 8) | (_regs.L);
            sum--;

            _regs.H = (byte)(sum >> 8);
            _regs.L = (byte)sum;
            SetIndicatorOfPair(sum);

        }

        /// <summary>
        /// 3B
        /// DCX SP 
        /// </summary>
        void DCX_SP()
        {
            int sum = _regs.SP - 1;
            _regs.SP = (ushort)sum;
            SetIndicatorOfPair(sum);
        }

        /// <summary>
        /// Sets UI after INX or DCX on the 8085: the overflow indicator of INX and the underflow
        /// indicator of DCX (Newbridge Microsystems, CA80C85B data sheet, 1989, page 9-14). That this
        /// means the pair wraps round is worked out: for signed numbers there is V.
        /// </summary>
        /// <param name="result">
        /// The pair plus or minus one, before it is cut to 16 bits.
        /// </param>
        private void SetIndicatorOfPair(int result)
        {
            if (_is8085)
            {
                _regs.UIF = (result & 0x10000) != 0;
            }
        }
        #endregion DCX

        #region Extended Instruction - 16 bit DSUB
        /*
		[DSUB] [08]
		 */

        /// <summary>
        /// 08
        /// DSUB, 8085 only: HL less BC.
        /// </summary>
        /// <remarks>
        /// It changes Z, S, P, CY, AC, UI and V (Newbridge Microsystems, CA80C85B data sheet, 1989,
        /// table 9 on page 9-15), but the page does not say how for a 16-bit result. Used here is
        /// Intel's wording for any result (MCS-80/85 Family User's Manual, January 1983, page 5-3): Z
        /// and P look at all its bits, AC is the carry out of bit 3. That is worked out.
        /// </remarks>
        void DSUB()
        {
            int hl = _regs.H << 8 | _regs.L;
            // Subtracting is adding the operand with all bits turned round, and 1.
            int turned = ~(_regs.B << 8 | _regs.C) & 0xFFFF;
            int sum = hl + turned + 1;
            byte high = (byte)(sum >> 8);
            byte low = (byte)sum;

            _regs.H = high;
            _regs.L = low;
            _regs.ZF = (high | low) == 0;
            _regs.SF = (high & 0x80) != 0;
            _regs.PF = CalcParity((byte)(high ^ low), 8);
            _regs.AC = (((hl & 0xF) + (turned & 0xF) + 1) & 0x10) != 0;
            _regs.CF = (sum & 0x10000) == 0;
            SetOverflowAndIndicator(hl >> 8, turned >> 8, high);
        }
        #endregion Extended Instruction - DSUB

        ///////////////////
        // END of 16 bit
        ///////////////////

        #region Rotate		

        // Reference for the strange mnemonnics (that is oposite of what one should believe)
        // https://retrocomputing.stackexchange.com/questions/24782/why-are-the-intel-8080s-rotate-instructions-called-opposite-to-intuition

        /*
		RLC  07
		RRC  0F
		RAL  17
		RAR  1F
		[ARHL] [10]
		[RDEL] [18]
		*/


        /// <summary>
        /// 07
        /// RLC (Rotate Accumulator Left)
        /// Rotate the content of the register A left one bit.
        /// Rotate A7 into A0 and into the carry flip flop
        /// </summary>
        /// 
        void RLC()
        {
            byte tmpA = _regs.A;
            _regs.A = ((byte)((tmpA << 1) | ((tmpA >> 7) & 0x01)));
            _regs.CF = (tmpA & 0x80) != 0;

        }

        /// <summary>
        /// 0F
        /// RLC (Rotate Accumulator Right)
        /// Rotate the content of the register A right one bit.
        /// Rotate A0 into A7 and into the carry flip flop
        /// </summary>
        void RRC()
        {
            byte tmpA = _regs.A;
            _regs.A = ((byte)((tmpA >> 1) | (tmpA & 0x01) << 7));
            _regs.CF = (tmpA & 0x01) != 0;

        }

        /// <summary>
        /// 17
        /// RAL (Rotate Accumulator Left Through Carry)
        /// Rotate the content of the register A left one bit.
        /// Rotate the content of carry flip-flop onto A0
        /// Rotate A7 into the carry flip-flop
        /// </summary>
        void RAL()
        {
            int carry = 0;
            if (_regs.CF) carry = 1;

            byte tmpA = _regs.A;
            _regs.A = (byte)((tmpA << 1) | carry);
            _regs.CF = (tmpA & 0x80) != 0;
        }


        /// <summary>
        /// 1F
        /// RAR (Rotate Accumulator Right Through Carry)
        /// Rotate the content of the register A right one bit.
        /// Rotate the content of carry flip-flop onto A7
        /// Rotate A0 into the carry flip-flop
        /// </summary>
        void RAR()
        {
            int carry = 0;
            if (_regs.CF) carry = 1;

            byte tmpA = _regs.A;
            _regs.A = (byte)((tmpA >> 1) | (carry << 7));
            _regs.CF = (tmpA & 0x01) != 0;

        }

        /// <summary>
        /// 10
        /// ARHL, 8085 only: shift HL right one bit. The sign stays and L0 goes into carry.
        /// </summary>
        void ARHL()
        {
            int hl = _regs.H << 8 | _regs.L;

            _regs.CF = (hl & 1) != 0;
            hl = (hl >> 1) | (hl & 0x8000);
            _regs.H = (byte)(hl >> 8);
            _regs.L = (byte)hl;
        }

        /// <summary>
        /// 18
        /// RDEL, 8085 only: rotate DE left one bit through carry.
        /// </summary>
        /// <remarks>
        /// It changes CY and V (Newbridge Microsystems, CA80C85B data sheet, 1989, table 9 on page
        /// 9-15). When V is set is not said there; the overflow of doubling DE is worked out.
        /// </remarks>
        void RDEL()
        {
            int de = _regs.D << 8 | _regs.E;
            int rotated = (de << 1) | (_regs.CF ? 1 : 0);

            _regs.D = (byte)(rotated >> 8);
            _regs.E = (byte)rotated;
            _regs.CF = (rotated & 0x10000) != 0;
            _regs.VF = ((de ^ rotated) & 0x8000) != 0;
        }

        #endregion Rotate		

        #region Immediate
        /*
		ADI b C6
		ACI b CE
		SUI b D6
		SBI b DE
		ANI b E6
		XRI b EE
		ORI b F6
		CPI b FE
		[LDHI b][28]
		[LDSI b][38]
		*/

        /// <summary>
        /// C6
        /// ADI (Add Immediate)
        /// </summary>
        void ADI()
        {
            doAdd((byte)_regs.fetched!.OpcodeArgument);
        }


        /// <summary>
        /// CE
        /// ACI (Add Immediate with Carry)
        /// </summary>
        void ACI()
        {
            doAddWithCarry((byte)_regs.fetched!.OpcodeArgument, _regs.CF);
        }


        /// <summary>
        /// D6
        /// SUI (Subtract Immediate)
        /// </summary>
        void SUI()
        {
            _regs.A = doSubWithCarry((byte)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// DE
        /// SBI (Subtract Immediate with Borrow)
        /// </summary>
        void SBI()
        {
            _regs.A = doSubWithCarry((byte)_regs.fetched!.OpcodeArgument, _regs.CF);
        }


        /// <summary>
        /// E6
        /// ANI (AND Immediate) 
        /// </summary>
        void ANI()
        {
            doANA((byte)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// EE		
        /// XRI (XOR Immediate)
        /// </summary>
        void XRI()
        {
            doXRA((byte)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// F6
        /// ORI (OR Immediate)
        /// </summary>
        void ORI()
        {
            doORA((byte)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// FE
        /// CPI (Compare Immediate)
        /// </summary>
        void CPI()
        {
            doCMP((byte)_regs.fetched!.OpcodeArgument);
        }


        /// <summary>
        /// 28
        /// LDHI b, 8085 only: load DE with HL plus the byte.
        /// </summary>
        void LDHI()
        {
            LoadDe((_regs.H << 8 | _regs.L) + (int)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// 38
        /// LDSI b, 8085 only: load DE with SP plus the byte.
        /// </summary>
        void LDSI()
        {
            LoadDe(_regs.SP + (int)_regs.fetched!.OpcodeArgument);
        }

        private void LoadDe(int value)
        {
            _regs.D = (byte)(value >> 8);
            _regs.E = (byte)value;
        }


        #endregion Immediate
        #region Specials
        /*
		DAA* 27
		CMA 2F
		STC 37
		CMC 3F
		*/

        /// <summary>
        /// 27
        ///
        /// DAA (Decimal Adjust Accumulator) is a one-byte instruction in the 8080 and 8085 microprocessors that adjusts the value of the accumulator (A)
        /// to conform to the binary-coded decimal (BCD) format.
        ///
        /// DAA is used when adding decimal numbers. It is the only instruction whose function requires use of the auxiliary carry flag.
        /// In multi-byte arithmetic operations, the DAA instruction typically is coded immediately after the arith-
        /// metic instruction so that the auxiliary carry flag is not altered unintentionally.
        /// </summary>
        void DAA()
        {

            // DAA operates as follows: 
            // 
            // 1.If the least significant four bits of the accumulator have a value greater than nine, or if the auxiliary
            // carry flag is ON, DAA adds six to the accumulator,
            // 
            // 2.If the most significant four bits of the accumulator have a value greater than nine, or if the carry
            // flag is ON, DAA adds six to the most significant four bits of the accumulator.


            byte lsb = (byte)(_regs.A & 0x0F);
            byte msb = (byte)(_regs.A >> 4);

            byte tmpa = 0;
            bool saveCarry = _regs.CF;

#if _not_sure_why_i_put_this_in_but_its_wrong_
			if ((_cpuType != Cpu8080.CpuType.Cpu8080) && _regs.VF)
			{
				//TODO: Validate
				// 8085 + VF 

				if ((_regs.AC | (_regs.A & 0xf) > 9)) { tmpa -= 6; _regs.AC = true; }
				if ((_regs.CF) | (_regs.A > 0x99)) { tmpa -= 0x60; _regs.CF = true; }
			}
			else
#endif
            {

                if ((_regs.AC || (_regs.A & 0xf) > 9))
                {
                    tmpa |= 6;
                }

                if (
                    (_regs.CF) ||
                    ((_regs.A & 0xF0) > 0x90) ||
                    ((_regs.A & 0xF0) >= 0x90) && ((_regs.A & 0x0F) > 9)
                    )
                {
                    tmpa |= 0x60;
                    saveCarry = true;

                }
            }

            // Not settled, 8085 only: what DAA does to V and UI. The correction goes through the adder
            // of ADD, so the two come out as for the addition of 0x00, 0x06, 0x60 or 0x66. No printed
            // page says so: figure 8 on page 9-14 of the CA80C85B data sheet (Newbridge Microsystems,
            // 1989) gives V for "8 and 16-bit arithmetic operations" without a list of instructions,
            // and Intel's MCS-80/85 Family User's Manual (January 1983, page 5-9) does not know the two
            // flags. The adder is used because the manual describes DAA as two additions of 6 ("6 is
            // added to the accumulator"); leaving the two flags alone would be as good a guess.
            doAddWithCarry(tmpa, false);

            SetZSP(_regs.A);
            _regs.CF = saveCarry;
        }

        /// <summary>
        /// 2F
        /// CMA (not)
        /// </summary>
        void CMA()
        {
            _regs.A = (byte)~_regs.A;
        }

        /// <summary>
        /// 37
        /// STC
        /// </summary>
        void STC()
        {
            _regs.CF = true;
        }

        /// <summary>
        /// 3F
        /// </summary>
        void CMC()
        {
            _regs.CF = !_regs.CF;
        }

        #endregion Specials
    }


}
