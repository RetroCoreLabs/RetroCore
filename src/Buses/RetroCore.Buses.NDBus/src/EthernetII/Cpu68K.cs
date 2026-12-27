//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The 68000 of the Ethernet II card together with the board logic around it: the clock, the
    /// halt line, the priority part for interrupt levels 1 to 7 and the interrupt acknowledge.
    /// </summary>
    /// <remarks>
    /// <para>Written new for the move. In the old repository the 68000 emulator itself was a class
    /// of this name and had all of this inside it. This repository's 68000
    /// (<see cref="MC68KCpu"/>) runs one whole instruction per call and is told one interrupt
    /// level and vector by the hardware around it, so the board logic lives here and the card and
    /// its tests keep calling the names they called before. Only members that the card or a test
    /// uses are here.</para>
    ///
    /// <para>Clocks: the old emulator had a clock count on one instruction only (NOP: 4) and
    /// none on any other, and entering an interrupt cost none. So one call of
    /// <see cref="ExecuteOneClockCycle"/> ran one whole instruction, and a NOP held the CPU for
    /// 4 calls. That is kept here as it was, because the card is clocked by the ND-100 side at
    /// the rate the old code clocked it and the card's tests count those calls. This
    /// repository's 68000 does count real clocks per instruction; they are not used by this
    /// class. Giving the card's 68000 its real clock is an open question of the move (question
    /// 37 in the questions file of the move).</para>
    ///
    /// <para>Difference from the old emulator that stays: the old "runaway guard" (halt after
    /// many traps in a row) is not carried over.</para>
    /// </remarks>
    public sealed class Cpu68K
    {
        private readonly MC68KCpu _core;

        /// <summary>This repository's 68000 that runs the card's firmware.</summary>
        public MC68KCpu Core => _core;

        /// <summary>The registers, under the names of the old emulator. Card: 4 uses; tests: 61.</summary>
        public readonly Cpu68KRegisterView regs;

        // Clocks still to pass before the instruction that ran last is over. Old emulator:
        // regs.Cycles.
        private int _clocksLeft;

        // The old emulator's instruction table gave NOP a clock count of 4 ("cycles: 4") and
        // every other instruction none.
        private const ushort NopOpcode = 0x4E71;
        private const int OldClocksOfNop = 4;

        // Set when the 68000 asks for an interrupt vector: the step that is running enters an
        // interrupt and runs no instruction.
        private bool _interruptEntered;

        // The halt line (old emulator: the HALT bit of its stop mode).
        private bool _halted;

        // Set by a reset that found start address 0: no valid code in RAM, so the CPU does not
        // run (old emulator: stop mode STOP).
        private bool _stoppedNoCode;

        /// <summary>Creates the card's 68000 on the card's bus.</summary>
        /// <param name="bus">The card's own bus.</param>
        /// <param name="level">Which 68000 family member.</param>
        public Cpu68K(ISystemBus bus, CpuLevel level)
        {
            _core = new MC68KCpu(bus, level);
            // The interrupt acknowledge cycle: the 68000 asks for the vector when it takes the interrupt.
            _core.InterruptVectorRequest = AnswerInterruptVector;
            regs = new Cpu68KRegisterView(_core, this);
        }

        #region System clock ticker

        /// <summary>
        /// One clock of the 68000. When the last instruction's clocks are used up: look for an
        /// interrupt, then run the next instruction and take its clock count (the old emulator's
        /// count: 4 for NOP, none for all others). Then one clock passes.
        /// </summary>
        /// <param name="IsStepping">Not used (old signature).</param>
        /// <returns>The program counter.</returns>
        public uint ExecuteOneClockCycle(bool IsStepping)
        {
            //Handle waiting Interrupts and NMI (but only between instructions)
            if (_clocksLeft == 0)
            {
                CheckAndHandleInterrupts();
            }

            if (!_halted && !_stoppedNoCode)
            {
                if (_clocksLeft == 0)
                {
                    // Cycles == 0 means we are starting a new opcode
                    long finishedBefore = _core.TotalInstructionsExecuted;
                    _interruptEntered = false;
                    _core.ExecuteOneSafe();
                    if (_interruptEntered)
                    {
                        // Old emulator: entering the interrupt and the first instruction of
                        // its handler happened in the same clock.
                        _core.ExecuteOneSafe();
                    }

                    // Old emulator: regs.Cycles = the instruction's count from the table.
                    if (_core.TotalInstructionsExecuted != finishedBefore && _core.State.IR == NopOpcode)
                        _clocksLeft = OldClocksOfNop;
                    else
                        _clocksLeft = 0;

                    // The RESET instruction ran: reset the devices around the cpu.
                    if (_core.State.ResetPending != 0)
                    {
                        _core.State.ResetPending = 0;
                        ExecuteResetAck();
                    }
                }

                if (_clocksLeft > 0)
                    _clocksLeft--;
            }

            return _core.State.PC;
        }

        #endregion System clock ticker

        /// <summary>
        /// Halt the processor
        /// </summary>
        /// <param name="halt"></param>
        internal void SetHalt(bool halt)
        {
            _halted = halt;
        }

        /// <summary>
        /// Takes away every reason the CPU stands still: the halt line, "no code after reset",
        /// the STOP instruction and the halt after a double fault. Old emulator: the assignment
        /// <c>regs.stopMode = StopMode.NONE</c>.
        /// </summary>
        internal void ClearAllStops()
        {
            _halted = false;
            _stoppedNoCode = false;
            _core.State.StopFlag = 0;
            _core.State.HaltedFlag = 0;
        }

        /// <summary>
        /// Raise a bus error trap
        /// </summary>
        public void RaiseTrapBusError(uint physical_address, uint virtual_address, bool isRead, byte MemorySpace)
        {
            // Old emulator: threw its own trap exception from inside the memory access. Here the
            // 68000's safe step catches this one and enters the bus error.
            throw new BusErrorException(virtual_address, isRead);
        }

        #region External Interrupts

        // Interrupt acknowledge event
        public delegate void InterruptAckEvent(InterruptAck iack);
        public event InterruptAckEvent? OnInterruptAck;

        // Reset acknowledge event
        public delegate void ResetAckEvent();
        public event ResetAckEvent? OnReset;

        /// <summary>
        /// Bitmask of pending interrupt levels (bit N = level N pending).
        /// Visible for testing/debugging level-triggered interrupt behavior.
        /// </summary>
        public int pending_irq = 0;
        bool nmi_pending;

        /// <summary>
        /// When CPU is reset or when the reset instruction is executed
        /// </summary>
        public void ExecuteResetAck()
        {
            if (OnReset != null)
            {
                OnReset();
            }
        }

        public void SetIrqFlag(IrqType type)
        {
            switch (type)
            {
                case IrqType.RESET:
                    Logger.Log($"Executing RESET", Logger.LogLevel.CPU);

                    // Default after a reset we enable the "on board" interrupt controller logic
                    _InterruptControllerEnabled = true;

                    // Reset devices around the cpu
                    ExecuteResetAck();

                    // Clear the cpu; it reads the initial SP and the initial PC from the vectors
                    _core.Reset();
                    _clocksLeft = 0;
                    _halted = false;

                    if (_core.State.PC == 0)
                        _stoppedNoCode = true; // No valid code in RAM; so dont run CPU
                    else
                        _stoppedNoCode = false;
                    break;
                default:
                    break;
            }
        }

        #endregion External Interrupts

        #region Interrupt using "Interrupt controller" logic (like having an 74LS148 priority encoder)

        /// <summary>
        /// Controls if the Interrupts are enabled or not
        /// </summary>		
        private bool _InterruptControllerEnabled = false;

        public void EnableInterrupts(bool state)
        {
            // Log if there is a state change
            if (_InterruptControllerEnabled != state)
            {
                if (state)
                {
                    Logger.Log($"IRQ Controller: Enabled", Logger.LogLevel.CPU);
                }
                else
                {
                    Logger.Log($"IRQ Controller: Disabled", Logger.LogLevel.CPU);
                }
                _InterruptControllerEnabled = state;
            }
        }

        /// <summary>
        /// The CPU has seven interrupt levels, with levels 1 through 7 being strictly prioritized.
        /// This means a higher number can always interrupt a lower one.
        /// In the status register, you can use a special instruction to set the minimum interrupt level, which blocks interrupts at that level or lower.
        /// For instance, if you set the interrupt level to 3, only levels 4 to 7 can cause an exception.
        /// 
        /// Level 7 is a Non-maskable interrupt (NMI) and can't be ignored. Level 1 can be interrupted by any higher level, and level 0 means no interrupts at all (or interrupts are disabled).
        /// </summary>
        /// <param name="interruptLevel"></param>
        public void InterruptControllerSetInterrupt(byte interruptLevel, bool state = true)
        {
            if (state)
            {
                Logger.Log($"IRQ Controller: Setting level {interruptLevel}]", Logger.LogLevel.CPU);
                SetPendingInterrupt(interruptLevel);
            }
            else
            {
                Logger.Log($"IRQ Controller: Clearing level {interruptLevel}]", Logger.LogLevel.CPU);
                ClearPendingInterrupt(interruptLevel);
            }
        }

        /// <summary>
        /// Set Bit flag for the pending interrupt level
        /// </summary>
        /// <param name="interruptLevel"></param>
        private void SetPendingInterrupt(byte interruptLevel)
        {
            if (interruptLevel == 7) // NMI
            {
                // NMI active ?
                if (regs.IPL == 7)
                {
                    // NMI was active, queue a NMI interrupt
                    nmi_pending = true;
                    return;
                }
            }

            // Queue the interrupt
            pending_irq |= 1 << interruptLevel;
        }

        /// <summary>
        /// Clear Bit flag for the pending interrupt level
        /// </summary>
        /// <param name="pendingInterruptLevel"></param>
        private void ClearPendingInterrupt(byte pendingInterruptLevel)
        {
            if ((pendingInterruptLevel == 7) && (nmi_pending))
            {
                nmi_pending = false; // clear the nmi pending
                return;
            }

            // Clear the interrupt pending bit
            pending_irq &= ~(1 << pendingInterruptLevel);
        }

        /// <summary>
        /// Calulate the higheste interrupt nymber based
        /// on the bits set in the interrupt controller
        /// </summary>
        /// <returns></returns>
        private byte GetHighestPendingInterruptLevel()
        {
            // Extract the current interrupt priority level from the status register
            byte currentIPL = regs.IPL;

            // Check for NMI (level 7)
            if (nmi_pending)
            {
                nmi_pending = false;
                return 7; // Level 7 corresponds to NMI
            }

            // Check if there are any pending interrupts
            if (pending_irq == 0)
            {
                return 0;
            }

            // The CPU has seven interrupt levels, with levels 1 through 7 being strictly prioritized.
            for (int i = 7; i > 0; i--)
            {
                // Check if the interrupt is pending
                if ((pending_irq & (1 << i)) != 0)
                {
                    // Check if the interrupt is of higher priority than the current IPL
                    if (i > currentIPL)
                    {
                        // Yes, return the interrupt level
                        //pending_irq &= ~(1 << i);
                        return (byte)i;
                    }
                }
            }

            return 0;
        }

        #endregion Interrupt using "Interrupt controller" logic (like having an 74LS148 priority encoder)

        /// <summary>
        /// Check and Handle pending interrupts
        /// Called by the CPU every clock cycles after an instruction completes
        /// </summary>
        private void CheckAndHandleInterrupts()
        {
            // Nothing stands on the 68000's interrupt lines unless this instruction boundary finds
            // a request below.
            _core.PendingInterruptLevel = 0;
            _core.PendingInterruptVector = 0;

            byte pendingInterruptLevel = GetHighestPendingInterruptLevel();

            // Check if interrupt controller has been disabled
            // But Interrupt Level 7 is still served.??
            if ((!_InterruptControllerEnabled)) return;  //&& (pendingInterruptLevel != 7)) return;

            if (pendingInterruptLevel != 0)
            {
                // (Old emulator: woke the CPU from a STOP instruction here. This repository's
                // 68000 does that itself when it takes the interrupt.)

                // If the CPU is still stopped for another reason (HALT/CRASHED/PAUSED/STOP),
                // do not service the interrupt.
                if (_halted || _stoppedNoCode || _core.State.HaltedFlag != 0 || _core.StopMode != StopMode.NONE) return;

                // The level goes onto the 68000's interrupt lines. The 68000 takes it in the step
                // the caller makes right after this, and asks for the vector at that moment
                // (AnswerInterruptVector below).
                _core.PendingInterruptLevel = pendingInterruptLevel;
            }
        }

        /// <summary>
        /// The interrupt acknowledge cycle. Called by the 68000 at the moment it takes the
        /// interrupt at <paramref name="level"/>; the card is asked who it is, and the answer is
        /// the vector the 68000 enters through.
        /// </summary>
        /// <param name="level">The interrupt level the 68000 is taking.</param>
        /// <returns>The vector number.</returns>
        private int AnswerInterruptVector(int level)
        {
            _interruptEntered = true;
            byte pendingInterruptLevel = (byte)level;

            // vector number = 24 + interrupt priority level
            byte vectorNumber = (byte)((byte)TrapVector.SpuriousInterrupt + pendingInterruptLevel);

            // Enter Interrupt Acknowledge cycle

            // Clear the pending interrupt BEFORE the IACK callback.
            // MC68000 uses level-triggered interrupts: the device's IACK handler
            // may re-assert the interrupt (e.g., MFP clears one pending then timer
            // fires again). Clearing first ensures the re-assertion isn't lost.
            ClearPendingInterrupt(pendingInterruptLevel);

            // Potentially obtain a vector number from the interrupting device
            InterruptAck iack = new InterruptAck(pendingInterruptLevel);
            iack.VectorNumber = vectorNumber;

            /// Raise event to allow external logic to handle the interrupt
            if (OnInterruptAck != null)
            {
                OnInterruptAck(iack);
            }

            // Interrupt handled ?
            if (iack.handled)
            {
                switch (iack.interruptAck)
                {
                    case InterruptAck.InterruptAckType.AutoVector:
                        // use precalculated value
                        break;
                    case InterruptAck.InterruptAckType.Spurious:
                        vectorNumber = (byte)TrapVector.SpuriousInterrupt;
                        break;
                    case InterruptAck.InterruptAckType.Vectored:
                        if ((vectorNumber >= 0x02) && (vectorNumber <= 0xff))
                        {
                            vectorNumber = iack.VectorNumber;
                        }
                        break;
                    default:
                        break;
                }
            }

            Logger.Log($"Handling interrupt level {iack.InterruptLevel}. Vector = {(TrapVector)iack.VectorNumber}", Logger.LogLevel.CPU);

            // (Old emulator: jumped to the interrupt routine here. This repository's 68000 enters
            // the interrupt itself, through the vector returned.)
            return vectorNumber;
        }
    }

    /// <summary>
    /// The card's 68000 registers under the names the old emulator gave them. Only what the card
    /// or a test reads or writes.
    /// </summary>
    public sealed class Cpu68KRegisterView
    {
        private readonly MC68KCpu _core;
        private readonly Cpu68K _owner;

        internal Cpu68KRegisterView(MC68KCpu core, Cpu68K owner)
        {
            _core = core;
            _owner = owner;
        }

        /// <summary>Program counter. Card: 2 uses; tests: 35.</summary>
        public uint PC { get => _core.State.PC; set => _core.State.PC = value; }

        /// <summary>Interrupt priority level - Current interrupt mask. Tests: 7 uses.</summary>
        public byte IPL { get => (byte)(_core.State.InterruptMask & 7); set => _core.State.InterruptMask = value & 7; }

        /// <summary>Address register 0. Tests.</summary>
        public uint A0 => _core.State.A0;

        /// <summary>Address register 1. Tests.</summary>
        public uint A1 => _core.State.A1;

        /// <summary>Address register 2. Tests.</summary>
        public uint A2 => _core.State.A2;

        /// <summary>Address register 3. Tests.</summary>
        public uint A3 => _core.State.A3;

        /// <summary>Data register 0. Tests.</summary>
        public uint D0 => _core.State.D0;

        /// <summary>Data register 1. Tests.</summary>
        public uint D1 => _core.State.D1;

        /// <summary>The function code of the last bus access. Card: 2 uses (trace and bus error log).</summary>
        public int FunctionCode => _core.State.FunctionCode;

        /// <summary>The status register, as a value that prints the way the old one did. Tests: 3 uses.</summary>
        public Cpu68KStatusRegisterView StatusRegister => new Cpu68KStatusRegisterView(SRHelpers.GetSR(ref _core.State), _core);

        // The members below came back on 2026-12-27 for two copied test files that run a firmware
        // routine on the card's 68000 by hand (Nd100EthernetIIOracleDramDumpTests,
        // Nd100TcpIpFirmwareExecutionTests). Each is the old member; the count is its uses there.

        /// <summary>
        /// Read ADDRESS register. Register 7 is the stack pointer of the current mode (user or
        /// supervisor), in the old emulator and in this repository's. Tests: 1 use.
        /// </summary>
        /// <param name="reg">ADDRESS Register 0-7</param>
        public uint ReadA(int reg) => RegisterAccess.ReadA(ref _core.State, reg);

        /// <summary>
        /// Write ADDRESS register, all 32 bits (the old method's default size; no test passes another).
        /// Tests: 5 uses.
        /// </summary>
        /// <param name="reg">ADDRESS Register 0-7</param>
        /// <param name="value">32 bit value</param>
        public void WriteA(int reg, uint value) => RegisterAccess.WriteA(ref _core.State, reg, value);

        /// <summary>Read DATA register 0-7. Tests: 1 use.</summary>
        public uint ReadD(int reg) => RegisterAccess.ReadD(ref _core.State, reg);

        /// <summary>Write DATA register 0-7, all 32 bits (the old method's default size). Tests: 1 use.</summary>
        public void WriteD(int reg, uint value) => RegisterAccess.WriteD(ref _core.State, reg, value, OperationSize.Long);

        /// <summary>Address register 5. Tests: 1 use.</summary>
        public uint A5 { get => ReadA(5); set => WriteA(5, value); }

        /// <summary>Address register 6. Tests: 1 use.</summary>
        public uint A6 { get => ReadA(6); set => WriteA(6, value); }

        /// <summary>Address register 7 - Stack pointer (USP/SSP/MSP). Tests: 3 uses.</summary>
        public uint A7 { get => ReadA(7); set => WriteA(7, value); }

        /// <summary>
        /// The supervisor bit of the status register. Old emulator: the bit alone; the two stack
        /// pointers are separate registers there and here, so nothing else moves. Tests: 1 use.
        /// </summary>
        public bool S
        {
            get => _core.State.SupervisorFlag != 0;
            set => _core.State.SupervisorFlag = value ? 1 : 0;
        }

        /// <summary>
        /// The old emulator kept one stop state in its registers. The one use (a test) writes
        /// <see cref="StopMode.NONE"/> to let the CPU run. Any other value has no user and is
        /// refused, so that a new use is seen and built instead of doing something half right.
        /// </summary>
        public StopMode stopMode
        {
            set
            {
                if (value != StopMode.NONE)
                    throw new NotSupportedException("Cpu68K.regs.stopMode: only StopMode.NONE can be written; " + value + " is not built.");
                _owner.ClearAllStops();
            }
        }
    }

    /// <summary>The 68000 status register as a value, with the old emulator's text form.</summary>
    public readonly struct Cpu68KStatusRegisterView
    {
        private readonly ushort _statusRegister;
        private readonly MC68KCpu _core;

        internal Cpu68KStatusRegisterView(ushort statusRegister, MC68KCpu core)
        {
            _statusRegister = statusRegister;
            _core = core;
        }

        /// <summary>
        /// Writes the status register of the CPU. Old emulator: the value was cut to the bits a
        /// 68000 has (mask A71F hex) and stored; the second argument did nothing there (its body
        /// was a comment). Tests: 1 use.
        /// </summary>
        /// <param name="value">The 16 bits.</param>
        /// <param name="triggerIRQ">Not used (old signature).</param>
        public void SetSR(ushort value, bool triggerIRQ = true)
        {
            SRHelpers.SetSR(ref _core.State, (ushort)(value & 0xA71F));
        }

        /// <summary>The 16 bits of the status register.</summary>
        public ushort GetSR() => _statusRegister;

        public override string ToString()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            if ((_statusRegister & 0x8000) != 0)
                sb.Append("T");
            else
                sb.Append("t");

            if ((_statusRegister & 0x2000) != 0)
                sb.Append("S");
            else
                sb.Append("s");

            if ((_statusRegister & 0x1000) != 0)
                sb.Append("M");
            else
                sb.Append("m");

            if ((_statusRegister & 0x0010) != 0)
                sb.Append("X");
            else
                sb.Append("x");

            if ((_statusRegister & 0x0008) != 0)
                sb.Append("N");
            else
                sb.Append("n");

            if ((_statusRegister & 0x0004) != 0)
                sb.Append("Z");
            else
                sb.Append("z");

            if ((_statusRegister & 0x0002) != 0)
                sb.Append("O");
            else
                sb.Append("o");

            if ((_statusRegister & 0x0001) != 0)
                sb.Append("C");
            else
                sb.Append("c");

            return sb.ToString();
        }
    }

    public class InterruptAck : EventArgs
    {
        public enum InterruptAckType
        {
            /// <summary>
            /// Use autovector, this is the most common type of interrupt
            /// </summary>
            AutoVector,

            /// <summary>
            ///  Triggers the spurious interrupt vector (0x18)
            ///  This delightful event occurs on a real 68K if BERR is asserted during the interrupt acknowledge cycle(basically, no devices wanted to RSVP).
            /// </summary>
            Spurious,

            /// <summary>
            ///  DTACK was asserted during the interrupt acknowledge cycle, and the device is providing the vector number.
            /// </summary>
            Vectored

        }
        public InterruptAck(ushort level)
        {
            InterruptLevel = level;
            interruptAck = InterruptAckType.AutoVector;
            handled = false;
        }

        /// <summary>
        /// WHat level is the CPU interrupting at
        /// </summary>
        public ushort InterruptLevel { get; set; }

        /// <summary>
        /// What response is the CPU given from the logic owning the interrupt level
        /// </summary>
        public InterruptAckType interruptAck = InterruptAckType.AutoVector;

        /// <summary>
        /// When InterruptAckType is Vectored, this is the vector number
        /// </summary>
        public byte VectorNumber { get; set; }

        /// <summary>
        /// Set to true if code has handled this event
        /// </summary>
        public bool handled { get; set; }
    }
}
