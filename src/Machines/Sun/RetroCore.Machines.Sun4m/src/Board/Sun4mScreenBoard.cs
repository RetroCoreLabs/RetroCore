//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// A Sun-4m board as the screen cards in its SBus slots see it.
    /// </summary>
    internal sealed class Sun4mScreenBoard : ISunSbusScreenBoard
    {
        // The cards drive SBIRQ5* (Single Chip GX/TGX Theory of Operations, Sun, July 1993).
        private const int InterruptLevel = 5;

        private readonly SystemBus.SystemBus _bus;
        private readonly int _space;
        private readonly Sun4mSbus _sbus;
        private readonly int _firstNumber;

        /// <summary>
        /// Makes the view of a board.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus.
        /// </param>
        /// <param name="space">
        /// The CPU's physical space that holds the slots.
        /// </param>
        /// <param name="sbus">
        /// The SBus.
        /// </param>
        /// <param name="firstNumber">
        /// The boot PROM's number for slot 0 of <paramref name="sbus"/>.
        /// </param>
        public Sun4mScreenBoard(SystemBus.SystemBus bus, int space, Sun4mSbus sbus, int firstNumber)
        {
            _bus = bus;
            _space = space;
            _sbus = sbus;
            _firstNumber = firstNumber;
        }

        /// <summary>
        /// The machine's media folder, which holds the ROMs folder; null until the host has named it.
        /// </summary>
        public string? MediaFolder { get; set; }

        /// <inheritdoc/>
        public string? RomsFolder => MediaFolder == null ? null : Path.Combine(MediaFolder, RetroCorePaths.RomsSubfolder);

        /// <inheritdoc/>
        public void Install(IMemoryDevice device, string name) => _bus.GetSpaceMapper(_space).InstallDevice(device, name);

        /// <inheritdoc/>
        public void Remove(string name) => _bus.GetSpaceMapper(_space).RemoveDevice(name);

        /// <inheritdoc/>
        public void List(IChip chip, string name, bool fitted)
        {
            if (fitted)
            {
                _bus.RegisterChip(chip, name);
            }
            else
            {
                _bus.UnregisterChip(chip);
            }
        }

        /// <inheritdoc/>
        public void SetInterrupt(int slot, bool asserted) => _sbus.SetLevel(slot - _firstNumber, InterruptLevel, asserted);

        /// <inheritdoc/>
        public long ReadEmulatedNanoseconds() => _sbus.ReadEmulatedNanoseconds();

        /// <inheritdoc/>
        public bool TryFindProm(string fileName, out byte[] image, out string path)
        {
            if (MediaFolder == null)
            {
                image = Array.Empty<byte>();
                path = string.Empty;
                return false;
            }
            return MachineBase.TryLoadFirmwareByFilename(typeof(Sun4mMachine), MediaFolder, new[] { fileName }, out image, out path);
        }

        /// <inheritdoc/>
        public string? RefusalOf(SunSbusScreenCard card) => null;
    }
}
