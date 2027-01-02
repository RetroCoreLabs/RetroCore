//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Persistence;
using RetroCore.SystemBus.Memory;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The 2 KB EEPROM of a Sun-3, where the machine's settings stand: memory size to test, boot
    /// device, console and the rest. It keeps them without power, so the framework keeps them in a
    /// file.
    /// </summary>
    /// <remarks>
    /// The machine fills it as the factory did; a file from an earlier run then takes the place of
    /// those values. Software changes it with plain writes (the PROM monitor's q command, the
    /// eeprom program of SunOS).
    /// </remarks>
    // "The EEPROM device consists of one 2816 type EEPROM providing 2K Bytes of electrically erasable storage": Sun-3
    // Architecture Manual, version 2.0 (16 May 1985), section 5.9. The manual gives the type of the chip, not its maker or
    // year: those are not stated.
    [Chip(0,
        Name = "Settings EEPROM (2 KB)",
        Description = "The EEPROM that holds the settings of the Sun-3 without power: the memory size to test, the boot device, the console and the rest.",
        PartNumber = "2816")]
    public sealed class Sun3Eeprom : RAM, IBatteryBackedMemory
    {
        // ── Fields ──

        private readonly string _nvramId;
        private bool _dirty;
        private int _consoleFromSoftware = NotReplaced;

        // ── Constants ──

        /// <summary>
        /// The EEPROM's size in bytes.
        /// </summary>
        public const int Bytes = 0x800;

        /// <summary>
        /// Where the console byte stands (eed_console, SunOS 4.1.3 sys/stand/mon/h/eeprom.h).
        /// </summary>
        public const uint ConsoleOffset = 0x01F;

        private const int NotReplaced = -1;

        // ── Constructors ──

        /// <summary>
        /// Builds the EEPROM with its factory settings.
        /// </summary>
        /// <param name="startAddress">
        /// Where it stands in the board's I/O space.
        /// </param>
        /// <param name="factorySettings">
        /// The 2 KB it holds before any software has changed it.
        /// </param>
        /// <param name="nvramId">
        /// The name of the file the framework keeps it in (without <c>.bin</c>).
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="nvramId"/> is null.
        /// </exception>
        public Sun3Eeprom(uint startAddress, byte[] factorySettings, string nvramId)
            : base(startAddress, Bytes, factorySettings, "EEPROM")
        {
            _nvramId = nvramId ?? throw new ArgumentNullException(nameof(nvramId));
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string NvramId => _nvramId;

        /// <inheritdoc/>
        public int NvramSize => Bytes;

        /// <inheritdoc/>
        public bool NvramDirty => _dirty;

        /// <summary>
        /// The console byte that software set last, whatever <see cref="ReplaceConsole"/> put there since.
        /// </summary>
        public byte ConsoleFromSoftware => _consoleFromSoftware == NotReplaced ? RawData[ConsoleOffset] : (byte)_consoleFromSoftware;

        // ── Public methods ──

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            if ((address & (Bytes - 1)) == ConsoleOffset)
            {
                _consoleFromSoftware = NotReplaced;
            }
            base.Write(address, value);
            _dirty = true;
        }

        /// <summary>
        /// Puts the console that goes with the chosen screen card in the EEPROM, for this run only.
        /// </summary>
        /// <param name="console">
        /// The console byte.
        /// </param>
        /// <remarks>
        /// The display setting of the machine is a choice of the user of this program, not of the
        /// software in the machine. The file keeps the byte software set last: otherwise one start
        /// with no screen would leave the console on the serial port in every later start with one.
        /// </remarks>
        public void ReplaceConsole(byte console)
        {
            if (_consoleFromSoftware == NotReplaced)
            {
                _consoleFromSoftware = RawData[ConsoleOffset];
            }
            RawData[ConsoleOffset] = console;
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            byte[] copy = (byte[])RawData.Clone();
            if (_consoleFromSoftware != NotReplaced)
            {
                copy[ConsoleOffset] = (byte)_consoleFromSoftware;
            }
            return copy;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A file shorter than the EEPROM leaves the rest of the factory settings as they are.
        /// </remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            int count = Math.Min(data.Length, Bytes);
            data.Slice(0, count).CopyTo(RawData);
            _consoleFromSoftware = NotReplaced;
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            _dirty = false;
        }
    }
}
