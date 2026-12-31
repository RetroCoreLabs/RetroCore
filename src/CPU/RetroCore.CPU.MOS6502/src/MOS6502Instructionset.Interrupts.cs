//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Interrupt service path — <c>RESET</c> / <c>NMI</c> / <c>IRQ</c> plus the
    /// <c>BRK</c> / <c>RTI</c> instruction helpers that share the frame layout.
    /// Ported verbatim from legacy <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs</c>
    /// (methods <c>IRQ</c>, <c>NMI</c>, <c>Reset</c>). Interrupt priority matches
    /// silicon: RESET over NMI over IRQ.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>NMI vector — low byte at <c>$FFFA</c>, high byte at <c>$FFFB</c>.</summary>
        public const ushort VECTOR_NMI = 0xFFFA;

        /// <summary>RESET vector — low byte at <c>$FFFC</c>, high byte at <c>$FFFD</c>.</summary>
        public const ushort VECTOR_RESET = 0xFFFC;

        /// <summary>IRQ / BRK vector — low byte at <c>$FFFE</c>, high byte at <c>$FFFF</c>. Shared between maskable IRQ and <c>BRK</c>.</summary>
        public const ushort VECTOR_IRQ = 0xFFFE;

        /// <summary>
        /// Service a maskable IRQ — no-op when the I flag is set (interrupts disabled).
        /// Pushes PC and the status register (with B cleared so the RTI handler can
        /// tell IRQ from BRK), sets I, then jumps through the IRQ vector at
        /// <c>$FFFE/$FFFF</c>. Matches silicon including the 7-cycle timing.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ServiceIRQ()
        {
            if (_regs.State.I) return;

            ushort returnPc = _regs.State.PC;
            Push16(returnPc);

            _regs.State.B = false;
            Push(_regs.GetStatusRegister());
            _regs.State.I = true;
            // 65C02 clears the decimal flag on interrupt entry; NMOS leaves D unchanged.
            if (_cpuLevel == CpuLevel6502.CMOS_65C02) _regs.State.D = false;

            _regs.AddressAbsolute = VECTOR_IRQ;
            ushort vector = _data.ReadMemory16(VECTOR_IRQ);
            _regs.State.PC = vector;

            // Notify the call-stack tracker so IRQ entries appear in stack
            // traces — without this the matching RTI is an unbalanced pop.
            _cpu.CallStack?.OnCall(callerPc: returnPc, targetPc: vector, returnPc: returnPc);

            // Legacy setup: 7 cycles is the silicon-correct timing for IRQ entry.
            // The legacy port set Cycles=1 as a workaround for the surrounding
            // cycle-counting loop — here we leave the full 7 so consumers that
            // read TotalCycles see the correct value.
            _regs.State.Cycles = 7;
        }

        /// <summary>
        /// Service a non-maskable interrupt — always fires regardless of the I flag
        /// (NMI is non-maskable by silicon). Same frame layout as IRQ, but reads the
        /// vector from <c>$FFFA/$FFFB</c> and takes 8 cycles.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ServiceNMI()
        {
            ushort returnPc = _regs.State.PC;
            Push16(returnPc);

            _regs.State.B = false;
            Push(_regs.GetStatusRegister());
            _regs.State.I = true;
            // 65C02 clears the decimal flag on interrupt entry; NMOS leaves D unchanged.
            if (_cpuLevel == CpuLevel6502.CMOS_65C02) _regs.State.D = false;

            _regs.AddressAbsolute = VECTOR_NMI;
            ushort vector = _data.ReadMemory16(VECTOR_NMI);
            _regs.State.PC = vector;

            _cpu.CallStack?.OnCall(callerPc: returnPc, targetPc: vector, returnPc: returnPc);

            _regs.State.Cycles = 8;
        }

        /// <summary>
        /// Service the RESET line — loads PC from the reset vector at <c>$FFFC/$FFFD</c>,
        /// clears A / X / Y, parks SP at <c>$FD</c> (matching the three implicit stack
        /// pushes the silicon does before fetching the vector), clears flags except
        /// <c>I</c> which is set to mask IRQs until the boot ROM has a chance to run.
        /// Takes 8 cycles.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ServiceReset()
        {
            _regs.AddressAbsolute = VECTOR_RESET;
            _regs.State.PC = _bus.ReadMemory16(VECTOR_RESET);

            _regs.State.A = 0;
            _regs.State.X = 0;
            _regs.State.Y = 0;
            _regs.State.SP = 0xFD;

            _regs.State.N = false;
            _regs.State.V = false;
            _regs.State.B = false;
            _regs.State.D = false;
            _regs.State.I = true;   // IRQs masked during reset — boot ROM clears when ready.
            _regs.State.Z = false;
            _regs.State.C = false;

            _regs.AddressRelative = 0;
            _regs.AddressAbsolute = 0;
            _regs.FetchedValue = 0;

            _regs.State.Cycles = 8;
        }

        /// <summary>
        /// <c>BRK</c> handler shared by the Control category — software interrupt.
        /// PC is incremented past the BRK-padding byte, then pushed along with the
        /// status register (with B set to 1 in the pushed copy so the RTI handler can
        /// tell BRK from IRQ). The IRQ vector is used as the target — same as a
        /// maskable IRQ would go to.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ServiceBRK()
        {
            // Silicon behaviour: BRK is a 2-byte instruction but the second byte is
            // ignored / reserved. PC points to the "next" byte when we arrive here;
            // bump one more so the return address points past the padding byte.
            _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

            ushort returnPc = _regs.State.PC;
            Push16(returnPc);

            bool saveB = _regs.State.B;
            _regs.State.B = true;
            Push(_regs.GetStatusRegister());    // Push with B=1 (stack copy only).
            _regs.State.B = saveB;

            _regs.State.I = true;
            // 65C02 clears the decimal flag on interrupt entry; NMOS leaves D unchanged.
            if (_cpuLevel == CpuLevel6502.CMOS_65C02) _regs.State.D = false;

            ushort vector = _data.ReadMemory16(VECTOR_IRQ);
            _regs.State.PC = vector;

            _cpu.CallStack?.OnCall(callerPc: returnPc, targetPc: vector, returnPc: returnPc);
        }

        /// <summary>
        /// <c>RTI</c> handler shared by the Control category — return from interrupt.
        /// Pops the status register from the stack first, then pops the 16-bit
        /// return PC. The popped status register's B bit is ignored (B is not a true
        /// hardware latch; it only exists in the pushed stack byte).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ServiceRTI()
        {
            byte sr = Pop();
            _regs.SetStatusRegister(sr);
            _regs.State.PC = Pop16();
            // Notify the tracker so IRQ/NMI/BRK frames pushed by
            // ServiceIRQ/ServiceNMI/ServiceBRK get balanced. Without this
            // the interrupt frame leaks until a forgiving-pop RTS observes
            // a matching enclosing returnPc (per ADR 0003), which is fragile.
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        /// <summary>
        /// Check the IRQ latch (on <see cref="RegistersBase"/>) and service the
        /// highest-priority pending interrupt. Called between instruction boundaries
        /// by <c>CpuMOS6502.ExecuteOne</c>. Priority: RESET over NMI over IRQ.
        /// Returns the cycle cost of the serviced interrupt (0 when none fired).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int CheckAndServiceInterrupt()
        {
            if (_regs.ReadIrqFlag(IrqType.RESET))
            {
                _regs.ClearIrqFlag(IrqType.RESET);
                ServiceReset();
                return 8;
            }
            if (_regs.ReadIrqFlag(IrqType.NMI))
            {
                _regs.ClearIrqFlag(IrqType.NMI);
                ServiceNMI();
                return 8;
            }
            if (_regs.ReadIrqFlag(IrqType.IRQ))
            {
                if (_regs.State.I) return 0;   // IRQ masked — leave the latch set for the next check.
                if (!_cpu.IrqIsHeldByTheParts) _regs.ClearIrqFlag(IrqType.IRQ);
                ServiceIRQ();
                return 7;
            }
            return 0;
        }
    }
}
