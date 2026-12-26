//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The 256 bytes of internal data RAM, held inside the CPU state struct so the hot path
    /// touches no heap object. Index 00h-7Fh is the lower 128 (register banks at 00h-1Fh,
    /// bit-addressable bytes at 20h-2Fh); 80h-FFh is the upper 128, present only on the
    /// 8052 family and reached only indirectly (manual pages 1-8 and 1-9).
    /// </summary>
    [InlineArray(256)]
    public struct Mcs51InternalRam
    {
        /// <summary>
        /// First element; the runtime lays out the other 255 after it.
        /// </summary>
        private byte _element0;
    }

    /// <summary>
    /// The hot-path state of one MCS-51 core: every register, special function register,
    /// port latch and pin, timer and serial-port internal, and the interrupt controller.
    /// Mutable struct with public fields, no heap references.
    /// </summary>
    /// <remarks>
    /// The special function registers are stored one field each, in the layout of the
    /// manual's SFR memory map (manual page 2-10). PSW is stored WITHOUT its parity bit:
    /// the parity bit is "set/cleared by hardware each instruction cycle to indicate an
    /// odd/even number of one bits in the accumulator" (page 3-6), so it is worked out from
    /// ACC whenever PSW is read.
    /// </remarks>
    public struct CpuStateMcs51
    {
        // ── Program counter and the core registers ───────────────────────────

        /// <summary>
        /// Program counter (16 bits).
        /// </summary>
        public ushort PC;

        /// <summary>
        /// Address of the instruction being executed (for the debugger and the trace).
        /// </summary>
        public ushort PrevPC;

        /// <summary>
        /// Opcode of the instruction being executed.
        /// </summary>
        public byte Opcode;

        /// <summary>
        /// Accumulator (SFR E0h).
        /// </summary>
        public byte ACC;

        /// <summary>
        /// B register (SFR F0h).
        /// </summary>
        public byte B;

        /// <summary>
        /// Program status word (SFR D0h) WITHOUT the parity bit, which is worked out from ACC.
        /// Bit 7 CY, 6 AC, 5 F0, 4 RS1, 3 RS0, 2 OV, 1 user flag.
        /// </summary>
        public byte PSW;

        /// <summary>
        /// Stack pointer (SFR 81h). Pre-incremented on push, post-decremented on pop.
        /// </summary>
        public byte SP;

        /// <summary>
        /// Data pointer low byte (SFR 82h).
        /// </summary>
        public byte DPL;

        /// <summary>
        /// Data pointer high byte (SFR 83h).
        /// </summary>
        public byte DPH;

        // ── Ports: the latches the program writes, the levels the outside world drives ──

        /// <summary>
        /// Port 0 latch (SFR 80h).
        /// </summary>
        public byte P0;

        /// <summary>
        /// Port 1 latch (SFR 90h).
        /// </summary>
        public byte P1;

        /// <summary>
        /// Port 2 latch (SFR A0h).
        /// </summary>
        public byte P2;

        /// <summary>
        /// Port 3 latch (SFR B0h).
        /// </summary>
        public byte P3;

        /// <summary>
        /// Port 0 level driven by the outside world. A pin reads low when either its latch or
        /// the outside world pulls it low. FFh means nothing outside pulls any pin low.
        /// </summary>
        public byte P0Input;

        /// <summary>
        /// Port 1 level driven by the outside world.
        /// </summary>
        public byte P1Input;

        /// <summary>
        /// Port 2 level driven by the outside world.
        /// </summary>
        public byte P2Input;

        /// <summary>
        /// Port 3 level driven by the outside world.
        /// </summary>
        public byte P3Input;

        // ── Interrupt, timer, serial and power control SFRs ──────────────────

        /// <summary>
        /// Interrupt enable register (SFR A8h).
        /// </summary>
        public byte IE;

        /// <summary>
        /// Interrupt priority register (SFR B8h).
        /// </summary>
        public byte IP;

        /// <summary>
        /// Timer/counter control register (SFR 88h).
        /// </summary>
        public byte TCON;

        /// <summary>
        /// Timer/counter mode register (SFR 89h).
        /// </summary>
        public byte TMOD;

        /// <summary>
        /// Timer 0 low byte (SFR 8Ah).
        /// </summary>
        public byte TL0;

        /// <summary>
        /// Timer 0 high byte (SFR 8Ch).
        /// </summary>
        public byte TH0;

        /// <summary>
        /// Timer 1 low byte (SFR 8Bh).
        /// </summary>
        public byte TL1;

        /// <summary>
        /// Timer 1 high byte (SFR 8Dh).
        /// </summary>
        public byte TH1;

        /// <summary>
        /// Serial port control register (SFR 98h).
        /// </summary>
        public byte SCON;

        /// <summary>
        /// The receive buffer: what a read of SBUF (SFR 99h) returns.
        /// </summary>
        public byte SbufReceive;

        /// <summary>
        /// The transmit buffer: what the last write to SBUF (SFR 99h) loaded.
        /// </summary>
        public byte SbufTransmit;

        /// <summary>
        /// Power control register (SFR 87h).
        /// </summary>
        public byte PCON;

        // ── Internal data RAM ────────────────────────────────────────────────

        /// <summary>
        /// The internal data RAM. Reset leaves it alone (manual page 3-26).
        /// </summary>
        public Mcs51InternalRam Ram;

        // ── Interrupt controller internals ───────────────────────────────────

        /// <summary>
        /// The two "interrupt in progress" flip-flops: bit 0 low priority, bit 1 high priority.
        /// RETI clears the higher one that is set (manual page 3-25).
        /// </summary>
        public byte InterruptInProgress;

        /// <summary>
        /// Vector of the interrupt whose hardware LCALL runs as the next instruction, or 0 for
        /// none (no vector is at address 0).
        /// </summary>
        public ushort PendingVector;

        /// <summary>
        /// Priority level of <see cref="PendingVector"/>: 0 low, 1 high.
        /// </summary>
        public byte PendingLevel;

        /// <summary>
        /// The interrupt requests the polling cycle sees: one bit per source in IE order
        /// (bit 0 IE0, 1 TF0, 2 IE1, 3 TF1, 4 RI or TI), sampled at S5P2 of the cycle before the
        /// last cycle of the instruction, already masked by IE.
        /// </summary>
        public byte PolledRequests;

        /// <summary>
        /// IP as it was when <see cref="PolledRequests"/> was sampled.
        /// </summary>
        public byte PolledPriority;

        /// <summary>
        /// Set by an instruction that is RETI or writes IE or IP: the polling cycle at its end
        /// may not generate an interrupt (manual page 3-24, condition 3).
        /// </summary>
        public bool InterruptBlockedByInstruction;

        // ── Pin samples taken at S5P2 of the previous machine cycle ──────────

        /// <summary>
        /// INT0 (P3.2) as sampled in the previous machine cycle; edge detection needs it.
        /// </summary>
        public bool Int0Sample;

        /// <summary>
        /// INT1 (P3.3) as sampled in the previous machine cycle.
        /// </summary>
        public bool Int1Sample;

        /// <summary>
        /// T0 (P3.4) as sampled in the previous machine cycle.
        /// </summary>
        public bool T0Sample;

        /// <summary>
        /// T1 (P3.5) as sampled in the previous machine cycle.
        /// </summary>
        public bool T1Sample;

        /// <summary>
        /// A 1-to-0 transition was seen on T0; the count appears in the next machine cycle
        /// (manual page 3-10).
        /// </summary>
        public bool T0CountPending;

        /// <summary>
        /// A 1-to-0 transition was seen on T1; the count appears in the next machine cycle.
        /// </summary>
        public bool T1CountPending;

        // ── Serial port internals ────────────────────────────────────────────

        /// <summary>
        /// The divide-by-2 stage between timer 1 overflows and the serial clock when SMOD is 0.
        /// </summary>
        public bool SerialTimer1Half;

        /// <summary>
        /// The transmitter's divide-by-16 counter (0-15).
        /// </summary>
        public byte TxDivide16;

        /// <summary>
        /// The receiver's divide-by-16 counter (0-15). Reset when a start bit is detected.
        /// </summary>
        public byte RxDivide16;

        /// <summary>
        /// True while a transmission is in progress.
        /// </summary>
        public bool TxBusy;

        /// <summary>
        /// Divide-by-16 rollovers (modes 1-3) or machine cycles (mode 0) since the write to SBUF.
        /// </summary>
        public byte TxCount;

        /// <summary>
        /// True while a reception is in progress.
        /// </summary>
        public bool RxBusy;

        /// <summary>
        /// The bit time the receiver is in: 0 the start bit, then the data bits, then the stop
        /// bit (modes 1-3); or the machine cycle count of a mode 0 reception.
        /// </summary>
        public byte RxBitIndex;

        /// <summary>
        /// The bits received so far (data bits from bit 0 up, then the ninth or stop bit).
        /// </summary>
        public ushort RxShift;

        /// <summary>
        /// The three samples the bit detector takes at counter states 7, 8 and 9 (bit 0, 1, 2).
        /// </summary>
        public byte RxVotes;

        /// <summary>
        /// RXD (P3.0) as sampled at the previous receive clock, for start-bit detection.
        /// </summary>
        public bool RxdSample;

        // ── Bookkeeping ──────────────────────────────────────────────────────

        /// <summary>
        /// Machine cycles the last step took.
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Instructions retired since reset.
        /// </summary>
        public long TotalInstructionsExecuted;

        /// <summary>
        /// Stop latch: <see cref="StopMode.WAIT"/> in Idle, <see cref="StopMode.HALT"/> in Power Down.
        /// </summary>
        public StopMode stopMode;
    }
}
