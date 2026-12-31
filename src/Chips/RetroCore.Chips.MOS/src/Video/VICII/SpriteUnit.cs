//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System.Numerics;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The 8-sprite (MOB) sequencer: per-sprite DMA/display state, 24-bit
    /// shifters, the per-pixel decode + priority logic, and the two collision
    /// detectors (sprite-sprite and sprite-data).
    /// </summary>
    /// <remarks>
    /// The sequencer follows the sprite rules of "vic-ii.txt" 3.8.1, with one correction: the
    /// display is switched off in cycle 58, not in cycle 16, because a sprite's last line would be
    /// lost otherwise.
    /// </remarks>
    public sealed class SpriteUnit
    {
        /// <summary>
        /// The value of <see cref="h_first"/> for X 0-7; it goes up by one for every 8 dots.
        /// </summary>
        public const int FirstCell = 13;

        /// <summary>First horizontal visible cycle, per sprite.</summary>
        public byte[] h_first = new byte[8];

        /// <summary>Last horizontal visible cycle, per sprite.</summary>
        public byte[] h_last = new byte[8];

        /// <summary>X-offset within the 8-pixel raster, per sprite.</summary>
        public byte[] h_offset = new byte[8];

        /// <summary>Pointer byte read by the p-access, per sprite.</summary>
        public byte[] p_data = new byte[8];

        /// <summary>Sprite DMA enabled, per sprite.</summary>
        public bool[] dma_enabled = new bool[8];

        // The same as one bit for each sprite: it is asked for in every cycle.
        private byte _dmaBits;

        /// <summary>Sprite display enabled, per sprite.</summary>
        public bool[] disp_enabled = new bool[8];

        /// <summary>Vertical expansion flip-flop, per sprite.</summary>
        public bool[] expand = new bool[8];

        /// <summary>6-bit MOB-data counter, per sprite.</summary>
        public byte[] mc = new byte[8];

        /// <summary>6-bit MOB-data counter base, per sprite.</summary>
        public byte[] mc_base = new byte[8];

        /// <summary>
        /// The three bytes of the latest s-accesses, per sprite, in bits 23-0. They go to
        /// <see cref="shift"/> together, in the cycle after the last one was read.
        /// </summary>
        public uint[] data = new uint[8];

        /// <summary>24-bit shift register, per sprite; bit 23 is the next dot.</summary>
        public uint[] shift = new uint[8];

        /// <summary>
        /// The dot each sprite shows now: 0 none, 1 multicolour 0, 2 sprite colour, 3 multicolour 1.
        /// </summary>
        public byte[] outp = new byte[8];

        // Registers as the dots see them; a write reaches them in the middle of a cycle.
        private byte _expandX, _multicolour, _behind;

        // The X position as the comparator sees it, one cycle after the register.
        private readonly byte[] _startCell = new byte[8];
        private readonly byte[] _startDot = new byte[8];
        private bool _positionsChanged;

        // The sequencers, one bit for each sprite.
        private int _waiting;      // starts when the beam reaches its X
        private int _running;      // has started and has dots left
        private int _held;         // stands still around the accesses for its data
        private int _secondHalf;   // X-expanded, and at the second half of a wide dot
        private int _secondDot;    // the next dot is the second one of a pair
        private int _wasSecondDot; // the same for the dot it shows now

        // The places on the scale of h_first where a waiting sprite starts, one bit for each. X has 9 bits,
        // so there are 77 of them.
        private ulong _startsLow, _startsHigh;

        /// <summary>
        /// Per-sprite colours: [sprite, slot] where slot 0 unused, 1 = multicolour
        /// 0, 2 = main colour, 3 = multicolour 1. The alpha channel is cleared and
        /// reused as a bitmask marking which sprite produced the colour.
        /// </summary>
        public uint[,] colors = new uint[8, 4];

        /// <summary>Whether the chip is of the later kind, see <see cref="Vic2Base.IsLaterChip"/>.</summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>Reset all per-sprite state.</summary>
        public void Reset()
        {
            for (int i = 0; i < 8; i++)
            {
                h_first[i] = 0;
                h_last[i] = 0;
                h_offset[i] = 0;
                p_data[i] = 0;
                dma_enabled[i] = false;
                disp_enabled[i] = false;
                expand[i] = false;
                mc[i] = 0;
                mc_base[i] = 0;
                data[i] = 0;
                shift[i] = 0;
                outp[i] = 0;
                _startCell[i] = 0;
                _startDot[i] = 0;
                for (int j = 0; j < 4; j++)
                {
                    colors[i, j] = 0;
                }
            }
            _dmaBits = 0;
            _expandX = 0;
            _multicolour = 0;
            _behind = 0;
            _waiting = 0;
            _running = 0;
            _held = 0;
            _secondHalf = 0;
            _secondDot = 0;
            _wasSecondDot = 0;
            _positionsChanged = true;
        }

        /// <summary>
        /// Switches DMA on for each enabled sprite whose Y matches the current raster line, and
        /// clears its MCBASE ("vic-ii.txt" 3.8.1 rule 3).
        /// </summary>
        /// <param name="reg">Register file.</param>
        /// <param name="v_count">Current raster line.</param>
        public void Start(VicRegisters reg, uint v_count)
        {
            byte me = reg[VReg.SPENA_me];
            for (int i = 0; i < 8; i++)
            {
                if (!dma_enabled[i] && (me & (1 << i)) != 0 && (v_count & 0xFF) == reg[VReg.SP0Y + (i * 2)])
                {
                    dma_enabled[i] = true;
                    _dmaBits |= (byte)(1 << i);
                    mc_base[i] = 0;
                    expand[i] = true;
                }
            }
        }

        /// <summary>
        /// Changes over the expansion flip-flop of each Y-expanded sprite with DMA on ("vic-ii.txt"
        /// 3.8.1 rule 2).
        /// </summary>
        /// <param name="mye">Sprite Y-expansion register ($D017).</param>
        public void ToggleExpansion(byte mye)
        {
            for (int i = 0; i < 8; i++)
            {
                if (dma_enabled[i] && (mye & (1 << i)) != 0)
                {
                    expand[i] = !expand[i];
                }
            }
        }

        /// <summary>
        /// Loads MC from MCBASE for every sprite. The display goes on for a sprite with DMA on
        /// whose Y matches the current raster line, and off for a sprite with DMA off.
        /// </summary>
        /// <param name="reg">Register file.</param>
        /// <param name="v_count">Current raster line.</param>
        public void UpdateMCDispEnable(VicRegisters reg, ushort v_count)
        {
            byte me = reg[VReg.SPENA_me];
            for (int i = 0; i < 8; i++)
            {
                mc[i] = mc_base[i];
                if (!dma_enabled[i])
                {
                    disp_enabled[i] = false;
                }
                else if ((me & (1 << i)) != 0 && (v_count & 0xFF) == reg[VReg.SP0Y + (i * 2)])
                {
                    disp_enabled[i] = true;
                }
            }
        }

        /// <summary>
        /// Loads MCBASE from MC for each sprite whose expansion flip-flop is set, and ends DMA
        /// when it reached 63, the end of the sprite data. ("vic-ii.txt" 3.8.1 rules 7 and 8 say
        /// "add 2, then 1"; the counter has gone 3 further by then, and the load also covers a
        /// line with missing accesses.)
        /// </summary>
        public void UpdateMCBase()
        {
            for (int i = 0; i < 8; i++)
            {
                if (expand[i])
                {
                    mc_base[i] = mc[i];
                    if (mc_base[i] == 0x3F)
                    {
                        dma_enabled[i] = false;
                        _dmaBits &= (byte)~(1 << i);
                    }
                }
            }
        }

        /// <summary>
        /// A write to $D017. Clearing a bit sets the sprite's expansion flip-flop. When that
        /// happens in the cycle before MCBASE is loaded, MC and MCBASE meet on the same lines and
        /// MC becomes a mix of the two: AND on its odd bits, OR on its even bits.
        /// </summary>
        /// <param name="mye">New value of the register.</param>
        /// <param name="crunchCycle">True in the cycle before MCBASE is loaded.</param>
        public void WriteExpansion(byte mye, bool crunchCycle)
        {
            const int OddBits = 0x2A;
            const int EvenBits = 0x15;
            for (int i = 0; i < 8; i++)
            {
                if ((mye & (1 << i)) == 0 && !expand[i])
                {
                    if (crunchCycle)
                    {
                        mc[i] = (byte)((OddBits & mc[i] & mc_base[i]) | (EvenBits & (mc[i] | mc_base[i])));
                    }
                    expand[i] = true;
                }
            }
        }

        /// <summary>Moves a sprite's data counter on by one; it has 6 bits.</summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        public void CountDataByte(uint s_index)
        {
            mc[s_index] = (byte)((mc[s_index] + 1) & 0x3F);
        }

        /// <summary>
        /// Puts the next byte of a sprite line into the sprite's data latch. After three bytes the
        /// first one is in the upper 8 bits, which is the byte shown first ("vic-ii.txt" 3.8.1
        /// rule 5).
        /// </summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="value">The byte read from memory.</param>
        public void ShiftInDataByte(uint s_index, byte value)
        {
            data[s_index] = ((data[s_index] << 8) | value) & 0x00FFFFFF;
        }

        /// <summary>The sprites (one bit each) whose DMA is on.</summary>
        /// <returns>Bit 0 for sprite 0.</returns>
        public byte DmaBits()
        {
            return _dmaBits;
        }

        private static byte Bits(bool[] flags)
        {
            int bits = 0;
            for (int i = 0; i < flags.Length; i++)
            {
                bits |= flags[i] ? 1 << i : 0;
            }
            return (byte)bits;
        }

        /// <summary>
        /// Moves every sprite on by one dot and returns the colour of the front sprite, or 0 when
        /// no sprite has a dot here. The alpha bits carry one bit for each sprite with a dot.
        /// Also latches sprite-sprite collisions.
        /// </summary>
        /// <param name="cell">
        /// The 8 dots the beam is in, on the scale of <see cref="h_first"/>.
        /// </param>
        /// <param name="dot">Dot of the cycle, 0-7.</param>
        /// <param name="pointerSprite">Sprite whose first data byte is read in this cycle, or -1.</param>
        /// <param name="dataSprite">Sprite whose last data bytes are read in this cycle, or -1.</param>
        /// <param name="displayCheck">True in the cycle that switches the sprite display.</param>
        /// <param name="reg">Register file.</param>
        /// <returns>The front sprite's colour (alpha = sprites with a dot).</returns>
        public uint Decode(int cell, int dot, int pointerSprite, int dataSprite, bool displayCheck, VicRegisters reg)
        {
            switch (dot)
            {
                case TakeOffDot:
                    if (dataSprite >= 0)
                    {
                        _running &= ~(1 << dataSprite);
                        outp[dataSprite] = 0;
                    }
                    break;
                case HoldDot:
                    if (pointerSprite >= 0)
                    {
                        _held |= 1 << pointerSprite;
                    }
                    break;
                case LoadDot:
                    if (dataSprite >= 0)
                    {
                        shift[dataSprite] = data[dataSprite];
                    }
                    if (displayCheck)
                    {
                        _waiting = Bits(disp_enabled);
                        FindStarts();
                    }
                    break;
                case RegisterDot:
                    _behind = reg[VReg.SPBGPR_mdp];
                    _expandX = reg[VReg.XXPAND_mxe];
                    if (IsLaterChip)
                    {
                        FollowColourModeLaterChip(reg[VReg.SPMC_mmc]);
                    }
                    break;
                case LetGoDot:
                    if (dataSprite >= 0)
                    {
                        _held &= ~(1 << dataSprite);
                    }
                    if (!IsLaterChip)
                    {
                        FollowColourMode(reg[VReg.SPMC_mmc]);
                    }
                    break;
            }

            if (StartsIn(cell))
            {
                StartSprites(cell, dot);
            }
            if (_running == 0)
            {
                return 0;
            }
            bool lastBeforeHold = IsLaterChip && pointerSprite >= 0 && dot == HoldDot - 1;
            for (int left = _running & ~_held; left != 0; left &= left - 1)
            {
                int sprite = BitOperations.TrailingZeroCount(left);
                MoveOn(sprite, lastBeforeHold && sprite == pointerSprite);
            }
            return Combine(reg);
        }

        // The dots of a cycle at which something reaches the sequencers.
        private const int TakeOffDot = 2;
        private const int HoldDot = 3;
        private const int LoadDot = 4;
        private const int RegisterDot = 6;
        private const int LetGoDot = 7;

        // Starts the waiting sprites whose X is where the beam is ("vic-ii.txt" 3.8.1 rule 6).
        private void StartSprites(int cell, int dot)
        {
            for (int left = _waiting & ~_running & ~_held; left != 0; left &= left - 1)
            {
                int sprite = BitOperations.TrailingZeroCount(left);
                if (_startCell[sprite] == cell && _startDot[sprite] == dot && shift[sprite] != 0)
                {
                    int bit = left & -left;
                    _running |= bit;
                    _secondHalf &= ~bit;
                    _secondDot &= ~bit;
                    outp[sprite] = 0;
                }
            }
        }

        // One dot of one sprite: its shift register moves on, at every second dot only when it is X-expanded.
        private void MoveOn(int sprite, bool lastBeforeHold)
        {
            int bit = 1 << sprite;
            if ((_secondHalf & bit) != 0)
            {
                _secondHalf &= ~bit;
                return;
            }
            _secondHalf |= _expandX & bit;

            uint bits = shift[sprite];
            bool second = (_secondDot & bit) != 0;
            if (bits == 0 && !second)
            {
                _running &= ~bit;    // all dots are out
                outp[sprite] = 0;
                return;
            }
            shift[sprite] = (bits << 1) & 0x00FFFFFF;
            if (second)
            {
                // The pair is shown to its end, also when the sprite has left the multicolour mode since.
                _secondDot &= ~bit;
                _wasSecondDot |= bit;
                return;
            }
            // A pair gives both bits at its first dot; a dot of its own counts as the first bit of a pair
            // ("vic-ii.txt" 3.8.2: "1" is the colour of "10").
            bool pairs = (_multicolour & bit) != 0;
            outp[sprite] = (byte)((bits >> 22) & (pairs && !lastBeforeHold ? 3u : 2u));
            _wasSecondDot &= ~bit;
            _secondDot |= pairs ? bit : 0;
        }

        // Puts the sprites' dots on top of each other and notes where two of them meet.
        private uint Combine(VicRegisters reg)
        {
            int present = 0;
            uint front = 0;
            for (int left = _running; left != 0; left &= left - 1)
            {
                int sprite = BitOperations.TrailingZeroCount(left);
                int value = outp[sprite];
                if (value != 0)
                {
                    if (present == 0)
                    {
                        front = colors[sprite, value];
                    }
                    present |= left & -left;
                }
            }
            if ((present & (present - 1)) != 0)
            {
                if (reg[VReg.SPSPCL_mcm] == 0)
                {
                    // Only the first collision after the register was read gives an interrupt.
                    reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IMMC;
                }
                reg[VReg.SPSPCL_mcm] |= (byte)present;
            }
            return front | ((uint)present << 24);
        }

        // The colour mode of the 6569: when it goes on, the next dot of the sprite counts as the second one of a
        // pair; when it goes off, a pair that has begun is cut short. Read off the spritesplit programs of the
        // C64 test collection.
        private void FollowColourMode(byte value)
        {
            int changed = value ^ _multicolour;
            _secondDot = (_secondDot & ~changed) | (value & changed);
            _multicolour = value;
        }

        // The colour mode of the 8565: which dot of a pair comes next stays as it was. For a sprite in the
        // second half of a wide dot the change counts from the start of that dot, so that it is the first one of
        // a pair now, or no longer. Read off the same programs.
        private void FollowColourModeLaterChip(byte value)
        {
            int inWideDot = (value ^ _multicolour) & _secondHalf & ~_wasSecondDot;
            _secondDot = (_secondDot & ~inWideDot) | (value & inWideDot);
            _multicolour = value;
        }

        /// <summary>
        /// Tells whether any sprite can show a dot in the next 8 dots. Only for a cycle without
        /// sprite accesses and without the display check.
        /// </summary>
        /// <param name="cell">The 8 dots, on the scale of <see cref="h_first"/>.</param>
        /// <returns>False when <see cref="SkipCell"/> can take the place of 8 dots.</returns>
        public bool ShowsIn(int cell)
        {
            return _running != 0 || StartsIn(cell);
        }

        private bool StartsIn(int cell)
        {
            return (((cell < 64 ? _startsLow : _startsHigh) >> (cell & 63)) & 1) != 0;
        }

        // Notes the places where the waiting sprites start.
        private void FindStarts()
        {
            _startsLow = 0;
            _startsHigh = 0;
            for (int left = _waiting; left != 0; left &= left - 1)
            {
                int cell = _startCell[BitOperations.TrailingZeroCount(left)];
                if (cell < 64)
                {
                    _startsLow |= 1UL << cell;
                }
                else
                {
                    _startsHigh |= 1UL << (cell & 63);
                }
            }
        }

        /// <summary>
        /// Does for 8 dots without a sprite what <see cref="Decode"/> does besides drawing.
        /// </summary>
        /// <param name="reg">Register file.</param>
        public void SkipCell(VicRegisters reg)
        {
            _behind = reg[VReg.SPBGPR_mdp];
            _expandX = reg[VReg.XXPAND_mxe];
            _multicolour = reg[VReg.SPMC_mmc];
        }

        /// <summary>
        /// Ends a cycle of dots: the comparators take over the X positions of the registers.
        /// </summary>
        public void LatchPositions()
        {
            if (!_positionsChanged)
            {
                return;
            }
            _positionsChanged = false;
            for (int i = 0; i < 8; i++)
            {
                _startCell[i] = h_first[i];
                _startDot[i] = h_offset[i];
            }
            FindStarts();
        }

        /// <summary>Priority bits ($D01B) as the current dot sees them.</summary>
        public byte Behind => _behind;

        /// <summary>
        /// Check for a sprite-to-data collision between the bitmap colour
        /// (alpha = foreground) and the sprite colour (alpha = producer bitmask),
        /// latching the collision register and the IMBC interrupt.
        /// </summary>
        /// <param name="bmc">Bitmap/graphics colour.</param>
        /// <param name="sc">Sprite colour.</param>
        /// <param name="reg">Register file.</param>
        public void TestMobDataCollision(uint bmc, uint sc, VicRegisters reg)
        {
            if ((sc & bmc & 0xFF000000) != 0)
            {
                if (reg[VReg.SPFGCL_mcd] == 0)
                {
                    // Only the first collision after the register was read gives an interrupt.
                    reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IMBC;
                }
                reg[VReg.SPFGCL_mcd] |= (byte)(sc >> 24);
            }
        }

        /// <summary>
        /// The graphics/sprite priority multiplexer. Resolves the final pixel from
        /// the bitmap colour, the sprite colour, and the per-sprite data-priority
        /// bits.
        /// </summary>
        /// <param name="bmc">Bitmap colour (alpha 0 = background, 0xFF = foreground).</param>
        /// <param name="sc">Sprite colour (alpha = producer bitmask, 0 = none).</param>
        /// <param name="mdp">Sprite data-priority register ($D01B).</param>
        /// <returns>The final opaque pixel.</returns>
        public uint ColorMultiplexer(uint bmc, uint sc, byte mdp)
        {
            uint sprites = sc >> 24;
            uint front = sprites & (~sprites + 1);   // the lowest numbered sprite with a dot here
            uint c;
            if (sc == 0)
            {
                c = bmc; // no sprite colour, use the bitmap colour
            }
            else if ((front & mdp) != 0)   // the front sprite decides, also when another one shows through
            {
                if ((bmc & 0xFF000000) == 0) // data priority set, sprite behind foreground
                {
                    c = sc; // bitmap is background, use sprite colour
                }
                else
                {
                    c = bmc; // bitmap colour is foreground
                }
            }
            else
            {
                c = sc; // sprite is in front of the bitmap colour
            }
            return c | 0xFF000000;
        }

        /// <summary>
        /// Recompute a sprite's horizontal extent and offsets when a position /
        /// MSB / expansion register changes.
        /// </summary>
        /// <param name="i">Sprite index 0-7.</param>
        /// <param name="mx">Sprite X low byte.</param>
        /// <param name="mx8">Sprite X MSB register ($D010).</param>
        /// <param name="mxe">Sprite X-expansion register ($D01D).</param>
        /// <param name="mye">Sprite Y-expansion register ($D017).</param>
        public void UpdateSpritePositions(int i, byte mx, byte mx8, byte mxe, byte mye)
        {
            // mxb: MSB for each X position
            ushort xpos = (ushort)(((mx8 & (1 << i)) << (8 - i)) | mx);

            int hFirst = (xpos / 8) + FirstCell;
            h_first[i] = (byte)hFirst;
            _positionsChanged = true;
            h_offset[i] = (byte)(xpos & 7);

            bool xExpanded = (mxe & (1 << i)) != 0;
            int w = (xExpanded ? 5 : 2) + ((h_offset[i] != 0) ? 1 : 0);

            // Clamp to byte range to prevent wraparound for sprites near the right edge.
            int hLast = hFirst + w;
            h_last[i] = (byte)(hLast > 255 ? 255 : hLast);

            // 1. The expansion flip flop is set as long as the MxYE bit is cleared.
            if ((mye & (1 << i)) == 0)
            {
                expand[i] = true;
            }
        }
    }
}
