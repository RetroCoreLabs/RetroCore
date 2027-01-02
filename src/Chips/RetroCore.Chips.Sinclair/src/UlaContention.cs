//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// How long the ULA makes the processor wait when both want the picture memory.
    /// </summary>
    /// <remarks>
    /// <para><b>How it is used</b></para>
    /// This class only calculates. The machine asks it at the start of each memory cycle of the processor, in each
    /// T-state of a port cycle and in each T-state in which the processor only works inside, and makes the processor
    /// wait that long.
    /// <para><b>The pattern</b></para>
    /// In each group of 8 T-states the ULA fetches four bytes. A memory cycle that starts in the first six T-states of the
    /// pattern waits 6, 5, 4, 3, 2 or 1 T-states, in the last two it does not wait. The pattern starts 3 T-states before
    /// the first fetch of a picture line (14335 on the 48K, 14361 on the 128K) and lasts 128 T-states. Only the first
    /// T-state of a memory cycle counts.
    /// Source: Sinclair Wiki, "Contended memory", https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory.
    /// </remarks>
    public sealed class UlaContention
    {
        /// <summary>
        /// T-states between the start of the pattern and the first fetch of a line.
        /// </summary>
        private const int StartBeforeFetch = 3;

        private readonly UlaTiming _timing;
        private readonly bool _pagedMemory;
        private readonly int _start;

        /// <summary>
        /// Makes the calculation for one ULA.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        public UlaContention(UlaVariant variant)
        {
            _timing = UlaTiming.For(variant);
            _pagedMemory = variant == UlaVariant.Ula128K;
            _start = _timing.FirstFetch - StartBeforeFetch;
        }

        /// <summary>
        /// First T-state of the frame in which an access waits.
        /// </summary>
        public int Start => _start;

        private static ReadOnlySpan<byte> Pattern => [6, 5, 4, 3, 2, 1, 0, 0];

        /// <summary>
        /// Says whether an address is in memory that the processor shares with the ULA.
        /// </summary>
        /// <param name="address">
        /// Address on the bus, $0000 to $FFFF.
        /// </param>
        /// <param name="bankAtC000">
        /// The RAM bank that a 128K has at $C000; the 48K does not use it.
        /// </param>
        /// <returns>
        /// True for $4000 to $7FFF, and on the 128K also for $C000 to $FFFF while bank 1, 3, 5 or 7 is there.
        /// </returns>
        public bool IsContended(uint address, int bankAtC000)
        {
            uint quarter = (address >> 14) & 3;
            if (quarter == 1) return true;
            return quarter == 3 && _pagedMemory && (bankAtC000 & 1) != 0;
        }

        /// <summary>
        /// Gives the wait of a memory cycle in contended memory.
        /// </summary>
        /// <param name="frameTState">
        /// T-state of the frame in which the cycle wants to start; 0 is the first one with INT low.
        /// </param>
        /// <returns>
        /// T-states to wait, 0 to 6.
        /// </returns>
        public int MemoryDelay(int frameTState)
        {
            int sinceStart = frameTState - _start;
            if (sinceStart < 0) return 0;
            int line = sinceStart / _timing.TStatesPerLine;
            if (line >= UlaConstants.ScreenHeight) return 0;
            int inLine = sinceStart - (line * _timing.TStatesPerLine);
            return inLine < UlaTiming.PictureTStates ? Pattern[inLine & 7] : 0;
        }

        /// <summary>
        /// Gives the wait of a port cycle, all its parts together.
        /// </summary>
        /// <param name="frameTState">
        /// T-state of the frame in which the cycle wants to start.
        /// </param>
        /// <param name="port">
        /// Port address; an even one is a port of the ULA.
        /// </param>
        /// <param name="highByteContended">
        /// True when the port address, taken as a memory address, is in contended memory (see <see cref="IsContended"/>).
        /// </param>
        /// <returns>
        /// T-states to wait in addition to the 4 of the cycle.
        /// </returns>
        /// <remarks>
        /// The four T-states of the cycle, C for "waits, then runs", N for "runs at once":
        /// even port N:1, C:3; odd port N:4; even port with a contended high byte C:1, C:3; odd port with a contended high
        /// byte C:1, C:1, C:1, C:1.
        /// Source: Sinclair Wiki, "Contended I/O", https://sinclair.wiki.zxnet.co.uk/wiki/Contended_I/O.
        /// </remarks>
        public int PortDelay(int frameTState, uint port, bool highByteContended)
        {
            bool ulaPort = (port & 1) == 0;
            int delay = highByteContended ? MemoryDelay(frameTState) : 0;
            if (ulaPort)
            {
                return delay + MemoryDelay(frameTState + delay + 1);
            }
            if (!highByteContended) return 0;
            for (int t = 1; t < 4; t++)
            {
                delay += MemoryDelay(frameTState + delay + t);
            }
            return delay;
        }
    }
}
