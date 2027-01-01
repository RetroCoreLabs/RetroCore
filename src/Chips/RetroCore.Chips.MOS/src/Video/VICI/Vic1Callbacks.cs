//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// VIC-I video-memory fetch callback (screen codes + character data).
    /// </summary>
    /// <param name="address">
    /// 14-bit VIC address within the selected bank.
    /// </param>
    /// <returns>
    /// The fetched byte.
    /// </returns>
    public delegate byte Vic1MemoryFetch(ushort address);

    /// <summary>
    /// VIC-I colour-RAM fetch callback (the 4-bit colour nibble per cell).
    /// </summary>
    /// <param name="cellIndex">
    /// Linear character-cell index.
    /// </param>
    /// <returns>
    /// The colour nibble (bits 0-2 foreground, bit 3 multicolour flag).
    /// </returns>
    public delegate byte Vic1ColorFetch(int cellIndex);

    /// <summary>
    /// VIC-I analog input (paddle / light pen). Host returns the current value.
    /// </summary>
    /// <returns>
    /// The 8-bit analog value.
    /// </returns>
    public delegate byte Vic1AnalogInput();
}
