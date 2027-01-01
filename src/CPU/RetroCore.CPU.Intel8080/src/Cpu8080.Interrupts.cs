//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;

namespace RetroCore.CPU.Intel8080
{
    public partial class Cpu8080
    {
        /// <summary>
        /// Clocks of the RESTART the 8085 generates itself for TRAP, RST 7.5, RST 6.5 and RST 5.5:
        /// a first machine cycle of six states and two stack writes of three.
        /// </summary>
        /// <remarks>
        /// Source: Intel, MCS-80/85 Family User's Manual, January 1983, page 2-15 with figure 2-19.
        /// Out of HLT it is the same (page 2-16 with figure 2-20). The 8080 has none of these pins.
        /// </remarks>
        private const int InternalRestartClocks = 12;

        /// <summary>
        /// Check for pending interrupts and execute the associated vectored restart.
        /// Called by <see cref="ExecuteOne"/> <i>before</i> fetching the next
        /// instruction — matches the real 8080 / 8085 silicon behaviour where the
        /// interrupt-service window opens between instruction boundaries.
        ///
        /// <para>Priority order (highest first) matches the 8085 specification:</para>
        /// <list type="number">
        ///   <item><description>TRAP — non-maskable, always serviced when pending. Vector 0x24.</description></item>
        ///   <item><description>RST7.5 — maskable, sticky flip-flop, cleared only by internal logic. Vector 0x3C.</description></item>
        ///   <item><description>RST6.5 — maskable. Vector 0x34.</description></item>
        ///   <item><description>RST5.5 — maskable. Vector 0x2C.</description></item>
        ///   <item><description>INTR — maskable, non-vectored. Reads opcode off the data bus (<see cref="Intel8080Registers.INTR_Opcode"/>) and executes it — no automatic PC save; the opcode is typically a RST or CALL instruction that pushes PC itself.</description></item>
        /// </list>
        ///
        /// <para>Reference: https://www.geeksforgeeks.org/interrupts-8085-microprocessor/</para>
        /// </summary>
        /// <returns>Clocks the interrupt entry took, or 0 when no interrupt was taken.</returns>
        public int CheckForInterrupt()
        {
            /*
             Check for interrupts in this order

                TRAP highest
                RST7.5
                RST6.5
                RST5.5
                INTR lowest
            */

            int vector = -1;
            int entryClocks = 0;

            // Any interrupts pending ?
            if (_regs.InterruptPending == 0) return 0;

            if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.TRAP))
            {
                _regs.InterruptEnable = false;
                _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.TRAP);
                vector = 0x24; // TRAP address

