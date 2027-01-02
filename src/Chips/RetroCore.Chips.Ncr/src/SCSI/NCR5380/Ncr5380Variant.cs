//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   page 14 (Target Command bit 7), page 20 (end of DMA), appendix A5 page 54 (NCR 53C80)
//   AMD MOS Microprocessors and Peripherals Data Book 1987, page 2-3 (Am5380, one page)
//   AMD Data Communication Products 1992, Am53C80A, pages 1-52 to 1-84
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The parts that share the register set of the NCR 5380.
    /// </summary>
    public enum Ncr5380Variant
    {
        /// <summary>
        /// NCR 5380, the NMOS part in 40 pins. The design manual describes this one.
        /// </summary>
        Ncr5380 = 0,

        /// <summary>
        /// NCR 53C80, the CMOS part (design manual, appendix A5, page 54).
        /// </summary>
        Ncr53C80,

        /// <summary>
        /// AMD Am5380, the NMOS part of AMD. The one page of the 1987 data book names no
        /// difference from the NCR 5380, so it behaves as the NCR 5380 here.
        /// </summary>
        Am5380,

        /// <summary>
        /// AMD Am53C80A, the CMOS part of AMD (1992 data book, pages 1-52 to 1-84).
        /// </summary>
        Am53C80A,
    }

    /// <summary>
    /// Everything in which the parts differ, in one place. The chip asks these questions and
    /// never looks at the variant itself.
    /// </summary>
    /// <remarks>
    /// Differences that are not modelled because no program can see them through the registers:
    /// the package and pin numbers, the pull-up on the RST input of the NCR 53C80 (design manual,
    /// page 54: it stops false reset interrupts on a bus without terminators) and the shorter
    /// handshake times of the CMOS parts.
    /// </remarks>
    internal readonly struct Ncr5380VariantTraits
    {
        /// <summary>
        /// Bit 7 of the Target Command register reads 1 when the last byte of a DMA send has gone out on
        /// the SCSI bus.
        /// </summary>
        /// <remarks>
        /// NCR 53C80: design manual pages 14 and 54. Am53C80A: 1992 data book, page 1-62. The NCR 5380 has
        /// no such bit.
        /// </remarks>
        public readonly bool HasLastByteSent;

        /// <summary>
        /// After EOP in an initiator receive the part still answers a further REQ of the same phase with
        /// ACK, without a DMA request.
        /// </summary>
        /// <remarks>
        /// True for the NCR 5380 (design manual, pages 20 and 54). False for the NCR 53C80: it holds ACK
        /// back until Start DMA Initiator Receive is written again (page 54). The Am53C80A sheet has the
        /// sentence of the NCR 5380 (page 1-64) and none about holding ACK back, so it is true there.
        /// </remarks>
        public readonly bool AcknowledgesAfterEndOfDma;

        private Ncr5380VariantTraits(bool hasLastByteSent, bool acknowledgesAfterEndOfDma)
        {
            HasLastByteSent = hasLastByteSent;
            AcknowledgesAfterEndOfDma = acknowledgesAfterEndOfDma;
        }

        /// <summary>
        /// Gives the differences of one part.
        /// </summary>
        /// <param name="variant">
        /// The part.
        /// </param>
        /// <returns>
        /// The answers for that part.
        /// </returns>
        public static Ncr5380VariantTraits Of(Ncr5380Variant variant)
        {
            switch (variant)
            {
                case Ncr5380Variant.Ncr53C80:
                    return new Ncr5380VariantTraits(hasLastByteSent: true, acknowledgesAfterEndOfDma: false);
                case Ncr5380Variant.Am53C80A:
                    return new Ncr5380VariantTraits(hasLastByteSent: true, acknowledgesAfterEndOfDma: true);
                default:
                    return new Ncr5380VariantTraits(hasLastByteSent: false, acknowledgesAfterEndOfDma: true);
            }
        }
    }
}
