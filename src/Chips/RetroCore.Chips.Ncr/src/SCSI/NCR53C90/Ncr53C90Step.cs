//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), flow charts on pages 49 to 57
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The steps of the sequencer. The names follow the flow charts of the 53C90 data sheet.
    /// </summary>
    public enum Ncr53C90Step
    {
        /// <summary>
        /// Nothing runs: "DISCONN IDLE", "INIT IDLE" or "TARGET IDLE" (pages 51, 56, 57).
        /// </summary>
        Idle = 0,

        /// <summary>
        /// "BUS FREE WAIT" (page 53): the bus must be free for 1200 ns.
        /// </summary>
        BusFreeWait,

        /// <summary>
        /// "ASSERT BSY AND ARB ID" (page 53): BSY and the own ID are driven for 2200 ns.
        /// </summary>
        ArbitrationDelay,

        /// <summary>
        /// "ASSERT SEL" (page 54): SEL is driven for 1200 ns.
        /// </summary>
        AssertSel,

        /// <summary>
        /// "SET DEST ID" (page 54): both IDs, and ATN if asked, are driven for 4 clocks.
        /// </summary>
        SetDestinationId,

        /// <summary>
        /// "RELEASE BSY" (page 54): BSY released, 400 ns wait.
        /// </summary>
        ReleaseBusy,

        /// <summary>
        /// "TIMEOUT BSY" (page 54): waits for BSY from the other device until the time-out.
        /// </summary>
        TimeoutBusy,

        /// <summary>
        /// "TIMEOUT ABORT" (page 54): 200 microseconds more for a late BSY.
        /// </summary>
        TimeoutAbort,

        /// <summary>
        /// "DESKEW WAIT" (page 54): 2 clocks, then SEL and the data lines are released.
        /// </summary>
        DeskewWait,

        /// <summary>
        /// Select with ATN, "WAIT FOR REQ" before the message byte (page 51).
        /// </summary>
        SelectMessageOut,

        /// <summary>
        /// Select with ATN and stop, "WAIT FOR REQ" after the message byte (page 51).
        /// </summary>
        SelectStopWaitForReq,

        /// <summary>
        /// Select, "WAIT FOR REQ" before a command byte or a pad byte (page 51).
        /// </summary>
        SelectCommand,

        /// <summary>
        /// Reselect command, "CHG TO MSG IN PHASE" (page 51).
        /// </summary>
        ReselectMessageIn,

        /// <summary>
        /// Reselect command, after "SEND BYTE" (page 51).
        /// </summary>
        ReselectDone,

        /// <summary>
        /// Initiator sends a byte: the data lines are driven, ACK not yet.
        /// </summary>
        InitiatorSendSetup,

        /// <summary>
        /// Initiator sends a byte: ACK is driven until REQ goes false.
        /// </summary>
        InitiatorSendAck,

        /// <summary>
        /// Initiator received a byte: ACK is driven until REQ goes false.
        /// </summary>
        InitiatorReceiveAck,

        /// <summary>
        /// Transfer information or transfer pad, "WAIT FOR REQ" (page 57).
        /// </summary>
        TransferWaitForReq,

        /// <summary>
        /// The last byte of a message in phase was taken; ACK stays driven (page 57, "RCV BYTE NACK").
        /// </summary>
        TransferMessageDone,

        /// <summary>
        /// Initiator command complete, waits for the status byte (page 57).
        /// </summary>
        CommandCompleteStatus,

        /// <summary>
        /// Initiator command complete, "WAIT FOR REQ" before the message byte (page 57).
        /// </summary>
        CommandCompleteMessage,

        /// <summary>
        /// Message accepted, "WAIT FOR REQ" after ACK was released (page 57).
        /// </summary>
        MessageAcceptedWaitForReq,

        /// <summary>
        /// BSY was lost while connected as initiator; the interrupt follows after the detect time.
        /// </summary>
        DisconnectDetect,

        /// <summary>
        /// "BUS SETTLE DELAY" (page 49): another device selects or reselects the chip.
        /// </summary>
        BusSettleDelay,

        /// <summary>
        /// Selected: "ASSERT BUS" (page 49), BSY driven until SEL goes false.
        /// </summary>
        SelectedAssertBus,

        /// <summary>
        /// Selected with ATN: "MSG OUT PHASE" (page 49), 400 ns wait.
        /// </summary>
        SelectedMessageSettle,

        /// <summary>
        /// Selected with ATN: "EXAMINE BYTE" (page 49).
        /// </summary>
        SelectedMessageByte,

        /// <summary>
        /// Reselected: "ASSERT BUS" (page 49), BSY driven until SEL goes false.
        /// </summary>
        ReselectedAssertBus,

        /// <summary>
        /// Reselected: "WAIT FOR REQ" (page 49).
        /// </summary>
        ReselectedWaitForReq,

        /// <summary>
        /// Reselected: the message byte was taken; ACK stays driven (page 49).
        /// </summary>
        ReselectedDone,

        /// <summary>
        /// Command sequence: "CHANGE TO CMD PHASE" (page 55), 400 ns wait.
        /// </summary>
        CommandSequenceSettle,

        /// <summary>
        /// Command sequence: "Cmd Decode" after the first byte (page 55).
        /// </summary>
        CommandSequenceFirst,

        /// <summary>
        /// Command sequence: a later byte was taken (page 55).
        /// </summary>
        CommandSequenceByte,

        /// <summary>
        /// Command sequence: asks for the next byte or ends (page 55).
        /// </summary>
        CommandSequenceMore,

        /// <summary>
        /// Target command: the phase lines were changed; 400 or 800 ns wait (page 56).
        /// </summary>
        TargetPhaseSettle,

        /// <summary>
        /// Target command: a received byte goes into the FIFO (page 56).
        /// </summary>
        TargetByteTaken,

        /// <summary>
        /// Target command: decides the next byte or the end (page 56).
        /// </summary>
        TargetNext,

        /// <summary>
        /// Target sends a byte: the data lines are driven, REQ not yet.
        /// </summary>
        TargetSendSetup,

        /// <summary>
        /// Target sends a byte: REQ is driven until ACK comes.
        /// </summary>
        TargetSendReq,

        /// <summary>
        /// Target sent a byte: waits for ACK to go false.
        /// </summary>
        TargetSendAck,

        /// <summary>
        /// Target receives a byte: REQ is driven until ACK comes.
        /// </summary>
        TargetReceiveReq,

        /// <summary>
        /// Target received a byte: waits for ACK to go false.
        /// </summary>
        TargetReceiveAck,
    }
}
