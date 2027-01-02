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
    /// <para><b>The gate array of the +2A and the +3</b></para>
    /// Its waits are 1, 0, 7, 6, 5, 4, 3, 2, from T-state 14365 of the frame: "14365 1, 14366 No delay, 14367 7, 14368 6,
    /// 14369 5, 14370 4, 14371 3, 14372 2, 14373 1, 14374 No delay, 14375 7, 14376 6 and so on, until cycle 14494 ... and
    /// no more delays are inserted until 14593 (=14365+228) when the cycle repeats". The banks 4, 5, 6 and 7 are the
    /// held ones, wherever they are in the address space. Only the start of a memory cycle is held ("on the +2A/+3,
    /// these entries are combined into just one. This means that, for example, JR becomes pc:4,pc+1:8"), and port $FE
    /// is not held; the page says it is not known whether the ports $7FFD and $1FFD are, so <see cref="PortDelay"/>
    /// gives no wait for any port.
    /// Source: comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3",
    /// https://worldofspectrum.org/faq/reference/128kreference.htm.
    /// </remarks>
    public sealed class UlaContention
    {
        /// <summary>
        /// First T-state of the frame in which the gate array of the +2A and the +3 holds the processor.
        /// </summary>
        private const int GateArrayStart = 14365;

        /// <summary>
        /// T-states of a line in which the gate array holds the processor: 14365 to 14494.
        /// </summary>
        private const int GateArrayHeldTStates = 130;

        /// <summary>
        /// T-states between the start of the pattern and the first fetch of a line.
        /// </summary>
        private const int StartBeforeFetch = 3;

        private readonly UlaTiming _timing;
        private readonly bool _pagedMemory;
        private readonly bool _gateArray;
        private readonly int _heldTStates;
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
            _pagedMemory = variant != UlaVariant.Ula48K;
            _gateArray = variant == UlaVariant.GateArray40077;
            _heldTStates = _gateArray ? GateArrayHeldTStates : UlaTiming.PictureTStates;
            _start = _gateArray ? GateArrayStart : _timing.FirstFetch - StartBeforeFetch;
        }

        /// <summary>
        /// First T-state of the frame in which an access waits.
        /// </summary>
        public int Start => _start;

        private static ReadOnlySpan<byte> Pattern => [6, 5, 4, 3, 2, 1, 0, 0];

        private static ReadOnlySpan<byte> GateArrayPattern => [1, 0, 7, 6, 5, 4, 3, 2];

        /// <summary>
        /// Gets a value indicating whether the chip holds the processor only at the start of a memory cycle, and never
        /// in a T-state in which the processor works inside or in a port cycle: the gate array of the +2A and the +3.
        /// The two ULAs look at the address alone, in every T-state.
        /// </summary>
        public bool HoldsMemoryCyclesOnly => _gateArray;

        /// <summary>
        /// Says whether the processor shares a RAM bank of a machine with paging with the chip.
        /// </summary>
        /// <param name="bank">
        /// The bank, 0 to 7.
        /// </param>
        /// <returns>
        /// True for the banks 1, 3, 5 and 7 with the ULA of the 128K, and for the banks 4, 5, 6 and 7 with the gate
        /// array of the +2A and the +3. With the ULA of the 48K only bank 5 counts, the number its 16 KB at $4000 have
        /// on the bigger machines.
        /// </returns>
        public bool IsContendedBank(int bank)
        {
            if (_gateArray) return bank >= 4;
            return _pagedMemory ? (bank & 1) != 0 : bank == 5;
        }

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
        /// True for $4000 to $7FFF, and on a machine with paging also for $C000 to $FFFF while a bank is there for which
        /// <see cref="IsContendedBank"/> says true.
        /// </returns>
        /// <remarks>
        /// This is the memory map with a ROM at $0000 and bank 5 at $4000. For the maps of RAM only of the +2A and the
        /// +3 the machine asks <see cref="IsContendedBank"/> for each of the four banks.
        /// </remarks>
        public bool IsContended(uint address, int bankAtC000)
        {
            uint quarter = (address >> 14) & 3;
            if (quarter == 1) return true;
            return quarter == 3 && _pagedMemory && IsContendedBank(bankAtC000);
        }

        /// <summary>
        /// Gives the wait of a memory cycle in contended memory.
        /// </summary>
        /// <param name="frameTState">
        /// T-state of the frame in which the cycle wants to start; 0 is the first one with INT low.
        /// </param>
        /// <returns>
        /// T-states to wait, 0 to 6; 0 to 7 with the gate array of the +2A and the +3.
        /// </returns>
        public int MemoryDelay(int frameTState)
        {
            int sinceStart = frameTState - _start;
            if (sinceStart < 0) return 0;
            int line = sinceStart / _timing.TStatesPerLine;
            if (line >= UlaConstants.ScreenHeight) return 0;
            int inLine = sinceStart - (line * _timing.TStatesPerLine);
            if (inLine >= _heldTStates) return 0;
            return _gateArray ? GateArrayPattern[inLine & 7] : Pattern[inLine & 7];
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
        /// T-states to wait in addition to the 4 of the cycle; always 0 with the gate array of the +2A and the +3.
        /// </returns>
        /// <remarks>
        /// The four T-states of the cycle, C for "waits, then runs", N for "runs at once":
        /// even port N:1, C:3; odd port N:4; even port with a contended high byte C:1, C:3; odd port with a contended high
        /// byte C:1, C:1, C:1, C:1.
        /// Source: Sinclair Wiki, "Contended I/O", https://sinclair.wiki.zxnet.co.uk/wiki/Contended_I/O.
        /// </remarks>
        public int PortDelay(int frameTState, uint port, bool highByteContended)
        {
            if (_gateArray) return 0;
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
