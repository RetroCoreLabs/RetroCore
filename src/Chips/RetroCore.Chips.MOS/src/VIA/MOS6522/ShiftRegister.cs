//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    internal class ShiftRegister
    {
        public event Mos6522ShiftOutput? OnShiftRegisterTX;

        // Fired immediately before an internal-clock shift-IN samples CB2 — lets a serially-scanned
        // peripheral (matrix keyboard over the SR) present the next data bit on the CB2 pin.
        public event Mos6522ShiftInClock? OnShiftInClock;

        Registers _regs;
        byte _data;
        int _bitCount;       // 0-7: bits shifted so far
        int _phase;          // 0-1: two sub-phases per bit (clock high, clock low + shift)
        bool _active;        // true when shifting is in progress
        int _t2Divider;      // internal T2 counter for SR baud rate
        int _t2DividerLatch; // T2 low latch value (reload value)
        int _tx_pending;     // Mac compatibility: pending TX byte (-1 = none)
        int _extBitCount;    // bits accumulated by the external-clock bit-level shift-in (0..7)

        // Opt-in: when true, a shift-out-under-external-clock (ACR SRC = 111) SR write delivers the byte to
        // the peripheral IMMEDIATELY (OnShiftRegisterTX, at write time) IN ADDITION to setting the instant SR
        // interrupt. The host (Mac IIci ROM) still gets its instant completion — it does not wait for the PIC
        // to clock the byte, it uses a timed delay after a shift-out — but the byte now actually reaches the
        // firmware's CB1-clocked receive loop (function_011) via the modem's RX queue, which the legacy path
        // never did (it only delivered on an IFR-write ack the ROM never issues for shift-out, so the
        // firmware received nothing and InitADB deadlocked). The 8-entry RX queue absorbs the host racing
        // ahead of the slow PIC. Only the Mac IIci LLE ADB modem (AppleADBModemPic) flips this on; every
        // other VIA user (HLE ADB, C64 1541, BBC, Apple II, …) keeps the deliver-on-ack behaviour.
        internal bool ExternalShiftOutEnabled;

        // ── DIAG (additive, side-effect-free): the fw→host reply path has TWO independent 8-bit assemblers —
        //    the modem's own (AppleADBModemPic._txByte → DbgHostBytesOut) and THIS VIA shift register (the byte
        //    the host CPU actually reads). They stay in lockstep only if every reply bit the modem emits is also
        //    accepted here. A reply bit that arrives before the host has put the SR in shift-in mode is silently
        //    dropped by ExternalShiftInBit below, but the modem still counts it — so DbgHostBytesOut can grow
        //    while the host latches mis-framed (garbage) bytes. These counters expose that drift so a test can
        //    distinguish a transport-framing bug from a genuine host-side (ROM ADB Manager) bug. ──
        internal long DbgExtShiftInDropped;   // reply bits dropped here because the SR was not in shift-in mode
        internal long DbgExtShiftInAccepted;  // reply bits actually shifted into the host SR
        internal long DbgExtShiftInBytes;     // whole bytes the host SR latched (SR IFR raised on the 8th bit)
        internal byte DbgLastExtShiftInByte;  // most recent byte the host SR latched
        internal readonly byte[] DbgExtShiftInRing = new byte[16]; // ring of the last 16 latched bytes
        internal int DbgExtShiftInRingPos;    // next write index into DbgExtShiftInRing (0..15)

        internal ShiftRegister(Registers via_regs)
        {
            _regs = via_regs;
            Clear();
        }

        internal void Clear()
        {
            _tx_pending = -1;
            _bitCount = 0;
            _phase = 0;
            _active = false;
            _t2Divider = 0;
            _t2DividerLatch = 0;
            _extBitCount = 0;
        }

        /// <summary>
        /// External CB1-clocked bit-level shift-IN — the faithful path for a serial peripheral that
        /// bit-bangs the VIA's CB1 clock and presents data on CB2 (the Mac ADB transceiver / 342S0440-B
        /// PIC). Each call shifts ONE bit in (MSB-first, matching the byte-mode <see cref="ClockOnePhase"/>
        /// shift-in), and after 8 bits raises the SR interrupt flag. Only acts in shift-in-under-external-
        /// clock mode (ACR SRC = 011); in any other SR mode CB1 edges do not shift, exactly as on real
        /// silicon — so the firmware clocking CB1 before the host configures the SR does no harm.
        /// </summary>
        /// <param name="bit">The CB2 data bit sampled on this CB1 active edge.</param>
        internal void ExternalShiftInBit(bool bit)
        {
            if ((_regs.ACR & ACRFlags.SRC_MASK) != ACRFlags.SRC_ShiftInClock)
            {
                // DIAG: a reply bit arrived before the host enabled shift-in → dropped here, but the modem
                // still counts it toward its own byte assembly. This is the framing-desync the cursor-tracking
                // investigation is testing for; the actual shift behaviour is unchanged (we still early-return).
                DbgExtShiftInDropped++;
                return;
            }

            DbgExtShiftInAccepted++;
            _data = (byte)((_data << 1) | (bit ? 1 : 0));
            _extBitCount++;
            if (_extBitCount >= 8)
            {
                _extBitCount = 0;
                _regs.IFR |= IrqFlags.ShiftRegister;
                DbgExtShiftInBytes++;
                DbgLastExtShiftInByte = _data;
                DbgExtShiftInRing[DbgExtShiftInRingPos] = _data;
                DbgExtShiftInRingPos = (DbgExtShiftInRingPos + 1) & 0x0F;
            }
        }

        /// <summary>
        /// Pull ONE bit OUT of the shift register onto CB2 on the peripheral's external CB1 clock — the live,
        /// faithful model of a peripheral reading the host's shift-out byte over the bidirectional CB2 line
        /// (the Mac IIci ADB firmware's <c>function_011</c>). Returns -1 when the SR is NOT in
        /// shift-out-under-external-clock mode (so the caller knows the peripheral is the SENDER this edge, not
        /// the receiver); otherwise returns the bit (0/1), MSB first, and rotates the byte left so the SR
        /// RECIRCULATES (datasheet shift-out) — a peripheral that clocks more reads than the host queued
        /// re-reads the same command byte instead of the idle line. Does NOT raise the SR interrupt (the host
        /// already got the instant interrupt on its SR write and uses a timed delay, not a per-bit wait).
        /// </summary>
        /// <returns>-1 if not in external-clock shift-out mode; otherwise the CB2 data bit (0 or 1).</returns>
        internal int ExternalShiftOutBit()
        {
            if (!ExternalShiftOutEnabled ||
                (_regs.ACR & ACRFlags.SRC_MASK) != ACRFlags.SRC_ShiftOutClock)
            {
                return -1; // peripheral is the sender (or SR idle) this edge — not a host→peripheral bit
            }

            int bit = (_data & 0x80) != 0 ? 1 : 0;
            _data = (byte)(((_data << 1) & 0xFE) | ((_data >> 7) & 1)); // recirculate MSB → bit 0
            if (++_extBitCount >= 8)
            {
                _extBitCount = 0;
                // The peripheral has now clocked all 8 bits OUT of the host SR — raise the SR interrupt so the
                // host knows the byte was actually read. This is what keeps the host's shift-out WINDOW open
                // until the (much slower) firmware has read the command, instead of the host racing past on a
                // faked instant interrupt and closing the window after ~38 cycles (the real-rate deadlock).
                _regs.IFR |= IrqFlags.ShiftRegister;
            }
            return bit;
        }

        /// <summary>
        /// Called by the VIA when the IFR ShiftRegister bit is cleared by writing to IFR.
        /// Triggers a "Transmit" event for Mac compatibility.
        /// </summary>
        internal void IrqAcked()
        {
            if (_tx_pending >= 0)
            {
                OnShiftRegisterTX?.Invoke((byte)_tx_pending);
                _tx_pending = -1;
            }
        }

        internal byte Read()
        {
            // Real 6522: in an internal-clock shift-IN mode (SRC 001 / 010) every READ of the shift
            // register returns the byte just assembled AND re-arms the next 8-bit transfer — the device
            // pulls consecutive bytes (high byte then low byte) by polling the SR interrupt flag and
            // re-reading the SR (exactly what the Commodore LCD KERNAL's keyboard scan does). Capture
            // the current byte first, then re-arm.
            ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;
            bool internalShiftIn = srMode == ACRFlags.SRC_ShiftInPHI2 || srMode == ACRFlags.SRC_ShiftInT2;
            byte current = _data;
            if (internalShiftIn)
            {
                StartShift();
            }
            else if (_active && ((_regs.IFR & IrqFlags.ShiftRegister) != 0))
            {
                // Preserve the prior restart-while-active behaviour for the other SR modes.
                StartShift();
            }
            return current;
        }

        /// <summary>
        /// Halt and re-zero the shift state so the next read re-arms a freshly aligned transfer.
        /// </summary>
        /// <remarks>
        /// Called when a serially-scanned peripheral's own "start of transfer" strobe fires — the
        /// Commodore LCD keyboard controller latches its 16-bit frame when the KERNAL pulses the SL
        /// line (VIA port-B bit 0, 0→1). Stopping the shift here freezes the peripheral's freshly
        /// latched data (the keyboard's <c>_keyShift</c> is only consumed while the SR is actively
        /// clocking) until the device's dummy read re-arms the transfer, so the first assembled byte is
        /// the clean high byte instead of one corrupted by a shift still in flight from the previous
        /// byte. A cycle-accurate model gets this for free; an instruction-granular one must be told.
        /// </remarks>
        internal void ResetShiftInTransfer()
        {
            _bitCount = 0;
            _phase = 0;
            _active = false;
            _regs.IFR &= ~IrqFlags.ShiftRegister;
        }

        internal void Write(byte value)
        {
            _data = value;

            ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;

            // External-clock shift-out (ACR SRC = 111). The host completes instantly (it relies on the SR
            // interrupt being set the moment it writes the SR; it then uses a timed delay, NOT a per-bit
            // wait, before reading back) — so the instant IFR is set on BOTH paths below.
            if (srMode == ACRFlags.SRC_ShiftOutClock)
            {
                if (ExternalShiftOutEnabled)
                {
                    // Mac IIci LLE: the byte just landed in _data. The peripheral reads it LIVE, bit-by-bit,
                    // off this shift register via ExternalShiftOutBit (clocked by its own CB1) — exactly like
                    // the real wired-AND CB2 line. Do NOT raise the SR interrupt here: it fires only after the
                    // peripheral has clocked all 8 bits out (ExternalShiftOutBit), which keeps the host's
                    // shift-out window open until the slow firmware has actually read the command.
                    _extBitCount = 0;
                }
                else
                {
                    // Legacy: complete instantly + deliver the byte when the host acks the SR interrupt.
                    _regs.IFR |= IrqFlags.ShiftRegister;
                    _tx_pending = value;
                }
                return;
            }

            // Mac compatibility: PHI2 shift-out zeroing
            if (srMode == ACRFlags.SRC_ShiftOutPHI2)
            {
                // Start proper shift for PHI2 mode
                StartShift();
                return;
            }

            // For T2 and other modes, start the shift state machine
            if (srMode != ACRFlags.SRC_DISABLED)
            {
                StartShift();
            }
        }

        /// <summary>
        /// Mac convenience: receive a complete byte instantly (simulates external-clock shift-in).
        /// </summary>
        public void ReceiveSerialData(byte value)
        {
            if ((_regs.ACR & ACRFlags.SRC_MASK) == ACRFlags.SRC_ShiftInClock)
            {
                _data = value;
                _regs.IFR |= IrqFlags.ShiftRegister;
            }
        }

        /// <summary>Gets a value indicating whether the mode in the ACR takes its clock from timer 2 (data sheet, modes 1, 4 and 5).</summary>
        internal bool IsClockedByTimer2
        {
            get
            {
                ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;
                return srMode == ACRFlags.SRC_ShiftInT2 || srMode == ACRFlags.SRC_ShiftOutT2 || srMode == ACRFlags.SRC_ShiftOutFreeT2;
            }
        }

        /// <summary>
        /// True while <see cref="Clock"/> has something to do: a transfer is going on that the chip
        /// clocks itself.
        /// </summary>
        internal bool IsClocking
        {
            get
            {
                ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;
                return _active && srMode != ACRFlags.SRC_DISABLED
                    && srMode != ACRFlags.SRC_ShiftInClock && srMode != ACRFlags.SRC_ShiftOutClock;
            }
        }

        /// <summary>
        /// Called every PHI2 cycle. Handles PHI2-clocked and T2-clocked SR modes.
        /// </summary>
        internal void Clock()
        {
            if (!_active)
                return;

            ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;

            switch (srMode)
            {
                case ACRFlags.SRC_ShiftInPHI2:   // 010: Shift in under PHI2
                case ACRFlags.SRC_ShiftOutPHI2:  // 110: Shift out under PHI2
                    ClockOnePhase();
                    break;

                case ACRFlags.SRC_ShiftInT2:      // 001: Shift in under T2
                case ACRFlags.SRC_ShiftOutT2:     // 101: Shift out under T2
                case ACRFlags.SRC_ShiftOutFreeT2: // 100: Shift out free-running at T2 rate
                                                  // T2 low latch is the baud rate divider
                    _t2Divider--;
                    if (_t2Divider <= 0)
                    {
                        _t2Divider = _t2DividerLatch + 1;
                        ClockOnePhase();
                    }
                    break;

                // External clock (011, 111) and disabled (000): no-op in Clock()
                default:
                    break;
            }
        }

        /// <summary>
        /// Called from Signal(CB1) for external-clock SR modes (011, 111).
        /// </summary>
        internal void ExternalClock(bool cb1State)
        {
            if (!_active)
                return;

            ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;
            if (srMode != ACRFlags.SRC_ShiftInClock && srMode != ACRFlags.SRC_ShiftOutClock)
                return;

            // Shift on each CB1 transition (2 transitions per bit)
            ClockOnePhase();
        }

        /// <summary>
        /// Process one sub-phase of the shift operation.
        /// Phase 0 = first half of bit period (CB1 clock toggle).
        /// Phase 1 = second half (actual shift happens here).
        /// </summary>
        private void ClockOnePhase()
        {
            _phase++;
            if (_phase < 2)
                return; // First sub-phase: just toggle clock, no shift yet

            _phase = 0;

            // Second sub-phase: perform the actual bit shift
            bool isShiftOut = (((byte)_regs.ACR >> 4) & 1) != 0; // ACR bit 4: 1 = shift out

            if (isShiftOut)
            {
                // Shift out: rotate left, MSB wraps to bit 0 (per datasheet)
                _data = (byte)(((_data << 1) & 0xFE) | ((_data >> 7) & 1));
            }
            else
            {
                // Shift in: shift left, bit 0 comes from CB2 input.
                // Give a serially-scanned peripheral (e.g. a matrix keyboard clocked over the SR)
                // the chance to present the next data bit on CB2 before we sample it — the model of
                // the VIA driving CB1 out and the device answering on CB2 for that bit.
                OnShiftInClock?.Invoke();
                _data = (byte)((_data << 1) | (_regs.CB2Pin ? 1 : 0));
            }

            _bitCount++;

            if (_bitCount >= 8)
            {
                // 8 bits complete
                ACRFlags srMode = _regs.ACR & ACRFlags.SRC_MASK;
                if (srMode == ACRFlags.SRC_ShiftOutFreeT2)
                {
                    // Free-running: restart automatically, with no interrupt flag: "the Shift Register
                    // Counter is disabled" (data sheet, mode 4)
                    _bitCount = 0;
                    _phase = 0;
                }
                else
                {
                    _regs.IFR |= IrqFlags.ShiftRegister;

                    // One-shot: stop. The device re-reads the SR to pull the next 8-bit byte, which
                    // re-arms the transfer (see Read) — this halts the shift between bytes so a slow
                    // reader (e.g. the keyboard decoding the column byte before reading the modifier
                    // byte) never overruns into the next byte.
                    _active = false;
                }
            }
        }

        /// <summary>
        /// Start/restart the shift operation.
        /// </summary>
        private void StartShift()
        {
            _bitCount = 0;
            _phase = 0;
            _active = true;

            // Load T2 divider from T2 low latch for T2-clocked modes
            _t2DividerLatch = _regs.T2CL;
            _t2Divider = _t2DividerLatch + 1;
        }
    }
}
