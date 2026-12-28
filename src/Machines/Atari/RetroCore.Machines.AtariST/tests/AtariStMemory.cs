//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Shifter;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Reads and writes the memory of an Atari ST from a test, without moving its time.
    /// </summary>
    internal static class AtariStMemory
    {
        /// <summary>
        /// A reader of the machine's memory for a second video chip.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <returns>The reader.</returns>
        public static AtariSTShifterRamRead VideoReader(AtariSTMachine machine)
        {
            return address => (ushort)((machine.Cpu68000.ReadByteForDebugger(address) << 8) | machine.Cpu68000.ReadByteForDebugger(address + 1));
        }

        /// <summary>
        /// Writes words, high byte first.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="address">
        /// Address of the first word.
        /// </param>
        /// <param name="words">
        /// The words.
        /// </param>
        public static void Write(AtariSTMachine machine, uint address, params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                uint at = address + (uint)(2 * i);
                machine.Cpu68000.WriteByteForDebugger(at, (byte)(words[i] >> 8));
                machine.Cpu68000.WriteByteForDebugger(at + 1, (byte)words[i]);
            }
        }
    }
}
