//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.Intel8080
{
    // Data Transfer Instruction Group

    public partial class Intel8080Instructionset
    {

        #region MOV_A_x

        /*
		MOV A, A 7F
			A, B 78
			A, C 79
			A, D 7A
			A, E 7B
			A, H 7C
			A, L 7D
			A, M 7E
		*/

        /// <summary>
        ///  7F
        /// </summary>
        private void MOV_A_A()
        {
            _regs.A = _regs.A;
        }

        /// <summary>
        /// 78
        /// </summary>
        private void MOV_A_B()
        {
            _regs.A = _regs.B;
        }


        /// <summary>
        /// 79
        /// </summary>
        private void MOV_A_C()
        {
            _regs.A = _regs.C;
        }

        /// <summary>
        /// 7A
        /// </summary>
        private void MOV_A_D()
        {
            _regs.A = _regs.D;
        }

        /// <summary>
        /// 7B
        /// </summary>
        private void MOV_A_E()
        {
            _regs.A = _regs.E;
        }

        /// <summary>
        /// 7C
        /// </summary>
        private void MOV_A_H()
        {
            _regs.A = _regs.H;
        }

        /// <summary>
        /// 7D
        /// </summary>
        private void MOV_A_L()
        {
            _regs.A = _regs.L;
        }

        /// <summary>
        /// 7E
        /// </summary>
        private void MOV_A_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.A = _bus.ReadMemory((uint)addr);
        }

        #endregion MOV_A_x

        #region MOV_B_x

        /*
		MOV B, A 47
			B, B 40
			B, C 41
			B, D 42
			B, E 43
			B, H 44
			B, L 45
			B, M 46
		*/
        /// <summary>
        ///  47
        /// </summary>
        private void MOV_B_A()
        {
            _regs.B = _regs.A;
        }

        /// <summary>
        /// 40
        /// </summary>
        private void MOV_B_B()
        {
            _regs.B = _regs.B;
        }


        /// <summary>
        /// 41
        /// </summary>
        private void MOV_B_C()
        {
            _regs.B = _regs.C;
        }

        /// <summary>
        /// 42
        /// </summary>
        private void MOV_B_D()
        {
            _regs.B = _regs.D;
        }

        /// <summary>
        /// 43
        /// </summary>
        private void MOV_B_E()
        {
            _regs.B = _regs.E;
        }

        /// <summary>
        /// 44
        /// </summary>
        private void MOV_B_H()
        {
            _regs.B = _regs.H;
        }

        /// <summary>
        /// 45
        /// </summary>
        private void MOV_B_L()
        {
            _regs.B = _regs.L;
        }

        /// <summary>
        /// 7E
        /// </summary>
        private void MOV_B_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.B = _bus.ReadMemory((uint)addr);
        }

        #endregion MOV_B_x

        #region  MOV_C_x

        /*
		MOV C, A 4F
			C, B 48
			C, C 49
			C, D 4A
			C, E 4B
			C, H 4C
			C, L 4D
			C, M 4E
		*/
        /// <summary>
        ///  4F
        /// </summary>
        private void MOV_C_A()
        {
            _regs.C = _regs.A;
        }

        /// <summary>
        /// 48
        /// </summary>
        private void MOV_C_B()
        {
            _regs.C = _regs.B;
        }


        /// <summary>
        /// 49
        /// </summary>
        private void MOV_C_C()
        {
            _regs.C = _regs.C;
        }

        /// <summary>
        /// 4A
        /// </summary>
        private void MOV_C_D()
        {
            _regs.C = _regs.D;
        }

        /// <summary>
        /// 4B
        /// </summary>
        private void MOV_C_E()
        {
            _regs.C = _regs.E;
        }

        /// <summary>
        /// 4C
        /// </summary>
        private void MOV_C_H()
        {
            _regs.C = _regs.H;
        }

        /// <summary>
        /// 4D
        /// </summary>
        private void MOV_C_L()
        {
            _regs.C = _regs.L;
        }

        /// <summary>
        /// 4E
        /// </summary>
        private void MOV_C_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.C = _bus.ReadMemory((uint)addr);
        }

        #endregion  MOV_C_x

        #region  MOV_D_x

        /*
		MOV D, A 57
			D, B 50
			D, C 51
			D, D 52
			D, E 53
			D, H 54
			D, L 55
			D, M 56

		*/
        /// <summary>
        ///  57
        /// </summary>
        private void MOV_D_A()
        {
            _regs.D = _regs.A;
        }

        /// <summary>
        /// 50
        /// </summary>
        private void MOV_D_B()
        {
            _regs.D = _regs.B;
        }


        /// <summary>
        /// 51
        /// </summary>
        private void MOV_D_C()
        {
            _regs.D = _regs.C;
        }

        /// <summary>
        /// 52
        /// </summary>
        private void MOV_D_D()
        {
            _regs.D = _regs.D;
        }

        /// <summary>
        /// 53
        /// </summary>
        private void MOV_D_E()
        {
            _regs.D = _regs.E;
        }

        /// <summary>
        /// 54
        /// </summary>
        private void MOV_D_H()
        {
            _regs.D = _regs.H;
        }

        /// <summary>
        /// 55
        /// </summary>
        private void MOV_D_L()
        {
            _regs.D = _regs.L;
        }

        /// <summary>
        /// 56
        /// </summary>
        private void MOV_D_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.D = _bus.ReadMemory((uint)addr);
        }

        #endregion  MOV_D_x

        #region  MOV_E_x

        /*
		MOV E, A 5F
			E, B 58
			E, C 59
			E, D 5A
			E, E 5B
			E, H 5C
			E, L 5D
			E, M 5E

		*/
        /// <summary>
        ///  5F
        /// </summary>
        private void MOV_E_A()
        {
            _regs.E = _regs.A;
        }

        /// <summary>
        /// 58
        /// </summary>
        private void MOV_E_B()
        {
            _regs.E = _regs.B;
        }


        /// <summary>
        /// 59
        /// </summary>
        private void MOV_E_C()
        {
            _regs.E = _regs.C;
        }

        /// <summary>
        /// 5A
        /// </summary>
        private void MOV_E_D()
        {
            _regs.E = _regs.D;
        }

        /// <summary>
        /// 5B
        /// </summary>
        private void MOV_E_E()
        {
            _regs.E = _regs.E;
        }

        /// <summary>
        /// 5C
        /// </summary>
        private void MOV_E_H()
        {
            _regs.E = _regs.H;
        }

        /// <summary>
        /// 5D
        /// </summary>
        private void MOV_E_L()
        {
            _regs.E = _regs.L;
        }

        /// <summary>
        /// 5E
        /// </summary>
        private void MOV_E_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.E = _bus.ReadMemory((uint)addr);
        }

        #endregion  MOV_E_x

        #region  MOV_H_x

        /*
		MOV H, A 67
			H, B 60
			H, C 61
			H, D 62
			H, E 63
			H, H 64
			H, L 65
			H, M 66

		*/
        /// <summary>
        ///  67
        /// </summary>
        private void MOV_H_A()
        {
            _regs.H = _regs.A;
        }

        /// <summary>
        /// 60
        /// </summary>
        private void MOV_H_B()
        {
            _regs.H = _regs.B;
        }


        /// <summary>
        /// 61
        /// </summary>
        private void MOV_H_C()
        {
            _regs.H = _regs.C;
        }

        /// <summary>
        /// 62
        /// </summary>
        private void MOV_H_D()
        {
            _regs.H = _regs.D;
        }

        /// <summary>
        /// 63
        /// </summary>
        private void MOV_H_E()
        {
            _regs.H = _regs.E;
        }

        /// <summary>
        /// 64
        /// </summary>
        private void MOV_H_H()
        {
            _regs.H = _regs.H;
        }

        /// <summary>
        /// 65
        /// </summary>
        private void MOV_H_L()
        {
            _regs.H = _regs.L;
        }

        /// <summary>
        /// 66
        /// </summary>
        private void MOV_H_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.H = _bus.ReadMemory((uint)addr);
        }

        #endregion  MOV_H_x

        #region  MOV_L_x

        /*
		MOV L, A 6F
			L, B 68
			L, C 69
			L, D 6A
			L, E 6B
			L, H 6C
			L, L 6D
			L, M 6E

		*/
        /// <summary>
        ///  6F
        /// </summary>
        private void MOV_L_A()
        {
            _regs.L = _regs.A;
        }

        /// <summary>
        /// 68
        /// </summary>
        private void MOV_L_B()
        {
            _regs.L = _regs.B;
        }


        /// <summary>
        /// 69
        /// </summary>
        private void MOV_L_C()
        {
            _regs.L = _regs.C;
        }

        /// <summary>
        /// 6A
        /// </summary>
        private void MOV_L_D()
        {
            _regs.L = _regs.D;
        }

        /// <summary>
        /// 6B
        /// </summary>
        private void MOV_L_E()
        {
            _regs.L = _regs.E;
        }

        /// <summary>
        /// 6C
        /// </summary>
        private void MOV_L_H()
        {
            _regs.L = _regs.H;
        }

        /// <summary>
        /// 6D
        /// </summary>
        private void MOV_L_L()
        {
            _regs.L = _regs.L;
        }

        /// <summary>
        /// 6E
        /// </summary>
        private void MOV_L_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.L = _bus.ReadMemory((uint)addr);
        }

        #endregion  MOV_L_x

        #region MOV_M_x

        /*
		MOV M, A 77
			M, B 70
			M, C 71
			M, D 72
			M, E 73
			M, H 73
			M, L 75

		*/

        /// <summary>
        ///  77
        /// </summary>
        private void MOV_M_A()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.A);
        }

        /// <summary>
        /// 70
        /// </summary>
        private void MOV_M_B()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.B);
        }


        /// <summary>
        /// 71
        /// </summary>
        private void MOV_M_C()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.C);
        }

        /// <summary>
        /// 72
        /// </summary>
        private void MOV_M_D()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.D);
        }

        /// <summary>
        /// 73
        /// </summary>
        private void MOV_M_E()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.E);
        }

        /// <summary>
        /// 74
        /// </summary>
        private void MOV_M_H()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.H);
        }

        /// <summary>
        /// 75
        /// </summary>
        private void MOV_M_L()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, _regs.L);
        }

        /// <summary>
        /// 7E
        /// </summary>
        private void MOV_M_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _regs.A = _bus.ReadMemory((uint)addr);
        }

        #endregion MOV_M_x

        #region MVI_x

        /*
		MVI A, b 3E
			B, b 06
			C, b 0E
			D, b 16
			E, b 1E
			H, b 26
			L, b 2E
			M, b 36
		*/

        /// <summary>
        ///  3E
        /// </summary>
        private void MVI_A()
        {
            _regs.A = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 06
        /// </summary>
        private void MVI_B()
        {
            _regs.B = (byte)_regs.fetched!.OpcodeArgument;
        }


        /// <summary>
        /// 0E
        /// </summary>
        private void MVI_C()
        {
            _regs.C = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 16
        /// </summary>
        private void MVI_D()
        {
            _regs.D = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 1E
        /// </summary>
        private void MVI_E()
        {
            _regs.E = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 26
        /// </summary>
        private void MVI_H()
        {
            _regs.H = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 2E
        /// </summary>
        private void MVI_L()
        {
            _regs.L = (byte)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// 36
        /// </summary>
        private void MVI_M()
        {
            int addr = _regs.H << 8 | _regs.L;
            _bus.WriteMemory((uint)addr, (byte)_regs.fetched!.OpcodeArgument);
        }

        #endregion MVI_x

        #region Exchange
        /// <summary>
        /// EB
        /// XCHG (Exchange) is a one-byte instruction in the 8080 microprocessor that exchanges the values of the DE and HL register pairs. 
        /// </summary>
        void XCHG()
        {
            byte tmp = _regs.H;
            _regs.H = _regs.D;
            _regs.D = tmp;

            tmp = _regs.L;
            _regs.L = _regs.E;
            _regs.E = tmp;
        }

        #endregion Exchange

        #region LXI - Load Immediate
        /*
		LXI B, d 01
			D, d 11
			H, d 21
			SP,d 31
		*/

        /// <summary>
        /// 01
        /// LXI B (Load Immediate)
        /// </summary>
        void LXI_B()
        {
            _regs.B = (byte)((_regs.fetched!.OpcodeArgument >> 8) & 0xFF);
            _regs.C = (byte)(_regs.fetched!.OpcodeArgument & 0xFF);

        }

        /// <summary>
        /// 11
        /// LXI D (Load Immediate)
        /// </summary>
        void LXI_D()
        {
            _regs.D = (byte)((_regs.fetched!.OpcodeArgument >> 8) & 0xFF);
            _regs.E = (byte)(_regs.fetched!.OpcodeArgument & 0xFF);

        }

        /// <summary>
        /// 21
        /// LXI H (Load Immediate)
        /// </summary>
        void LXI_H()
        {
            _regs.H = (byte)((_regs.fetched!.OpcodeArgument >> 8) & 0xFF);
            _regs.L = (byte)(_regs.fetched!.OpcodeArgument & 0xFF);

        }

        /// <summary>
        /// 31
        /// LXI D (Load Immediate)
        /// </summary>
        void LXI_SP()
        {
            _regs.SP = (ushort)_regs.fetched!.OpcodeArgument;
        }
        #endregion LXI


        ////////////////////////////
        // LOAD/STORE OPCODES
        ////////////////////////////

        #region Load/Store



        /// <summary>
        /// 0A
        /// LDAX B 
        /// </summary>
        void LDAX_B()
        {
            int addr = _regs.B << 8 | _regs.C;
            _regs.A = _bus.ReadMemory((uint)addr);
        }


        /// <summary>
        /// 1A
        /// LDAX D 
        /// </summary>
        void LDAX_D()
        {
            int addr = _regs.D << 8 | _regs.E;
            _regs.A = _bus.ReadMemory((uint)addr);
        }

        /// <summary>
        /// 2A
        /// LHLD a
        /// LHLD (Load HL Direct) is a three-byte instruction in the 8080 microprocessor that loads the HL register pair with a 16-bit value stored at a specified memory address.
        /// </summary>
        void LHLD()
        {
            uint memAddr = (uint)_regs.fetched!.OpcodeArgument;
            _regs.L = _bus.ReadMemory(memAddr);
            _regs.H = _bus.ReadMemory(memAddr + 1);

        }

        /// <summary>
        /// 3A
        /// LDA a
        /// LDA (Load Accumulator Direct) is a three-byte instruction in the 8080 microprocessor that loads the accumulator (register A) with a value stored at a specified memory address. 
        /// </summary>
        void LDA()
        {
            uint memAddr = (uint)_regs.fetched!.OpcodeArgument;
            _regs.A = _bus.ReadMemory(memAddr);
        }



        /*

		[LHLX] [ED]
		STAX B 02
		STAX D 12
		SHLD a 22
		STA a 32
		[SHLX] [D9]

		*/


        /// <summary>
        /// ED
        /// LHLX, 8085 only: load L from where DE points and H from the address after it.
        /// </summary>
        void LHLX()
        {
            int addr = _regs.D << 8 | _regs.E;
            _regs.L = _bus.ReadMemory((uint)addr);
            _regs.H = _bus.ReadMemory((uint)((addr + 1) & 0xFFFF));
        }


        /// <summary>
        /// 02
        /// STAX B
        /// </summary>
        void STAX_B()
        {
            int addr = _regs.B << 8 | _regs.C;
            _bus.WriteMemory((uint)addr, _regs.A);
        }

        /// <summary>
        /// 12
        /// STAX D
        /// </summary>
        void STAX_D()
        {
            int addr = _regs.D << 8 | _regs.E;
            _bus.WriteMemory((uint)addr, _regs.A);
        }


        /// <summary>
        /// 22
        /// SHLD a
        /// </summary>
        void SHLD()
        {
            uint memAddr = (uint)_regs.fetched!.OpcodeArgument;

            _bus.WriteMemory(memAddr, _regs.L);
            _bus.WriteMemory(memAddr + 1, _regs.H);
        }

        /// <summary>
        /// 32
        /// STA a
        /// </summary>
        void STA()
        {
            _bus.WriteMemory((uint)_regs.fetched!.OpcodeArgument, _regs.A);
        }

        /// <summary>
        /// D9
        /// SHLX, 8085 only: store L where DE points and H at the address after it.
        /// </summary>
        void SHLX()
        {
            int addr = _regs.D << 8 | _regs.E;
            _bus.WriteMemory((uint)addr, _regs.L);
            _bus.WriteMemory((uint)((addr + 1) & 0xFFFF), _regs.H);
        }
        #endregion Load/Store
    }
}
