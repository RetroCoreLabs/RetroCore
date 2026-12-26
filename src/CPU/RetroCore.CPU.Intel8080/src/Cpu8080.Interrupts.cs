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
        ///   <item><description>INTR — maskable, non-vectored. Reads opcode off the data bus (<see cref="Intel8080Registers.INTR_Opcode"/>) and executes it — no automatic PC save; the opcode is typically a RST instruction that pushes PC itself.</description></item>
        /// </list>
        ///
        /// <para>Reference: https://www.geeksforgeeks.org/interrupts-8085-microprocessor/</para>
        /// </summary>
        public void CheckForInterrupt()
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

            // Any interrupts pending ?
            if (_regs.InterruptPending == 0) return;

            // Clear the WAIT flag to let the CPU continue executing
            if (_regs.stopMode.HasFlag(RetroCore.CPU.Base.StopMode.WAIT))
            {
                _regs.stopMode &= ~RetroCore.CPU.Base.StopMode.WAIT;
            }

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

                    _regs.ClearExecutingTempRegs();
                    // Execute the opcode the external interrupt controller placed on the data bus.
                    // This is typically a RST n instruction (single-byte vectored restart).
                    Intel8080Instruction? instruction = _inst.Lookup(_regs.INTR_Opcode);

                    if (instruction != null)
                    {
                        instruction.Execute?.Invoke();
                        _regs.Cycles += instruction.Cycles;
                    }
                    Logger.Log($"Interrupt INTR, executing 0x{_regs.INTR_Opcode:X4}", Logger.LogLevel.Opcodes);
                    _regs.INTR_Opcode = 0x00; // clear opc
                }
            }

            // Vector set ?
            if (vector > 0)
            {
                // Push the return address (the PC of the instruction that would have run next).
                // If waking from a HLT, PC was already past the HLT after fetch — the legacy
                // code pushed PC+1 in that case to match silicon behaviour. We preserve the
                // same convention here because the HLT-wake return-address is 1 byte past
                // the HLT opcode per the 8080 programmer's manual.
                ushort returnPc;
                if (_regs.stopMode.HasFlag(RetroCore.CPU.Base.StopMode.WAIT))
                {
                    returnPc = (ushort)(_regs.PC + 1);
                    StackPushWord(returnPc);
                }
                else
                {
                    returnPc = (ushort)_regs.PC;
                    StackPushWord(returnPc);
                }

                ushort callerPc = (ushort)_regs.PC;
                _regs.PC = (ushort)vector;

                // Notify the call-stack tracker so interrupt entries appear
                // in stack traces. Without this, an IRQ that lands inside a
                // handler is invisible to the debugger — the tracker would
                // only see the matching RET as an unbalanced pop. The hook
                // is null-checked so attaching no debugger costs one branch.
                CallStack?.OnCall(callerPc: callerPc, targetPc: (uint)vector, returnPc: returnPc);

                // Interrupt takes 12 cycles (silicon-timing constant for the vectored restart sequence).
                _regs.Cycles += 12;
            }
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
        /// then executes the opcode inline when it services INTR.
        /// </summary>
        /// <param name="opcode">Opcode to execute in response to INTR — usually 0xC7..0xFF (RST 0..7).</param>
        public void Set_INTR_Opcode(byte opcode)
        {
            _regs.InterruptPending |= 1 << (int)Intel8080Registers.InterruptPin.INTR;
            _regs.INTR_Opcode = opcode;
        }
    }
}
