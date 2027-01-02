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
    /// The nine control signals of the bus as bits of one value, and the values of the three phase
    /// signals.
    /// </summary>
    /// <remarks>
    /// The signals are those of S1 4.6, p.27 and S2 5.6, p.32. Which bit stands for which signal
    /// is this program's own choice; no document gives it. The phase values follow from the bits:
    /// MSG, C/D and I/O as in S1 Table 5-1, p.35.
    /// </remarks>
    public enum SCSIControl : uint
    {
        /// <summary>
        /// I/O: true when the direction is towards the initiator.
        /// </summary>
        Input = 0x001,

        /// <summary>
        /// C/D: true when the data lines carry a command, a status or a message, false for data.
        /// </summary>
        Control = 0x002,

        /// <summary>
        /// MSG: true in the message phases.
        /// </summary>
        Message = 0x004,

        /// <summary>
        /// BSY: the bus is in use. Wired-OR.
        /// </summary>
        Busy = 0x008,

        /// <summary>
        /// SEL: an initiator selects a target, or a target reselects an initiator.
        /// </summary>
        Select = 0x010,

        /// <summary>
        /// REQ: the target asks for one byte transfer.
        /// </summary>
        Request = 0x020,

        /// <summary>
        /// ACK: the initiator answers REQ.
        /// </summary>
        Acknowledge = 0x040,

        /// <summary>
        /// ATN: the initiator has a message for the target.
        /// </summary>
        Attention = 0x080,

        /// <summary>
        /// RST: reset of the whole bus. Wired-OR.
        /// </summary>
        Reset = 0x100,

        /// <summary>
        /// All nine control signals.
        /// </summary>
        All = 0x1FF,

        /// <summary>
        /// DATA OUT phase: MSG, C/D and I/O all false.
        /// </summary>
        PhaseDataOut = 0,

        /// <summary>
        /// DATA IN phase: I/O true.
        /// </summary>
        PhaseDataIn = Input,

        /// <summary>
        /// COMMAND phase: C/D true.
        /// </summary>
        PhaseCommand = Control,

        /// <summary>
        /// STATUS phase: C/D and I/O true.
        /// </summary>
        PhaseStatus = Control | Input,

        /// <summary>
        /// MESSAGE OUT phase: MSG and C/D true.
        /// </summary>
        PhaseMessageOut = Message | Control,

        /// <summary>
        /// MESSAGE IN phase: MSG, C/D and I/O true.
        /// </summary>
        PhaseMessageIn = Message | Control | Input,

        /// <summary>
        /// The three signals that name the phase.
        /// </summary>
        PhaseMask = Message | Control | Input,
    }
}
