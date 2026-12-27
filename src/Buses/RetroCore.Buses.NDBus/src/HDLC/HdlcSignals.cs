//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus.HDLC
{
    /// <summary>
    /// The outputs of the card's signal block. Each one feeds a bit in the card's status registers.
    /// </summary>
    internal enum HdlcSignalOut
    {
        /// <summary>Receiver data available: receive transfer status bit 0.</summary>
        RDA,

        /// <summary>Receiver status available: receive transfer status bit 1, level 13 check.</summary>
        RSA,

        /// <summary>Receiver active: receive transfer status bit 2.</summary>
        RXA,

        /// <summary>Transmitter active: transmit transfer status bit 2, request-to-send logic.</summary>
        TXA,

        /// <summary>Transmit buffer empty: transmit transfer status bit 0, level 12 check.</summary>
        TBMT,

        /// <summary>Transmitter underrun: transmit transfer status bit 1, level 12 check.</summary>
        TXU,
    }

    /// <summary>
    /// Called by <see cref="HdlcSignals"/> each time it drives one of its outputs.
    /// </summary>
    /// <param name="signal">Which output.</param>
    /// <param name="value">Its new level.</param>
    internal delegate void HdlcSignalChangedHandler(HdlcSignalOut signal, bool value);

    /// <summary>
    /// The few signals and registers of the COM5025 chip that the HDLC card's DMA path uses, one block per card.
    ///
    /// The card moves whole frames by DMA (<c>DMAReceiver</c>, <c>DMATransmitter</c>, <c>HDLCFrame</c>); the chip on the
    /// real card adds only a handful of signals that SINTRAN reads in the status registers. This block holds exactly
    /// those, at signal level, and nothing of the chip's serial machinery: no bit shifter, no bit stuffing, no chip
    /// checksum, no chip clock. Character-at-a-time (programmed I/O) use of the chip is therefore not emulated: an IOX+5
    /// write drops TBMT and nothing raises it again until a reset, and IOX+0 always reads 0.
    ///
    /// The rules are the ones the card's COM5025 model (<c>Emulated.HW/SMC/COM/COM5025</c>, kept in the repository) followed
    /// while the card used it, so SINTRAN reads the same values as before:
    /// <list type="bullet">
    /// <item>outputs are reported on every drive, not only on a change (the chip model's change checks are commented out,
    /// <c>COM5025.cs</c> SetInputPinValue and SetOutputPinValue);</item>
    /// <item>receiver enable is a LEVEL: every low write resets RDA, RSA and RXA and clears the end-of-message group of
    /// the receive status (datasheet: "A low level disables the RDP and resets RDA, RSA and RXACT");</item>
    /// <item>the receive status byte uses the datasheet layout, RSOM in bit 0.</item>
    /// </list>
    /// The nd100x counterpart is <c>src/devices/hdlc/hdlc_signals.c</c>; it differs on receiver enable (nd100x acts on a
    /// falling edge and keeps RXA), see section 3.4 of DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md.
    /// </summary>
    internal sealed class HdlcSignals
    {
        // Inputs
        private bool rxe;
        private bool txe;

        // Outputs
        private bool rda;
        private bool rsa;
        private bool rxa;
        private bool txa;
        private bool tbmt;
        private bool txu;

        // Registers
        private byte rxStatus;
        private byte txControl;
        private byte mode;
        private byte sync;
        private byte length;

        /// <summary>Receiver start of message (receive status bit 0).</summary>
        internal const byte RxStatusRSOM = 0x01;

        /// <summary>Receiver end of message (receive status bit 1).</summary>
        internal const byte RxStatusREOM = 0x02;

        /// <summary>Abort or go-ahead received (receive status bit 2).</summary>
        internal const byte RxStatusRAB = 0x04;

        /// <summary>Receiver overrun (receive status bit 3).</summary>
        internal const byte RxStatusROR = 0x08;

        /// <summary>Assembled bit count (receive status bits 4-6).</summary>
        internal const byte RxStatusABC = 0x70;

        /// <summary>Checksum error (receive status bit 7).</summary>
        internal const byte RxStatusRERR = 0x80;

        /// <summary>
        /// The bits a status read, or receiver enable low, clears. RSOM and RERR stay
        /// (the chip model's MASK_CLEAR_ON_RSR and MASK_CLEAR_ON_RECEIVER_DISABLE).
        /// </summary>
        internal const byte RxStatusClearedByRead = RxStatusREOM | RxStatusRAB | RxStatusROR | RxStatusABC;

        /// <summary>Transmitter start of message (transmitter control bit 0).</summary>
        internal const byte TxControlTSOM = 0x01;

        /// <summary>Transmitter error (transmitter control bit 7): read-only, never set here, so it reads back 0.</summary>
        internal const byte TxControlTERR = 0x80;

        /// <summary>
        /// Raised each time an output is driven.
        /// </summary>
        internal event HdlcSignalChangedHandler? OnSignalChanged;

        /// <summary>Receiver enable input.</summary>
        internal bool RXE => rxe;

        /// <summary>Transmitter enable input.</summary>
        internal bool TXE => txe;

        /// <summary>Receiver data available output.</summary>
        internal bool RDA => rda;

        /// <summary>Receiver status available output.</summary>
        internal bool RSA => rsa;

        /// <summary>Receiver active output.</summary>
        internal bool RXA => rxa;

        /// <summary>Transmitter active output.</summary>
        internal bool TXA => txa;

        /// <summary>Transmit buffer empty output.</summary>
        internal bool TBMT => tbmt;

        /// <summary>Transmitter underrun output.</summary>
        internal bool TXU => txu;

        /// <summary>The receive status byte, without the clear a read does.</summary>
        internal byte RxStatus => rxStatus;

        /// <summary>The transmitter control byte (IOX+6 and DUMP DATA MODULE).</summary>
        internal byte TxControl => txControl;

        /// <summary>The parameter control (mode) byte (IOX+1, INITIALIZE, DUMP DATA MODULE).</summary>
        internal byte Mode => mode;

        /// <summary>The sync/address byte (IOX+3, INITIALIZE, DUMP DATA MODULE).</summary>
        internal byte Sync => sync;

        /// <summary>The character length byte (INITIALIZE, DUMP DATA MODULE; an IOX+4 read clears it).</summary>
        internal byte Length => length;

        /// <summary>
        /// The chip's reset input: card power-on, and DMA DEVICE CLEAR. Datasheet: "clear all flags and status
        /// conditions, set TBMT = 1". Registers and inputs go to 0 without an edge, so receiver enable low is not seen
        /// and RXA, RSA, RDA, TXA and TXU keep their state; TBMT rises and is reported.
        /// </summary>
        internal void Reset()
        {
            rxStatus = 0;
            txControl = 0;
            mode = 0;
            sync = 0;
            length = 0;
            rxe = false;
            txe = false;
            Drive(HdlcSignalOut.TBMT, ref tbmt, true);
        }

        /// <summary>
        /// Drive the receiver enable input (IOX+11 bit 2, RECEIVER START/CONTINUE).
        /// A low level resets RDA, RSA and RXA and clears the end-of-message group of the receive status, on every low
        /// write and not only on a fall, as the chip model did.
        /// </summary>
        /// <param name="value">New level.</param>
        internal void SetRXE(bool value)
        {
            rxe = value;
            if (value)
            {
                return;
            }

            Drive(HdlcSignalOut.RDA, ref rda, false);
            Drive(HdlcSignalOut.RSA, ref rsa, false);
            Drive(HdlcSignalOut.RXA, ref rxa, false);
            rxStatus = (byte)(rxStatus & ~RxStatusClearedByRead);
        }

        /// <summary>
        /// Drive the transmitter enable input (IOX+13 bit 2). TXA follows it at once.
        /// </summary>
        /// <param name="value">New level.</param>
        internal void SetTXE(bool value)
        {
            txe = value;
            Drive(HdlcSignalOut.TXA, ref txa, value);
        }

        /// <summary>
        /// Drive receiver active: RECEIVER START/CONTINUE 1, list empty 0.
        /// </summary>
        /// <param name="value">New level.</param>
        internal void SetRXA(bool value)
        {
            Drive(HdlcSignalOut.RXA, ref rxa, value);
        }

        /// <summary>
        /// Load a new receive status byte (the DMA receiver does this after each frame it delivers).
        /// RSA rises when any bit other than RSOM goes from 0 to 1.
        /// </summary>
        /// <param name="status">The new status byte (RxStatus* bits).</param>
        internal void SetRxStatus(byte status)
        {
            byte oldBits = (byte)(rxStatus & ~RxStatusRSOM);
            byte newBits = (byte)(status & ~RxStatusRSOM);
            byte rising = (byte)(~oldBits & newBits);

            rxStatus = status;
            if (rising != 0)
            {
                Drive(HdlcSignalOut.RSA, ref rsa, true);
            }
        }

        /// <summary>
        /// Read the receive status byte (IOX+2, DUMP DATA MODULE): returns it, then clears the end-of-message group
        /// and drops RSA.
        /// </summary>
        /// <returns>The status byte as it was before the read.</returns>
        internal byte ReadRxStatus()
        {
            byte value = rxStatus;
            rxStatus = (byte)(rxStatus & ~RxStatusClearedByRead);
            Drive(HdlcSignalOut.RSA, ref rsa, false);
            return value;
        }

        /// <summary>
        /// Read the receiver data buffer (IOX+0, and the DMA path's read of it): always 0, since no byte is ever
        /// assembled here; drops RDA.
        /// </summary>
        /// <returns>0.</returns>
        internal byte ReadRxData()
        {
            Drive(HdlcSignalOut.RDA, ref rda, false);
            return 0;
        }

        /// <summary>
        /// IOX+5 transmit data byte: TBMT drops ("TBMT = 0 on any write access to TDB"). No transmitter takes the byte,
        /// so TBMT stays 0 until a reset.
        /// </summary>
        internal void WriteTxData()
        {
            Drive(HdlcSignalOut.TBMT, ref tbmt, false);
        }

        /// <summary>
        /// IOX+7 transmitter control byte: stored with bit 7 forced to 0. Start of message clears underrun.
        /// </summary>
        /// <param name="value">The byte written.</param>
        internal void WriteTxControl(byte value)
        {
            txControl = (byte)(value & ~TxControlTERR);
            if ((txControl & TxControlTSOM) != 0)
            {
                Drive(HdlcSignalOut.TXU, ref txu, false);
            }
        }

        /// <summary>
        /// IOX+1, and INITIALIZE: store the parameter control (mode) byte.
        /// </summary>
        /// <param name="value">The byte.</param>
        internal void WriteMode(byte value)
        {
            mode = value;
        }

        /// <summary>
        /// IOX+3, and INITIALIZE: store the sync/address byte.
        /// </summary>
        /// <param name="value">The byte.</param>
        internal void WriteSync(byte value)
        {
            sync = value;
        }

        /// <summary>
        /// INITIALIZE (and an IOX+4 read, with 0): store the character length byte.
        /// </summary>
        /// <param name="value">The byte.</param>
        internal void WriteLength(byte value)
        {
            length = value;
        }

        /// <summary>
        /// Set an output and report it. Reported on every drive, as the chip model did (its change check is
        /// commented out): the card re-runs its interrupt check each time.
        /// </summary>
        private void Drive(HdlcSignalOut signal, ref bool pin, bool value)
        {
            pin = value;
            OnSignalChanged?.Invoke(signal, value);
        }
    }
}
