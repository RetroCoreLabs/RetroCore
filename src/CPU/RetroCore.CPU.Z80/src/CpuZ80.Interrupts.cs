//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    public partial class CpuZ80
    {
        /// <summary>
        /// Raised by RETI (ED 4D), which the Z80 peripheral chips look for on the bus to end the interrupt in
        /// service (Zilog UM008101-0601 p. 29).
        /// </summary>
        public event ReturnFromInterruptHandler? OnReturnFromInterrupt;

        /// <summary>
        /// Asked for the byte on the data bus when the CPU takes a maskable interrupt, for a device that chooses
        /// its vector then, such as the Z80 CTC. When null, the byte given to <see cref="SetINT"/> or
        /// <see cref="SetIntLine"/> is used.
        /// </summary>
        public InterruptAcknowledgeHandler? InterruptAcknowledge { get; set; }

        /// <summary>
        /// Checks for pending interrupts and delivers the highest-priority one that can be serviced now.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Called by <see cref="ExecuteOne"/> before the next instruction is fetched. This matches the silicon, where
        /// the interrupt-service window opens between instructions. Either interrupt ends a HALT (IsHalted and
        /// StopMode.WAIT are cleared).
        /// </para>
        /// Priority order, highest first:
        ///  - NMI: non-maskable, always serviced. Pushes PC, clears IFF1 (IFF2 is kept for RETN to restore), jumps to
        ///    0x0066. 11 T-states.
        ///  - INT: maskable, only serviced when IFF1 is true.
        /// What INT does depends on <see cref="InterruptMode"/>:
        ///  - IM 0: executes the opcode the external controller placed on the data bus
        ///    (<see cref="CpuStateZ80.IntDataBus"/>), typically a <c>RST n</c>. The instruction's own T-states and 2
        ///    more.
        ///  - IM 1: vectored <c>CALL 0x0038</c>. 13 T-states.
        ///  - IM 2: vectored <c>CALL</c> through the table at (I shifted left by 8) OR (IntDataBus AND 0xFE). 19
        ///    T-states.
        /// </remarks>
        public void CheckForInterrupt()
        {
            if (_regs.State.NmiPending)
            {
                ServiceNmi();
                return;
            }

            if ((_regs.State.IntPending || _regs.State.IntLineActive) && _regs.State.IFF1)
            {
                ServiceInt();
            }
        }

        /// <summary>
        /// Raise the NMI line. Sampled on the next <see cref="ExecuteOne"/> boundary.
        /// </summary>
        public void SetNMI()
        {
            _regs.State.NmiPending = true;
        }

        /// <summary>
        /// Leaves one interrupt request, which waits until the CPU accepts it.
        /// </summary>
        /// <remarks>
        /// This is right for a device that holds the line until the acknowledge cycle. A device that lets go of the
        /// line by itself uses <see cref="SetIntLine"/>.
        /// </remarks>
        /// <param name="dataBus">
        /// Byte the interrupt controller puts on the data bus. IM 1 ignores it, IM 0 executes it, IM 2 uses it as the
        /// low byte of the vector-table index.
        /// </param>
        public void SetINT(byte dataBus = 0xFF)
        {
            _regs.State.IntPending = true;
            _regs.State.IntDataBus = dataBus;
        }

        /// <summary>
        /// Drop the INT line — called by peripherals when their request is deasserted or after acknowledgement.
        /// </summary>
        public void ClearINT()
        {
            _regs.State.IntPending = false;
        }

        /// <summary>
        /// Sets the level of the INT line.
        /// </summary>
        /// <remarks>
        /// The CPU looks at it at the end of each instruction and keeps no memory of it (Zilog, Z80 CPU User Manual,
        /// UM008011-0816, p. 12): a request that ends while interrupts are off is never seen, and one that is still
        /// there when they are turned on again interrupts once more.
        /// </remarks>
        /// <param name="active">
        /// True while the device holds the line low.
        /// </param>
        /// <param name="dataBus">
        /// Byte on the data bus in the acknowledge cycle; see <see cref="SetINT"/>.
        /// </param>
        public void SetIntLine(bool active, byte dataBus = 0xFF)
        {
            _regs.State.IntLineActive = active;
            if (active)
            {
                _regs.State.IntDataBus = dataBus;
            }
        }

        internal void TellReturnFromInterrupt() => OnReturnFromInterrupt?.Invoke();

        /// <summary>
        /// Services a non-maskable interrupt: clears IFF1, pushes PC and jumps to <c>0x0066</c>, in 11 T-states.
        /// </summary>
        /// <remarks>
        /// IFF2 stays and RETN copies it back (Zilog UM008011-0816 p. 18-19); copying IFF1 into it here would lose the
        /// state when a second NMI comes inside the handler.
        /// </remarks>
        private void ServiceNmi()
        {
            if (_regs.State.IsHalted)
            {
                _regs.State.IsHalted = false;
                _regs.State.StopMode &= ~StopMode.WAIT;
                _regs.State.PC = (ushort)((_regs.State.PC + 1) & AddressMask);  // advance past HALT
            }

            _regs.State.NmiPending = false;
            _regs.State.IFF1 = false;

            if (_busClock != null)
            {
                // "The CPU response to a nonmaskable interrupt is similar to a normal memory read operation. The
                // only difference is that the contents of the data bus are ignored" (Zilog p. 13, figure 10): an
                // opcode fetch whose byte is thrown away, one T-state longer because a push follows, as in RST:
                // 11 (5, 3, 3).
                FetchOpcodeClocked(_regs.State.PC);
                InternalTStates(RefreshAddress, 1);
            }

            ushort returnPc = (ushort)_regs.State.PC;
            ushort callerPc = returnPc;
            _inst.PushWord(returnPc);
            _regs.State.PC = 0x0066;
            _regs.State.Cycles += 11;

            // Notify the call-stack tracker so NMI entries appear in stack
            // traces. Without this, an NMI that lands inside a handler is
            // invisible to the debugger — the tracker would only see the
            // matching RETN as an unbalanced pop. Hook is null-checked so
            // running without a debugger costs one branch.
            CallStack?.OnCall(callerPc: callerPc, targetPc: 0x0066, returnPc: returnPc);

            Logger.Log("[CPU Z80] NMI — jump to 0x0066", Logger.LogLevel.Opcodes);
        }

        /// <summary>
        /// Services a maskable interrupt. Only called when IFF1 is true.
        /// </summary>
        /// <remarks>
        /// Clears both interrupt flip-flops (IFF1 = IFF2 = 0), performs the mode-specific action and pays the T-state
        /// cost that belongs to it.
        /// </remarks>
        private void ServiceInt()
        {
            if (_regs.State.IsHalted)
            {
                _regs.State.IsHalted = false;
                _regs.State.StopMode &= ~StopMode.WAIT;
                _regs.State.PC = (ushort)((_regs.State.PC + 1) & AddressMask);
            }

            _regs.State.IntPending = false;
            _regs.State.IFF1 = false;
            _regs.State.IFF2 = false;
            bool clocked = _busClock != null;
            if (clocked) StartAcknowledgeClocked();
            if (InterruptAcknowledge != null)
            {
                _regs.State.IntDataBus = InterruptAcknowledge();
            }
            if (clocked) EndAcknowledgeClocked();

            ushort intReturnPc = (ushort)_regs.State.PC;
            ushort intCallerPc = intReturnPc;
            uint intVector = 0;

            switch (_regs.State.InterruptMode)
            {
                case InterruptMode.Mode0:
                    {
                        // Execute the opcode the controller put on the data bus.
                        // Default 0xFF (RST 38H) if nothing was set — matches
                        // many Z80 systems' wiring.
                        byte op = _regs.State.IntDataBus;
                        Z80Instruction? instr = _inst.Lookup(op);
                        if (instr != null)
                        {
                            // The acknowledge cycle stands in for the opcode fetch and is two T-states longer;
                            // what the instruction adds to its fetch follows as always.
                            if (clocked) InternalTStates(RefreshAddress, instr.IdleAfterFetch);
                            instr.Execute?.Invoke();
                            // Two more than the instruction by itself (Zilog UM008011-0816 p. 19).
                            _regs.State.Cycles += instr.Cycles + 2;
                        }
                        else
                        {
                            // Fall back to RST 38H behaviour.
                            if (clocked) InternalTStates(RefreshAddress, 1);
                            _inst.PushWord(_regs.State.PC);
                            _regs.State.PC = 0x0038;
                            _regs.State.Cycles += 13;
                        }
                        Logger.Log($"[CPU Z80] INT IM0 — executed 0x{op:X2}", Logger.LogLevel.Opcodes);
                        break;
                    }

                case InterruptMode.Mode1:
                    // A restart to 0038h, two T-states longer than RST (Zilog p. 19): the acknowledge cycle of 7
                    // with the T-state before the push, then the two writes.
                    if (clocked) InternalTStates(RefreshAddress, 1);
                    _inst.PushWord(_regs.State.PC);
                    _regs.State.PC = 0x0038;
                    intVector = 0x0038;
                    _regs.State.Cycles += 13;
                    Logger.Log("[CPU Z80] INT IM1 — jump to 0x0038", Logger.LogLevel.Opcodes);
                    break;

                case InterruptMode.Mode2:
                    {
                        // Vector table address = (I << 8) | (IntDataBus & 0xFE).
                        // "seven to fetch the lower eight bits from the interrupting device, six to save the
                        // program counter, and six to obtain the jump address" (Zilog p. 20): the program counter
                        // is pushed before the table is read.
                        ushort tableAddr = (ushort)((_regs.State.I << 8) | (_regs.State.IntDataBus & 0xFE));
                        if (clocked) InternalTStates(RefreshAddress, 1);
                        _inst.PushWord(_regs.State.PC);
                        ushort vector = _inst.DataBus.ReadMemory16(tableAddr);
                        _regs.State.PC = vector;
                        intVector = vector;
                        _regs.State.Cycles += 19;
                        Logger.Log($"[CPU Z80] INT IM2 — table {tableAddr:X4} → {vector:X4}", Logger.LogLevel.Opcodes);
                        break;
                    }
            }

            // Mode 0 executes an opcode (typically RST n which itself
            // pushes PC + jumps); the RST handler's own OnCall hook covers
            // tracker bookkeeping for that path. Modes 1 + 2 push PC here
            // and jump to a vector — we record the tracker frame for them
            // explicitly. Hook is null-checked to keep the no-debugger
            // hot-path cost at one branch.
            if (intVector != 0)
            {
                CallStack?.OnCall(callerPc: intCallerPc, targetPc: intVector, returnPc: intReturnPc);
            }
        }
    }
}
