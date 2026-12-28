//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Intel8080
{
    public partial class Intel8080Instructionset
    {

        #region Restart
        /*
		RST 0 C7
		RST 1 CF
		RST 2 D7
		RST 3 DF
		RST 4 E7
		RST 5 EF
		RST 6 F7
		RST 7 FF
		[RST V] [CB]
		*/

        /// <summary>
        /// C7
        /// </summary>
        void RST_0()
        {
            doRST(0);
        }

        /// <summary>
        /// CF
        /// </summary>
        void RST_1()
        {
            doRST(1);
        }

        /// <summary>
        /// D7
        /// </summary>
        void RST_2()
        {
            doRST(2);
        }

        /// <summary>
        /// DF
        /// </summary>
        void RST_3()
        {
            doRST(3);
        }

        /// <summary>
        /// E7
        /// </summary>
        void RST_4()
        {
            doRST(4);
        }

        /// <summary>
        /// EF
        /// </summary>
        void RST_5()
        {
            doRST(5);
        }

        /// <summary>
        /// F7
        /// </summary>
        void RST_6()
        {
            doRST(6);
        }

        /// <summary>
        /// FF
        /// </summary>
        void RST_7()
        {
            doRST(7);
        }

        /// <summary>
        /// CB
        /// </summary>
        void RST_V()
        {
            // 8080: Undocumented JMP
            // 8085: JX nnnn

            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                JMP();
            }
            else
            {
                if (_regs.VF)
                {
                    // Taken it writes the return address: two machine cycles of 3 states more.
                    _regs.Cycles += 6;
                    doRST(8);
                }
            }
        }

        private byte[] vectors = new byte[]
        {
            0x00, 0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38, // RST 0-> RST7
			0x40,  // RST V, 

		};

        /// <summary>
        /// RST (Restart) is a one-byte instruction in the 8080 and 8085 microprocessors that causes a "software interrupt" to be generated.
        /// The interrupt vector is a 3-bit value that specifies the address of the interrupt service routine (ISR) that will be called when the interrupt occurs.
        /// The possible values of <paramref name="n"/> are 0, 1, 2, 3, 4, 5, 6, and 7, which correspond to the interrupt vectors 0x00, 0x08, 0x10, 0x18, 0x20, 0x28, 0x30, and 0x38, respectively.
        /// </summary>
        /// <param name="n">Restart index (0–7).</param>
        void doRST(byte n)
        {
            if (n > vectors.Length) return;
            // At this point _regs.PC has already been advanced past the
            // 1-byte RST opcode — so it is the return address. The place of the
            // call is where the instruction was fetched; an RST that an interrupt
            // put on the bus was not fetched, and there it is the interrupted
            // address (see CheckForInterrupt). The call-stack hook is null-checked
            // so the line is free when no debugger is attached.
            uint returnPc = (uint)_regs.PC;
            uint targetPc = vectors[n];
            StackPushWord((ushort)_regs.PC);
            _regs.PC = vectors[n];
            _cpu.CallStack?.OnCall(callerPc: _regs.fetched!.StartAddress, targetPc: targetPc, returnPc: returnPc);
        }

        #endregion Restart


        #region Restart Vector
        /*
		RST 0 0000H
		RST 1 0008H
		RST 2 0010H
		RST 3 0018H
		RST 4 0020H
		TRAP 0024H 
		RST 5 0028H
		RST 5.5 002CH 
		RST 6 0030H
		RST 6.5 0034H 
		RST 7 0038H
		RST 7.5 003CH
		*/
        #endregion Restart Vector


        #region Jump

        /*
		JMP a C3
		JNZ a C2
		JZ a CA
		JNC a D2
		JC a DA
		JPO a E2
		JPE a EA
		JP a F2
		JM a FA
		PCHL E9
		[JNUI] [DD]
		[JUI] [FD]
		*/

        /// <summary>
        /// C3
        /// </summary>
        void JMP()
        {
            _regs.PC = (ushort)_regs.fetched!.OpcodeArgument;
        }

        /// <summary>
        /// C2
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JNZ()
        {
            doBranch(!_regs.ZF);
        }

        /// <summary>
        /// CA
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JZ()
        {
            doBranch(_regs.ZF);
        }

        /// <summary>
        /// D2
        /// JNC a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JNC()
        {
            doBranch(!_regs.CF);
        }

        /// <summary>
        /// DA
        /// JC a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JC()
        {
            doBranch(_regs.CF);
        }

        /// <summary>
        /// E2
        /// JPO a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JPO()
        {
            doBranch(!_regs.PF);
        }

        /// <summary>
        /// EA
        /// JPE a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JPE()
        {
            doBranch(_regs.PF);
        }

        /// <summary>
        /// F2
        /// JP a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JP()
        {
            doBranch(!_regs.SF);
        }

        /// <summary>
        /// FA
        /// JM a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsConditionalBranch)]
        void JM()
        {
            doBranch(_regs.SF);
        }

        /// <summary>
        /// E9
        /// PCHL 
        /// </summary>
        void PCHL()
        {
            _regs.PC = (ushort)(_regs.H << 8 | _regs.L);
        }
        /// <summary>
        /// DD
        /// JNUI
        /// </summary>
        void JNUI()
        {
            // 8080: Undocumented CALL
            // 8085: JNX nnnn

            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                CALL();
            }
            else
            {
                // !JMP
                doBranch(!_regs.UIF);
            }
        }

        /// <summary>
        /// FD
        /// JUI 
        /// </summary>
        void JUI()
        {
            // 8080: Undocumented CALL
            // 8085: JX nnnn

            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                CALL();
            }
            else
            {
                // JMP
                doBranch(_regs.UIF);
            }
        }


        private void doBranch(bool branch)
        {
            if (branch)
            {
                _regs.PC = (ushort)_regs.fetched!.OpcodeArgument;

                // The 8085 reads the second address byte only when it jumps: 7 states not taken, 10
                // taken. The 8080 always reads it and always takes 10. (MCS-80/85 Family User's
                // Manual, January 1983, table 5-1, page 5-19.)
                if (_cpuType == Cpu8080.CpuType.CPU8085)
                {
                    _regs.Cycles += 3;
                }
            }
        }
        #endregion Jump

        #region Call

        /*
		CALL a CD
		CNZ a C4
		CZ a CC
		CNC a D4
		CC a DC
		CPO a E4
		CPE a EC
		CP a F4
		CM a FC
		*/

        /// <summary>
        /// CD - CALL
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction)]
        void CALL()
        {
            doCALL(true, false);
        }


        /// <summary>
        /// C4 - CNZ a
        ///
        /// CNZ (Call on Not Zero) is a conditional jump instruction in the Intel 8080 microprocessor.
        /// It is used to call a subroutine (jump to a specific address and execute a series of instructions) only if the zero flag (Z) is not set.
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CNZ()
        {
            doCALL(!_regs.ZF);
        }

        /// <summary>
        /// CC - CZ a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CZ()
        {
            doCALL(_regs.ZF);
        }


        /// <summary>
        /// D4 - CNC a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CNC()
        {
            doCALL(!_regs.CF);
        }


        /// <summary>
        /// DC - CC a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CC()
        {
            doCALL(_regs.CF);
        }

        /// <summary>
        /// E4 - CPO a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CPO()
        {
            doCALL(!_regs.PF);
        }

        /// <summary>
        /// EC - CPE a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CPE()
        {
            doCALL(_regs.PF);
        }

        /// <summary>
        /// F4 - CP a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CP()
        {
            doCALL(!_regs.SF);
        }

        /// <summary>
        ///  FC - CM a
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall)]
        void CM()
        {
            doCALL(_regs.SF);
        }


        void doCALL(bool call, bool addCycles = true)
        {
            _cpu.BranchTaken = call;

            if (call)
            {
                if (addCycles)
                {
                    // Not taken / taken: 11/17 on the 8080 and 9/18 on the 8085, which also skips the
                    // read of the second address byte when it does not call. (MCS-80/85 Family User's
                    // Manual, January 1983, table 5-1, page 5-19.)
                    _regs.Cycles += _cpuType == Cpu8080.CpuType.CPU8085 ? 9 : 6;
                }

                // At this point _regs.PC has already been advanced past the
                // 3-byte CALL instruction (opcode + 16-bit immediate) — so it
                // IS the return address. The place of the call: see doRST.
                uint returnPc = (uint)_regs.PC;
                uint targetPc = (uint)_regs.fetched!.OpcodeArgument;
                StackPushWord((ushort)_regs.PC);
                _regs.PC = (ushort)targetPc;
                _cpu.CallStack?.OnCall(callerPc: _regs.fetched!.StartAddress, targetPc: targetPc, returnPc: returnPc);
            }
        }
        #endregion Call


        #region Return

        /*
		RET C9
		RNZ C0
		RZ C8
		RNC D0
		RC D8
		RPO E0
		RPE E8
		RP F0
		RM F
		*/

        /// <summary>
        /// C9
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction)]
        public void RET()
        {
            // Unconditional RET is 10 cycles per the 8080 cycle table. We pop the stack
            // directly here instead of calling doRet(true), because doRet adds +6 cycles
            // to turn the base-5 Rcc-not-taken timing into the base-11 Rcc-taken timing
            // — that +6 would be wrong on the unconditional path.
            _regs.PC = StackPullWord();
            _cpu.BranchTaken = true;
            _cpu.CallStack?.OnReturn((uint)_regs.PC);
        }

        /// <summary>
        ///  C0
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RNZ()
        {
            doRet(!_regs.ZF);
        }

        /// <summary>
        ///  C8
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RZ()
        {
            doRet(_regs.ZF);
        }
        /// <summary>
        /// D0
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RNC()
        {
            doRet(!_regs.CF);
        }

        /// <summary>
        /// D8
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RC()
        {
            doRet(_regs.CF);

        }

        /// <summary>
        /// E0
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RPO()
        {
            doRet(!_regs.PF);
        }

        /// <summary>
        /// E8
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RPE()
        {
            doRet(_regs.PF);
        }

        /// <summary>
        /// F0
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RP()
        {
            doRet(!_regs.SF);
        }

        /// <summary>
        /// F
        /// </summary>
        [InstructionMetadata(InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn)]
        void RM()
        {
            doRet(_regs.SF);
        }

        void doRet(bool ret)
        {
            _cpu.BranchTaken = ret;

            if (ret)
            {
                _regs.PC = StackPullWord();
                _regs.Cycles += 6; // Not taken / taken: 5/11 on the 8080, 6/12 on the 8085.
                _cpu.CallStack?.OnReturn((uint)_regs.PC);
            }
        }

        #endregion Return



    }
}

