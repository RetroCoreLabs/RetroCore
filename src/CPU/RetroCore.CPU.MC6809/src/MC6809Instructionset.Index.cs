//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 Index Register / Stack pointer instructions
//
// Finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Table 6 - page 28 in MC6809.pdf.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of Index Register / Stack pointer instructions.
    /// Table 6 - page 28 in MC6809.pdf.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Compare memory from stack pointer (S)
        /// </summary>
        public void CMPS()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Compare memory from user stack pointer (U)
        /// </summary>
        public void CMPU()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Compare memory from index register (X)
        /// </summary>
        public void CMPX()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Compare memory from index register (Y)
        /// </summary>
        public void CMPY()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Load effective address into stack pointer (S)
        /// </summary>
        public void LEAS()
        {
            _regs.State.S = (ushort)_regs.AddressAbsolute;
        }

        /// <summary>
        /// Load effective address into user stack pointer (U)
        /// </summary>
        public void LEAU()
        {
            _regs.State.U = (ushort)_regs.AddressAbsolute;
        }

        /// <summary>
        /// Load effective address into index register (X). Sets Z based on result (X-family only affects Z).
        /// </summary>
        public void LEAX()
        {
            _regs.State.X = (ushort)_regs.AddressAbsolute;
            SetFlag(CCFlags.Z, (_regs.State.X == 0));
        }

        /// <summary>
        /// Load effective address into index register (Y). Sets Z based on result.
        /// </summary>
        public void LEAY()
        {
            _regs.State.Y = (ushort)_regs.AddressAbsolute;
            SetFlag(CCFlags.Z, (_regs.State.Y == 0));
        }

        /// <summary>
        /// Load stack pointer from memory (S)
        /// </summary>
        public void LDS()
        {
            _regs.State.S = FetchW();

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.S);
        }

        /// <summary>
        /// Load stack pointer from memory (U)
        /// </summary>
        public void LDU()
        {
            _regs.State.U = FetchW();

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.U);
        }

        /// <summary>
        /// Load index register from memory (X)
        /// </summary>
        public void LDX()
        {
            _regs.State.X = FetchW();

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.X);
        }

        /// <summary>
        /// Load index register from memory (Y)
        /// </summary>
        public void LDY()
        {
            _regs.State.Y = FetchW();

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.Y);
        }

        /// <summary>
        /// Push A, B, CC, DP, D, X, Y, U, or PC onto hardware stack
        /// </summary>
        public void PSHS()
        {
            DoPush(Stack.SystemStack, Fetch());
        }

        /// <summary>
        /// Push A, B, CC, DP, D, X, Y, S, or PC onto user stack
        /// </summary>
        public void PSHU()
        {
            DoPush(Stack.UserStack, Fetch());
        }

        /// <summary>
        /// Pull A, B, CC, DP, D, X, Y, U, or PC from hardware stack
        /// </summary>
        public void PULS()
        {
            DoPull(Stack.SystemStack, Fetch());
        }

        /// <summary>
        /// Pull A, B, CC, DP, D, X, Y, S, or PC from user stack
        /// </summary>
        public void PULU()
        {
            DoPull(Stack.UserStack, Fetch());
        }

        /// <summary>
        /// Store stack pointer (S) to memory
        /// </summary>
        public void STS()
        {
            StoreW(_regs.State.S);

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.S);
        }

        /// <summary>
        /// Store user stack pointer (U) to memory
        /// </summary>
        public void STU()
        {
            StoreW(_regs.State.U);

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.U);
        }

        /// <summary>
        /// Store index register (X) to memory
        /// </summary>
        public void STX()
        {
            StoreW(_regs.State.X);

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.X);
        }

        /// <summary>
        /// Store index register (Y) to memory
        /// </summary>
        public void STY()
        {
            StoreW(_regs.State.Y);

            ClearFlag(CCFlags.V);
            SetNZW(_regs.State.Y);
        }

        /// <summary>
        /// Add B accumulator to X (unsigned)
        /// </summary>
        public void ABX()
        {
            _regs.State.X = (ushort)(_regs.State.X + _regs.State.B);
        }

        #region Helper functions

        /// <summary>
        /// PSHS / PSHU implementation. Push order (top of frame last): PC, U-or-S,
        /// Y, X, DP, B, A, CC. Only bits set in <paramref name="w"/> are pushed.
        /// </summary>
        /// <param name="stack">Target stack — S (hardware) or U (user).</param>
        /// <param name="w">Post-byte selecting which registers to push.</param>
        private void DoPush(Stack stack, byte w)
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// PULS / PULU implementation. Pull order is the reverse of push —
        /// CC first, PC last. Only bits set in <paramref name="selector"/> are popped.
        /// </summary>
        /// <param name="stack">Target stack — S (hardware) or U (user).</param>
        /// <param name="selector">Post-byte selecting which registers to pull.</param>
        private void DoPull(Stack stack, byte selector)
        {
            // When PC is pulled, this belongs to it (RetroCore's own, keep it):
            //
            //
            //// Pulling PC off the SYSTEM stack is a subroutine return — the
            //// dominant 6809 / OS-9 return idiom (`PULS …,PC` paired with an
            //// entry `PSHS …`). Notify the call-stack tracker so it pops the
            //// frame, exactly as RTS / RTI do. Without this every `PULS …,PC`
            //// leaks an un-popped OnCall frame and the DAP stack trace grows
            //// without bound (see DOCS/BUG_MC6809_CallStack_PulsPC_Leak.md).
            //// Gate on the system stack: `PULU …,PC` is legal but is not the
            //// subroutine-return path. The tracker no-ops an underflowing
            //// OnReturn (a PC pull with no matching tracked call).
            //if (stack == Stack.SystemStack)
            //    _cpu.CallStack?.OnReturnFromStack(_regs.State.PC, _regs.State.S);
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Format a PSH/PUL post-byte for disassembly — returns a space-separated
        /// list of selected register names (<c>CC A B DP X Y S/U PC</c>).
        /// </summary>
        /// <param name="s">Target stack (determines whether bit 6 renders as "U" or "S").</param>
        /// <param name="b">Post-byte to decode.</param>
        public static string DecodePullPushPostByte(Stack s, byte b)
        {
            string retval = "";
            string[] registers = new string[] {
                "CC", "A", "B", "DP", "X", "U", "STACK", "PC"
            };

            if (s == Stack.UserStack)
            {
                // Default is SystemStack(S); change to UserStack(U).
                registers[6] = "U";
            }
            else
            {
                registers[6] = "S";
            }

            for (int i = 0; i < 8; i++)
            {
                if (BitTest(b, i))
                {
                    if (retval.Length > 0)
                    {
                        retval += " ";
                    }
                    retval += registers[i];
                }
            }

            return retval;
        }

        #endregion
    }
}
