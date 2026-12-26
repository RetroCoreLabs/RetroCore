//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 Misc Operations finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Interrupt vectors — table 4-6 of http://www.maddes.net/m6809pm/sections.htm#sec4_4

using RetroCore.CPU.Base;
using RetroCore.Common;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 6809 Miscellaneous instructions — NOP, SYNC,
    /// CWAI, condition-code manipulation (ANDCC / ORCC), unconditional
    /// control transfers (JMP, JSR, RTS, RTI), software interrupts
    /// (SWI / SWI2 / SWI3), and the undocumented HCF.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Illegal opcode 0xCF — HCF ("Halt and Catch Fire"). Sets the CPU
        /// into the <see cref="StopMode.CRASHED"/> state.
        /// </summary>
        public void HaltAndCatchFire()
        {
            // Set CPU state to crashed.
            _regs.State.stopMode |= StopMode.CRASHED;
        }

        /// <summary>
        /// AND condition code register.
        ///
        /// This instruction logically ANDs the contents of the Condition Codes register with the
        /// immediate byte specified in the instruction.
        ///
        /// The result is placed back into the Condition Codes register.
        /// </summary>
        public void ANDCC()
        {
            byte tmp = Fetch();
            _regs.SetFlagsFromByte((byte)(tmp & _regs.CalculateFlagsToByte()));
        }

        /// <summary>
        /// AND condition code register, then wait for interrupt.
        /// CRITICAL: must push all registers to stack BEFORE waiting.
        /// When the interrupt arrives, the handler skips the push (already done).
        /// </summary>
        public void CWAI()
        {
            byte tmp = Fetch();
            _regs.SetFlagsFromByte((byte)(tmp & _regs.CalculateFlagsToByte()));

            // CWAI pushes ALL registers to stack immediately.
            // This is the key difference from normal interrupt handling.
            PushRegistersIRQ(true);

            // Now set wait flag — interrupt handlers will skip push.
            _regs.WaitingForCwai = true;
        }

        /// <summary>
        /// No operation.
        /// </summary>
        public void NOP()
        {
        }

        /// <summary>
        /// OR condition code register.
        /// </summary>
        public void ORCC()
        {
            byte tmp = Fetch();
            byte currentFlags = _regs.CalculateFlagsToByte();
            byte result = (byte)(tmp | currentFlags);

            _regs.SetFlagsFromByte(result);
        }

        /// <summary>
        /// Jump — PC receives the pre-computed effective address.
        /// </summary>
        public void JMP()
        {
            _regs.State.PC = (ushort)_regs.AddressAbsolute;
        }

        /// <summary>
        /// Jump to subroutine — push the return address, then jump.
        /// </summary>
        public void JSR()
        {
            // JSR length is mode-dependent (2-5 bytes); use the fetched
            // instruction's StartAddress to get the real callerPc.
            uint callerPc = _regs.fetched != null ? _regs.fetched.StartAddress : (uint)_regs.State.PC;
            uint returnPc = _regs.State.PC;
            uint targetPc = (uint)_regs.AddressAbsolute;
            StackPushWord(Stack.SystemStack, _regs.State.PC);
            _regs.State.PC = (ushort)targetPc;
            // The return address now sits at S. Reporting it lets the tracker drop frames the guest
            // abandoned by moving S instead of returning (ICallStackTracker.OnCallOnStack).
            _cpu.CallStack?.OnCallOnStack(callerPc: callerPc, targetPc: targetPc, returnPc: returnPc, returnSlot: _regs.State.S);
        }

        /// <summary>
        /// Return from interrupt.
        /// Pulls the frame that was pushed on interrupt entry — full frame
        /// when the E flag (Entire) is set, PC+CC only when it is clear.
        /// </summary>
        public void RTI()
        {
            // Read "Condition Code" flags first from stack.
            _regs.SetFlagsFromByte(StackPullByte(Stack.SystemStack));

            // Pull the entire list of registers from stack.
            // For FAST IRQ the E flag will be false.
            if (CheckFlag(CCFlags.E))
            {
                _regs.State.A = StackPullByte(Stack.SystemStack);
                _regs.State.B = StackPullByte(Stack.SystemStack);
                _regs.State.DP = StackPullByte(Stack.SystemStack);
                _regs.State.X = StackPullWord(Stack.SystemStack);
                _regs.State.Y = StackPullWord(Stack.SystemStack);
                _regs.State.U = StackPullWord(Stack.SystemStack);
            }

            // Pull the original PC from stack.
            _regs.State.PC = StackPullWord(Stack.SystemStack);
            _cpu.CallStack?.OnReturnFromStack(_regs.State.PC, _regs.State.S);
        }

        /// <summary>
        /// Return from subroutine — pull PC off the system stack.
        /// </summary>
        public void RTS()
        {
            _regs.State.PC = StackPullWord(Stack.SystemStack);
            _cpu.CallStack?.OnReturnFromStack(_regs.State.PC, _regs.State.S);
        }

        #region SWI interrupts

        /// <summary>
        /// Where the return PC sits in an entire interrupt frame, counted up from S after the push:
        /// CC, A, B, DP (1 byte each), X, Y, U (2 bytes each), then PC at S+10.
        /// </summary>
        private const int SwiReturnSlotOffset = 10;

        /*
         * The SWI, SWI2 and SWI3 instructions each invoke a Software Interrupt.
         * Each of these instructions first set the E flag in the CC register and then push the machine
         * state onto the hardware stack (S).
         * After stacking the machine state, the SWI instruction sets the I and F interrupt masks in the
         * CC register. SWI2 and SWI3 do not modify the mask.
         *
         * Finally, control is transferred to the interrupt service routine whose address is obtained
         * from the vector which corresponds to the particular instruction.
         */

        /// <summary>
        /// Software interrupt — pushes the entire frame, masks I + F, vectors through <c>0xFFFA</c>.
        /// </summary>
        public void SWI()
        {
            // SWI is 1 byte ($3F); PC has been advanced past it. returnPc = current PC; callerPc = PC - 1.
            uint returnPc = _regs.State.PC;
            uint callerPc = (returnPc - 1u) & 0xFFFFu;

            PushRegistersIRQ(true);

            // The SWI instruction sets the I and F interrupt masks in the CC register.
            SetFlag(CCFlags.I, true);
            SetFlag(CCFlags.F, true);

            ushort target = ReadWord((ushort)InterruptVectors.SWI);
            _regs.State.PC = target;
            _cpu.CallStack?.OnCallOnStack(callerPc: callerPc, targetPc: target, returnPc: returnPc, returnSlot: (uint)(_regs.State.S + SwiReturnSlotOffset));
        }

        /// <summary>
        /// Software interrupt 2.
        ///
        /// When Motorola introduced the 6809, they designated SWI2 as an instruction reserved for
        /// the end user, and not to be used in packaged software. Under the OS9 operating system,
        /// SWI2 is used to invoke Service Requests. Does NOT mask I / F.
        /// </summary>
        public void SWI2()
        {
            // SWI2 is 2 bytes ($10 $3F); callerPc = current PC - 2.
            uint returnPc = _regs.State.PC;
            uint callerPc = (returnPc - 2u) & 0xFFFFu;

            PushRegistersIRQ(true);
            ushort target = ReadWord((ushort)InterruptVectors.SWI2);
            _regs.State.PC = target;
            _cpu.CallStack?.OnCallOnStack(callerPc: callerPc, targetPc: target, returnPc: returnPc, returnSlot: (uint)(_regs.State.S + SwiReturnSlotOffset));
        }

        /// <summary>
        /// Software interrupt 3. Does NOT mask I / F.
        /// </summary>
        public void SWI3()
        {
            // SWI3 is 2 bytes ($11 $3F); callerPc = current PC - 2.
            uint returnPc = _regs.State.PC;
            uint callerPc = (returnPc - 2u) & 0xFFFFu;

            PushRegistersIRQ(true);
            ushort target = ReadWord((ushort)InterruptVectors.SWI3);
            _regs.State.PC = target;
            _cpu.CallStack?.OnCallOnStack(callerPc: callerPc, targetPc: target, returnPc: returnPc, returnSlot: (uint)(_regs.State.S + SwiReturnSlotOffset));
        }

        #endregion SWI interrupts

        /// <summary>
        /// Synchronize with interrupt line — halt execution and wait for interrupt.
        ///
        /// The SYNC instruction allows software to synchronize itself with an external hardware event (interrupt).
        ///
        /// When executed, SYNC places the CPU's data and address busses into a high-impedance state, stops
        /// executing instructions and waits for an interrupt. None of the Condition Code flags are directly
        /// affected by this instruction.
        ///
        /// When a signal is asserted on any one of the CPU's 3 interrupt lines (IRQ, FIRQ or NMI), the CPU
        /// clears the synchronizing state and resumes processing. If the interrupt type is not masked and the
        /// interrupt signal remains asserted for at least 3 cycles, then the CPU will stack the machine state
        /// accordingly and vector to the interrupt service routine.
        ///
        /// If the interrupt type is masked, or the interrupt signal was asserted for less than 3 cycles, then
        /// the CPU will simply resume execution at the following instruction without invoking the interrupt
        /// service routine.
        /// </summary>
        public void SYNC()
        {
            _regs.WaitingForSync = true;
            Logger.Log("[MC6809] Waiting for SYNC", Logger.LogLevel.CPU);
        }

        #region 6309-only Logical Memory Operations (AIM / OIM / EIM / TIM)

        // Placeholders for 6309 code. The 6309 Logical Memory Operations
        // table is reproduced below for reference:
        //
        //   ______________________________________________________________________________
        //  |  Mnem  |   Immed.   |   Direct   |   Indexed  |  Extended  |  Inherent  |
        //  |--------+------------+------------+------------+------------+------------|
        //  |*AIM    |            | 02   6   3 | 62   7+  3+| 72   7   4 |            |
        //  |*EIM    |            | 05   6   3 | 65   7+  3+| 75   7   4 |            |
        //  |*OIM    |            | 01   6   3 | 61   7+  3+| 71   7   4 |            |
        //  |*TIM    |            | 0B   6   3 | 6B   7+  3+| 7B   5   4 |            |
        //   ------------------------------------------------------------------------------

        /// <summary>
        /// Logical AND of Immediate Value with Memory Byte (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void AIM()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Exclusive-OR of Immediate Value with Memory Byte (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void EIM()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Logical OR of Immediate Value with Memory Byte (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void OIM()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Bit Test Immediate Value with Memory Byte (6309-only).
        /// The TIM instruction logically ANDs the contents of a byte in memory with an 8-bit immediate value.
        /// The resulting value is tested and then discarded.
        /// Placeholder for 6309 code.
        /// </summary>
        public void TIM()
        {
            // Placeholder for 6309 code.
        }

        #endregion

        #region 6309-only Bit Transfer / Manipulation (BAND / BIAND / BOR / BIOR / BEOR / BIEOR / LDBT / STBT)

        /*  https://www.6809.org.uk/dragon/6309.txt
         *
         *  Bit Transfer/Manipulation
         *
         *    _____________________
         *   |  Mnem  |   Direct   |                  Post-Byte
         *   |        |            |
         *   |        | OP  ~/~  # |          --------------------------
         *   |--------+------------|         | 7  6 | 5  4  3 | 2  1  0 |
         *   |*BAND   | 11  7/6  4 |          --------------------------
         *   |        | 30         |
         *   |*BIAND  | 11  7/6  4 |          Bits 7 and 6: Register
         *   |        | 31         |
         *   |*BOR    | 11  7/6  4 |            00 - CC   10 - B
         *   |        | 32         |            01 - A    11 - Unused
         *   |*BIOR   | 11  7/6  4 |
         *   |        | 33         |          Bits 5, 4 and 3: Source Bit
         *   |*BEOR   | 11  7/6  4 |
         *   |        | 34         |          Bits 2, 1 and 0: Destination bit
         *   |*BIEOR  | 11  7/6  4 |
         *   |        | 35         |
         *   |*LDBT   | 11  7/6  4 |      Source/Destination Bit in binary form:
         *   |        | 36         |
         *   |*STBT   | 11  8/7  4 |      0 - 000   2 - 010   5 - 100    6 - 110
         *   |        | 37         |      1 - 001   3 - 011   5 - 101    7 - 111
         *    ---------------------
         *
         *   Both the source and destination bit portions of the post-byte are
         *   looked at by the 6309 as the actual bit NUMBER to transfer/store.
         *   Use the binary equivalent of the numbers (0 thru 7) and position
         *   them into the bit area of the post byte.
         */

        /// <summary>
        /// Logically AND Register Bit with Memory Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BAND()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Logically AND Register Bit with Inverted Memory Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BIAND()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Logically OR Memory Bit with Register Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BOR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Logically OR Register Bit with Inverted Memory Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BIOR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Exclusive-OR Register Bit with Memory Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BEOR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Exclusively-OR Register Bit with Inverted Memory Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void BIEOR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Load Memory Bit into Register Bit (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void LDBT()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Store value of a Register Bit into Memory (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void STBT()
        {
            // Placeholder for 6309 code.
        }

        #endregion
    }
}
