//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

// Status:
//	Implemented: Sequencing Instructions
//
// Missing:
// *   Test code to verify all variants


namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Sequencing Instructions


        /// <summary>
        /// Jump
        /// Code: 124 000
        /// Format: JMP&lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The next instruction is taken from the effective address of the JMP instruction(the effective address is ioaded into the program counter).
        ///
        /// Affected: (P)
        /// </summary>
        private void JMP()
        {
            // A jump to the address in the L register is a return: tell the debugger's call stack.
            if (cpu.CallStack != null) cpu.CallStackRules.ReportReturnIfJumpToLink();
            regs.currentRegisters.P = (ushort)regs.fetched.EffectiveAddress;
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
                    Logger.Log($"JMP {Numeric.Num2Str(regs.currentRegisters.P)} = {sym}  [PIL={regs.PIL} PVL={regs.PVL}]", Logger.LogLevel.CPU);
                }
            }
        }

        /// <summary>
        /// JPL - Transfer P to L and jump
        /// Code: 134 000
        /// Format; JPL&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the program counter are transferred to the L register and the next instruction is taken from the effective address of the JPL instruction.
        /// Note that the L register points to the instruction after the jump(the program counter incremented before transfer to the L register).
        ///
        /// Affected: (P), (L)
        /// </summary>
        private void JPL()
        {
            // MICROCODE-VALIDATED 2026-07-20: addressing mode 5 (",X ,B", X=1 I=0 B=1) does NOT
            // update L on real ND-110/ND-120 silicon.
            //
            // Seven of the eight JPL entries begin with "A,P B,L ALUF,PASSA ALUD,B", i.e. L := P
            // (RASK CS 007340/007344/007350/007354/007360/007370/007374 =
            //  ND-110-RASK.LISTING.TXT:12289, 12294, 12299, 12304, 12309, 12319, 12324).
            // The mode-5 entry, RASK CS 007364-007367 (:12314-12317), is instead
            //   "A,X B,B ALUF,A+B ALUD,NONE IDBS,GPR T,JMP T,HOLD JMPXB"
            // - it forms X+B and hands over to JMPXB (CS 000213, :433) which is
            //   "ALUD,NONE IDBS,LA COMM,JMP,XB T,JMP T,HOLD".
            // Neither micro-word writes L, and the sequence is BIT-IDENTICAL to plain JMP's mode-5
            // entry (CS 007264-007267, :12233-12236) - the two instructions literally share the
            // JMPXB tail, so JPL,X,B cannot save a link. The ND-120 DELILAH microcode agrees
            // verbatim (ND-120-DELILAH-L.LISTING.TXT:15417-15429 vs :15365 for mode 0).
            // Confirmed live against the RASK oracle: mode 5 leaves L at its seeded value while the
            // mode-4 control returns L = P+1.
            // A JPL that saves the link is a call: tell the debugger's call stack (it steps out with it).
            if ((cpu.CallStack != null) && (regs.fetched.Adressingmode != AdressingMode.BrelativeIndexedAddressing))
                cpu.CallStackRules.ReportCall();
            if (regs.fetched.Adressingmode != AdressingMode.BrelativeIndexedAddressing)
                regs.currentRegisters.L = regs.currentRegisters.P;
            regs.currentRegisters.P = (ushort)regs.fetched.EffectiveAddress;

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
                    Logger.Log($"JPL {Numeric.Num2Str(regs.currentRegisters.P)} = {sym}  [PIL={regs.PIL} PVL={regs.PVL}]", Logger.LogLevel.CPU);
                }
            }

        }




        // The 8 jump conditions are as follows


        /// <summary>
        /// JAP - Jump if A register is positive or zero, A bit 15 = 0.
        /// Code: 130 000
        /// Format: JAP &lt;disp.&gt;
        ///
        /// Affected: (P)
        /// </summary>
        private void JAP()
        {
            CJP((regs.currentRegisters.A & (1 << 15)) == 0);
        }

        /// <summary>
        /// JAN - Jump if A register is negative, A bit 15 = 1.
        /// Code: 130 400
        /// Format: JAN &lt;disp.&gt;
        ///
        /// Affected: (P)
        /// </summary>
        private void JAN()
        {
            CJP((regs.currentRegisters.A & (1 << 15)) != 0);
        }

        /// <summary>
        /// JAZ - Jump if A register is zero.
        /// Code: 131 000
        /// Format: JAZ&lt;disp&gt;
        ///
        /// Affected: (P)
        /// </summary>
        private void JAZ()
        {
            // MICROCODE-VALIDATED 2026-07-20: JAZ does NOT touch STS.
            // RASK CS 007310-007313 (ND-110-RASK.LISTING.TXT:12259-12262) is
            //   "A,A ALUF,PASSA ALUD,NONE IDBS,LA COMM,CJMP,F=0 T,JMP T,HOLD CJP1"
            // - there is NO "STS,xx" token in the micro-word, and STS bits 0-7 are only written by
            // the STS,EA / STS,ES / STS,LO tokens (see the STSOperation decode). ALUD,NONE means the
            // PASSA result is not even latched. The same holds for every other CJP entry
            // (JAP 007300, JAN 007304, JAF 007314, JPC 007320, JNC 007324, JXZ 007330, JXN 007334).
            // The live RASK oracle confirms it: with A=0 and C seeded 0 the taken jump leaves C=0,
            // with C seeded 1 it leaves C=1 - C is simply PRESERVED.
            // The removed line ("STS.C = (A == 0)") was a fabricated carry side effect.
            CJP(regs.currentRegisters.A == 0);
        }

        /// <summary>
        /// JAF - Jump if A register is filled (not zero)
        /// Code: 131 400
        /// Format: JAF&lt;disp. &gt;
        ///
        /// Affected: (P)
        /// </summary>
        private void JAF()
        {
            CJP(regs.currentRegisters.A != 0);
        }


        /// <summary>
        /// JXN - Jump if X register is negative. X bit 15 = 1.
        /// Code: 133 400
        /// Format: JXN &lt;disp. &gt;
        ///
        /// Affected: (P)
        /// </summary>
        private void JXN()
        {
            CJP((regs.currentRegisters.X & (1 << 15)) != 0);
        }

        /// <summary>
        /// JXZ - Jump if X register is zero.
        /// Code: 133 000
        /// Format: JXZ &lt;disp. &gt;_
        ///
        /// Affected: (P)
        /// </summary>
        private void JXZ()
        {
            CJP(regs.currentRegisters.X == 0);
        }

        /// <summary>
        /// JPC - Count and jump if X register is positive or zero.
        /// Code: 132000
        /// Format: JPC&lt;disp. &gt;
        /// 
        /// X is incremented by one, and if the X bit 15 equals zero after the incrementation, the jump takes place.
        /// Affected: (P) and (X) 
        /// </summary>
        private void JPC()
        {
            regs.currentRegisters.X = (ushort)(regs.currentRegisters.X + 1);

            CJP((regs.currentRegisters.X & (1 << 15)) == 0);
        }

        /// <summary>
        /// JNC - Count and jump if X register is negative.
        /// Code: 132 400
        /// Format: JNC&lt;disp.&gt;
        /// X is incremented by one; if then the X bit 15 equals one, the jump takes place.
        /// 
        /// Affected: (P) and(X) 
        /// </summary>
        private void JNC()
        {
            regs.currentRegisters.X = (ushort)(regs.currentRegisters.X + 1);

            CJP((regs.currentRegisters.X & (1 << 15)) != 0);

        }


        /// <summary>
        /// CJP - Conditional jump
        /// Instruction bits 8-10 are used to specify one of 8 jump conditions.
        ///
        /// If the specified condition becomes true, the displacement is added to the program counter and a jump relative to current location takes place.
        /// The range is 128 locations backwards and 127 locations forwards. If the specified condition is false, no jump takes place.
        ///
        /// Execution time depends on conditions, but is the same for all instructions.
        ///
        /// A conditional jump instruction must be specified by means of the 8 mnemonics listed below.
        /// It is illegal to specify CJP or any combinations of, B, | and , X.
        /// </summary>
        private void CJP(bool condition)
        {
            if (!condition) return;


            // Add Displacement to the original PC, so we need to reduce the PC with the decoded Instruction Size first (since PC counter is already ticked one address)
            //regs.PC = doAdd(regs.PC - regs.decodedOpCode.InstructionSize, regs.decodedOpCode.mriDisplacement);

            // MICROCODE-VALIDATED 2026-07-20: the address arithmetic must NOT touch STS.
            // doAdd() writes STS C (and O/Q) as a side effect, but the whole CJP family
            // (RASK CS 007300-007337, ND-110-RASK.LISTING.TXT:12249-12287) carries NO "STS,xx"
            // token, so no status bit is written by a conditional jump - taken or not. The
            // effective address is formed by the COMM,CJMP command from the latched displacement
            // (IDBS,LA), not by a status-updating ALU pass. Confirmed live against the RASK
            // oracle: C keeps whatever it was seeded with across a taken and a non-taken jump.
            // Plain wrapping 16-bit add, identical arithmetic to the old doAdd() call minus the
            // flag write-back.
            regs.PC = (ushort)((ushort)(regs.PC - 1) + (ushort)regs.fetched.mriDisplacement);

        }


        #endregion Sequencing Instructions

    }
}
