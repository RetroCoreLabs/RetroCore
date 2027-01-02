//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   page 8 (DBP: "Data parity is odd"), page 10 (check at a read of Current SCSI Data),
//   page 11 (check when Input Data is loaded), page 12 (parity is generated with ASSERT DATA BUS),
//   page 15 (check during selection, DBP in bit 0 of Current SCSI Bus Status), page 21
//

using System.Numerics;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The parity line DBP of a SCSI bus, as one device on the bus sees and drives it.
    /// </summary>
    /// <remarks>
    /// The SCSI bus package has no parity line. A bus that gets one gives the chip an object of
    /// this kind through <c>NCR5380SCSI.ParityLine</c>; until then the chip has no line, reads
    /// DBP as false and checks nothing.
    /// </remarks>
    public interface INcr5380ParityLine
    {
        /// <summary>
        /// Gets the level of DBP on the bus: true when any device drives it true.
        /// </summary>
        bool Asserted { get; }

        /// <summary>
        /// Sets what this chip puts on DBP.
        /// </summary>
        /// <param name="asserted">
        /// True: the chip drives DBP true. False: the chip lets DBP go.
        /// </param>
        void Drive(bool asserted);
    }

    /// <summary>
    /// Parity generator and checker of the chip. SCSI parity is odd: the eight data lines and
    /// DBP together carry an odd number of ones (design manual, page 8).
    /// </summary>
    internal static class Ncr5380Parity
    {
        /// <summary>
        /// Works out DBP for a byte the chip sends.
        /// </summary>
        /// <param name="data">
        /// The byte on the data lines.
        /// </param>
        /// <returns>
        /// True when DBP must be true to make the number of ones odd.
        /// </returns>
        public static bool Generate(byte data)
        {
            return (BitOperations.PopCount(data) & 1) == 0;
        }

        /// <summary>
        /// Checks a byte the chip takes in.
        /// </summary>
        /// <param name="data">
        /// The byte on the data lines.
        /// </param>
        /// <param name="parityLine">
        /// The level of DBP.
        /// </param>
        /// <returns>
        /// True when the number of ones is even: a parity error.
        /// </returns>
        public static bool IsError(byte data, bool parityLine)
        {
            return Generate(data) != parityLine;
        }
    }
}
