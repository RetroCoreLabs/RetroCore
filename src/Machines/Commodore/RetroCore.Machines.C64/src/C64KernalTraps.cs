//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Buses.IEC;
using RetroCore.CPU.MOS6502;
using RetroCore.Devices.IEC;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// The fast way to load and save: when a program calls LOAD ($FFD5) or SAVE ($FFD8) of the KERNAL for
    /// a disk drive with a disk in it, the file goes straight between the disk image and memory, and the
    /// KERNAL routine returns as if it had done the work over the serial bus.
    /// </summary>
    /// <remarks>
    /// The two entries themselves are watched, not the pointer at $0330 they jump through, so it works
    /// whatever that pointer holds. Anything the traps do not handle (tape, an empty drive, VERIFY) runs
    /// in the real KERNAL, which then gives its own error, such as DEVICE NOT PRESENT.
    /// </remarks>
    internal sealed class C64KernalTraps
    {
        private const ushort LoadEntry = 0xFFD5;
        private const ushort SaveEntry = 0xFFD8;

        // Error numbers the KERNAL returns in A.
        private const byte FileNotFound = 4;
        private const byte WriteError = 5;

        // What the KERNAL's own LOAD leaves behind, measured 2026-12-27 on this machine with the genuine
        // KERNAL and a LOAD over the serial bus; the autostart/defaults program of the C64 test collection
        // holds the same two chip values from a real C64.
        private const byte EndOfFile = 0x40;            // ST: the last byte came with end-of-file
        private const byte TalkChannel = 0x60;          // SA: the KERNAL reads the file on channel 0
        private const uint BusTimerHigh = 0xDC07;       // timer B of CIA 1 times the serial bus
        private const byte BusTimeout = 0x04;           // 1024 cycles
        private const uint SerialPort = 0xDD00;
        private const byte SerialLinesFree = 0x07;      // the VIC bank bits stay, ATN, CLK and DATA are let go

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly IECBus _serialBus;
        private readonly C64IoBlock _io;
        private readonly IecDriveBay _drives;
        private readonly IecRealRomDrives _realRomDrives;
        private readonly int _firstDevice;

        internal C64KernalTraps(C64Board board, IecDriveBay drives, IecRealRomDrives realRomDrives, int firstDevice)
        {
            _bus = board.Bus;
            _cpu = board.Cpu;
            _serialBus = board.SerialBus;
            _io = board.IoBlock;
            _drives = drives;
            _realRomDrives = realRomDrives;
            _firstDevice = firstDevice;
            _cpu.RegisterPcTrap(LoadEntry, Load);
            _cpu.RegisterPcTrap(SaveEntry, Save);
        }

        /// <summary>
        /// Gets or sets a value indicating whether the traps work. When off, every file goes over the
        /// serial bus, bit by bit.
        /// </summary>
        internal bool Enabled { get; set; } = true;

        // LOAD. On entry A = 0 for LOAD, 1 for VERIFY, and X/Y the address to load to. On return X/Y and
        // $AE/$AF hold the address after the last byte, and carry is clear.
        // Returns true when the call was handled here, false to let the KERNAL do it.
        private bool Load()
        {
            if (!Enabled || !TryGetDrive(out IECDiskDrive drive) || _cpu.Registers.State.A != 0)
            {
                return false;
            }

            string name = ReadFileName();
            byte device = Read(C64KernalZeroPage.DeviceNumber);
            byte[]? file = null;                    // no name: an error, as below
            if (name.Length > 0)
            {
                file = name[0] == '$' ? drive.GetDirectoryProgram() : drive.GetFile(name);
            }
            if (file == null || file.Length < 2)
            {
                // Also a LOAD that failed is said in the bus trace: no bit moved on the bus.
                _serialBus.NoteShortcut(IecShortcut.Load, device, name, 0, "FILE NOT FOUND");
                ReturnError(FileNotFound);
                return true;
            }

            // Secondary address 0 loads where the caller says (BASIC: $0801); any other loads where the
            // first two bytes of the file say.
            int start = Read(C64KernalZeroPage.SecondaryAddress) == 0
                ? _cpu.Registers.State.X | (_cpu.Registers.State.Y << 8)
                : file[0] | (file[1] << 8);
            int length = file.Length - 2;
            for (int i = 0; i < length; i++)
            {
                _bus.WriteMemory((uint)((start + i) & 0xFFFF), file[2 + i]);
            }
            int end = (start + length) & 0xFFFF;

            // Without this the bus trace shows a LOAD that did nothing on the serial bus.
            _serialBus.NoteShortcut(IecShortcut.Load, device, name, length, string.Empty);

            C64ProgramLoader.WritePointer(_bus, C64KernalZeroPage.LoadEnd, end);
            _cpu.Registers.State.X = (byte)end;
            _cpu.Registers.State.Y = (byte)(end >> 8);
            LeaveAsTheKernalDoes();
            _cpu.Registers.State.C = false;
            ReturnToCaller();
            return true;
        }

        // SAVE. On entry A = the zero-page address of a pointer to the first byte, and X/Y = the address
        // after the last byte (C64 Programmer's Reference Guide).
        private bool Save()
        {
            // With no file name the KERNAL gives its own error, MISSING FILE NAME.
            if (!Enabled || !TryGetDrive(out IECDiskDrive drive) || Read(C64KernalZeroPage.FileNameLength) == 0)
            {
                return false;
            }

            string name = ReadFileName();
            byte device = Read(C64KernalZeroPage.DeviceNumber);
            byte pointer = _cpu.Registers.State.A;
            int start = Read(pointer) | (Read((byte)(pointer + 1)) << 8);
            int end = _cpu.Registers.State.X | (_cpu.Registers.State.Y << 8);
            if (end < start)
            {
                _serialBus.NoteShortcut(IecShortcut.Save, device, name, 0, "WRITE ERROR");
                ReturnError(WriteError);
                return true;
            }

            // The file starts with its load address.
            byte[] file = new byte[end - start + 2];
            file[0] = (byte)start;
            file[1] = (byte)(start >> 8);
            for (int i = 2; i < file.Length; i++)
            {
                file[i] = Read((uint)((start + i - 2) & 0xFFFF));
            }

            if (!drive.SaveFile(name, file))        // the disk is full or write protected
            {
                _serialBus.NoteShortcut(IecShortcut.Save, device, name, 0, "WRITE ERROR");
                ReturnError(WriteError);
                return true;
            }

            // The file went to the disk without a bit on the serial bus: say so in the bus trace.
            _serialBus.NoteShortcut(IecShortcut.Save, device, name, file.Length - 2, string.Empty);
            ReturnSuccess();
            return true;
        }

        // Programs look at these after a LOAD: BASIC at ST, and one that talks to the drive itself needs
        // the clock line let go, which the KERNAL holds low from its reset until its first use of the bus.
        private void LeaveAsTheKernalDoes()
        {
            _bus.WriteMemory(C64KernalZeroPage.Status, EndOfFile);
            _bus.WriteMemory(C64KernalZeroPage.SecondaryAddress, TalkChannel);
            if (_io.Mode == C64IoMode.Io)       // else these addresses are memory
            {
                _bus.WriteMemory(BusTimerHigh, BusTimeout);
                _bus.WriteMemory(SerialPort, (byte)(Read(SerialPort) & SerialLinesFree));
            }
        }

        private byte Read(uint address) => _bus.ReadMemory(address);

        private bool TryGetDrive(out IECDiskDrive drive)
        {
            int unit = Read(C64KernalZeroPage.DeviceNumber) - _firstDevice;
            // A drive that runs its own ROM is asked over the bus. The bay may still hold the built-in
            // drive that sat there before, with its disk, so HasDisk alone would answer for the wrong one.
            if (_drives.IsValidUnit(unit) && !_realRomDrives.Holds(unit) && _drives.Drives[unit].HasDisk)
            {
                drive = _drives.Drives[unit];
                return true;
            }
            drive = null!;
            return false;
        }

        private string ReadFileName()
        {
            int length = Read(C64KernalZeroPage.FileNameLength);
            int start = Read(C64KernalZeroPage.FileNamePointer) | (Read(C64KernalZeroPage.FileNamePointer + 1) << 8);
            StringBuilder name = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                name.Append((char)Read((uint)((start + i) & 0xFFFF)));
            }
            return name.ToString();
        }

        private void ReturnSuccess()
        {
            _bus.WriteMemory(C64KernalZeroPage.Status, 0x00);
            _cpu.Registers.State.C = false;
            ReturnToCaller();
        }

        private void ReturnError(byte error)
        {
            _cpu.Registers.State.C = true;
            _cpu.Registers.State.A = error;
            ReturnToCaller();
        }

        // What RTS does: the return address on the stack points at the last byte of the JSR.
        private void ReturnToCaller()
        {
            byte stack = _cpu.Registers.State.SP;
            int low = Read(0x0100u | (byte)(stack + 1));
            int high = Read(0x0100u | (byte)(stack + 2));
            _cpu.Registers.State.SP = (byte)(stack + 2);
            _cpu.Registers.State.PC = (ushort)(((high << 8) | low) + 1);
        }
    }
}
