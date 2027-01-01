//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Chips.Amd;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64.Cartridges;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Raised when a cartridge changed its ROM bank or its GAME and EXROM pins.
    /// </summary>
    internal delegate void C64CartridgeLinesChanged();

    /// <summary>
    /// The cartridge slot: a cartridge from a .crt file. What the types of cartridges do is in the classes
    /// in the folder Cartridges, one for each type (<see cref="C64CartridgeBoard"/> is the common part).
    /// </summary>
    /// <remarks>
    /// The cartridge puts up to 8 KB at $8000 (ROML) and up to 8 KB at $A000 or $E000 (ROMH), and pulls
    /// two pins that tell the PLA where: GAME and EXROM. A type that is not known here shows its first
    /// bank and has no registers.
    /// </remarks>
    internal sealed class C64Cartridge
    {
        // Hardware types, as numbered in the .crt file header.
        private const int TypeActionReplay = 1;
        private const int TypeOcean = 5;
        private const int TypeSuperGames = 8;
        private const int TypeAtomicPower = 9;
        private const int TypeC64Gs = 15;
        private const int TypeDinamic = 17;
        private const int TypeMagicDesk = 19;
        private const int TypeEasyFlash = 32;
        private const int TypeRetroReplay = 36;
        private const int TypePagefox = 53;

        // The subtype of a Retro Replay that is a Nordic Replay.
        private const int SubTypeNordicReplay = 1;

        private const string FreezeButtonName = "Freeze";

        private readonly C64IoBlock _ioBlock;
        private C64CrtImage? _image;
        private C64CartridgeBoard? _board;
        private C64CartridgeSave? _save;

        /// <summary>Creates an empty slot.</summary>
        /// <param name="ioBlock">The I/O area, for the registers of the cartridge.</param>
        internal C64Cartridge(C64IoBlock ioBlock)
        {
            _ioBlock = ioBlock;
            FreezeClock = new C64FreezeButtonClock(this);
        }

        /// <summary>Raised when the bank or the pins changed, so the memory map must be worked out again.</summary>
        internal event C64CartridgeLinesChanged? LinesChanged;

        /// <summary>Gets the name of the cartridge, or <see langword="null"/> when the slot is empty.</summary>
        internal string? Name { get; private set; }

        /// <summary>Gets the GAME pin: <see langword="true"/> = high, as with no cartridge.</summary>
        internal bool Game => _board == null || _board.Game;

        /// <summary>Gets the EXROM pin: <see langword="true"/> = high, as with no cartridge.</summary>
        internal bool Exrom => _board == null || _board.Exrom;

        /// <summary>Gets a value indicating whether the cartridge has taken over most of the memory map.</summary>
        internal bool IsUltimax => !Game && Exrom;

        /// <summary>
        /// Gets a value indicating whether the Ultimax map also holds in the VIC's half of the clock.
        /// </summary>
        internal bool IsUltimaxInVicHalf => IsUltimax && _board!.IsUltimaxInVicHalf;

        /// <summary>
        /// Gets a value indicating whether the cartridge must see the processor's accesses to its memory.
        /// </summary>
        internal bool WatchesMemory => _board != null && _board.WatchesMemory;

        /// <summary>Gets the freeze button, for its pins on the interrupt lines.</summary>
        internal C64FreezeButton FreezeButton { get; } = new C64FreezeButton();

        /// <summary>Gets the part that gives the freeze button its clocks; the board puts it on the scheduler.</summary>
        internal C64FreezeButtonClock FreezeClock { get; }

        /// <summary>Gets the names of the buttons on the cartridge.</summary>
        internal string[] Buttons => _board != null && _board.HasFreezeButton ? new[] { FreezeButtonName } : Array.Empty<string>();

        /// <summary>Gets the 8 KB the cartridge shows at $8000. The bus holds this array; a bank is copied into it.</summary>
        internal byte[] RomLow { get; } = new byte[0x2000];

        /// <summary>Gets the 8 KB the cartridge shows at $A000 or $E000. The bus holds this array too.</summary>
        internal byte[] RomHigh { get; } = new byte[0x2000];

        /// <summary>
        /// Puts a cartridge in the slot. The C64 looks for one at power-on only, so the machine must be
        /// switched off and on after this.
        /// </summary>
        /// <param name="image">The parsed .crt file.</param>
        /// <param name="fileName">The name to show when the file gives none.</param>
        /// <param name="time">Gives the time of the machine, for a cartridge that needs it.</param>
        /// <param name="savePath">The file for what a program writes into its flash memory.</param>
        internal void Insert(C64CrtImage image, string fileName, MachineTime time, string savePath)
        {
            Eject();        // nothing of the cartridge that was in the slot stays behind
            _image = image;
            Name = string.IsNullOrEmpty(image.Name) ? fileName : image.Name;
            _board = CreateBoard(image, time);
            _save = new C64CartridgeSave(_board, savePath);
            _board.ConnectWindows(RomLow, RomHigh);
            _ioBlock.OnExpansionWrite = WriteIo;
            _ioBlock.OnExpansionRead = ReadIo;
            _ioBlock.Expansion.OnExpansionPeek = PeekIo;
            Reset();
        }

        /// <summary>
        /// Takes the cartridge out. The machine must be switched off and on after this.
        /// </summary>
        /// <returns><see langword="false"/> when the slot was empty.</returns>
        internal bool Eject()
        {
            if (Name == null)
            {
                return false;
            }
            Save();
            FreezeButton.Reset();
            Name = null;
            _image = null;
            _board = null;
            _save = null;
            _ioBlock.OnExpansionWrite = null;
            _ioBlock.OnExpansionRead = null;
            _ioBlock.Expansion.OnExpansionPeek = null;
            Array.Clear(RomLow);
            Array.Clear(RomHigh);
            LinesChanged?.Invoke();
            return true;
        }

        /// <summary>Saves what a program wrote into the cartridge, if it did and it is not saved yet.</summary>
        internal void Save() => _save?.Save();

        /// <summary>Does the same, but not while the program may still be writing.</summary>
        /// <param name="now">The machine's time in nanoseconds.</param>
        internal void SaveWhenQuiet(long now) => _save?.SaveWhenQuiet(now);

        /// <summary>Passes the RESET line on to the cartridge, if there is one.</summary>
        internal void Reset()
        {
            FreezeButton.Reset();
            if (_board != null)
            {
                _board.IsFreezeButtonDown = false;
                _board.Reset();
                LinesChanged?.Invoke();
            }
        }

        /// <summary>Presses a button of the cartridge.</summary>
        /// <param name="name">Its name, upper or lower case.</param>
        /// <returns><see langword="false"/> when the cartridge has no such button.</returns>
        internal bool Press(string name)
        {
            if (_board == null || !_board.HasFreezeButton || !string.Equals(name, FreezeButtonName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            FreezeButton.Press();
            _board.IsFreezeButtonDown = true;
            FreezeClock.ButtonPressed();
            return true;
        }

        /// <summary>
        /// One clock of the freeze button, before the bus access of that clock. Only needed while
        /// <see cref="C64FreezeButton.NeedsClock"/>. Called by <see cref="C64FreezeButtonClock"/>.
        /// </summary>
        /// <param name="processorWrites">Whether the processor writes in this clock.</param>
        internal void ClockFreezeButton(bool processorWrites)
        {
            bool freeze = FreezeButton.Clock(processorWrites, _board!.CanFreeze);
            _board.IsFreezeButtonDown = FreezeButton.IsDown;
            if (freeze)
            {
                _board.Freeze();
                LinesChanged?.Invoke();
            }
        }

        /// <summary>
        /// Builds the details the host shows for the cartridge, from the .crt header and the pins and
        /// bank as they are now.
        /// </summary>
        /// <returns>The details, in display order.</returns>
        internal CartridgeDetail[] Describe()
        {
            if (_image == null || _board == null)
            {
                return Array.Empty<CartridgeDetail>();
            }
            string type = _image.HardwareType.ToString(CultureInfo.InvariantCulture);
            string? typeName = _board.TypeName;
            List<CartridgeDetail> details = new List<CartridgeDetail>
            {
                new CartridgeDetail("Hardware type", typeName == null ? type : type + " (" + typeName + ")"),
                new CartridgeDetail("Banking", _board.Banking),
                new CartridgeDetail("Banks", _image.BankCount.ToString(CultureInfo.InvariantCulture)
                    + ", bank " + _board.Bank.ToString(CultureInfo.InvariantCulture) + " mapped"),
                new CartridgeDetail("EXROM / GAME", (Exrom ? "high" : "low") + " / " + (Game ? "high" : "low")),
                new CartridgeDetail("Memory mode", ModeName()),
            };
            if (_save!.Outcome != null)
            {
                details.Add(new CartridgeDetail("Written by the program", _save.Outcome));
            }
            return details.ToArray();
        }

        /// <summary>The processor reads the area of the cartridge.</summary>
        /// <param name="address">The address.</param>
        /// <param name="selected">Whether the PLA selects the cartridge for this read.</param>
        /// <param name="otherByte">The byte without the cartridge: the C64's RAM, or what is left on the bus.</param>
        /// <param name="value">The byte, when it is not simply what the PLA selects.</param>
        /// <returns><see langword="false"/> to leave the read to the PLA.</returns>
        internal bool TryReadMemory(uint address, bool selected, byte otherByte, out byte value)
        {
            bool watched = _board!.WatchesMemory;
            bool answered = _board.TryReadMemory(address, selected, otherByte, out value);
            FollowWatch(watched);
            return answered;
        }

        /// <summary>The processor writes to the area of the cartridge.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        /// <returns><see langword="true"/> when the C64's RAM does not get the byte.</returns>
        internal bool WriteMemory(uint address, byte value)
        {
            bool watched = _board!.WatchesMemory;
            bool taken = _board.WriteMemory(address, value);
            FollowWatch(watched);
            return taken;
        }

        // The memory map holds the filter that shows the cartridge its accesses, so it must know when the
        // cartridge starts or stops needing it.
        private void FollowWatch(bool before)
        {
            if (_board!.WatchesMemory != before)
            {
                LinesChanged?.Invoke();
            }
        }

        private static C64CartridgeBoard CreateBoard(C64CrtImage image, MachineTime time)
        {
            switch (image.HardwareType)
            {
                case TypeActionReplay: return new C64ActionReplayBoard(image, canPutRamAtA000: false);
                case TypeOcean: return new C64OceanBoard(image);
                case TypeSuperGames: return new C64SuperGamesBoard(image);
                case TypeAtomicPower: return new C64ActionReplayBoard(image, canPutRamAtA000: true);
                case TypeC64Gs: return new C64GsBoard(image);
                case TypeDinamic: return new C64DinamicBoard(image);
                case TypeMagicDesk: return new C64MagicDeskBoard(image);
                case TypeEasyFlash: return new C64EasyFlashBoard(image, time);
                case TypeRetroReplay: return new C64RetroReplayBoard(image, image.SubType == SubTypeNordicReplay);
                case TypePagefox: return new C64PagefoxBoard(image);
                default: return new C64CartridgeBoard(image);
            }
        }

        private string ModeName()
        {
            if (!Exrom)
            {
                return Game ? "8K game" : "16K game";
            }
            return Game ? "cartridge ROM off" : "Ultimax";
        }

        // The processor wrote $DE00-$DFFF.
        private void WriteIo(uint address, byte value)
        {
            if (_board!.WriteIo(address, value))
            {
                LinesChanged?.Invoke();
            }
        }

        // The processor read $DE00-$DFFF. Where the cartridge does not answer, the byte the VIC read last
        // is still on the bus.
        private byte ReadIo(uint address)
        {
            bool answered = _board!.TryReadIo(address, peek: false, out byte value, out bool changed);
            if (changed)
            {
                LinesChanged?.Invoke();
            }
            return answered ? value : _ioBlock.ReadOpenBus();
        }

        // The debugger looks at $DE00-$DFFF: the same byte, and no bank is switched.
        private byte PeekIo(uint address)
            => _board!.TryReadIo(address, peek: true, out byte value, out _) ? value : _ioBlock.ReadOpenBus();
    }
}
