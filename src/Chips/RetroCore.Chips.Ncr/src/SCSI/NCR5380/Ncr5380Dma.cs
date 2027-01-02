//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   pages 6 and 7 (DRQ, DACK, EOP, READY), page 11 (Input Data), page 13 (BLOCK MODE DMA,
//   DMA MODE), pages 15 and 16 (END OF DMA, DMA REQUEST), pages 16 and 17 (the start
//   registers), page 20 (EOP), pages 24 and 25 (data transfers, halting a DMA operation),
//   timing diagrams 11.3 to 11.8 on pages 27 to 32, appendix A5 page 54 (NCR 53C80)
//

using System;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// What a start register told the DMA logic to do.
    /// </summary>
    internal enum Ncr5380DmaDirection
    {
        /// <summary>
        /// No start register was written since DMA MODE was set.
        /// </summary>
        None = 0,

        /// <summary>
        /// Start DMA Send, address 5: DMA side to SCSI bus, as initiator or as target (page 16).
        /// </summary>
        Send,

        /// <summary>
        /// Start DMA Target Receive, address 6 (page 17).
        /// </summary>
        TargetReceive,

        /// <summary>
        /// Start DMA Initiator Receive, address 7 (page 17).
        /// </summary>
        InitiatorReceive,
    }

    /// <summary>
    /// What one look of the DMA logic at the bus did.
    /// </summary>
    [Flags]
    internal enum Ncr5380DmaResult
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None = 0,

        /// <summary>
        /// A latch of the handshake changed.
        /// </summary>
        Changed = 1,

        /// <summary>
        /// A byte was loaded into Input Data from the bus. Parity is checked at this moment
        /// (page 11).
        /// </summary>
        Latched = 2,

        /// <summary>
        /// The DRQ pin went true.
        /// </summary>
        RequestRaised = 4,

        /// <summary>
        /// The other device took a byte the chip sent: it answered the byte on the bus with its
        /// REQ (chip as initiator) or its ACK (chip as target).
        /// </summary>
        Sent = 8,
    }

    /// <summary>
    /// The DMA logic: the automatic REQ/ACK handshake of DMA mode and the pins DRQ, DACK, EOP and
    /// READY towards the DMA side.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each direction is the chain of events of its timing diagram:
    /// </para>
    /// <para>
    /// - Initiator send (11.4, page 28): a DMA write cycle loads Output Data. REQ true with a phase match
    ///   makes ACK true. REQ false makes DRQ true for the next byte. ACK goes false only after the next
    ///   DMA cycle has ended (page 25: "requires DACK to cycle before ACK goes inactive").
    /// - Initiator receive (11.6, page 30): REQ true with a phase match loads Input Data, makes ACK true
    ///   and DRQ true. ACK goes false when REQ is false and the DMA read cycle has ended.
    /// - Target send (11.3, page 27): a DMA write cycle loads Output Data. With the cycle ended and ACK
    ///   false, REQ goes true. ACK true makes REQ false and DRQ true.
    /// - Target receive (11.5, page 29): with ACK false and no cycle open, REQ goes true. ACK true loads
    ///   Input Data, makes REQ false and DRQ true.
    /// </para>
    /// <para>
    /// A DMA cycle ends when DACK goes false, and in block mode when the read or write strobe
    /// ends (page 13).
    /// </para>
    /// </remarks>
    internal sealed class Ncr5380Dma
    {
        private Ncr5380Wait _acknowledgeOn;
        private Ncr5380Wait _acknowledgeOff;
        private Ncr5380Wait _requestOn;
        private Ncr5380Wait _requestOff;
        private Ncr5380Wait _readyWait;

        // A strobe has been given and its cycle has not ended yet.
        private bool _cycleOpen;

        // In a send, the DMA side answered DRQ with a cycle that had the read strobe. DACK took
        // the request away (page 24) and nothing was loaded. Whether the chip asks again for the
        // same byte is in no document; here it does not, until it is started again.
        private bool _requestSpent;

        // Fields and not properties from here on: the chip looks at them on every clock.

        /// <summary>
        /// The direction the last start register set.
        /// </summary>
        public Ncr5380DmaDirection Direction;

        /// <summary>
        /// Input Data, address 6 when read (page 11).
        /// </summary>
        public byte InputData;

        /// <summary>
        /// Send: a DMA write cycle has loaded Output Data and the byte has not gone out yet.
        /// </summary>
        public bool OutputFull;

        /// <summary>
        /// Receive: Input Data holds a byte no DMA read cycle has taken yet.
        /// </summary>
        public bool InputFull;

        /// <summary>
        /// The handshake asserts ACK (initiator).
        /// </summary>
        public bool Acknowledge;

        /// <summary>
        /// The handshake asserts REQ (target).
        /// </summary>
        public bool Request;

        /// <summary>
        /// Initiator send: a DMA cycle has ended since ACK went true.
        /// </summary>
        public bool CycleSinceAcknowledge;

        /// <summary>
        /// Initiator receive: the chip may answer REQ. Set by the start register.
        /// </summary>
        /// <remarks>
        /// The NCR 53C80 clears it at EOP (page 54).
        /// </remarks>
        public bool ReceiveArmed;

        /// <summary>
        /// The DACK pin: true while the DMA side acknowledges.
        /// </summary>
        public bool Dack;

        /// <summary>
        /// The EOP pin: true while the DMA side signals end of process.
        /// </summary>
        public bool Eop;

        /// <summary>
        /// The DRQ pin, also bit 6 of Bus and Status (page 15).
        /// </summary>
        public bool DataRequest;

        /// <summary>
        /// The READY pin: the chip is ready for the next byte of a block mode transfer (page 7).
        /// </summary>
        public bool Ready;

        /// <summary>
        /// END OF DMA, bit 7 of Bus and Status (page 15).
        /// </summary>
        public bool EndOfDma;

        /// <summary>
        /// LAST BYTE SENT, bit 7 of Target Command on the parts that have it (page 54).
        /// </summary>
        public bool LastByteSent;

        /// <summary>
        /// A start register was written while DMA MODE is set.
        /// </summary>
        /// <param name="direction">
        /// The direction of that register.
        /// </param>
        public void Start(Ncr5380DmaDirection direction)
        {
            Direction = direction;
            _requestSpent = false;
            if (direction == Ncr5380DmaDirection.InitiatorReceive) ReceiveArmed = true;
        }

        /// <summary>
        /// DMA MODE was reset, or the chip was reset: the handshake stops.
        /// </summary>
        /// <remarks>
        /// "This bit [END OF DMA] is reset when the DMA MODE bit is reset" (page 15). "DRQ can be
        /// cleared by ... resetting the DMA MODE bit" (page 15). ACK goes false: page 25 gives
        /// the reset of DMA MODE as the other way, besides a DACK cycle, to let ACK go. The last
        /// received byte stays in Input Data (page 25). When LAST BYTE SENT is cleared is in no
        /// document; it is cleared here with END OF DMA.
        /// </remarks>
        /// <returns>
        /// True when the DRQ pin went false.
        /// </returns>
        public bool Stop()
        {
            bool requestFell = DataRequest;
            Direction = Ncr5380DmaDirection.None;
            OutputFull = false;
            InputFull = false;
            Acknowledge = false;
            Request = false;
            CycleSinceAcknowledge = false;
            ReceiveArmed = false;
            DataRequest = false;
            Ready = false;
            EndOfDma = false;
            LastByteSent = false;
            _cycleOpen = false;
            _requestSpent = false;
            _acknowledgeOn.Running = false;
            _acknowledgeOff.Running = false;
            _requestOn.Running = false;
            _requestOff.Running = false;
            _readyWait.Running = false;
            return requestFell;
        }

        /// <summary>
        /// The DACK pin goes true. "DRQ goes inactive when DACK is asserted" (page 24).
        /// </summary>
        /// <returns>
        /// True when the DRQ pin went false.
        /// </returns>
        public bool AssertDack()
        {
            Dack = true;
            if (!DataRequest) return false;
            DataRequest = false;
            return true;
        }

        /// <summary>
        /// The write or the read strobe is given while DACK is true.
        /// </summary>
        /// <param name="write">
        /// True for the write strobe, which loads Output Data; false for the read strobe.
        /// </param>
        /// <param name="dmaMode">
        /// The DMA MODE bit.
        /// </param>
        /// <param name="traits">
        /// The differences of the part.
        /// </param>
        /// <returns>
        /// True when EOP was recognised in this cycle: END OF DMA went from clear to set.
        /// </returns>
        public bool Strobe(bool write, bool dmaMode, in Ncr5380VariantTraits traits)
        {
            _cycleOpen = true;
            if (Direction == Ncr5380DmaDirection.Send)
            {
                if (write) OutputFull = true;
                else _requestSpent = true;
            }

            // "The EOP pulse will not be recognized (END OF DMA bit set) unless EOP, DACK and
            // either IOR or IOW are concurrently active"; it counts "during a DMA transfer
            // (DMAMODE true)" (page 20).
            if (!Eop || !dmaMode || EndOfDma) return false;
            EndOfDma = true;
            if (!traits.AcknowledgesAfterEndOfDma) ReceiveArmed = false;
            return true;
        }

        /// <summary>
        /// The strobe ends. In block mode this ends the byte (page 13).
        /// </summary>
        /// <param name="blockMode">
        /// The BLOCK MODE DMA bit.
        /// </param>
        public void EndStrobe(bool blockMode)
        {
            if (blockMode) EndCycle();
        }

        /// <summary>
        /// The DACK pin goes false. Outside block mode this ends the byte (page 13: "the rising
        /// edge of DACK indicates the end of each byte being transferred").
        /// </summary>
        public void ReleaseDack()
        {
            Dack = false;
            EndCycle();
        }

        /// <summary>
        /// Looks at the bus once and acts.
        /// </summary>
        /// <param name="targetMode">
        /// The TARGETMODE bit.
        /// </param>
        /// <param name="blockMode">
        /// The BLOCK MODE DMA bit.
        /// </param>
        /// <param name="request">
        /// REQ on the bus.
        /// </param>
        /// <param name="acknowledge">
        /// ACK on the bus.
        /// </param>
        /// <param name="phaseMatch">
        /// The phase lines equal the phase bits of Target Command.
        /// </param>
        /// <param name="timing">
        /// The waits.
        /// </param>
        /// <param name="clock">
        /// The clock of the chip.
        /// </param>
        /// <param name="traits">
        /// The differences of the part.
        /// </param>
        /// <returns>
        /// What happened.
        /// </returns>
        public Ncr5380DmaResult Step(
            bool targetMode,
            bool blockMode,
            bool request,
            bool acknowledge,
            bool phaseMatch,
            Ncr5380Timing timing,
            Ncr5380Clock clock,
            in Ncr5380VariantTraits traits)
        {
            if (Direction == Ncr5380DmaDirection.None) return Ncr5380DmaResult.None;

            Ncr5380DmaResult result = Ncr5380DmaResult.None;

            // A DMA cycle is under way: a strobe was given and the byte has not ended. Outside
            // block mode the byte ends when DACK goes false, in block mode with the strobe
            // (page 13, BLOCK MODE DMA).
            bool cycleRuns = _cycleOpen;

            // The chip is ready for a DMA cycle.
            bool wantsCycle;

            // A wait is asked only while its condition holds or it is still running; a wait at
            // rest whose condition is false has nothing to do.
            if (Direction == Ncr5380DmaDirection.Send && !targetMode)
            {
                // "A phase mismatch prevents the recognition of REQ" (page 22).
                bool acknowledgeDue = request && phaseMatch && OutputFull && !Acknowledge;
                if ((acknowledgeDue || _acknowledgeOn.Running) && _acknowledgeOn.Due(acknowledgeDue, timing.RequestToAcknowledge, clock))
                {
                    Acknowledge = true;
                    OutputFull = false;
                    CycleSinceAcknowledge = false;
                    if (EndOfDma) LastByteSent = true;
                    result |= Ncr5380DmaResult.Changed | Ncr5380DmaResult.Sent;
                }

                // "The NCR 5380 requires DACK to cycle before ACK goes inactive" (page 25): ACK
                // of a byte goes when REQ is false and the next byte has been written. After EOP
                // no further DMA cycle comes, and ACK goes with REQ alone. The manual says that
                // second half in no single sentence; it follows from page 20, where after a send
                // with EOP "a phase change interrupt can be used to signal the completion" and
                // the target may even ask for more data with REQ, and from page 25, "phase
                // changes cannot occur if ACK is active".
                bool releaseDue = Acknowledge && !request && (CycleSinceAcknowledge || EndOfDma);
                if ((releaseDue || _acknowledgeOff.Running) && _acknowledgeOff.Due(releaseDue, timing.AcknowledgeRelease, clock))
                {
                    Acknowledge = false;
                    result |= Ncr5380DmaResult.Changed;
                }

                // Table 11.4: "REQ false to DRQ true". Before the first byte there is no
                // handshake to wait for.
                wantsCycle = !OutputFull && !_requestSpent && !(Acknowledge && request);
            }
            else if (Direction == Ncr5380DmaDirection.Send)
            {
                bool requestDue = OutputFull && !Request && !acknowledge && !cycleRuns;
                if ((requestDue || _requestOn.Running) && _requestOn.Due(requestDue, timing.RequestAssert, clock))
                {
                    Request = true;
                    result |= Ncr5380DmaResult.Changed;
                }
                bool requestEndDue = Request && acknowledge;
                if ((requestEndDue || _requestOff.Running) && _requestOff.Due(requestEndDue, timing.RequestRelease, clock))
                {
                    Request = false;
                    OutputFull = false;
                    if (EndOfDma) LastByteSent = true;
                    result |= Ncr5380DmaResult.Changed | Ncr5380DmaResult.Sent;
                }

                // Table 11.3: "ACK true to DRQ true".
                wantsCycle = !OutputFull && !_requestSpent;
            }
            else if (Direction == Ncr5380DmaDirection.InitiatorReceive && !targetMode)
            {
                // Input Data is loaded "during a DMA Initiator receive when REQ goes active"
                // (page 11).
                bool acknowledgeDue = request && phaseMatch && !Acknowledge && !InputFull && ReceiveArmed;
                if ((acknowledgeDue || _acknowledgeOn.Running) && _acknowledgeOn.Due(acknowledgeDue, timing.RequestToAcknowledge, clock))
                {
                    InputFull = true;
                    Acknowledge = true;
                    result |= Ncr5380DmaResult.Changed | Ncr5380DmaResult.Latched;
                }

                // Table 11.6: "DACK false to ACK false (REQ false)" and "REQ false to ACK false
                // (DACK false)".
                bool releaseDue = Acknowledge && !request && !InputFull && !cycleRuns;
                if ((releaseDue || _acknowledgeOff.Running) && _acknowledgeOff.Due(releaseDue, timing.AcknowledgeRelease, clock))
                {
                    Acknowledge = false;
                    result |= Ncr5380DmaResult.Changed;
                }
                wantsCycle = InputFull;
            }
            else if (Direction == Ncr5380DmaDirection.TargetReceive && targetMode)
            {
                // After EOP no further byte is asked for (page 6: "no additional bytes will be
                // requested"; page 25: EOP is the easy way to stop the extra REQ of a target).
                bool requestDue = !Request && !InputFull && !acknowledge && !cycleRuns && !EndOfDma;
                if ((requestDue || _requestOn.Running) && _requestOn.Due(requestDue, timing.RequestAssert, clock))
                {
                    Request = true;
                    result |= Ncr5380DmaResult.Changed;
                }

                // Input Data is loaded "during a DMA Target receive operation when ACK goes
                // active" (page 11).
                bool requestEndDue = Request && acknowledge;
                if ((requestEndDue || _requestOff.Running) && _requestOff.Due(requestEndDue, timing.RequestRelease, clock))
                {
                    InputFull = true;
                    Request = false;
                    result |= Ncr5380DmaResult.Changed | Ncr5380DmaResult.Latched;
                }
                wantsCycle = InputFull;
            }
            else
            {
                // The start register and TARGETMODE do not fit together (page 13: "must be
                // consistent"). What the chip does then is in no document; nothing is done here.
                wantsCycle = false;
            }

            // After EOP the chip "prevents additional DMA requests" (page 54). Only the initiator
            // send has a wait of its own here: DRQ follows REQ false (table 11.4), and ACK is
            // still true then. In the other three cases DRQ comes with the step that took the
            // byte, and before the first byte there is no handshake to wait for.
            int readyWait = Direction == Ncr5380DmaDirection.Send && !targetMode && Acknowledge ? timing.SendDataRequest : 0;
            bool ready = wantsCycle && !EndOfDma;
            if (readyWait > 0 || _readyWait.Running) ready = _readyWait.Due(ready, readyWait, clock);

            // READY is a pin of its own; nothing else in the chip follows it, so a change of it
            // alone asks for no further look.
            Ready = ready;

            // DRQ rises when the chip is ready and DACK is false (tables 11.3 to 11.6: "DACK
            // false to DRQ true"). In block mode DACK stays true, so DRQ comes once, for the
            // first byte, and READY takes its place (page 24).
            if (ready && !Dack && !DataRequest)
            {
                DataRequest = true;
                result |= Ncr5380DmaResult.Changed | Ncr5380DmaResult.RequestRaised;
            }
            return result;
        }

        // The byte of the open cycle is done: a sent byte counts as the DACK cycle that lets ACK
        // go, a received byte has left Input Data for the DMA side.
        private void EndCycle()
        {
            if (!_cycleOpen) return;
            _cycleOpen = false;
            if (Direction == Ncr5380DmaDirection.Send)
            {
                if (Acknowledge) CycleSinceAcknowledge = true;
            }
            else
            {
                InputFull = false;
            }
        }
    }
}
