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

namespace RetroCore.SystemBus.Banking
{
    /// <summary>
    /// Fluent builder for a bankable ROM. Called from
    /// <see cref="ROMBuilder.WithBankController"/>. Chain <see cref="DefineBank"/>
    /// once per bank, then <see cref="AddressMappingBuilder.At"/> /
    /// <see cref="AddressMappingBuilder.Offset"/> to describe the CPU↔ROM
    /// address mapping per bank, then <see cref="LoadArray"/> or
    /// <see cref="LoadFile"/> to supply the ROM data.
    ///
    /// <code>
    /// .ROM("Dragon64_ROM")
    ///     .WithBankController(samChip, regionName: "ROM")
    ///         .DefineBank(0, "32K_Mode")
    ///             .At(0x8000, 0xBFFF)
    ///             .At(0xFFF0, 0xFFFF).Offset(0x3FF0)
    ///         .DefineBank(1, "64K_Mode")
    ///             .At(0xC000, 0xFFFF)
    ///     .LoadArray(data);
    /// </code>
    /// </summary>
    public class BankControllerBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly IBankController _controller;
        private readonly string _regionName;
        private readonly string _romName;
        private readonly BankableDeviceInfo _deviceInfo;

        internal BankControllerBuilder(MachineBuilder machineBuilder, IBankController controller, string regionName, string romName)
        {
            _machineBuilder = machineBuilder;
            _controller = controller;
            _regionName = regionName;
            _romName = romName;
            _deviceInfo = new BankableDeviceInfo(controller, romName, regionName, Array.Empty<byte>());
        }

        /// <summary>Declare a new bank with the supplied ID and name.</summary>
        public BankDefinitionBuilder DefineBank(int id, string name)
        {
            BankDefinition bankDef = new BankDefinition(id, name);
            _deviceInfo.AddBank(bankDef);
            Logger.Log($"[BankController] Defining bank {id} '{name}' for region '{_regionName}'", Logger.LogLevel.Device);
            return new BankDefinitionBuilder(this, bankDef);
        }

        /// <summary>Supply the ROM data and register the bankable device with the machine builder.</summary>
        public MemoryBuilder LoadArray(byte[] data)
        {
            Logger.Log($"[BankController] Loading {data.Length} bytes for '{_romName}' (region: {_regionName})", Logger.LogLevel.Device);
            BankableDeviceInfo deviceInfoWithData = new BankableDeviceInfo(_controller, _romName, _regionName, data);
            for (int i = 0; i < _deviceInfo.Banks.Count; i++)
            {
                deviceInfoWithData.AddBank(_deviceInfo.Banks[i]);
            }
            _machineBuilder.RegisterBankableROM(deviceInfoWithData);
            return new MemoryBuilder(_machineBuilder);
        }

        /// <summary>Load ROM data from a file (resolved through the machine builder's path resolver).</summary>
        public MemoryBuilder LoadFile(string filename)
        {
            string resolvedPath = _machineBuilder.ResolvePath(filename);
            Logger.Log($"[BankController] Loading ROM from file: {filename}", Logger.LogLevel.Device);
            Logger.Log($"      Resolved Path: {resolvedPath}", Logger.LogLevel.Device);

            if (!File.Exists(resolvedPath))
            {
                Logger.Log($"[BankController] ERROR: ROM file not found: {resolvedPath}", Logger.LogLevel.Error);
                throw new FileNotFoundException($"ROM file not found: {resolvedPath}");
            }

            byte[] data = File.ReadAllBytes(resolvedPath);
            Logger.Log($"      File Size: {data.Length} bytes ({data.Length / 1024.0:F2} KB)", Logger.LogLevel.Device);
            return LoadArray(data);
        }
    }

    /// <summary>Fluent helper for declaring a bank's address mappings — returned by <see cref="BankControllerBuilder.DefineBank"/>.</summary>
    public class BankDefinitionBuilder
    {
        private readonly BankControllerBuilder _parentBuilder;
        private readonly BankDefinition _bankDefinition;

        internal BankDefinitionBuilder(BankControllerBuilder parentBuilder, BankDefinition bankDefinition)
        {
            _parentBuilder = parentBuilder;
            _bankDefinition = bankDefinition;
        }

        /// <summary>Map a CPU address range to the ROM. Chain <see cref="AddressMappingBuilder.Offset"/> to specify a non-zero ROM offset, or <see cref="AddressMappingBuilder.At"/> to add another mapping, or <see cref="AddressMappingBuilder.LoadArray"/> to finalise.</summary>
        public AddressMappingBuilder At(uint cpuStart, uint cpuEnd) => new AddressMappingBuilder(this, cpuStart, cpuEnd);

        /// <summary>Declare another bank in the same region.</summary>
        public BankDefinitionBuilder DefineBank(int id, string name) => _parentBuilder.DefineBank(id, name);

        /// <summary>Finalise with ROM data from a byte array.</summary>
        public MemoryBuilder LoadArray(byte[] data) => _parentBuilder.LoadArray(data);

        /// <summary>Finalise with ROM data from a file.</summary>
        public MemoryBuilder LoadFile(string filename) => _parentBuilder.LoadFile(filename);

        internal void AddMapping(uint cpuStart, uint cpuEnd, uint romOffset)
        {
            _bankDefinition.AddMapping(cpuStart, cpuEnd, romOffset);
            Logger.Log($"      Bank {_bankDefinition.BankId} '{_bankDefinition.Name}': CPU ${cpuStart:X4}-${cpuEnd:X4} → ROM offset ${romOffset:X4}", Logger.LogLevel.Device);
        }
    }

    /// <summary>Fluent helper for chaining <c>.At(...)</c> mappings with optional <c>.Offset(...)</c>.</summary>
    public class AddressMappingBuilder
    {
        private readonly BankDefinitionBuilder _parentBuilder;
        private readonly uint _cpuStart;
        private readonly uint _cpuEnd;

        internal AddressMappingBuilder(BankDefinitionBuilder parentBuilder, uint cpuStart, uint cpuEnd)
        {
            _parentBuilder = parentBuilder;
            _cpuStart = cpuStart;
            _cpuEnd = cpuEnd;
        }

        /// <summary>Set a non-zero ROM offset for the current mapping and return to the bank builder.</summary>
        public BankDefinitionBuilder Offset(uint romOffset)
        {
            _parentBuilder.AddMapping(_cpuStart, _cpuEnd, romOffset);
            return _parentBuilder;
        }

        /// <summary>Finalise the current mapping at offset 0 and start another.</summary>
        public AddressMappingBuilder At(uint cpuStart, uint cpuEnd)
        {
            _parentBuilder.AddMapping(_cpuStart, _cpuEnd, 0);
            return new AddressMappingBuilder(_parentBuilder, cpuStart, cpuEnd);
        }

        /// <summary>Finalise the current mapping and move to another bank.</summary>
        public BankDefinitionBuilder DefineBank(int id, string name)
        {
            _parentBuilder.AddMapping(_cpuStart, _cpuEnd, 0);
            return _parentBuilder.DefineBank(id, name);
        }

        /// <summary>Finalise the current mapping and load ROM data.</summary>
        public MemoryBuilder LoadArray(byte[] data)
        {
            _parentBuilder.AddMapping(_cpuStart, _cpuEnd, 0);
            return _parentBuilder.LoadArray(data);
        }

        /// <summary>Finalise the current mapping and load ROM from a file.</summary>
        public MemoryBuilder LoadFile(string filename)
        {
            _parentBuilder.AddMapping(_cpuStart, _cpuEnd, 0);
            return _parentBuilder.LoadFile(filename);
        }
    }
}
