//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    public partial class CpuMC6809
    {
        /// <summary>
        /// Service any pending interrupt (NMI / FIRQ / IRQ) and clear the
        /// corresponding latch. Returns true if an interrupt was serviced (so
        /// the execute loop can skip the normal fetch path). Respects the
        /// CC flag masks for FIRQ (<see cref="CCFlags.F"/>) and IRQ
        /// (<see cref="CCFlags.I"/>); NMI is always serviced.
        /// </summary>
        internal bool CheckForInterrupt()
        {
            // Service from the DELAYED latch output (IrqLatchQ), not the raw
            // pending flags — that is what enforces the one-instruction
            // recognition delay (see CpuState6809.IrqLatchD/Q). When an
            // interrupt is taken we also strip its bit out of D and Q so the
            // same edge cannot be re-recognised on the next clock.
            byte q = _regs.State.IrqLatchQ;

            if ((q & (byte)IrqType.NMI) != 0)
            {
                _regs.ClearIrqFlag(IrqType.NMI);
                ConsumeLatchedLine((byte)IrqType.NMI);
                ServiceInterrupt(NmiVector, saveEntire: true, maskIrq: true, maskFirq: true);
                _regs.NmiWasPrevious = true;
                return true;
            }

            if ((q & (byte)IrqType.FIRQ) != 0 && !_regs.CC_F)
            {
                _regs.ClearIrqFlag(IrqType.FIRQ);
                ConsumeLatchedLine((byte)IrqType.FIRQ);
                ServiceInterrupt(FirqVector, saveEntire: false, maskIrq: true, maskFirq: true);
                return true;
            }

            if ((q & (byte)IrqType.IRQ) != 0 && !_regs.CC_I)
            {
                _regs.ClearIrqFlag(IrqType.IRQ);
                ConsumeLatchedLine((byte)IrqType.IRQ);
                ServiceInterrupt(IrqVector, saveEntire: true, maskIrq: true, maskFirq: false);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Clock the interrupt synchroniser flip-flop once: promote the
        /// previously-sampled line state to the serviced output, then sample the
        /// current pending lines. Called at every instruction boundary (and once
        /// per idle tick in SYNC) so a freshly-asserted IRQ / FIRQ is not acted
        /// on until the following instruction — the 6809's interrupt-recognition
        /// latency (reference: VCC <c>mc6809.cpp</c> <c>LatchInterrupts</c>).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void LatchInterrupts()
        {
            _regs.State.IrqLatchQ = _regs.State.IrqLatchD;
            _regs.State.IrqLatchD = _regs.State.PendingIrqMask;
        }

        // Strip a serviced line out of both flip-flop stages so the same level /
        // edge is not recognised again on the next clock.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ConsumeLatchedLine(byte line)
        {
            byte keep = (byte)~line;
            _regs.State.IrqLatchD &= keep;
            _regs.State.IrqLatchQ &= keep;
        }

        /// <summary>
        /// Assert an interrupt line. A line raised while the CPU is parked in
        /// <c>SYNC</c> or <c>CWAI</c> is clocked into the synchroniser immediately,
        /// so it is recognised on the very next step; NMI, FIRQ and IRQ raised at
        /// any other time go through the one-instruction recognition delay, so the
        /// instruction that follows still completes before the interrupt is taken.
        /// </summary>
        /// <remarks>
        /// <para>
        /// MC6809 datasheet, page 9 footnote: "NMI, FIRQ, and IRQ requests are sampled on
        /// the falling edge of Q. One cycle is required for synchronization before these
        /// interrupts are recognized. The pending interrupt(s) will not be serviced until
        /// completion of the current instruction unless a SYNC or CWAI condition is
        /// present." NMI is not an exception to the synchroniser. The datasheet's HALT
        /// description (page 6) adds that an NMI arriving while the CPU is halted is
        /// "latched for later response".
        /// </para>
        /// <para>
        /// This matters for the CoCo Disk BASIC HALT-mode sector read
        /// (<c>LDB $FF4B / STB ,X+ / STA $FF40 / BRA</c> at $D889 in disk11.rom): the CPU
        /// halts after the <c>LDB</c> of the last byte, and the controller's
        /// end-of-command /INTRQ both releases HALT and raises NMI. The <c>STB</c> that
        /// stores that last byte must complete before the NMI is serviced. Latching NMI
        /// straight through the synchroniser (an earlier shortcut taken from another
        /// emulator core) serviced it first, so the last byte of every sector was lost and
        /// the NitrOS-9 kernel track loaded by DOS was damaged.
        /// </para>
        /// </remarks>
        /// <param name="type">The interrupt line(s) to assert.</param>
        public override void RaiseInterrupt(IrqType type)
        {
            base.RaiseInterrupt(type);
            // A line raised while parked in SYNC / CWAI is clocked in immediately
            // (CWAI is folded into the same wait state as SYNC). NMI, FIRQ and IRQ
            // raised at any other time take the full one-instruction recognition
            // delay (datasheet page 9 footnote).
            if (_regs.State.WaitingForSync || _regs.State.WaitingForCwai)
                LatchInterrupts();
        }

        /// <summary>
        /// Perform the interrupt entry sequence: push the appropriate
        /// register frame onto the system stack, set the CC masks, then
        /// jump to the vector at <paramref name="vectorAddress"/>.
        /// </summary>
        /// <param name="vectorAddress">Address of the 16-bit vector word.</param>
        /// <param name="saveEntire">True to push the full register set (NMI / IRQ / SWI family). False to push PC + CC only (FIRQ).</param>
        /// <param name="maskIrq">True to mask IRQ after the frame is pushed.</param>
        /// <param name="maskFirq">True to mask FIRQ after the frame is pushed.</param>
        internal void ServiceInterrupt(ushort vectorAddress, bool saveEntire, bool maskIrq, bool maskFirq)
        {
            // Vectoring to a handler ends any SYNC wait (the 6809 leaves the
            // synchronising state when it takes the interrupt).
            _regs.State.WaitingForSync = false;

            // CWAI: the register frame was already pushed by the CWAI
            // handler, and CWAI also pre-masked the incoming interrupt. We
            // only need to jump to the vector.
            // Which frame is on the stack decides where its return PC sits: CWAI always pushed the
            // entire frame, otherwise it is the one pushed here.
            bool entireFrame;
            if (_regs.WaitingForCwai)
            {
                _regs.WaitingForCwai = false;
                entireFrame = true;
            }
            else
            {
                // Set / clear the E flag to describe the frame we're about to push.
                _regs.CC_E = saveEntire;
                PushInterruptFrame(saveEntire);
                entireFrame = saveEntire;
            }

            // Entire frame: CC, A, B, DP, X, Y, U below the PC, so PC is at S+10.
            // FIRQ frame: only CC below the PC, so PC is at S+1.
            uint returnSlot = (uint)(_regs.State.S + (entireFrame ? 10 : 1));

            if (maskIrq) _regs.CC_I = true;
            if (maskFirq) _regs.CC_F = true;

            ushort callerPc = _regs.State.PC;
            ushort returnPc = callerPc;       // 6809 IRET pulls the saved PC verbatim.

            // Vector read — 6809 is big-endian.
            ISystemBus data = _inst.DataBus;
            byte hi = data.ReadMemory(vectorAddress);
            byte lo = data.ReadMemory(vectorAddress + 1u);
            ushort target = (ushort)((hi << 8) | lo);
            _regs.State.PC = target;

            // Notify the call-stack tracker so interrupt entries appear in
            // stack traces. Without this, the matching RTI / RTS is an
            // unbalanced pop on the tracker. Hook is null-checked so
            // running without a debugger costs one branch.
            CallStack?.OnCallOnStack(callerPc: callerPc, targetPc: target, returnPc: returnPc, returnSlot: returnSlot);

            // 6809 interrupt latency: NMI / IRQ / SWI ≈ 19 cycles, FIRQ ≈ 10.
            _regs.Cycles += saveEntire ? 19 : 10;
        }

        /// <summary>
        /// Push the standard 6809 register frame onto the system stack
        /// (S). Order (low → high byte pushed first): PC-L, PC-H, U-L, U-H,
        /// Y-L, Y-H, X-L, X-H, DP, B, A, CC. For FIRQ (<paramref name="entire"/>
        /// = false) only PC-L, PC-H, CC are pushed.
        /// </summary>
        private void PushInterruptFrame(bool entire)
        {
            ref ushort s = ref _regs.State.S;
            ISystemBus data = _inst.DataBus;

            // PC goes first (the low byte is pushed first so that PC ends up
            // word-aligned at the top of the frame).
            s--; data.WriteMemory(s, (byte)(_regs.State.PC & 0xFF));
            s--; data.WriteMemory(s, (byte)(_regs.State.PC >> 8));

            if (entire)
            {
                s--; data.WriteMemory(s, (byte)(_regs.State.U & 0xFF));
                s--; data.WriteMemory(s, (byte)(_regs.State.U >> 8));
                s--; data.WriteMemory(s, (byte)(_regs.State.Y & 0xFF));
                s--; data.WriteMemory(s, (byte)(_regs.State.Y >> 8));
                s--; data.WriteMemory(s, (byte)(_regs.State.X & 0xFF));
                s--; data.WriteMemory(s, (byte)(_regs.State.X >> 8));
                s--; data.WriteMemory(s, _regs.State.DP);
                s--; data.WriteMemory(s, _regs.State.B);
                s--; data.WriteMemory(s, _regs.State.A);
            }

            s--; data.WriteMemory(s, (byte)_regs.State.CC);
        }
    }
}
