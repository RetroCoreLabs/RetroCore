//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 7, 13, 14, 20 to 24, 28
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 14 to 17, 23 to 28
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The members of the NCR 53C90 family this chip can be.
    /// </summary>
    public enum Ncr53C90Model
    {
        /// <summary>
        /// The first NCR 53C90 (Emulex ESP100).
        /// </summary>
        Ncr53C90 = 0,

        /// <summary>
        /// NCR 53C90A and 53C90B (Emulex ESP100A).
        /// </summary>
        Ncr53C90A = 1,

        /// <summary>
        /// NCR 53C94, 53C95 and 53C96.
        /// </summary>
        Ncr53C94 = 2,
    }

    /// <summary>
    /// What one member of the family has and the others have not.
    /// </summary>
    /// <remarks>
    /// This is the only place that tells the models apart. The chip asks these fields and never
    /// the model itself.
    /// </remarks>
    internal sealed class Ncr53C90ModelTraits
    {
        /// <summary>
        /// The traits of the first NCR 53C90.
        /// </summary>
        public static readonly Ncr53C90ModelTraits Ncr53C90 = new Ncr53C90ModelTraits(Ncr53C90Model.Ncr53C90);

        /// <summary>
        /// The traits of the NCR 53C90A and 53C90B.
        /// </summary>
        public static readonly Ncr53C90ModelTraits Ncr53C90A = new Ncr53C90ModelTraits(Ncr53C90Model.Ncr53C90A);

        /// <summary>
        /// The traits of the NCR 53C94, 53C95 and 53C96.
        /// </summary>
        public static readonly Ncr53C90ModelTraits Ncr53C94 = new Ncr53C90ModelTraits(Ncr53C90Model.Ncr53C94);

        private Ncr53C90ModelTraits(Ncr53C90Model model)
        {
            bool later = model != Ncr53C90Model.Ncr53C90;
            bool c94 = model == Ncr53C90Model.Ncr53C94;

            Model = model;

            // 53C90A manual page 7: "three-byte message", "select with ATN3", "target DMA abort",
            // "interrupt polling bit", "Config 2 register", all new against the 53C90.
            HasSelectWithAtn3 = later;
            HasTargetAbortDma = later;
            HasInterruptStatusBit = later;

            // 53C90A manual page 28 (table 22) and page 30: reset ATN, code 1B. The command
            // table of the first 53C90 (data sheet page 30) has no such code.
            HasResetAtn = later;

            // 53C90A manual page 22: bits 4 to 0. 53C94 data sheet page 25: all eight bits.
            Configuration2Mask = c94 ? (byte)0xFF : later ? (byte)0x1F : (byte)0x00;

            // 53C94 data sheet page 26: bits 2 to 0. "did not exist in the original C90".
            Configuration3Mask = c94 ? (byte)0x07 : (byte)0x00;

            // 53C94 data sheet page 27: write address 0F.
            HasFifoBottomRegister = c94;

            // 53C90 data sheet page 33: "The remaining bits are reserved." 53C90A manual
            // page 20 and 53C94 data sheet page 23: bits 7 to 5 repeat the sequence step.
            FifoFlagsShowSequenceStep = later;

            // 53C90A manual page 14: the SCSI reset bit is set "regardless of the status of the
            // SCSI Reset Reporting Disable bit". 53C90 data sheet page 32 and 53C94 data sheet
            // page 16: only when reporting is not disabled.
            ResetBitSetWhenReportingDisabled = model == Ncr53C90Model.Ncr53C90A;

            // 53C90 data sheet page 37, the table of reset levels: "HR Transfer count zero = 0",
            // so a SCSI bus reset clears it. 53C90A manual page 13 and 53C94 data sheet page 16:
            // cleared by hardware reset or reset chip "(but not SCSI reset)".
            BusResetClearsTerminalCount = !later;

            // 53C90 data sheet page 37: the bus ID is among the registers "not initialized by a
            // chip reset". 53C94 data sheet page 24: "not changed by any reset". 53C90A manual
            // page 21: "cleared by a hardware reset or software reset command (but not SCSI
            // reset)".
            ChipResetClearsOwnId = model == Ncr53C90Model.Ncr53C90A;

            // 53C90 data sheet page 44: an initiator transfer information, transfer pad or
            // command complete command "issued when ACK is still asserted" is an illegal command.
            // The two later manuals do not have the sentence.
            IllegalWhileAckAsserted = !later;

            // 53C90 data sheet page 44: an illegal command interrupt is given "when a select or
            // reselect command is issued with DMA enabled after an enable selection/reselection
            // command with DMA enabled has been issued". The two later manuals do not have the
            // sentence.
            IllegalSelectWithDmaAfterEnableWithDma = !later;

            // 53C90A manual page 14: "Command Code 7 in the Command Register will not generate
            // an illegal command." The manual does not say what the code does; here it does
            // nothing. The other two documents do not have the sentence.
            CommandSevenIsNotIllegal = model == Ncr53C90Model.Ncr53C90A;

            // 53C90A manual page 8: after a selection or reselection by another device "any
            // further writes by the host processor will be ignored until the interrupt register
            // is read". 53C90 data sheet page 38: only "the command register is held reset" while
            // the sequence runs.
            BusInitiatedLocksWritesUntilRead = later;

            // 53C94 data sheet page 14: the FIFO bottom and flags are zeroed "at the beginning of
            // bus initiated selection or reselection". 53C90 data sheet page 37 resets the FIFO
            // on a hard reset only; its pages 38 list the bytes the FIFO holds after a selection,
            // which needs an empty FIFO, so the FIFO is emptied on the first 53C90 as well.
            // For the first 53C90 this is not stated in a document.

            PartNumber = c94 ? "53C94" : later ? "53C90A" : "53C90";
        }

        /// <summary>
        /// The model these traits belong to.
        /// </summary>
        public Ncr53C90Model Model { get; }

        /// <summary>
        /// The part number printed on the chip.
        /// </summary>
        public string PartNumber { get; }

        /// <summary>
        /// Command 46, select with ATN3, exists.
        /// </summary>
        public bool HasSelectWithAtn3 { get; }

        /// <summary>
        /// Command 04, target abort DMA, exists.
        /// </summary>
        public bool HasTargetAbortDma { get; }

        /// <summary>
        /// Command 1B, reset ATN, exists.
        /// </summary>
        public bool HasResetAtn { get; }

        /// <summary>
        /// Bit 7 of the status register shows the interrupt output.
        /// </summary>
        public bool HasInterruptStatusBit { get; }

        /// <summary>
        /// The bits of configuration register 2 that can be written and read back. Zero when
        /// the register does not exist.
        /// </summary>
        public byte Configuration2Mask { get; }

        /// <summary>
        /// The bits of configuration register 3 that can be written and read back. Zero when
        /// the register does not exist.
        /// </summary>
        public byte Configuration3Mask { get; }

        /// <summary>
        /// Write address 0F, the FIFO bottom register, exists.
        /// </summary>
        public bool HasFifoBottomRegister { get; }

        /// <summary>
        /// Bits 7 to 5 of the FIFO flags register repeat the sequence step.
        /// </summary>
        public bool FifoFlagsShowSequenceStep { get; }

        /// <summary>
        /// The SCSI reset bit of the interrupt register is set also when the reset interrupt is
        /// switched off in configuration register 1.
        /// </summary>
        public bool ResetBitSetWhenReportingDisabled { get; }

        /// <summary>
        /// A SCSI bus reset clears the "transfer count zero" bit of the status register.
        /// </summary>
        public bool BusResetClearsTerminalCount { get; }

        /// <summary>
        /// A hardware reset and the reset chip command clear the own bus ID.
        /// </summary>
        public bool ChipResetClearsOwnId { get; }

        /// <summary>
        /// An initiator transfer command given while the chip still holds ACK is illegal.
        /// </summary>
        public bool IllegalWhileAckAsserted { get; }

        /// <summary>
        /// Command code 07 makes no illegal command interrupt.
        /// </summary>
        /// <summary>
        /// True when a select or reselect command with the DMA bit is illegal after enable
        /// selection/reselection was given with the DMA bit.
        /// </summary>
        public bool IllegalSelectWithDmaAfterEnableWithDma { get; }

        public bool CommandSevenIsNotIllegal { get; }

        /// <summary>
        /// After another device selected or reselected the chip, writes to the FIFO and the
        /// command register are ignored until the interrupt register is read.
        /// </summary>
        public bool BusInitiatedLocksWritesUntilRead { get; }

        /// <summary>
        /// Gives the traits of a model.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <returns>
        /// The traits of that model.
        /// </returns>
        public static Ncr53C90ModelTraits For(Ncr53C90Model model)
        {
            switch (model)
            {
                case Ncr53C90Model.Ncr53C90A:
                    return Ncr53C90A;
                case Ncr53C90Model.Ncr53C94:
                    return Ncr53C94;
                default:
                    return Ncr53C90;
            }
        }
    }
}
