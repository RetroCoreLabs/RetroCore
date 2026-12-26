//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SPI
{
    /// <summary>
    /// A slave device on an <see cref="SpiBus"/>.
    /// </summary>
    /// <remarks>
    /// SPI is a byte-wide shift: while the master clocks eight bits out on MOSI, the selected slave clocks eight bits
    /// back on MISO. The bus calls <see cref="Exchange"/> once per byte, and only while the device's select line is
    /// active. A device that is not selected does not drive MISO.
    /// </remarks>
    public interface ISpiDevice
    {
        /// <summary>
        /// Called when the device's slave-select line changes.
        /// </summary>
        /// <param name="selected">
        /// True when the select line went active (low), false when it went inactive (high).
        /// </param>
        void SetSelected(bool selected);

        /// <summary>
        /// Shifts one byte while the device is selected.
        /// </summary>
        /// <param name="mosi">
        /// The byte the master sends.
        /// </param>
        /// <param name="mode">
        /// The clock mode the master shifts with.
        /// </param>
        /// <returns>
        /// The byte the device drives on MISO during the same eight clocks.
        /// </returns>
        byte Exchange(byte mosi, SpiMode mode);
    }
}
