//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   register chart on page 58 and the register pages 10 to 17
//

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The register bits of the NCR 5380 as plain numbers, written down from the manual for the
    /// tests. They are on purpose not taken from the chip package.
    /// </summary>
    internal static class Ncr5380Bits
    {
        /// <summary>
        /// Initiator Command bit 0, ASSERT DATA BUS.
        /// </summary>
        public const int IcrDataBus = 0x01;

        /// <summary>
        /// Initiator Command bit 1, ASSERT ATN.
        /// </summary>
        public const int IcrAtn = 0x02;

        /// <summary>
        /// Initiator Command bit 2, ASSERT SEL.
        /// </summary>
        public const int IcrSel = 0x04;

        /// <summary>
        /// Initiator Command bit 3, ASSERT BSY.
        /// </summary>
        public const int IcrBsy = 0x08;

        /// <summary>
        /// Initiator Command bit 4, ASSERT ACK.
        /// </summary>
        public const int IcrAck = 0x10;

        /// <summary>
        /// Initiator Command bit 5 when read, LA (lost arbitration).
        /// </summary>
        public const int IcrLa = 0x20;

        /// <summary>
        /// Initiator Command bit 6: AIP when read, TEST MODE when written.
        /// </summary>
        public const int IcrAipOrTest = 0x40;

        /// <summary>
        /// Initiator Command bit 7, ASSERT RST.
        /// </summary>
        public const int IcrRst = 0x80;

        /// <summary>
        /// Mode bit 0, ARBITRATE.
        /// </summary>
        public const int ModeArbitrate = 0x01;

        /// <summary>
        /// Mode bit 1, DMA MODE.
        /// </summary>
        public const int ModeDma = 0x02;

        /// <summary>
        /// Mode bit 2, MONITOR BUSY.
        /// </summary>
        public const int ModeMonitorBusy = 0x04;

        /// <summary>
        /// Mode bit 3, ENABLE EOP INTERRUPT.
        /// </summary>
        public const int ModeEopInterrupt = 0x08;

        /// <summary>
        /// Mode bit 4, ENABLE PARITY INTERRUPT.
        /// </summary>
        public const int ModeParityInterrupt = 0x10;

        /// <summary>
        /// Mode bit 5, ENABLE PARITY CHECKING.
        /// </summary>
        public const int ModeParityCheck = 0x20;

        /// <summary>
        /// Mode bit 6, TARGETMODE.
        /// </summary>
        public const int ModeTarget = 0x40;

        /// <summary>
        /// Mode bit 7, BLOCK MODE DMA.
        /// </summary>
        public const int ModeBlock = 0x80;

        /// <summary>
        /// Target Command bit 0, ASSERT I/O.
        /// </summary>
        public const int TcrIo = 0x01;

        /// <summary>
        /// Target Command bit 1, ASSERT C/D.
        /// </summary>
        public const int TcrCd = 0x02;

        /// <summary>
        /// Target Command bit 2, ASSERT MSG.
        /// </summary>
        public const int TcrMsg = 0x04;

        /// <summary>
        /// Target Command bit 3, ASSERT REQ.
        /// </summary>
        public const int TcrReq = 0x08;

        /// <summary>
        /// Target Command bit 7 of the NCR 53C80, LAST BYTE SENT.
        /// </summary>
        public const int TcrLastByteSent = 0x80;

        /// <summary>
        /// Current SCSI Bus Status bit 0, DBP.
        /// </summary>
        public const int StatusParity = 0x01;

        /// <summary>
        /// Current SCSI Bus Status bit 1, SEL.
        /// </summary>
        public const int StatusSel = 0x02;

        /// <summary>
        /// Current SCSI Bus Status bit 2, I/O.
        /// </summary>
        public const int StatusIo = 0x04;

        /// <summary>
        /// Current SCSI Bus Status bit 3, C/D.
        /// </summary>
        public const int StatusCd = 0x08;

        /// <summary>
        /// Current SCSI Bus Status bit 4, MSG.
        /// </summary>
        public const int StatusMsg = 0x10;

        /// <summary>
        /// Current SCSI Bus Status bit 5, REQ.
        /// </summary>
        public const int StatusReq = 0x20;

        /// <summary>
        /// Current SCSI Bus Status bit 6, BSY.
        /// </summary>
        public const int StatusBsy = 0x40;

        /// <summary>
        /// Current SCSI Bus Status bit 7, RST.
        /// </summary>
        public const int StatusRst = 0x80;

        /// <summary>
        /// Bus and Status bit 0, ACK.
        /// </summary>
        public const int BasAck = 0x01;

        /// <summary>
        /// Bus and Status bit 1, ATN.
        /// </summary>
        public const int BasAtn = 0x02;

        /// <summary>
        /// Bus and Status bit 2, BUSY ERROR.
        /// </summary>
        public const int BasBusyError = 0x04;

        /// <summary>
        /// Bus and Status bit 3, PHASE MATCH.
        /// </summary>
        public const int BasPhaseMatch = 0x08;

        /// <summary>
        /// Bus and Status bit 4, INTERRUPT REQUEST ACTIVE.
        /// </summary>
        public const int BasIrq = 0x10;

        /// <summary>
        /// Bus and Status bit 5, PARITY ERROR.
        /// </summary>
        public const int BasParityError = 0x20;

        /// <summary>
        /// Bus and Status bit 6, DMA REQUEST.
        /// </summary>
        public const int BasDrq = 0x40;

        /// <summary>
        /// Bus and Status bit 7, END OF DMA.
        /// </summary>
        public const int BasEndOfDma = 0x80;
    }
}
