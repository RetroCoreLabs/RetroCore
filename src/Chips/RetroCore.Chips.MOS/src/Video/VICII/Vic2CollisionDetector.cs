//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The collision registers $D01E and $D01F ([B] 3.8.2).
    /// </summary>
    internal sealed class Vic2CollisionDetector
    {
        private readonly Vic2Interrupts _interrupts;
        private int _withSprites;
        private int _withForeground;
        private int _deafToSprites;
        private int _deafToForeground;

        // Collisions in the dots after a read are lost. The program "spritevssprite" ([T]) needs that; the number of dots is
        // [no document].
        private const int DotsLostAfterRead = 12;

        /// <summary>
        /// Makes the registers.
        /// </summary>
        /// <param name="interrupts">
        /// Where the first collision reports.
        /// </param>
        internal Vic2CollisionDetector(Vic2Interrupts interrupts)
        {
            _interrupts = interrupts;
        }

        /// <summary>
        /// $D01E: the sprites that touched another sprite.
        /// </summary>
        internal int WithSprites => _withSprites;

        /// <summary>
        /// $D01F: the sprites that touched the foreground.
        /// </summary>
        internal int WithForeground => _withForeground;

        /// <summary>
        /// Clears both registers.
        /// </summary>
        internal void Reset()
        {
            _withSprites = 0;
            _withForeground = 0;
            _deafToSprites = 0;
            _deafToForeground = 0;
        }

        /// <summary>
        /// The program reads $D01E, which clears it.
        /// </summary>
        /// <returns>
        /// The register before that.
        /// </returns>
        internal int TakeWithSprites()
        {
            int value = _withSprites;
            _withSprites = 0;
            _deafToSprites = DotsLostAfterRead;
            return value;
        }

        /// <summary>
        /// The program reads $D01F, which clears it.
        /// </summary>
        /// <returns>
        /// The register before that.
        /// </returns>
        internal int TakeWithForeground()
        {
            int value = _withForeground;
            _withForeground = 0;
            _deafToForeground = DotsLostAfterRead;
            return value;
        }

        /// <summary>
        /// A cell without sprites goes by.
        /// </summary>
        internal void SkipCell()
        {
            if ((_deafToSprites | _deafToForeground) != 0)
            {
                Listening(ref _deafToSprites);
                Listening(ref _deafToForeground);
            }
        }

        /// <summary>
        /// Notes the collisions of a cell.
        /// </summary>
        /// <param name="sprites">
        /// The cell of each sprite.
        /// </param>
        /// <param name="shown">
        /// The sprites that have a dot in the cell.
        /// </param>
        /// <param name="foreground">
        /// The foreground dots of the graphics.
        /// </param>
        internal void NoteCell(Vic2SpriteCell[] sprites, int shown, ulong foreground)
        {
            ulong hearSprites = Listening(ref _deafToSprites);
            ulong hearForeground = Listening(ref _deafToForeground);
            ulong one = 0;
            ulong two = 0;
            for (int i = 0; i < sprites.Length; i++)
            {
                if ((shown & (1 << i)) != 0)
                {
                    two |= one & sprites[i].Dots;
                    one |= sprites[i].Dots;
                }
            }
            two &= hearSprites;
            foreground &= hearForeground;
            if ((two | (one & foreground)) == 0)
            {
                return;
            }
            int withSprites = 0;
            int withForeground = 0;
            for (int i = 0; i < sprites.Length; i++)
            {
                if ((shown & (1 << i)) != 0)
                {
                    withSprites |= (sprites[i].Dots & two) != 0 ? 1 << i : 0;
                    withForeground |= (sprites[i].Dots & foreground) != 0 ? 1 << i : 0;
                }
            }
            Note(ref _withSprites, withSprites, Vic2InterruptBits.MMC);
            Note(ref _withForeground, withForeground, Vic2InterruptBits.MBC);
        }

        // The dots of the next cell in which a register takes collisions.
        private static ulong Listening(ref int deaf)
        {
            if (deaf == 0)
            {
                return Vic2Dots.All;
            }
            if (deaf >= Vic2Dots.InCell)
            {
                deaf -= Vic2Dots.InCell;
                return 0;
            }
            ulong hears = ~Vic2Dots.Before(deaf);
            deaf = 0;
            return hears;
        }

        // Only the first collision after the register was empty interrupts ([B] 3.12).
        private void Note(ref int register, int sprites, Vic2InterruptBits source)
        {
            if (sprites == 0)
            {
                return;
            }
            bool first = register == 0;
            register |= sprites;
            if (first)
            {
                _interrupts.Raise(source);
            }
        }
    }
}
