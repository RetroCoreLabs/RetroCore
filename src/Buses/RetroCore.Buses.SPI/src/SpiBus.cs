//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.SPI
{
    /// <summary>
    /// One SPI bus: up to eight slave-select lines and a shared MISO line.
    /// </summary>
    /// <remarks>
    /// The master sets the levels of the select lines with <see cref="SetSelectLines"/> (bit n is the level of /SELn;
    /// the lines are active low, so a 0 bit selects the device on that line) and shifts each byte with
    /// <see cref="Exchange"/>.
    ///
    /// MISO with no selected device reads as $FF. The SD card specification asks the host to fit pull-up resistors on
    /// the card's data lines (SD Physical Layer Simplified Specification, "Bus Topology" / pull-up resistor RDAT), and
    /// in SPI mode the card's DAT0 pin is its data-out pin, so an undriven line shifts in as ones.
    ///
    /// More than one selected device at the same time is bus contention. What a real board then reads is not defined
    /// by any source found; this model ANDs the bytes (a device driving 0 wins over one driving 1). That rule is an
    /// assumption, kept only so a program that selects two devices does not crash the emulator; the
    /// <see cref="ContentionCount"/> counter shows when it happened.
    /// </remarks>
    public sealed class SpiBus
    {
        /// <summary>
        /// Number of slave-select lines on the bus.
        /// </summary>
        public const int LineCount = 8;

        private readonly ISpiDevice?[] _devices = new ISpiDevice?[LineCount];

        // Current select-line levels, bit n = /SELn. All high (nothing selected) at power-on.
        private byte _lineLevels = 0xFF;

        /// <summary>
        /// The current level of every select line; bit n is /SELn, 1 = inactive.
        /// </summary>
        public byte SelectLineLevels => _lineLevels;

        /// <summary>
        /// How many bytes were shifted while more than one device was selected.
        /// </summary>
        public long ContentionCount { get; private set; }

        /// <summary>
        /// Connects a device to a select line.
        /// </summary>
        /// <param name="device">
        /// The slave device.
        /// </param>
        /// <param name="line">
        /// The select line, 0 to 7.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="line"/> is not 0 to 7.
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="device"/> is null.
        /// </exception>
        public void Attach(ISpiDevice device, int line)
        {
            if (device == null)
            {
                throw new ArgumentNullException(nameof(device));
            }

            if (line < 0 || line >= LineCount)
            {
                throw new ArgumentOutOfRangeException(nameof(line), "SPI select line must be 0 to 7.");
            }

            _devices[line] = device;
            // Tell the new device the level its line has right now.
            device.SetSelected((_lineLevels & (1 << line)) == 0);
        }

        /// <summary>
        /// Returns the device on a select line, or null when the line has none.
        /// </summary>
        /// <param name="line">
        /// The select line, 0 to 7.
        /// </param>
        /// <returns>
        /// The device, or null.
        /// </returns>
        public ISpiDevice? GetDevice(int line)
        {
            if (line < 0 || line >= LineCount)
            {
                return null;
            }

            return _devices[line];
        }

        /// <summary>
        /// Sets the level of every select line and tells each device whose line changed.
        /// </summary>
        /// <param name="levels">
        /// Bit n is the new level of /SELn; 0 selects the device on that line.
        /// </param>
        public void SetSelectLines(byte levels)
        {
            byte changed = (byte)(levels ^ _lineLevels);
            _lineLevels = levels;
            if (changed == 0)
            {
                return;
            }

            for (int line = 0; line < LineCount; line++)
            {
                int bit = 1 << line;
                if ((changed & bit) == 0)
                {
                    continue;
                }

                ISpiDevice? device = _devices[line];
                if (device != null)
                {
                    device.SetSelected((levels & bit) == 0);
                }
            }
        }

        /// <summary>
        /// Shifts one byte between the master and the selected device.
        /// </summary>
        /// <param name="mosi">
        /// The byte the master sends.
        /// </param>
        /// <param name="mode">
        /// The clock mode.
        /// </param>
        /// <returns>
        /// The byte on MISO: the selected device's byte, or $FF when no device is selected.
        /// </returns>
        public byte Exchange(byte mosi, SpiMode mode)
        {
            int miso = 0xFF;
            int driving = 0;
            for (int line = 0; line < LineCount; line++)
            {
                if ((_lineLevels & (1 << line)) != 0)
                {
                    continue;
                }

                ISpiDevice? device = _devices[line];
                if (device == null)
                {
                    continue;
                }

                miso &= device.Exchange(mosi, mode);
                driving++;
            }

            if (driving > 1)
            {
                ContentionCount++;
            }

            return (byte)miso;
        }

        /// <summary>
        /// Puts every select line back to inactive (high), as the master's reset does.
        /// </summary>
        public void Reset()
        {
            SetSelectLines(0xFF);
        }
    }
}
