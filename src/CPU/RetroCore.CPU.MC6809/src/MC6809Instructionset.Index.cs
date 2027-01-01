//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 Index Register / Stack pointer instructions (DS Table 6, page 28)
//
// Sources:
//   MAN  Motorola, MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981
//   DS   Motorola, MC6809 data sheet, DS9845-R2, 1983
//   DSE  Motorola, MC6809E data sheet
//
// What an instruction does and how it sets each flag: MAN Appendix A.
//   ABX A-3, CMP A-33, LD A-44, LEA A-45, PSHS A-53, PSHU A-54, PULS A-55, PULU A-56, ST A-64.

using System.Numerics;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of Index Register / Stack pointer instructions.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Compare memory from stack pointer (S)
        /// </summary>
        public void CMPS()
        {
            Subtract16(_regs.State.S, FetchW());
        }

        /// <summary>
        /// Compare memory from user stack pointer (U)
        /// </summary>
        public void CMPU()
        {
            Subtract16(_regs.State.U, FetchW());
        }

        /// <summary>
        /// Compare memory from index register (X)
        /// </summary>
        public void CMPX()
        {
            Subtract16(_regs.State.X, FetchW());
        }

        /// <summary>
        /// Compare memory from index register (Y)
        /// </summary>
        public void CMPY()
        {
            Subtract16(_regs.State.Y, FetchW());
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
            PushRegisters(Stack.SystemStack, Fetch());
        }

        /// <summary>
        /// Push A, B, CC, DP, D, X, Y, S, or PC onto user stack
        /// </summary>
        public void PSHU()
        {
            PushRegisters(Stack.UserStack, Fetch());
        }

        /// <summary>
        /// Pull A, B, CC, DP, D, X, Y, U, or PC from hardware stack
        /// </summary>
        public void PULS()
        {
            PullRegisters(Stack.SystemStack, Fetch());
        }

        /// <summary>
        /// Pull A, B, CC, DP, D, X, Y, S, or PC from user stack
        /// </summary>
        public void PULU()
        {
            PullRegisters(Stack.UserStack, Fetch());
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
        /// The registers a PSH or PUL postbyte names, one bit for each (MAN Figure 2-1 B, page 2-2).
        /// </summary>
        [Flags]
        private enum StackedRegisters : byte
        {
            CC = 0x01,
            A = 0x02,
            B = 0x04,
            DP = 0x08,
            X = 0x10,
            Y = 0x20,

            /// <summary>
            /// U on the hardware stack, S on the user stack: a stack pointer cannot go onto its own stack.
            /// </summary>
            OtherStackPointer = 0x40,

            PC = 0x80,
        }

        /// <summary>
        /// PSHS and PSHU: pushes the named registers from bit 7 of the postbyte down to bit 0, so PC first and CC last
        /// (A-53, A-54). Of a 16-bit register the low byte goes first, which leaves it high byte first in memory.
        /// </summary>
        /// <param name="stack">
        /// The stack that is pushed onto.
        /// </param>
        /// <param name="postByte">
        /// The postbyte with one bit for each register.
        /// </param>
        private void PushRegisters(Stack stack, byte postByte)
        {
            StackedRegisters named = (StackedRegisters)postByte;

            if ((named & StackedRegisters.PC) != 0) StackPushWord(stack, _regs.State.PC);
            if ((named & StackedRegisters.OtherStackPointer) != 0)
                StackPushWord(stack, stack == Stack.SystemStack ? _regs.State.U : _regs.State.S);
            if ((named & StackedRegisters.Y) != 0) StackPushWord(stack, _regs.State.Y);
            if ((named & StackedRegisters.X) != 0) StackPushWord(stack, _regs.State.X);
            if ((named & StackedRegisters.DP) != 0) StackPushByte(stack, _regs.State.DP);
            if ((named & StackedRegisters.B) != 0) StackPushByte(stack, _regs.State.B);
            if ((named & StackedRegisters.A) != 0) StackPushByte(stack, _regs.State.A);
            if ((named & StackedRegisters.CC) != 0) StackPushByte(stack, _regs.CalculateFlagsToByte());

            _regs.State.extraCycles += StackedBytes(postByte);
        }

        /// <summary>
        /// PULS and PULU: pulls the named registers from bit 0 of the postbyte up to bit 7, so CC first and PC last
        /// (A-55, A-56). Of a 16-bit register the high byte comes first.
        /// </summary>
        /// <param name="stack">
        /// The stack that is pulled from.
        /// </param>
        /// <param name="postByte">
        /// The postbyte with one bit for each register.
        /// </param>
        private void PullRegisters(Stack stack, byte postByte)
        {
            StackedRegisters named = (StackedRegisters)postByte;

            if ((named & StackedRegisters.CC) != 0) _regs.SetFlagsFromByte(StackPullByte(stack));
            if ((named & StackedRegisters.A) != 0) _regs.State.A = StackPullByte(stack);
            if ((named & StackedRegisters.B) != 0) _regs.State.B = StackPullByte(stack);
            if ((named & StackedRegisters.DP) != 0) _regs.State.DP = StackPullByte(stack);
            if ((named & StackedRegisters.X) != 0) _regs.State.X = StackPullWord(stack);
            if ((named & StackedRegisters.Y) != 0) _regs.State.Y = StackPullWord(stack);
            if ((named & StackedRegisters.OtherStackPointer) != 0)
            {
                ushort pointer = StackPullWord(stack);
                if (stack == Stack.SystemStack) _regs.State.U = pointer;
                else _regs.State.S = pointer;
            }

            _regs.State.extraCycles += StackedBytes(postByte);

            if ((named & StackedRegisters.PC) == 0) return;
            _regs.State.PC = StackPullWord(stack);

            // Pulling PC off the SYSTEM stack is a subroutine return: the dominant 6809 / OS-9 return idiom is
            // PULS ...,PC paired with an entry PSHS .... Tell the call-stack tracker, exactly as RTS and RTI do, so that
            // it drops the frame. Without this every PULS ...,PC leaves a frame behind and the debugger's stack trace
            // grows without bound. PULU ...,PC is legal but is not the way back from a subroutine. The tracker ignores
            // a return that has no call.
            if (stack == Stack.SystemStack)
                _cpu.CallStack?.OnReturnFromStack(_regs.State.PC, _regs.State.S);
        }

        /// <summary>
        /// The bytes a PSH or PUL moves. Each takes one cycle on top of the five of the instruction (MAN page D-4,
        /// note 4).
        /// </summary>
        /// <param name="postByte">
        /// The postbyte with one bit for each register.
        /// </param>
        /// <returns>
        /// 0 to 12.
        /// </returns>
        private static byte StackedBytes(byte postByte)
        {
            // Bits 4 to 7 are the 16-bit registers: they count twice.
            return (byte)(BitOperations.PopCount(postByte) + BitOperations.PopCount(postByte & 0xF0u));
        }

        // The register of each postbyte bit, bit 0 first. Bit 6 is the stack pointer of the other stack.
        private static readonly string[] _hardwareStackNames = { "CC", "A", "B", "DP", "X", "Y", "U", "PC" };
        private static readonly string[] _userStackNames = { "CC", "A", "B", "DP", "X", "Y", "S", "PC" };

        /// <summary>
        /// The registers a PSH or PUL postbyte names, for a listing: <c>CC A B DP X Y U PC</c>, with S in the place of U
        /// for the user stack.
        /// </summary>
        /// <param name="s">
        /// The stack the instruction works on.
        /// </param>
        /// <param name="b">
        /// The postbyte.
        /// </param>
        /// <returns>
        /// The names with a space between them; empty when no bit is set.
        /// </returns>
        public static string DecodePullPushPostByte(Stack s, byte b)
        {
            string[] names = s == Stack.SystemStack ? _hardwareStackNames : _userStackNames;
            string list = "";
            for (int bit = 0; bit < names.Length; bit++)
            {
                if ((b & (1 << bit)) == 0) continue;
                list = list.Length == 0 ? names[bit] : list + " " + names[bit];
            }
            return list;
        }

        #endregion
    }
}
