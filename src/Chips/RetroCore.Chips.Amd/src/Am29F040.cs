//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Amd
{
    /// <summary>Gives the time of the machine the chip is in.</summary>
    /// <returns>Nanoseconds since the machine was made.</returns>
    public delegate long MachineTime();

    /// <summary>
    /// Am29F040B: 512 KB of flash memory in eight sectors of 64 KB, with the commands to program a byte
    /// and to erase a sector or the whole chip.
    /// </summary>
    /// <remarks>
    /// Source: AMD data sheet "Am29F040B, 4 Megabit (512 K x 8-Bit) CMOS 5.0 Volt-only, Uniform Sector
    /// Flash Memory", tables 1, 4 and 5 and the section "Write Operation Status".
    ///
    /// The chip has no interrupt and no pin that tells when it is ready: a program can only see its state by
    /// reading. It therefore needs no clock. It looks at the time of the machine at each access and works
    /// out how far an operation has come.
    ///
    /// Programming a byte takes 7 microseconds and erasing a sector 1 second, the typical times in the data
    /// sheet. No sector is protected.
    /// </remarks>
    [Chip(0,
        Name = "Am29F040B",
        Description = "Flash memory, 512 KB in eight sectors",
        Manufacturer = "Advanced Micro Devices",
        PartNumber = "Am29F040B")]
    public sealed class Am29F040 : ChipBase
    {
        /// <summary>The size of the memory.</summary>
        public const int Size = 0x80000;

        /// <summary>The size of one sector, the smallest part that can be erased.</summary>
        public const int SectorSize = 0x10000;

        /// <summary>What an autoselect read of address 0 gives: AMD.</summary>
        public const byte ManufacturerId = 0x01;

        /// <summary>What an autoselect read of address 1 gives.</summary>
        public const byte DeviceId = 0xA4;

        private const int SectorCount = Size / SectorSize;

        // Address lines A11 to A18 do not matter in the unlock writes (table 4, note 8).
        private const int CommandAddressMask = 0x7FF;
        private const int UnlockAddress1 = 0x555;
        private const int UnlockAddress2 = 0x2AA;
        private const byte UnlockData1 = 0xAA;
        private const byte UnlockData2 = 0x55;

        private const byte CommandReset = 0xF0;
        private const byte CommandAutoselect = 0x90;
        private const byte CommandProgram = 0xA0;
        private const byte CommandErase = 0x80;
        private const byte CommandChipErase = 0x10;
        private const byte CommandSectorErase = 0x30;
        private const byte CommandSuspend = 0xB0;
        private const byte CommandResume = 0x30;

        private const byte StatusNotData = 0x80;    // DQ7
        private const byte StatusToggle = 0x40;     // DQ6
        private const byte StatusTimeout = 0x20;    // DQ5
        private const byte StatusEraseStarted = 0x08; // DQ3
        private const byte StatusToggleErase = 0x04; // DQ2

        private const long ProgramTime = 7_000;
        private const long ProgramTimeLimit = 300_000;
        private const long SectorEraseWindow = 80_000;
        private const long SectorEraseTime = 1_000_000_000;

        private readonly byte[] _data = new byte[Size];
        private readonly MachineTime _time;

        private Step _step;
        private Operation _operation;
        private bool _autoselect;
        private bool _suspended;
        private byte _toggles;
        private byte _programData;
        private bool _programFails;
        private int _eraseSectors;      // one bit for each sector being erased or suspended
        private long _startsAt;
        private long _endsAt;
        private long _eraseLeft;
        private long _changes;

        /// <summary>Creates an erased chip.</summary>
        /// <param name="time">Gives the time of the machine.</param>
        /// <param name="name">The name of this chip on its board.</param>
        public Am29F040(MachineTime time, string name = "Am29F040B")
        {
            ArgumentNullException.ThrowIfNull(time);
            _time = time;
            Name = name;
            Array.Fill(_data, (byte)0xFF);
        }

        // How many writes of a command have come.
        private enum Step
        {
            Idle,
            Unlock1,
            Unlock2,
            ProgramData,
            Erase,
            EraseUnlock1,
            EraseUnlock2,
        }

        private enum Operation
        {
            None,
            Program,
            SectorErase,
            ChipErase,
        }

        /// <summary>Gets the memory itself, for loading an image and for saving it.</summary>
        public Span<byte> Data => _data;

        /// <summary>
        /// Gets how many times the memory was programmed or erased, for whoever saves it. A sector counts
        /// when its erasing is done.
        /// </summary>
        public long Changes
        {
            get
            {
                Settle();
                return _changes;
            }
        }

        /// <summary>
        /// Gets a value indicating whether a read of any address gives the byte stored there, and not a
        /// status or an identification.
        /// </summary>
        public bool IsReadingData
        {
            get
            {
                Settle();
                return _operation == Operation.None && !_autoselect && !_suspended;
            }
        }

        /// <summary>
        /// Puts the chip as it is after power-on: ready to be read. The stored bytes stay.
        /// </summary>
        public override void Reset()
        {
            _step = Step.Idle;
            _operation = Operation.None;
            _autoselect = false;
            _suspended = false;
            _eraseSectors = 0;
            _toggles = 0;
            _programFails = false;
        }

        /// <summary>Reads as the processor does. A read of the status flips its toggle bits.</summary>
        /// <param name="address">The address in the chip.</param>
        /// <returns>The byte stored, the status, or the identification.</returns>
        public byte Read(int address)
        {
            address &= Size - 1;
            Settle();
            if (_operation != Operation.None)
            {
                return ReadStatus(address);
            }
            if (_suspended && IsErasing(address))
            {
                // Erase suspended (table 5): DQ7 is 1, DQ6 stands still, DQ2 toggles.
                _toggles ^= StatusToggleErase;
                return (byte)(StatusNotData | (_toggles & StatusToggleErase));
            }
            if (_autoselect)
            {
                return (address & 3) switch
                {
                    0 => ManufacturerId,
                    1 => DeviceId,
                    _ => 0,     // 2: the sector is not protected
                };
            }
            return _data[address];
        }

        /// <summary>Writes one byte of a command. No write changes the memory by itself.</summary>
        /// <param name="address">The address in the chip.</param>
        /// <param name="value">The byte.</param>
        public void Write(int address, byte value)
        {
            address &= Size - 1;
            Settle();
            if (_operation != Operation.None)
            {
                WriteWhileBusy(address, value);
                return;
            }
            if (_step == Step.ProgramData)
            {
                _step = Step.Idle;
                StartProgram(address, value);
                return;
            }
            if (value == CommandReset)
            {
                _step = Step.Idle;
                _autoselect = false;
                return;
            }

            bool atFirst = (address & CommandAddressMask) == UnlockAddress1;
            bool atSecond = (address & CommandAddressMask) == UnlockAddress2;
            switch (_step)
            {
                case Step.Idle when _suspended && value == CommandResume:
                    ResumeErase();
                    return;
                case Step.Idle when atFirst && value == UnlockData1:
                    _step = Step.Unlock1;
                    return;
                case Step.Unlock1 when atSecond && value == UnlockData2:
                    _step = Step.Unlock2;
                    return;
                case Step.Unlock2 when atFirst && value == CommandAutoselect:
                    _step = Step.Idle;
                    _autoselect = true;
                    return;
                case Step.Unlock2 when atFirst && value == CommandProgram:
                    _step = Step.ProgramData;
                    return;
                case Step.Unlock2 when atFirst && value == CommandErase && !_suspended:
                    _step = Step.Erase;
                    return;
                case Step.Erase when atFirst && value == UnlockData1:
                    _step = Step.EraseUnlock1;
                    return;
                case Step.EraseUnlock1 when atSecond && value == UnlockData2:
                    _step = Step.EraseUnlock2;
                    return;
                case Step.EraseUnlock2 when value == CommandSectorErase:
                    _step = Step.Idle;
                    _autoselect = false;
                    _eraseSectors = 0;
                    _operation = Operation.SectorErase;
                    AddSector(address);
                    return;
                case Step.EraseUnlock2 when atFirst && value == CommandChipErase:
                    _step = Step.Idle;
                    _autoselect = false;
                    _eraseSectors = (1 << SectorCount) - 1;
                    _operation = Operation.ChipErase;
                    _startsAt = _time();
                    _endsAt = _startsAt + (SectorCount * SectorEraseTime);
                    return;
                default:
                    // A wrong address or byte puts the chip back to reading ("Command Definitions").
                    _step = Step.Idle;
                    _autoselect = false;
                    return;
            }
        }

        private void WriteWhileBusy(int address, byte value)
        {
            if (_operation == Operation.Program)
            {
                // Only after the time limit does the chip listen, and only to the reset command.
                if (_programFails && _time() >= _endsAt && value == CommandReset)
                {
                    _operation = Operation.None;
                }
                return;
            }
            if (_operation != Operation.SectorErase)
            {
                return;
            }
            bool started = _time() >= _startsAt;
            if (value == CommandSuspend)
            {
                _eraseLeft = _endsAt - Math.Max(_time(), _startsAt);
                _operation = Operation.None;
                _suspended = true;
            }
            else if (!started && value == CommandSectorErase)
            {
                AddSector(address);
            }
            else if (!started)
            {
                // Anything else in the 80 microseconds puts the chip back to reading. The sectors keep what
                // they held: nothing has been erased yet.
                _operation = Operation.None;
            }
        }

        private void StartProgram(int address, byte value)
        {
            _autoselect = false;
            if (_suspended && IsErasing(address))
            {
                return;
            }
            // Programming can only turn a 1 into a 0. Asking for the opposite runs into the time limit.
            byte result = (byte)(_data[address] & value);
            _data[address] = result;
            _changes++;
            _programData = value;
            _programFails = result != value;
            _operation = Operation.Program;
            _startsAt = _time();
            _endsAt = _startsAt + (_programFails ? ProgramTimeLimit : ProgramTime);
        }

        private void AddSector(int address)
        {
            _eraseSectors |= 1 << (address / SectorSize);
            _startsAt = _time() + SectorEraseWindow;
            _endsAt = _startsAt + (System.Numerics.BitOperations.PopCount((uint)_eraseSectors) * SectorEraseTime);
        }

        private void ResumeErase()
        {
            _suspended = false;
            _operation = Operation.SectorErase;
            _startsAt = _time();
            _endsAt = _startsAt + _eraseLeft;
        }

        private bool IsErasing(int address) => (_eraseSectors & (1 << (address / SectorSize))) != 0;

        // Ends an operation whose time has passed.
        private void Settle()
        {
            if (_operation == Operation.None || _time() < _endsAt)
            {
                return;
            }
            if (_operation == Operation.Program)
            {
                if (!_programFails)
                {
                    _operation = Operation.None;
                }
                return;
            }
            for (int sector = 0; sector < SectorCount; sector++)
            {
                if ((_eraseSectors & (1 << sector)) != 0)
                {
                    Array.Fill(_data, (byte)0xFF, sector * SectorSize, SectorSize);
                }
            }
            _changes++;
            _eraseSectors = 0;
            _operation = Operation.None;
        }

        // Table 5. The bits it does not name read 0 here; the data sheet does not say what they are.
        private byte ReadStatus(int address)
        {
            _toggles ^= StatusToggle;
            int status = _toggles & StatusToggle;
            if (_operation == Operation.Program)
            {
                status |= ~_programData & StatusNotData;
                if (_programFails && _time() >= _endsAt)
                {
                    status |= StatusTimeout;
                }
                return (byte)status;
            }
            if (_time() >= _startsAt)
            {
                status |= StatusEraseStarted;
            }
            if (IsErasing(address))
            {
                _toggles ^= StatusToggleErase;
                status |= _toggles & StatusToggleErase;
            }
            return (byte)status;
        }
    }
}
