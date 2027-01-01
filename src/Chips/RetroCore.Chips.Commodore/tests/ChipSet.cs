//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Chips.Commodore.Paula;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Which generation of the chips.
    /// </summary>
    public enum ChipGeneration
    {
        /// <summary>
        /// Agnus 8371 and Denise 8362, 512 KB of memory.
        /// </summary>
        Original,

        /// <summary>
        /// Agnus 8372B and Denise 8373, 2 MB.
        /// </summary>
        Enhanced,

        /// <summary>
        /// Alice and Lisa, 2 MB.
        /// </summary>
        Advanced
    }

    /// <summary>
    /// The three chips on one register bus, stepped one colour clock at a time.
    /// </summary>
    internal sealed class ChipSet
    {
        public const uint Window = 0xDFF000;

        public readonly byte[] Ram;
        public readonly AgnusBase Agnus;
        public readonly DeniseBase Denise;
        public readonly Paula8364 Paula;
        public readonly AmigaRegisterBus Bus;

        public ChipSet(ChipGeneration generation = ChipGeneration.Original)
        {
            AmigaRegisterBus? bus = null;
            Lisa? lisa = null;
            RegisterWriter write = (offset, value) => bus!.WriteFromChip(offset, value);
            Ram = new byte[generation == ChipGeneration.Original ? 0x80000 : 0x200000];
            switch (generation)
            {
                case ChipGeneration.Original:
                    Agnus = new Agnus8371(Ram, write);
                    Denise = new Denise8362(Agnus.Beam);
                    break;
                case ChipGeneration.Enhanced:
                    Agnus = new Agnus8372B(Ram, write);
                    Denise = new Denise8373(Agnus.Beam);
                    break;
                default:
                    Agnus = new Alice8374(Ram, write, (offset, data) => lisa!.WriteWide(offset, data));
                    Denise = lisa = new Lisa(Agnus.Beam);
                    break;
            }
            Paula = new Paula8364();
            bus = new AmigaRegisterBus(new IAmigaRegisterTarget[] { Agnus, Denise, Paula }, (Window, Window + 0xFFF));
            Bus = bus;
            Agnus.ConnectPaula(Paula);
            Agnus.OnBlitterFinished += Paula.BlitterFinished;
        }

        public void Set(int offset, int value) => Bus.Write16(Window + (uint)offset, (ushort)value, true);

        public int Get(int offset) => Bus.Read16(Window + (uint)offset, true);

        public void SetPointer(int offset, uint address)
        {
            Set(offset, (int)(address >> 16));
            Set(offset + 2, (int)(address & 0xFFFF));
        }

        public void Poke(uint address, params int[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                Ram[address + (i * 2)] = (byte)(words[i] >> 8);
                Ram[address + (i * 2) + 1] = (byte)words[i];
            }
        }

        public int Peek(uint address) => (Ram[address] << 8) | Ram[address + 1];

        public void Clock(int clocks = 1)
        {
            for (int i = 0; i < clocks; i++)
            {
                Agnus.Tick();
                Denise.Tick();
                Paula.Tick();
            }
        }

        public void RunTo(int line, int horizontal)
        {
            for (int i = 0; i < 4 * 313 * 227; i++)
            {
                Clock();
                if (Agnus.Beam.Line == line && Agnus.Beam.Horizontal == horizontal) return;
            }
            throw new InvalidOperationException($"The beam never came to line {line}, count {horizontal}.");
        }

        /// <summary>
        /// Runs until a whole picture has been made from start to end with the registers as they are.
        /// </summary>
        public uint[] WholePicture()
        {
            RunTo(0, 0x10);
            _ = Denise.HasNewFrame;
            while (!Denise.HasNewFrame) Clock();
            return Denise.GetDisplayBuffer()!;
        }

        /// <summary>
        /// The colour of a low resolution dot, counted as the window registers count.
        /// </summary>
        public static uint Dot(uint[] picture, int line, int dot, int half = 0)
        {
            // The first dot of the buffer is dot $36 * 2 - 8 = 100 of the line.
            int row = (line - DeniseBase.FirstPictureLine) * 2;
            return picture[(row * DeniseBase.PictureWidth) + ((dot - 100) * 2) + half];
        }
    }
}
