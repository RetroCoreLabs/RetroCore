//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The names the SCSI trace gives the first byte of a COMMAND, STATUS or MESSAGE phase, checked
    /// against the SCSI-2 draft X3T9.2/375R revision 10L (the text approved as X3.131-1994):
    /// table 10 (message codes), table 13 (IDENTIFY), table 27 (status byte codes) and
    /// table D.2 (operation codes).
    /// </summary>
    [TestFixture]
    public class ScsiTraceCodeNameTests
    {
        private const uint PhaseCommand = 2;
        private const uint PhaseStatus = 3;
        private const uint PhaseMessageIn = 7;

        /// <summary>
        /// Every one-byte message of table 10, and the extended message lead byte of table 11.
        /// </summary>
        /// <param name="code">
        /// The message byte.
        /// </param>
        /// <param name="name">
        /// The words the trace has to show for it.
        /// </param>
        [TestCase(0x00, "COMMAND COMPLETE")]
        [TestCase(0x01, "EXTENDED MESSAGE")]
        [TestCase(0x02, "SAVE DATA POINTER")]
        [TestCase(0x03, "RESTORE POINTERS")]
        [TestCase(0x04, "DISCONNECT")]
        [TestCase(0x05, "INITIATOR DETECTED ERROR")]
        [TestCase(0x06, "ABORT")]
        [TestCase(0x07, "MESSAGE REJECT")]
        [TestCase(0x08, "NO OPERATION")]
        [TestCase(0x09, "MESSAGE PARITY ERROR")]
        [TestCase(0x0A, "LINKED COMMAND COMPLETE")]
        [TestCase(0x0B, "LINKED COMMAND COMPLETE (WITH FLAG)")]
        [TestCase(0x0C, "BUS DEVICE RESET")]
        [TestCase(0x0D, "ABORT TAG")]
        [TestCase(0x0E, "CLEAR QUEUE")]
        [TestCase(0x0F, "INITIATE RECOVERY")]
        [TestCase(0x10, "RELEASE RECOVERY")]
        [TestCase(0x11, "TERMINATE I/O PROCESS")]
        [TestCase(0x20, "SIMPLE QUEUE TAG")]
        [TestCase(0x21, "HEAD OF QUEUE TAG")]
        [TestCase(0x22, "ORDERED QUEUE TAG")]
        [TestCase(0x23, "IGNORE WIDE RESIDUE")]
        [TestCase(0x12, "message 12h")]
        [TestCase(0xC2, "IDENTIFY, LUN 2, may disconnect")]
        [TestCase(0x81, "IDENTIFY, LUN 1")]
        public void MessageCodes_AreNamedAsTable10Says(int code, string name)
        {
            Assert.That(Describe(PhaseMessageIn, code), Does.Contain("(" + name + ")"));
        }

        /// <summary>
        /// Table 27: bits 5 to 1 carry the code; bits 7, 6 and 0 are reserved.
        /// </summary>
        /// <param name="code">
        /// The status byte.
        /// </param>
        /// <param name="name">
        /// The words the trace has to show for it.
        /// </param>
        [TestCase(0x00, "GOOD")]
        [TestCase(0x02, "CHECK CONDITION")]
        [TestCase(0x04, "CONDITION MET")]
        [TestCase(0x08, "BUSY")]
        [TestCase(0x10, "INTERMEDIATE")]
        [TestCase(0x14, "INTERMEDIATE-CONDITION MET")]
        [TestCase(0x18, "RESERVATION CONFLICT")]
        [TestCase(0x22, "COMMAND TERMINATED")]
        [TestCase(0x28, "QUEUE FULL")]
        [TestCase(0xC3, "CHECK CONDITION")]
        public void StatusCodes_AreNamedAsTable27Says(int code, string name)
        {
            Assert.That(Describe(PhaseStatus, code), Does.Contain("(" + name + ")"));
        }

        /// <summary>
        /// Table D.2: the operation codes the trace names.
        /// </summary>
        /// <param name="code">
        /// The operation code byte.
        /// </param>
        /// <param name="name">
        /// The words the trace has to show for it.
        /// </param>
        [TestCase(0x00, "TEST UNIT READY")]
        [TestCase(0x01, "REZERO UNIT / REWIND")]
        [TestCase(0x03, "REQUEST SENSE")]
        [TestCase(0x04, "FORMAT UNIT")]
        [TestCase(0x05, "READ BLOCK LIMITS")]
        [TestCase(0x07, "REASSIGN BLOCKS")]
        [TestCase(0x08, "READ(6)")]
        [TestCase(0x0A, "WRITE(6)")]
        [TestCase(0x0B, "SEEK(6)")]
        [TestCase(0x10, "WRITE FILEMARKS")]
        [TestCase(0x11, "SPACE")]
        [TestCase(0x12, "INQUIRY")]
        [TestCase(0x15, "MODE SELECT(6)")]
        [TestCase(0x16, "RESERVE / RESERVE UNIT")]
        [TestCase(0x17, "RELEASE / RELEASE UNIT")]
        [TestCase(0x19, "ERASE")]
        [TestCase(0x1A, "MODE SENSE(6)")]
        [TestCase(0x1B, "START STOP UNIT / LOAD UNLOAD")]
        [TestCase(0x1C, "RECEIVE DIAGNOSTIC RESULTS")]
        [TestCase(0x1D, "SEND DIAGNOSTIC")]
        [TestCase(0x1E, "PREVENT ALLOW MEDIUM REMOVAL")]
        [TestCase(0x25, "READ CAPACITY")]
        [TestCase(0x28, "READ(10)")]
        [TestCase(0x2A, "WRITE(10)")]
        [TestCase(0x2B, "SEEK(10) / LOCATE")]
        [TestCase(0x2F, "VERIFY(10)")]
        [TestCase(0x35, "SYNCHRONIZE CACHE")]
        [TestCase(0x37, "READ DEFECT DATA(10)")]
        [TestCase(0x3B, "WRITE BUFFER")]
        [TestCase(0x3C, "READ BUFFER")]
        [TestCase(0x42, "READ SUB-CHANNEL")]
        [TestCase(0x43, "READ TOC")]
        [TestCase(0x55, "MODE SELECT(10)")]
        [TestCase(0x5A, "MODE SENSE(10)")]
        [TestCase(0xA8, "READ(12)")]
        [TestCase(0xAA, "WRITE(12)")]
        public void OperationCodes_AreNamedAsTableD2Says(int code, string name)
        {
            Assert.That(Describe(PhaseCommand, code), Does.Contain("(" + name + ")"));
        }

        private static string Describe(uint phase, int code)
        {
            ScsiBusActivitySource source = new ScsiBusActivitySource("SCSI", new SCSIBus());
            // Member: byte place 0 in its phase, target 0.
            BusTraceRecord record = new BusTraceRecord(0, 0, phase, (uint)code, BusActivityKind.Data, 0);
            return source.DescribeRecord(record);
        }
    }
}
