//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported in part, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80scc.cpp
//   license:BSD-3-Clause, copyright-holders:Joakim Larsson Edstrom
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System.Collections.Generic;
using RetroCore.Common;

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    internal class Channel
    {
        string name = "not-set";

        /// <summary>
        /// Max length of receive FIFO
        /// </summary>
        private readonly int FIFO_LENGTH = 16;

        internal bool DcdChanged { get; set; } = false;
        internal bool CtsChanged { get; set; } = false;
        internal bool BreakChanged { get; set; } = false;

        // True while the receive line is held in a break; whether the receiver saw that break begin;
        // and how many changes of it wait for the External/Status latches to open. A reset forgets
        // the break: the rest of it is not seen.
        private bool _breakLine;
        private bool _breakSeen;
        private int _breakChangesWaiting;

        // The levels on the CTS and DCD inputs now; RR0 bits 5 and 3 can hold latched levels instead.
        private bool _ctsPin;
        private bool _dcdPin;

        /// <summary>
        /// Set by WR0 cmd 4 (Enable Int on Next RX char). When true, the very
        /// next byte received will force a RX interrupt regardless of WR1's
        /// "interrupt on first / all" mode. Cleared once an RX byte fires.
        /// </summary>
        internal bool RxIntOnNextChar { get; set; } = false;


        /// <summary>
        /// Register 0
        /// Command Register
        /// </summary>
        internal RR0Flags ReadRegister0 { get; set; }


        /// <summary>
        /// Read Register 1
        /// </summary>
        internal RR1Flags ReadRegister1 { get; set; }

        /// <summary>
        /// Write Register 1
        /// </summary>
        internal WR1Flags WriteRegister1 { get; set; }



        internal WR3Flags WriteRegister3 { get; set; }
        internal WR4Flags WriteRegister4 { get; set; }
        internal WR5Flags WriteRegister5 { get; set; }
        internal WR6Flags WriteRegister6 { get; set; }
        internal WR7Flags WriteRegister7 { get; set; }


        // SDLC registers
        internal WR10Flags WriteRegister10 { get; set; }
        internal WR11Flags WriteRegister11 { get; set; }
        internal WR12Flags WriteRegister12 { get; set; }
        internal WR13Flags WriteRegister13 { get; set; }
        internal WR14Flags WriteRegister14 { get; set; }

        /// <summary>
        /// Interrupt Enable for this Channel
        /// (Read and write access the same bits)
        /// </summary>
        internal R15Flags InterruptEnable { get; set; }

        internal Queue<byte> receiveQueue = new Queue<byte>();

        // ── Baud-rate generator (BRG) state ──────────────────────────────────
        // The BRG is a 16-bit down-counter clocked from PCLK or RTxC (WR14 bit1)
        // and reloaded from the WR13:WR12 time constant. When it counts down to
        // zero it sets RR0 bit1 (Zero Count) and — if WR15 Zero-Count-IE + WR1
        // Ext-int-enable + WR9 MIE are set — raises an External/Status interrupt.
        // The Mac IIci POST uses exactly this as its SCC interrupt self-test.
        // We model it as a per-Tick down-counter (one Tick == one CPU instruction)
        // so the zero-count period, measured in instructions, equals the programmed
        // reload — reproducing MAME's observable interrupt cadence (MAME drives it
        // from a wall-clock emu_timer; we cannot, so we match the effect not the clock).

        /// <summary>Current BRG down-count; 0 when the generator is idle/disabled.</summary>
        internal int BrgCounter;

        /// <summary>True while the BRG is enabled (WR14 BRG-enable AND WR15 Zero-Count-IE).</summary>
        internal bool BrgRunning;

        /// <summary>
        /// BRG reload value: the WR13:WR12 time constant plus 2.
        /// </summary>
        /// <remarks>
        /// Matches the Z8530 datasheet and MAME's <c>brg_const = 2 + (wr13&lt;&lt;8 | wr12)</c>
        /// (z80scc.cpp). The "+2" is the generator's two-cycle reload latency.
        /// </remarks>
        /// <returns>
        /// The number of BRG clocks between successive zero counts.
        /// </returns>
        internal int BrgReload()
        {
            return 2 + (((int)WriteRegister13 << 8) | (int)WriteRegister12);
        }

        /// <summary>
        /// The speed the receiver is set to.
        /// </summary>
        /// <param name="pclk">
        /// The clock on the PCLK pin, in Hz.
        /// </param>
        /// <returns>
        /// Bits per second, or 0 when it is not set up for asynchronous characters of eight bits
        /// without parity with its clock from the baud rate generator on PCLK.
        /// </returns>
        /// <remarks>
        /// Zilog SCC Technical Manual, September 1986: WR3 bits 7-6 = 11 eight bits, WR4 bit 0
        /// parity, bits 3-2 stop bits (00 synchronous), bits 7-6 the clock factor 1, 16, 32 or 64,
        /// WR11 bits 6-5 = 10 receive clock from the generator. The generator gives
        /// PCLK / (2 * (time constant + 2)).
        /// </remarks>
        internal int ReceiverBitsPerSecond(int pclk)
        {
            int wr4 = (int)WriteRegister4;
            const WR14Flags generator = WR14Flags.BRGEnable | WR14Flags.BRGSource;
            if ((WriteRegister3 & WR3Flags.MASK_BITS) != WR3Flags.FUNC_BITS_8
                || (wr4 & 0x01) != 0
                || (wr4 & 0x0C) == 0
                || ((int)WriteRegister11 & 0x60) != 0x40
                || (WriteRegister14 & generator) != generator)
            {
                return 0;
            }
            int factor = (wr4 >> 6) == 0 ? 1 : 8 << (wr4 >> 6);
            return pclk / (2 * BrgReload() * factor);
        }

        internal Channel(string channelName)
        {
            name = channelName;
        }

        internal void Clear()
        {
            DcdChanged = false;
            CtsChanged = false;
            RxIntOnNextChar = false;
            ExtLatchesClosed = false;
            BreakChanged = false;
            _breakLine = false;
            _breakSeen = false;
            _breakChangesWaiting = 0;
            // The CTS and DCD pins are wired outside the chip; a reset does not change them, so
            // _ctsPin and _dcdPin keep their levels and RR0 shows them below.

            // RR0 after a hardware or channel reset: Zilog Z8030/Z8530 SCC Technical Manual,
            // September 1986, Figure 3-8 "Z8530 Register Reset Values" (page 3-9): 0 1 . . . 1 0 0.
            //   bit 0 (RxCharAvail)   — 0, FIFO empty
            //   bit 1 (ZeroCount)     — 0 (was set here before 2026-11-22; the figure has 0)
            //   bit 2 (TxBufferEmpty) — 1
            //   bits 3 (DCD), 5 (CTS) — "." : not set by the reset, they show the inputs
            //   bit 4 (SyncHunt)      — "." : in async mode it reports the SYNC pin (section 4.2.3
            //                           page 4-7); this model has no SYNC pin and keeps it at 1
            //   bit 6 (TxUnderrun)    — 1
            //   bit 7 (BreakAbort)    — 0
            ReadRegister0 = RR0Flags.TxBufferEmpty | RR0Flags.SyncHunt | RR0Flags.TxUnderrun;
            if (_ctsPin)
            {
                ReadRegister0 |= RR0Flags.CTS;
            }
            if (_dcdPin)
            {
                ReadRegister0 |= RR0Flags.DCD;
            }

            // RR1: all error bits clear, AllSent set (transmitter idle).
            ReadRegister1 = RR1Flags.AllSent;

            // Write registers all back to 0 (datasheet documents reset state).
            WriteRegister1 = 0;
            WriteRegister3 = 0;
            WriteRegister4 = 0;
            WriteRegister5 = 0;
            WriteRegister6 = 0;
            WriteRegister7 = 0;
            WriteRegister10 = 0;
            WriteRegister11 = 0;
            WriteRegister12 = 0;
            WriteRegister13 = 0;
            WriteRegister14 = 0;
            // WR15 resets to 1111 1000 (Figure 3-8, page 3-9): Break/Abort, Tx Underrun/EOM, CTS,
            // Sync/Hunt and DCD enables on, Zero Count enable off. Before 2026-11-22 this was 0.
            InterruptEnable = (R15Flags)0xF8;

            // BRG stops and its counter clears on reset.
            BrgCounter = 0;
            BrgRunning = false;

            receiveQueue.Clear();
        }


        #region External/Status latches
        // Zilog Z8030/Z8530 SCC Technical Manual, September 1986, section 4.2.3 pages 4-6 and 4-7:
        //  - a source whose WR15 enable is 1 has a latch between it and its RR0 bit; one whose
        //    enable is 0 has none, and RR0 shows its level now;
        //  - the latches are not independent: a change on any enabled source closes them all at
        //    once, and the External/Status IP is set by that closing (only when WR1 bit 0, the
        //    master enable, is set; CheckIrq applies that);
        //  - while closed, RR0 holds the latched level of every enabled source;
        //  - Reset External/Status Interrupts (WR0 command 2) opens them; an input that changed an
        //    odd number of times since closes them again at once, an even number leaves them open.
        // Modelled for the two pins, CTS (RR0 bit 5) and DCD (RR0 bit 3). Zero Count needs no latch
        // (its RR0 bit "always reflects the current status", page 4-7). Sync/Hunt is not a pin this
        // model drives, so it does not close the latches here. Break/Abort (RR0 bit 7) is modelled
        // for asynchronous mode (SetBreak): both its changes are "guaranteed to cause the latches to
        // close, even if another External/Status interrupt is pending" (page 4-6), so a change that
        // comes while they are closed waits and closes them again after the next reset command.

        /// <summary>True while the External/Status latches are closed.</summary>
        internal bool ExtLatchesClosed { get; private set; }

        /// <summary>Opens the latches (Reset External/Status Interrupts) and closes them again at
        /// once if an enabled input now differs from its latched level.</summary>
        internal void OpenExtLatches()
        {
            ExtLatchesClosed = false;
            bool ctsMoved = InterruptEnable.HasFlag(R15Flags.CTS_IE) && ReadRegister0.HasFlag(RR0Flags.CTS) != _ctsPin;
            bool dcdMoved = InterruptEnable.HasFlag(R15Flags.DCD_IE) && ReadRegister0.HasFlag(RR0Flags.DCD) != _dcdPin;
            ShowPinsInRR0();
            bool breakMoved = _breakChangesWaiting > 0;
            if (breakMoved)
            {
                _breakChangesWaiting--;
                ReadRegister0 ^= RR0Flags.BreakAbort;
            }
            if (ctsMoved || dcdMoved || breakMoved)
            {
                ExtLatchesClosed = true;
                CtsChanged |= ctsMoved;
                DcdChanged |= dcdMoved;
                BreakChanged |= breakMoved;
            }
        }

        /// <summary>Puts each pin's level now into RR0, except an enabled input while the latches
        /// are closed, which keeps its latched level.</summary>
        private void ShowPinsInRR0()
        {
            if (!(ExtLatchesClosed && InterruptEnable.HasFlag(R15Flags.CTS_IE)))
            {
                ReadRegister0 = _ctsPin ? ReadRegister0 | RR0Flags.CTS : ReadRegister0 & ~RR0Flags.CTS;
            }
            if (!(ExtLatchesClosed && InterruptEnable.HasFlag(R15Flags.DCD_IE)))
            {
                ReadRegister0 = _dcdPin ? ReadRegister0 | RR0Flags.DCD : ReadRegister0 & ~RR0Flags.DCD;
            }
        }

        /// <summary>A pin changed: an enabled one closes the latches if they are open (RR0 takes the
        /// level first, then holds it); RR0 then shows every unlatched level.</summary>
        private void PinChanged(bool enabled)
        {
            if (enabled && !ExtLatchesClosed)
            {
                ShowPinsInRR0();
                ExtLatchesClosed = true;
            }
            ShowPinsInRR0();
        }

        #endregion External/Status latches

        #region Break
        /// <summary>
        /// The receive line goes into a break (held at 0) or comes back to 1.
        /// </summary>
        /// <param name="active">
        /// <c>true</c> when the break begins.
        /// </param>
        /// <returns>
        /// <c>true</c> when the receiver saw the break: it was enabled and in asynchronous mode when the break began.
        /// </returns>
        /// <remarks>
        /// Zilog Z8030/Z8530 SCC Technical Manual, September 1986, pages 4-6, 5-1 and 7-18: RR0
        /// bit 7 is set as long as 0s come in and reset when a 1 comes, which leaves one null
        /// character in the receive FIFO, without a framing error. In synchronous modes other
        /// than SDLC the bit is always 0; the SDLC abort is not modelled. The null character and
        /// framing error that start a break take one character time, which is not counted here.
        /// </remarks>
        internal bool SetBreak(bool active)
        {
            if (_breakLine == active)
            {
                return false;
            }
            _breakLine = active;
            bool receiving = WriteRegister3.HasFlag(WR3Flags.RX_ENABLE) && ((int)WriteRegister4 & 0x0C) != 0;
            if (active)
            {
                _breakSeen = receiving;
            }
            if (!_breakSeen)
            {
                return false;
            }
            if (!InterruptEnable.HasFlag(R15Flags.Break_Abort_IE))
            {
                ReadRegister0 = active ? ReadRegister0 | RR0Flags.BreakAbort : ReadRegister0 & ~RR0Flags.BreakAbort;
            }
            else if (ExtLatchesClosed)
            {
                _breakChangesWaiting++;
            }
            else
            {
                ShowPinsInRR0();
                ReadRegister0 ^= RR0Flags.BreakAbort;
                ExtLatchesClosed = true;
                BreakChanged = true;
            }
            if (!active && receiving)
            {
                InsertDataInFIFO(0);
            }
            return true;
        }

        #endregion Break

        #region DCD pin
        /// <summary>The level on the DCD input now (RR0 bit 3 can hold a latched level instead).</summary>
        public bool DCD { get { return _dcdPin; } set { SetDCD(value); } }


        /// <summary>
        /// Set DCD pin
        /// </summary>
        /// <param name="state"></param>
        internal void SetDCD(bool state)
        {
            // Detect if there is a PIN change, if yes - set change flag
            if (_dcdPin != state)
            {
                _dcdPin = state;
                bool enabled = InterruptEnable.HasFlag(R15Flags.DCD_IE);
                if (enabled && !ExtLatchesClosed)
                {
                    DcdChanged = true;
                }
                PinChanged(enabled);
                //Logger.Log($"[{name}]DCD changed to {state} - RR0 [{ReadRegister0}]",Logger.LogLevel.Device);
            }
        }

        #endregion DCD pin

        #region CTS pin
        /// <summary>The level on the CTS input now (RR0 bit 5 can hold a latched level instead).</summary>
        public bool CTS { get { return _ctsPin; } set { SetCTS(value); } }

        internal void SetCTS(bool state)
        {
            if (_ctsPin != state)
            {
                _ctsPin = state;
                bool enabled = InterruptEnable.HasFlag(R15Flags.CTS_IE);
                if (enabled && !ExtLatchesClosed)
                {
                    CtsChanged = true;
                }
                PinChanged(enabled);

                Logger.Log($"[{name}]CTS changed to {state} - RR0 [{ReadRegister0}]", Logger.LogLevel.Device);
            }
        }

        #endregion CTS pin


        internal void Reset()
        {
            // Channel reset (WR9 cmd 2 or 3) is equivalent to a full channel
            // clear: drops RX FIFO, resets RR0 to documented post-reset bits,
            // clears DCD/CTS-changed latches. Per Z8530 datasheet this does
            // NOT touch master interrupt control (WR9 MIE/StatusHigh bits),
            // the interrupt vector (WR2), or the other channel — those are
            // handled by the caller (regs.Clear() does the global wipe).
            Clear();
        }

        internal byte ReadDataFromFIFO()
        {
            if (receiveQueue.Count > 0)
            {
                byte data = receiveQueue.Dequeue();
                if (receiveQueue.Count == 0)
                    ReadRegister0 &= ~RR0Flags.RxCharAvail;
                return data;
            }
            else
            {
                ReadRegister0 &= ~RR0Flags.RxCharAvail;
                return 0;
            }
        }

        /// <summary>
        /// Return the byte at the FIFO head without dequeuing it or mutating
        /// status flags. Used by the debug-safe <c>PeekByte</c> path so the
        /// Cli <c>chip.read</c> browser can inspect the next-to-be-read byte
        /// without altering the guest-visible RX state.
        /// </summary>
        internal byte PeekDataFromFIFO()
        {
            return receiveQueue.Count > 0 ? receiveQueue.Peek() : (byte)0;
        }

        /// <summary>
        /// Queue data into the reive FIFO
        /// </summary>
        /// <param name="data">8-bit data to be queued</param>
        /// <returns>True if queued, false if FIFO full</returns>
        internal bool InsertDataInFIFO(byte data)
        {
            if (receiveQueue.Count > FIFO_LENGTH) return false; // FIFO is full
            receiveQueue.Enqueue(data);
            ReadRegister0 |= RR0Flags.RxCharAvail; // signal data available immediately
            return true;
        }

        /// <summary>
        /// Check if there is data in the receive FIFO
        /// </summary>
        /// <returns>Return true if there is data in the FIFO</returns>
        internal bool HasDataInFIFO()
        {
            return receiveQueue.Count > 0;
        }


    }

}
