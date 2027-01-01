//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Makes the 14-bit addresses the chip reads at ([B] 3.7.3, 3.8.1, 3.13).
    /// </summary>
    /// <remarks>
    /// $D018 has no copy inside the chip: each read takes the value of that moment ([B] 3.14.3).
    /// </remarks>
    internal sealed class Vic2MemoryAddresses
    {
        private Vic2AddressCheck? _isCharacterRom;
        private int _matrix;
        private int _characters;
        private int _bitmap;
        private int _refresh;
        private Vic2GraphicsMode _mode;
        private Vic2GraphicsMode _modeBefore;

        /// <summary>
        /// Where idle accesses read ([B] 3.6.2).
        /// </summary>
        internal const int Idle = 0x3FFF;

        // ECM holds address lines 10 and 9 low in graphics reads ([B] 3.7.3.5).
        private const int EcmLines = 0x39FF;
        private const int SpritePointers = 0x3F8;
        private const int RefreshRows = 0x3F00;

        // An idle line that becomes a bad line: the low byte of the address changes from $FF to $07 after the address was put
        // out (Linus Akesson, "Safe VSP"). The program "vsp-tester" ([T]) found these addresses on real chips; single 8565
        // give others.
        private const int LateBadLine = 0x38FF;
        private const int LateBadLineLaterChip = 0x3807;

        /// <summary>
        /// True for the 8562 and 8565.
        /// </summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>
        /// Clears the refresh counter and the memory of the last mode.
        /// </summary>
        internal void Reset()
        {
            _refresh = 0xFF;
            _modeBefore = _mode;
        }

        /// <summary>
        /// Gives the function that tells where the chip sees the character ROM.
        /// </summary>
        /// <param name="isCharacterRom">
        /// The function.
        /// </param>
        internal void SetCharacterRom(Vic2AddressCheck isCharacterRom)
        {
            _isCharacterRom = isCharacterRom;
        }

        /// <summary>
        /// The program writes $D018.
        /// </summary>
        /// <param name="value">
        /// VM13-VM10 in bits 7-4, CB13-CB11 in bits 3-1.
        /// </param>
        internal void SetPointers(int value)
        {
            _matrix = (value & 0xF0) << 6;
            _characters = (value & 0x0E) << 10;
            _bitmap = (value & 0x08) << 10;
        }

        /// <summary>
        /// The program writes $D011 or $D016.
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM and MCM.
        /// </param>
        internal void SetMode(Vic2GraphicsMode mode)
        {
            _mode = mode;
        }

        /// <summary>
        /// The clock is over: the mode it had is now the one before.
        /// </summary>
        internal void EndClock()
        {
            _modeBefore = _mode;
        }

        /// <summary>
        /// A new frame: the refresh counter becomes $FF ([B] 3.13).
        /// </summary>
        internal void StartFrame()
        {
            _refresh = 0xFF;
        }

        /// <summary>
        /// The address of a refresh read; the counter goes down after it ([B] 3.13).
        /// </summary>
        /// <returns>
        /// The address.
        /// </returns>
        internal int NextRefresh()
        {
            int address = RefreshRows | _refresh;
            _refresh = (_refresh - 1) & 0xFF;
            return address;
        }

        /// <summary>
        /// The address of a character pointer ([B] 3.7.3).
        /// </summary>
        /// <param name="vc">
        /// VC.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int CharacterPointer(int vc) => _matrix | vc;

        /// <summary>
        /// The address of the pointer of a sprite ([B] 3.8.1).
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int SpritePointer(int sprite) => _matrix | SpritePointers | sprite;

        /// <summary>
        /// The address of a graphics read in idle state ([B] 3.7.3.9). In the later chips ECM works one read later as in display
        /// state; for idle state that is [no document].
        /// </summary>
        /// <returns>
        /// The address.
        /// </returns>
        internal int IdleGraphics() => (AddressMode() & Vic2GraphicsMode.Ecm) != 0 ? EcmLines : Idle;

        /// <summary>
        /// The address of the graphics read in the clock in which an idle line becomes a bad line.
        /// </summary>
        /// <returns>
        /// The address.
        /// </returns>
        internal int GraphicsAtLateBadLine() => IsLaterChip ? LateBadLineLaterChip : LateBadLine;

        /// <summary>
        /// The address of a graphics read in display state ([B] 3.7.3.1, 3.7.3.3, 3.7.3.5).
        /// </summary>
        /// <param name="pointer">
        /// The character pointer of the column.
        /// </param>
        /// <param name="vc">
        /// VC.
        /// </param>
        /// <param name="rc">
        /// RC.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int Graphics(int pointer, int vc, int rc)
        {
            return _mode == _modeBefore
                ? Address(_mode, pointer, vc, rc)
                : AddressAfterChange(pointer, vc, rc);
        }

        private int Address(Vic2GraphicsMode mode, int pointer, int vc, int rc)
        {
            int address = (mode & Vic2GraphicsMode.Bmm) != 0
                ? _bitmap | (vc << 3) | rc
                : _characters | ((pointer & 0xFF) << 3) | rc;
            return (mode & Vic2GraphicsMode.Ecm) != 0 ? address & EcmLines : address;
        }

        // The read after a change of ECM or BMM.
        // 8562, 8565:  both bits work one read later ([T] modesplit, videomode).
        // 6567, 6569:  a bit that goes on works at once, BMM that goes off one read later [no document]. ECM that goes off works
        //              one read later for bitmaps ([T] videomode, a 6569R5; a 6569R1 is not late), and for characters in the
        //              ROM [no document].
        private int AddressAfterChange(int pointer, int vc, int rc)
        {
            if (IsLaterChip)
            {
                return Address(_modeBefore, pointer, vc, rc);
            }
            int address = Address(_mode, pointer, vc, rc);
            int before = Address(_modeBefore, pointer, vc, rc);
            bool toRom = IsCharacterRom(address);
            Vic2GraphicsMode off = _modeBefore & ~_mode;
            if (toRom && !IsCharacterRom(before))
            {
                // From RAM into the character ROM: the ROM still sees the low 8 bits of the old address [no document].
                address = (address & 0x3F00) | (before & 0xFF);
            }
            else if ((off & Vic2GraphicsMode.Bmm) != 0)
            {
                address = Address(_mode | Vic2GraphicsMode.Bmm, pointer, vc, rc);
            }
            bool bitmap = ((_mode | off) & Vic2GraphicsMode.Bmm) != 0;
            return (off & Vic2GraphicsMode.Ecm) != 0 && (toRom || bitmap) ? address & EcmLines : address;
        }

        private bool IsCharacterRom(int address) => _isCharacterRom != null && _isCharacterRom((ushort)address);

        private Vic2GraphicsMode AddressMode() => IsLaterChip ? _modeBefore : _mode;
    }
}
