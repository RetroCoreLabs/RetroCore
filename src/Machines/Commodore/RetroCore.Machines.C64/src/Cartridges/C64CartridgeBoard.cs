//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// The electronics of one type of cartridge: which of its memory it shows, how it drives the GAME and
    /// EXROM pins, and what answers in the I/O area. This class alone is a cartridge without a register.
    /// </summary>
    /// <remarks>
    /// The PLA of the C64 decides from GAME and EXROM whether the processor sees <see cref="RomLow"/> at
    /// $8000 and <see cref="RomHigh"/> at $A000 or $E000. The PLA selects a cartridge for reads only,
    /// except in Ultimax mode. A cartridge with RAM of its own therefore watches the address lines itself
    /// for writes, and the C64's RAM takes the same byte ("The C64 PLA Dissected", T. Giesel).
    /// </remarks>
    internal class C64CartridgeBoard
    {
        /// <summary>The size of one ROM or RAM bank.</summary>
        protected const int BankSize = 0x2000;

        private byte[] _romLow = new byte[BankSize];
        private byte[] _romHigh = new byte[BankSize];

        /// <summary>Creates the board.</summary>
        /// <param name="image">The parsed .crt file.</param>
        internal C64CartridgeBoard(C64CrtImage image)
        {
            Image = image;
            Game = image.Game;
            Exrom = image.Exrom;
        }

        /// <summary>Gets the name of the type for the host, or <see langword="null"/> when it is not known.</summary>
        internal virtual string? TypeName => Image.HardwareType == 0 ? "Normal" : null;

        /// <summary>Gets how the banks are switched, for the host.</summary>
        internal virtual string Banking => Image.BankCount > 1 ? "not emulated for this type, only bank 0 is mapped" : "none";

        /// <summary>Gets the GAME pin: <see langword="true"/> = high, as with no cartridge.</summary>
        internal bool Game { get; private set; }

        /// <summary>Gets the EXROM pin: <see langword="true"/> = high, as with no cartridge.</summary>
        internal bool Exrom { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the Ultimax map also holds in the VIC's half of the clock. A
        /// cartridge can pull GAME low in the processor's half only; the VIC then sees the Ultimax map in the
        /// reads it makes there (screen codes, first and third sprite bytes) and in no others.
        /// </summary>
        internal virtual bool IsUltimaxInVicHalf => true;

        /// <summary>Gets the ROM bank shown.</summary>
        internal int Bank { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the board must see the processor's accesses to $8000-$BFFF now.
        /// It costs one extra call for each memory access, so it is on only while the board has RAM there.
        /// </summary>
        internal bool WatchesMemory { get; private set; }

        /// <summary>
        /// Gets how many times the program wrote something that stays when the power goes: 0 for a cartridge
        /// without such memory.
        /// </summary>
        internal virtual long LastingChanges => 0;

        /// <summary>Gets a value indicating whether the cartridge has a freeze button.</summary>
        internal virtual bool HasFreezeButton => false;

        /// <summary>Gets a value indicating whether the button works now.</summary>
        internal virtual bool CanFreeze => false;

        /// <summary>Gets or sets a value indicating whether the freeze button is down, for a cartridge whose register shows it.</summary>
        internal bool IsFreezeButtonDown { get; set; }

        /// <summary>Gets the parsed .crt file.</summary>
        protected C64CrtImage Image { get; }

        /// <summary>Gets the 8 KB the cartridge shows at $8000.</summary>
        protected byte[] RomLow => _romLow;

        /// <summary>Gets the 8 KB the cartridge shows at $A000 or $E000.</summary>
        protected byte[] RomHigh => _romHigh;

        /// <summary>
        /// Gives the board the two arrays that are on the memory bus. A bank is copied into them.
        /// </summary>
        /// <param name="romLow">The 8 KB at $8000.</param>
        /// <param name="romHigh">The 8 KB at $A000 or $E000.</param>
        internal void ConnectWindows(byte[] romLow, byte[] romHigh)
        {
            _romLow = romLow;
            _romHigh = romHigh;
        }

        /// <summary>The RESET line of the expansion port: the registers go back to what they are at power-on.</summary>
        internal virtual void Reset()
        {
            SetLines(Image.Game, Image.Exrom);
            ShowRomBank(0);
        }

        /// <summary>
        /// The processor is about to read the vector of the interrupt the freeze button caused: the cartridge puts
        /// its own ROM there.
        /// </summary>
        internal virtual void Freeze()
        {
        }

        /// <summary>The processor wrote $DE00-$DFFF.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        /// <returns><see langword="true"/> when the pins or the memory shown may have changed.</returns>
        internal virtual bool WriteIo(uint address, byte value) => false;

        /// <summary>The processor reads $DE00-$DFFF.</summary>
        /// <param name="address">The address.</param>
        /// <param name="peek"><see langword="true"/> for a debugger's look, which switches no bank.</param>
        /// <param name="value">The byte, when the cartridge answers.</param>
        /// <param name="changed"><see langword="true"/> when the read itself switched the bank.</param>
        /// <returns><see langword="false"/> when nothing on the cartridge answers there.</returns>
        internal virtual bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            value = 0;
            changed = false;
            return false;
        }

        /// <summary>
        /// The processor reads the area of the cartridge while <see cref="WatchesMemory"/> is on.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="selected">Whether the PLA selects the cartridge for this read.</param>
        /// <param name="otherByte">The byte without the cartridge: the C64's RAM, or what is left on the bus.</param>
        /// <param name="value">The byte, when it is not simply what the PLA selects.</param>
        /// <returns><see langword="false"/> to leave the read to the PLA.</returns>
        internal virtual bool TryReadMemory(uint address, bool selected, byte otherByte, out byte value)
        {
            value = 0;
            return false;
        }

        /// <summary>
        /// The processor writes to the area of the cartridge: $8000-$BFFF while <see cref="WatchesMemory"/>
        /// is on, and $8000-$9FFF and $E000-$FFFF in Ultimax mode.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        /// <returns>
        /// <see langword="true"/> when the C64's RAM does not get the byte. In Ultimax mode it never does.
        /// </returns>
        internal virtual bool WriteMemory(uint address, byte value) => false;

        /// <summary>Makes a .crt file of the cartridge as it is now, see <see cref="LastingChanges"/>.</summary>
        /// <returns>The file, or <see langword="null"/> for a cartridge without such memory.</returns>
        internal virtual byte[]? MakeFile() => null;

        /// <summary>Sets the two pins; <see langword="true"/> = high.</summary>
        /// <param name="game">GAME.</param>
        /// <param name="exrom">EXROM.</param>
        protected void SetLines(bool game, bool exrom)
        {
            Game = game;
            Exrom = exrom;
        }

        /// <summary>Lets the board see memory accesses, or not.</summary>
        /// <param name="watch">Whether it must see them.</param>
        protected void WatchMemory(bool watch) => WatchesMemory = watch;

        /// <summary>Remembers which bank is shown.</summary>
        /// <param name="bank">The bank.</param>
        protected void SetBank(int bank) => Bank = bank;

        /// <summary>Shows a bank of the .crt file at $8000 and at $A000 or $E000.</summary>
        /// <param name="bank">The bank.</param>
        protected void ShowRomBank(int bank)
        {
            SetBank(bank);
            Array.Copy(Image.RomLowBank(bank), _romLow, BankSize);
            Array.Copy(Image.RomHighBank(bank), _romHigh, BankSize);
        }
    }
}
