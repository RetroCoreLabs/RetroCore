//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The memory side of the sprites: DMA, the counters MC and MCBASE, and the "advance line" flip-flop of the Y expansion
    /// ([B] 3.8.1 rules 1 to 5 and 7).
    /// </summary>
    internal sealed class Vic2SpriteCounters
    {
        private readonly byte[] _y = new byte[Count];
        private readonly byte[] _mc = new byte[Count];
        private readonly byte[] _mcBase = new byte[Count];
        private readonly byte[] _pointer = new byte[Count];
        private int _enabled;
        private int _expandY;
        private int _disturbed;

        /// <summary>
        /// Number of sprites.
        /// </summary>
        internal const int Count = 8;

        private const int CounterMask = 63;
        private const int End = 63;

        // MCBASE at power-on is usually 63 on the 6569 and 0 on the 8565 ([T] spritemcbase).
        private const byte AtPowerOn = 63;

        /// <summary>
        /// The sprites whose DMA is on, one bit each.
        /// </summary>
        internal int Dma { get; private set; }

        /// <summary>
        /// The "advance line" flip-flops, one bit each.
        /// </summary>
        internal int AdvanceLine { get; private set; }

        /// <summary>
        /// Switches all DMA off.
        /// </summary>
        internal void Reset()
        {
            Dma = 0;
            _disturbed = 0;
            AdvanceLine = 0xFF;
            for (int i = 0; i < Count; i++)
            {
                _mc[i] = 0;
                _mcBase[i] = AtPowerOn;
                _pointer[i] = 0;
            }
        }

        /// <summary>
        /// MC of a sprite, for the debugger.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// 0 to 63.
        /// </returns>
        internal int Mc(int sprite) => _mc[sprite];

        /// <summary>
        /// MCBASE of a sprite, for the debugger.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// 0 to 63.
        /// </returns>
        internal int McBase(int sprite) => _mcBase[sprite];

        /// <summary>
        /// The program writes $D015.
        /// </summary>
        /// <param name="sprites">
        /// The sprites switched on.
        /// </param>
        internal void SetEnabled(int sprites)
        {
            _enabled = sprites;
        }

        /// <summary>
        /// The program writes the Y of a sprite.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <param name="y">
        /// Y.
        /// </param>
        internal void SetY(int sprite, byte y)
        {
            _y[sprite] = y;
        }

        /// <summary>
        /// The program writes $D017. A bit that is 0 holds the flip-flop set (rule 1).
        /// </summary>
        /// <param name="expandY">
        /// The sprites expanded in Y.
        /// </param>
        /// <param name="disturbs">
        /// True in the clock before MCBASE takes MC: a flip-flop that is set only now spoils that count (rule 7a).
        /// </param>
        internal void SetExpandY(int expandY, bool disturbs)
        {
            _expandY = expandY;
            int setNow = ~expandY & ~AdvanceLine & 0xFF;
            AdvanceLine |= setNow;
            if (disturbs)
            {
                _disturbed |= setNow;
            }
        }

        /// <summary>
        /// Switches the DMA on for each sprite whose Y is this line (rule 2).
        /// </summary>
        /// <param name="line">
        /// The line number.
        /// </param>
        internal void CheckDma(int line)
        {
            int starting = _enabled & ~Dma & AtLine(line);
            if (starting == 0)
            {
                return;
            }
            Dma |= starting;
            AdvanceLine |= starting;
            for (int i = 0; i < Count; i++)
            {
                if ((starting & (1 << i)) != 0)
                {
                    _mcBase[i] = 0;
                }
            }
        }

        /// <summary>
        /// Turns the flip-flop over for each expanded sprite with its DMA on (rule 3).
        /// </summary>
        internal void TurnExpansion()
        {
            AdvanceLine ^= _expandY & Dma;
        }

        /// <summary>
        /// MC takes MCBASE for every sprite (rule 4).
        /// </summary>
        /// <param name="line">
        /// The line number.
        /// </param>
        /// <returns>
        /// The sprites whose display goes on: DMA on, Y this line, and still switched on. [B] does not name the last of the three:
        /// a sprite switched off after the DMA check is read but not shown ([T] spriteenable, seen on real chips).
        /// </returns>
        internal int LoadMc(int line)
        {
            for (int i = 0; i < Count; i++)
            {
                _mc[i] = _mcBase[i];
            }
            return Dma == 0 ? 0 : Dma & _enabled & AtLine(line);
        }

        /// <summary>
        /// MCBASE takes MC for each sprite whose flip-flop is set, and at 63 the DMA goes off (rule 7).
        /// </summary>
        internal void Advance()
        {
            if (Dma == 0)
            {
                _disturbed = 0;
                return;
            }
            for (int i = 0; i < Count; i++)
            {
                int bit = 1 << i;
                if ((Dma & AdvanceLine & bit) == 0)
                {
                    continue;
                }
                _mcBase[i] = (_disturbed & bit) != 0 ? Mixed(_mcBase[i], _mc[i]) : _mc[i];
                if (_mcBase[i] == End)
                {
                    Dma &= ~bit;
                }
            }
            _disturbed = 0;
        }

        /// <summary>
        /// A pointer was read.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <param name="pointer">
        /// MP7-MP0.
        /// </param>
        internal void SetPointer(int sprite, int pointer)
        {
            _pointer[sprite] = (byte)pointer;
        }

        /// <summary>
        /// The address of the next data byte of a sprite; MC goes up by 1 after the read (rule 5).
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int NextAddress(int sprite)
        {
            int address = (_pointer[sprite] << 6) | _mc[sprite];
            _mc[sprite] = (byte)((_mc[sprite] + 1) & CounterMask);
            return address;
        }

        // Rule 7a: bits 5, 3 and 1 are the AND of both counters, bits 4, 2 and 0 the OR.
        private static byte Mixed(int mcBase, int mc)
        {
            return (byte)((0b101010 & mcBase & mc) | (0b010101 & (mcBase | mc)));
        }

        // The sprites whose Y equals the low 8 bits of the line.
        private int AtLine(int line)
        {
            int found = 0;
            byte low = (byte)line;
            for (int i = 0; i < Count; i++)
            {
                found |= _y[i] == low ? 1 << i : 0;
            }
            return found;
        }
    }
}
