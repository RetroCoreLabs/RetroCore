//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Bus
{
    /// <summary>
    /// What Paula asks of Agnus: memory words for the disk and for the four sound channels. Agnus has the
    /// addresses and the memory slots, Paula has the data.
    /// </summary>
    public interface IPaulaDma
    {
        /// <summary>
        /// Asks how many words the disk wants moved in the three disk slots of this line. Asked once in
        /// each line, after the line strobe.
        /// </summary>
        /// <param name="toMemory">
        /// True when the words go from the disk to memory.
        /// </param>
        /// <returns>
        /// 0 to 3.
        /// </returns>
        int DiskWordsWanted(out bool toMemory);

        /// <summary>
        /// Takes the next word read from the disk.
        /// </summary>
        /// <returns>
        /// The word.
        /// </returns>
        ushort DiskWordToMemory();

        /// <summary>
        /// Gives Paula the next word to write to the disk.
        /// </summary>
        /// <param name="value">
        /// The word.
        /// </param>
        void DiskWordFromMemory(ushort value);

        /// <summary>
        /// Asks whether a sound channel wants a word. Agnus gives the word by writing the channel's data
        /// register.
        /// </summary>
        /// <param name="channel">
        /// 0 to 3.
        /// </param>
        /// <param name="restart">
        /// True when the channel starts at the beginning of its sound again.
        /// </param>
        /// <returns>
        /// True when a word must be fetched.
        /// </returns>
        bool SoundWantsWord(int channel, out bool restart);
    }
}
