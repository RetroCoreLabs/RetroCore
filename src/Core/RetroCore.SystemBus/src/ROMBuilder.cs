//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;
using RetroCore.SystemBus.Banking;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Fluent ROM loader. Created by <c>MemoryBuilder.ROM(...)</c>; caller
    /// then chains <see cref="LoadArray"/> or <see cref="LoadFile"/> to supply
    /// the ROM contents. Returns back to a <see cref="MemoryBuilder"/> so
    /// declarations can continue top-to-bottom.
    /// </summary>
    public class ROMBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private readonly string _name;
        private bool _useFastPath = true;

        internal ROMBuilder(MachineBuilder machineBuilder, uint startAddress, uint endAddress, string name)
        {
            _machineBuilder = machineBuilder;
            _startAddress = startAddress;
            _endAddress = endAddress;
            _name = name;
        }

        /// <summary>Force this ROM to dispatch through the slow path (<see cref="MemoryMapper"/>) instead of the fast byte[] path. Use for ROMs with side-effects on read or that need to sit alongside other overlapping devices.</summary>
        public ROMBuilder UseFastPath(bool useFast = true)
        {
            _useFastPath = useFast;
            return this;
        }

        /// <summary>Declare this ROM bankable. Returns a <see cref="BankControllerBuilder"/> that chains bank definitions then loads the ROM data.</summary>
        public BankControllerBuilder WithBankController(IBankController controller, string regionName = "ROM")
        {
            return new BankControllerBuilder(_machineBuilder, controller, regionName, _name);
        }

        /// <summary>Load ROM contents from an in-memory byte array. If the array is shorter than the mapped region the bus applies address masking for authentic ROM mirroring. Respects <see cref="UseFastPath"/> — when false, installs a slow-path <see cref="Memory.ROM"/> device instead.</summary>
        public MemoryBuilder LoadArray(byte[] data)
        {
            uint size = _endAddress - _startAddress + 1;
            if (data.Length != (int)size)
            {
                Logger.Log($"[ROM] {_name}: data size ({data.Length}) differs from region ({size}) — mirroring via address mask", Logger.LogLevel.Device);
            }

            if (_useFastPath)
            {
                _machineBuilder.TrackFastMemory(_startAddress, _endAddress, data, isReadOnly: true, _name);
            }
            else
            {
                Memory.ROM rom = new Memory.ROM(_startAddress, size, data, _name);
                _machineBuilder.GetMemoryMapper().InstallDevice(rom, _name);
            }

            return new MemoryBuilder(_machineBuilder);
        }

        /// <summary>Load ROM contents from a file. Requires <see cref="MachineBuilder.WithPathResolver"/> to be set when <paramref name="filename"/> is relative. Missing files create an empty ROM filled with 0xFF and a warning log entry.</summary>
        public MemoryBuilder LoadFile(string filename)
        {
            uint size = _endAddress - _startAddress + 1;
            string resolvedPath = _machineBuilder.ResolvePath(filename);

            Logger.Log($"[ROM] Loading {_name}", Logger.LogLevel.Device);
            Logger.Log($"      Filename: {filename}", Logger.LogLevel.Device);
            Logger.Log($"      Resolved Path: {resolvedPath}", Logger.LogLevel.Device);
            Logger.Log($"      Target Address: ${_startAddress:X4}-${_endAddress:X4}", Logger.LogLevel.Device);
            Logger.Log($"      Allocated Size: {size} bytes ({size / 1024.0:F2} KB)", Logger.LogLevel.Device);

            if (!File.Exists(resolvedPath))
            {
                Logger.Log($"[ROM] WARNING: ROM file not found: {resolvedPath} — using 0xFF-filled ROM for {_name}", Logger.LogLevel.Warning);
                byte[] emptyData = new byte[size];
                for (int i = 0; i < emptyData.Length; i++) emptyData[i] = 0xFF;
                _machineBuilder.TrackFastMemory(_startAddress, _endAddress, emptyData, isReadOnly: true, _name);
                return new MemoryBuilder(_machineBuilder);
            }

            byte[] data = File.ReadAllBytes(resolvedPath);
            Logger.Log($"      File Size: {data.Length} bytes ({data.Length / 1024.0:F2} KB)", Logger.LogLevel.Device);

            if (data.Length != (int)size)
            {
                Logger.Log($"[ROM] WARNING: ROM file size ({data.Length}) does not match region ({size}) for {_name} — resizing", Logger.LogLevel.Warning);
                byte[] resizedData = new byte[size];
                for (int i = 0; i < resizedData.Length; i++) resizedData[i] = 0xFF;
                int copySize = (int)Math.Min(data.Length, size);
                Array.Copy(data, 0, resizedData, 0, copySize);
                _machineBuilder.TrackFastMemory(_startAddress, _endAddress, resizedData, isReadOnly: true, _name);
            }
            else
            {
                _machineBuilder.TrackFastMemory(_startAddress, _endAddress, data, isReadOnly: true, _name);
            }

            return new MemoryBuilder(_machineBuilder);
        }

        /// <summary>
        /// Pre-load ROM contents as an overlay that can be switched off, as for the ROM at 0 of a CP/M
        /// machine that an I/O port write takes away. <see cref="MachineBuilder.Build"/> installs it on the bus.
        /// </summary>
        /// <param name="data">
        /// The ROM.
        /// </param>
        /// <param name="enabledAtBoot">
        /// Whether the overlay starts enabled.
        /// </param>
        /// <param name="dropsWrites">
        /// False when a write into the range reaches the memory underneath, which is usual; true when the
        /// board does not select that memory while the ROM is there, so the write is lost.
        /// </param>
        /// <returns>
        /// The memory words of the builder.
        /// </returns>
        public MemoryBuilder LoadArrayAsOverlay(byte[] data, bool enabledAtBoot = true, bool dropsWrites = false)
        {
            // Overlays aren't in the fast-memory-range list — they need to go
            // through SystemBus.InstallOverlay which happens post-Build. Track
            // on the machine builder and install after the bus is created.
            _machineBuilder.TrackOverlay(_startAddress, _endAddress, data, readOnly: true, _name, enabledAtBoot, dropsWrites);
            return new MemoryBuilder(_machineBuilder);
        }
    }
}
