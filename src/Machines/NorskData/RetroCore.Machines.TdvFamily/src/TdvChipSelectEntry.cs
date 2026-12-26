//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// What kind of chip a terminal model fits behind one mapper PROM select.
    /// </summary>
    public enum TdvChipSelectKind
    {
        /// <summary>
        /// Nothing fitted: reads give 0x00, writes go nowhere.
        /// </summary>
        Empty = 0,

        /// <summary>
        /// A ROM or EPROM: reads give its bytes, writes go nowhere.
        /// </summary>
        Rom = 1,

        /// <summary>
        /// Static RAM: reads and writes both reach it.
        /// </summary>
        Ram = 2,
    }

    /// <summary>
    /// One entry of a terminal model's chip-select table: the chip behind one select of the mapper
    /// PROM U27, as the board wires it.
    /// </summary>
    /// <remarks>
    /// The select only says which chip is enabled; the low address lines the chip sees are its own
    /// size, given as <see cref="AddressMask"/>. Select 6 is the screen RAM / set-up memory window on
    /// every model and is handled by <see cref="TdvMemoryMap"/> itself, so its entry is not used.
    /// </remarks>
    public readonly struct TdvChipSelectEntry
    {
        /// <summary>
        /// What is fitted.
        /// </summary>
        public readonly TdvChipSelectKind Kind;

        /// <summary>
        /// The chip's bytes; an empty array for <see cref="TdvChipSelectKind.Empty"/>.
        /// </summary>
        public readonly byte[] Data;

        /// <summary>
        /// The address lines the chip sees: its size less one.
        /// </summary>
        public readonly uint AddressMask;

        /// <summary>
        /// True for RAM that comes up cleared at power-on.
        /// </summary>
        public readonly bool ClearOnReset;

        /// <summary>
        /// Creates an entry.
        /// </summary>
        /// <param name="kind">
        /// What is fitted.
        /// </param>
        /// <param name="data">
        /// The chip's bytes.
        /// </param>
        /// <param name="addressMask">
        /// The chip's size less one.
        /// </param>
        /// <param name="clearOnReset">
        /// True for RAM cleared at power-on.
        /// </param>
        public TdvChipSelectEntry(TdvChipSelectKind kind, byte[] data, uint addressMask, bool clearOnReset)
        {
            Kind = kind;
            Data = data ?? throw new ArgumentNullException(nameof(data));
            if (kind != TdvChipSelectKind.Empty && data.Length != addressMask + 1)
            {
                throw new ArgumentException("The chip is " + data.Length + " bytes but its address mask covers " + (addressMask + 1) + ".", nameof(data));
            }
            AddressMask = addressMask;
            ClearOnReset = clearOnReset;
        }

        /// <summary>
        /// Nothing fitted.
        /// </summary>
        public static TdvChipSelectEntry Empty => new TdvChipSelectEntry(TdvChipSelectKind.Empty, Array.Empty<byte>(), 0, false);

        /// <summary>
        /// A ROM of the given size.
        /// </summary>
        /// <param name="image">
        /// The ROM's bytes.
        /// </param>
        /// <param name="addressMask">
        /// The ROM's size less one.
        /// </param>
        /// <returns>
        /// The entry.
        /// </returns>
        public static TdvChipSelectEntry Rom(byte[] image, uint addressMask) => new TdvChipSelectEntry(TdvChipSelectKind.Rom, image, addressMask, false);

        /// <summary>
        /// A RAM over the given array.
        /// </summary>
        /// <param name="storage">
        /// The RAM's bytes.
        /// </param>
        /// <param name="addressMask">
        /// The RAM's size less one.
        /// </param>
        /// <param name="clearOnReset">
        /// True when it comes up cleared at power-on.
        /// </param>
        /// <returns>
        /// The entry.
        /// </returns>
        public static TdvChipSelectEntry Ram(byte[] storage, uint addressMask, bool clearOnReset) => new TdvChipSelectEntry(TdvChipSelectKind.Ram, storage, addressMask, clearOnReset);
    }
}