                Logger.Log($"Interrupt TRAP, jump to {vector:X4}", Logger.LogLevel.Opcodes);
            }
            else if (_regs.InterruptEnable)
            {
                if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST7_5) && !_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST7_5))
                {
                    _regs.InterruptEnable = false;
                    _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.RST7_5, true);
                    vector = 0x3C;

                    Logger.Log($"Interrupt RST 7.5, jump to {vector:X4}", Logger.LogLevel.Opcodes);
                }
                else if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST6_5) && !_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST6_5))
                {
                    _regs.InterruptEnable = false;
                    _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.RST6_5);
                    vector = 0x34;

                    Logger.Log($"Interrupt RST 6.5, jump to {vector:X4}", Logger.LogLevel.Opcodes);
                }
                else if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST5_5) && !_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST5_5))
                {
                    _regs.InterruptEnable = false;
                    _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.RST5_5);
                    vector = 0x2C;

                    Logger.Log($"Interrupt RST 5.5, jump to {vector:X4}", Logger.LogLevel.Opcodes);
                }
                else if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.INTR))
                {
                    _regs.InterruptEnable = false;
                    _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.INTR);
                    EndHalt();

                    _regs.ClearExecutingTempRegs();
                    // Execute the instruction the external interrupt controller placed on the data bus:
                    // typically a RST n (single-byte vectored restart), or a CALL with its address.
                    Intel8080Instruction? instruction = _inst.Lookup(_regs.INTR_Opcode);

                    if (instruction != null)
                    {
                        // The instruction runs as if it had been fetched, so it takes the clocks it
                        // always takes on this processor. (MCS-80/85 Family User's Manual, January
                        // 1983: pages 2-13 and 2-14 for the 8085, page 4-11 for the 8080.) The count
                        // is set first because a conditional handler adds to it. PC stays where it is,
                        // so what the instruction pushes is the interrupted address.
                        Intel8080FetchedInstruction fromBus = _pooledFetched;
                        fromBus.Clear();
                        fromBus.StartAddress = _regs.PC;
                        fromBus.OpCode = _regs.INTR_Opcode;
                        fromBus.instruction = instruction;
                        fromBus.OpcodeArgument = instruction.OpcodeData == OpcodeDataType.ByteData
                            ? (byte)_regs.INTR_Operand
                            : _regs.INTR_Operand;
                        _regs.fetchedInstructionRef = fromBus;
                        _regs.Cycles = _cpuType != CpuType.Cpu8080 ? instruction.Cycles8085 : instruction.Cycles;
                        instruction.Execute?.Invoke();
                        entryClocks = _regs.Cycles;
                    }
                    Logger.Log($"Interrupt INTR, executing 0x{_regs.INTR_Opcode:X4}", Logger.LogLevel.Opcodes);
                    _regs.INTR_Opcode = 0x00; // clear opc
                    _regs.INTR_Operand = 0;
                }
            }

            // Vector set ?
            if (vector > 0)
            {
                EndHalt();

                // Push the return address (the PC of the instruction that would have run next).
                // Out of HLT that is the instruction after it: PC moved past the HLT when it was fetched.
                ushort returnPc = (ushort)_regs.PC;
                StackPushWord(returnPc);

                ushort callerPc = (ushort)_regs.PC;
                _regs.PC = (ushort)vector;

                // Notify the call-stack tracker so interrupt entries appear
                // in stack traces. Without this, an IRQ that lands inside a
                // handler is invisible to the debugger — the tracker would
                // only see the matching RET as an unbalanced pop. The hook
                // is null-checked so attaching no debugger costs one branch.
                CallStack?.OnCall(callerPc: callerPc, targetPc: (uint)vector, returnPc: returnPc);

                entryClocks = InternalRestartClocks;
            }

            return entryClocks;
        }

        /// <summary>
        /// Lets the CPU run again after HLT. Called only when an interrupt is taken: one that is
        /// masked or switched off leaves the CPU halted.
        /// </summary>
        /// <remarks>
        /// Source: Intel, MCS-80/85 Family User's Manual, January 1983: pages 2-8 (figure 2-11,
        /// VALIDINT) and 2-16 for the 8085, page 4-13 for the 8080. RESET ends it too, in
        /// <see cref="Reset"/>.
        /// </remarks>
        private void EndHalt()
        {
            _regs.stopMode &= ~RetroCore.CPU.Base.StopMode.WAIT;
        }

        /// <summary>
        /// Raise <paramref name="pin"/> on the interrupt latch. External peripherals
        /// (timers, UARTs, etc.) call this to signal the CPU — the pending bit is
        /// sampled on the next <see cref="ExecuteOne"/> call.
        /// </summary>
        /// <param name="pin">Which interrupt pin to raise. TRAP / RSTx.5 / INTR.</param>
        public void SetInterruptPending(Intel8080Registers.InterruptPin pin)
        {
            _regs.SetInterruptPending(pin);
        }

        /// <summary>
        /// Drop <paramref name="pin"/> from the interrupt latch. RST7.5 is latched on
        /// the silicon's sticky flip-flop — external callers cannot clear it; only the
        /// CPU's own interrupt-service path does, through the internal overload.
        /// </summary>
        /// <param name="pin">Which interrupt pin to clear.</param>
        public void ClearInterruptPending(Intel8080Registers.InterruptPin pin)
        {
            _regs.ClearInterruptPending(pin);
        }

        /// <summary>
        /// Set the opcode external hardware places on the data bus in response to an
        /// INTR acknowledgement. Typically a single-byte <c>RST n</c> instruction. The
        /// interrupt controller raises INTR and drops this opcode in one go; the CPU
        /// then executes the opcode inline when it services INTR. For a <c>CALL</c> use
        /// <see cref="Set_INTR_Opcode(byte, ushort)"/>.
        /// </summary>
        /// <param name="opcode">Opcode to execute in response to INTR — usually 0xC7..0xFF (RST 0..7).</param>
        public void Set_INTR_Opcode(byte opcode)
        {
            Set_INTR_Opcode(opcode, 0);
        }

        /// <summary>
        /// Raise INTR with an instruction of more than one byte for the data bus, such as the
        /// <c>CALL</c> an 8259 interrupt controller gives.
        /// </summary>
        /// <remarks>
        /// The CPU asks for the other bytes with further interrupt acknowledge cycles and does not
        /// move PC while it does. Source: Intel, MCS-80/85 Family User's Manual, January 1983, pages
        /// 2-13 and 2-14 for the 8085; MCS-80 User's Manual, October 1977, page 6-33 for the 8080.
        /// </remarks>
        /// <param name="opcode">First byte, for example 0xCD for <c>CALL</c>.</param>
        /// <param name="operand">
        /// The bytes after it, the first of them in the low half: for a <c>CALL</c> its address.
        /// </param>
        public void Set_INTR_Opcode(byte opcode, ushort operand)
        {
            _regs.SetInterruptPending(Intel8080Registers.InterruptPin.INTR);
            _regs.INTR_Opcode = opcode;
            _regs.INTR_Operand = operand;
        }
    }
}
