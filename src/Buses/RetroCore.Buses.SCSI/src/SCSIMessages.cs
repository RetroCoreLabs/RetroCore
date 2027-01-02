//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Codes of the SCSI standard, by the names the standard gives them.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
// The comment on an enum names the table it was taken from and the printed page.
//
// Names: the name of the standard with every word starting in a capital and nothing between the
// words; the comment on a member gives the standard's own writing. A number in brackets in the
// standard's name, as in READ(10), is the number of command bytes and follows the name.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The first byte of a message.
    /// </summary>
    /// <remarks>
    /// S2 6.5, Table 10, p.53; S1 5.5.2, Table 5-2, p.44. IDENTIFY is every value from 80h up and
    /// has no member here. The codes 20h to 2Fh begin a message of two bytes, 01h one of several
    /// bytes (S2 Table 9, p.52).
    /// </remarks>
    public enum SCSIMessages : byte
    {
        /// <summary>
        /// COMMAND COMPLETE, target to initiator.
        /// </summary>
        CommandComplete = 0x00,

        /// <summary>
        /// The first byte of an extended message; the second byte is the count of the bytes after
        /// it.
        /// </summary>
        ExtendedMessage = 0x01,

        /// <summary>
        /// SAVE DATA POINTER, target to initiator.
        /// </summary>
        SaveDataPointer = 0x02,

        /// <summary>
        /// RESTORE POINTERS, target to initiator.
        /// </summary>
        RestorePointers = 0x03,

        /// <summary>
        /// DISCONNECT.
        /// </summary>
        Disconnect = 0x04,

        /// <summary>
        /// INITIATOR DETECTED ERROR, initiator to target.
        /// </summary>
        InitiatorDetectedError = 0x05,

        /// <summary>
        /// ABORT, initiator to target.
        /// </summary>
        Abort = 0x06,

        /// <summary>
        /// MESSAGE REJECT, both ways.
        /// </summary>
        MessageReject = 0x07,

        /// <summary>
        /// NO OPERATION, initiator to target.
        /// </summary>
        NoOperation = 0x08,

        /// <summary>
        /// MESSAGE PARITY ERROR, initiator to target.
        /// </summary>
        MessageParityError = 0x09,

        /// <summary>
        /// LINKED COMMAND COMPLETE, target to initiator.
        /// </summary>
        LinkedCommandComplete = 0x0A,

        /// <summary>
        /// LINKED COMMAND COMPLETE (WITH FLAG), target to initiator.
        /// </summary>
        LinkedCommandCompleteWithFlag = 0x0B,

        /// <summary>
        /// BUS DEVICE RESET, initiator to target.
        /// </summary>
        BusDeviceReset = 0x0C,

        /// <summary>
        /// ABORT TAG, initiator to target. S2 only.
        /// </summary>
        AbortTag = 0x0D,

        /// <summary>
        /// CLEAR QUEUE, initiator to target. S2 only.
        /// </summary>
        ClearQueue = 0x0E,

        /// <summary>
        /// INITIATE RECOVERY. S2 only.
        /// </summary>
        InitiateRecovery = 0x0F,

        /// <summary>
        /// RELEASE RECOVERY, initiator to target. S2 only.
        /// </summary>
        ReleaseRecovery = 0x10,

        /// <summary>
        /// TERMINATE I/O PROCESS, initiator to target. S2 only.
        /// </summary>
        TerminateIoProcess = 0x11,

        /// <summary>
        /// SIMPLE QUEUE TAG, two bytes. S2 only.
        /// </summary>
        SimpleQueueTag = 0x20,

        /// <summary>
        /// HEAD OF QUEUE TAG, two bytes. S2 only.
        /// </summary>
        HeadOfQueueTag = 0x21,

        /// <summary>
        /// ORDERED QUEUE TAG, two bytes. S2 only.
        /// </summary>
        OrderedQueueTag = 0x22,

        /// <summary>
        /// IGNORE WIDE RESIDUE, two bytes. S2 only.
        /// </summary>
        IgnoreWideResidue = 0x23,
    }
}
