//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// An ATA / IDE channel's one trace: the bus activity window's source and the recorder the
    /// <c>bus.*</c> commands and the MCP tools use. Every task-file register access and every
    /// word over the data port, named by the drive selected at the time.
    /// </summary>
    /// <remarks>
    /// <para>For the window: one position per task-file register (Data through Status/Command),
    /// an <see cref="BusActivityKind.IoRead"/> or <see cref="BusActivityKind.IoWrite"/> sample per
    /// register access, a <see cref="BusActivityKind.Data"/> sample per word over the data port,
    /// and a <see cref="BusActivityKind.Command"/> sample for a write to the Command register.</para>
    /// <para>For the trace, each record has Address = the register offset (0 = data port, 7 =
    /// Status on a read and Command on a write), Value = the byte (or the whole word for the data
    /// port), Kind = <see cref="BusActivityKind.IoRead"/> or <see cref="BusActivityKind.IoWrite"/>
    /// (a data word keeps its direction), or <see cref="BusActivityKind.Command"/> for a Command
    /// write, and Member = the selected drive, 0 (master) or 1 (slave).</para>
    /// <para>Built on the channel's shareable <see cref="AtaBus.OnBusActivity"/> event, joined only
    /// while the trace records or a window watches (<see cref="TracedBusActivitySourceBase"/>).
    /// The control block register is position 8: Device Control on a write, Alternate Status on
    /// a read (ATA-3, X3T13/2008D revision 7b, 5.2.7 and 5.2.1); a Device Control write is read
    /// as its SRST and nIEN bits.</para>
    /// </remarks>
    public sealed class AtaBusActivitySource : TracedBusActivitySourceBase
    {
        /// <summary>The task file's eight registers, then the control block register.</summary>
        private const int RegisterCount = 9;

        /// <summary>The control block register's position.</summary>
        private const int ControlPosition = 8;

        // The filter's kinds, one bit each, never overlapping: a register read, a register
        // write (not the Command register), a word over the data port either way, a command.
        private const int KindRead = 1;
        private const int KindWrite = 2;
        private const int KindCommand = 4;
        private const int KindData = 8;
        private const int AllKindBits = KindRead | KindWrite | KindCommand | KindData;

        private readonly AtaBus _bus;
        private readonly AtaBusActivity _handler;
        private int _registerMask = 0x1FF;  // bit N = record register N
        private int _kindMask = AllKindBits;
        private int _driveMask = 3;         // bit 0 = master, bit 1 = slave

        /// <summary>Build the source over a channel.</summary>
        /// <param name="name">Picker name, normally "IDE".</param>
        /// <param name="bus">The channel.</param>
        public AtaBusActivitySource(string name, AtaBus bus)
            : base(name, "Register", RegisterCount,
                BusActivityKind.IoRead | BusActivityKind.IoWrite | BusActivityKind.Data | BusActivityKind.Command,
                ringCapacity: 4096)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnAccess;
        }

        /// <inheritdoc/>
        public override string FilterHelp =>
            "reg:<data, error, features, count, lba-low, lba-mid, lba-high, drive-head, status, command, control (Device Control and Alternate Status), or 0-8>  " +
            "kind:read,write,data,command (read and write are the task-file registers, data the data port)  drive:0,1 (master, slave). Example: kind:command";

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            switch (position)
            {
                case 0: return "Data";
                case 1: return "Error / Features";
                case 2: return "Sector count";
                case 3: return "LBA low";
                case 4: return "LBA mid";
                case 5: return "LBA high";
                case 6: return "Drive / head";
                case 7: return "Status / Command";
                case 8: return "Alternate status / Device control";
                default: return "register " + position;
            }
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            switch (sample.Kind)
            {
                case BusActivityKind.Command:
                    return "command 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
                case BusActivityKind.Data:
                    return "data word 0x" + sample.Value.ToString("X4", CultureInfo.InvariantCulture);
                case BusActivityKind.IoWrite:
                    return "write " + WriteName(sample.Position) + " = 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
                default:
                    return "read " + ReadName(sample.Position) + " = 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
            }
        }

        /// <inheritdoc/>
        public override string DescribeRecord(in BusTraceRecord record)
        {
            string drive = record.Member == 1 ? "slave:  " : "master: ";
            if (record.Kind == BusActivityKind.Command)
            {
                return drive + "command " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h ("
                    + AtaBusSniffer.DecodeCommand((byte)record.Value) + ")";
            }
            bool write = record.Kind == BusActivityKind.IoWrite;
            if (record.Address == 0)
            {
                return drive + (write ? "data out " : "data in  ") + record.Value.ToString("X4", CultureInfo.InvariantCulture) + "h";
            }
            string text = drive + (write ? "write " + WriteName(record.Address) : "read  " + ReadName(record.Address))
                + " = " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h";
            return write && record.Address == ControlPosition ? text + " (" + DeviceControlBits((byte)record.Value) + ")" : text;
        }

        /// <inheritdoc/>
        protected override void Hook()
        {
            _bus.OnBusActivity += _handler;
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.OnBusActivity -= _handler;
        }

        /// <inheritdoc/>
        protected override bool CheckTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            string[] values = term.Values;
            switch (term.Key)
            {
                case "reg":
                case "register":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (RegisterBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not an ATA register; use data, error, features, count, lba-low, lba-mid, lba-high, drive-head, status, command, control, or 0-8.";
                            return false;
                        }
                    }
                    return true;
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a kind the IDE channel records; use read, write, data or command.";
                            return false;
                        }
                    }
                    return true;
                case "drive":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (DriveBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a drive; use 0 (master) or 1 (slave).";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The IDE channel filter knows reg:, kind: and drive:; '" + term.Key + ":' is not one of them.";
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
        {
            int registers = 0x1FF;
            int kinds = AllKindBits;
            int drives = 3;
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm term = terms[i];
                string[] values = term.Values;
                int mask = 0;
                if (term.Key == "kind")
                {
                    for (int v = 0; v < values.Length; v++) mask |= KindBits(values[v]);
                    kinds &= mask;
                }
                else if (term.Key == "drive")
                {
                    for (int v = 0; v < values.Length; v++) mask |= DriveBits(values[v]);
                    drives &= mask;
                }
                else
                {
                    for (int v = 0; v < values.Length; v++) mask |= RegisterBits(values[v]);
                    registers &= mask;
                }
            }
            _registerMask = registers;
            _kindMask = kinds;
            _driveMask = drives;
        }

        /// <summary>One register or data-port access. Emulation thread.</summary>
        /// <param name="register">Which register.</param>
        /// <param name="value">Byte, or the full word for the data port.</param>
        /// <param name="isWrite">Direction.</param>
        private void OnAccess(AtaRegister register, ushort value, bool isWrite)
        {
            int offset = (byte)register;
            // Offset 7 is Status on a read and Command on a write; only the write is a command.
            bool command = isWrite && offset == 7;

            if (IsTracing)
            {
                int kindBit = offset == 0 ? KindData : command ? KindCommand : isWrite ? KindWrite : KindRead;
                int drive = _bus.SelectedDriveNumber;
                if ((_kindMask & kindBit) != 0 && (_registerMask & (1 << offset)) != 0 && (_driveMask & (1 << drive)) != 0)
                {
                    BusActivityKind kind = command ? BusActivityKind.Command : isWrite ? BusActivityKind.IoWrite : BusActivityKind.IoRead;
                    Record((uint)offset, value, kind, drive);
                }
            }

            ulong position = (ulong)offset;
            if (register == AtaRegister.Data)
            {
                Show(position, BusActivityKind.Data, value);
            }
            else if (command)
            {
                Show(position, BusActivityKind.Command, value);
            }
            else
            {
                Show(position, isWrite ? BusActivityKind.IoWrite : BusActivityKind.IoRead, value);
            }
        }

        // The register bits a filter word names; a register with two names on its two sides
        // (Error / Features, Status / Command) has one offset.
        private static int RegisterBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "data": return 1 << 0;
                case "error":
                case "features": return 1 << 1;
                case "count":
                case "sector-count": return 1 << 2;
                case "lba-low":
                case "sector": return 1 << 3;
                case "lba-mid":
                case "cylinder-low": return 1 << 4;
                case "lba-high":
                case "cylinder-high": return 1 << 5;
                case "drive-head":
                case "device": return 1 << 6;
                case "status":
                case "command": return 1 << 7;
                case "control":
                case "device-control":
                case "alt-status":
                case "alternate-status": return 1 << ControlPosition;
            }
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < RegisterCount)
            {
                return 1 << n;
            }
            return 0;
        }

        // The kind bit a filter word names.
        private static int KindBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "read": return KindRead;
                case "write": return KindWrite;
                case "command": return KindCommand;
                case "data": return KindData;
                default: return 0;
            }
        }

        // The drive bits a filter word names.
        private static int DriveBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "0":
                case "master": return 1;
                case "1":
                case "slave": return 2;
                default: return 0;
            }
        }

        /// <summary>Register name on the read side.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string ReadName(ulong position)
        {
            switch (position)
            {
                case 1: return "Error";
                case 7: return "Status";
                case 8: return "Alternate Status";
                default: return ShortName(position);
            }
        }

        /// <summary>Register name on the write side.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string WriteName(ulong position)
        {
            switch (position)
            {
                case 1: return "Features";
                case 7: return "Command";
                case 8: return "Device Control";
                default: return ShortName(position);
            }
        }

        /// <summary>Register name shared by both directions.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string ShortName(ulong position)
        {
            switch (position)
            {
                case 0: return "Data";
                case 2: return "Sector count";
                case 3: return "LBA low";
                case 4: return "LBA mid";
                case 5: return "LBA high";
                case 6: return "Drive / head";
                default: return "register " + position;
            }
        }

        /// <summary>
        /// A Device Control byte in words (ATA-3, X3T13/2008D revision 7b, 5.2.7): bit 2 SRST, the
        /// software reset, held while it is one; bit 1 nIEN, the device interrupt enabled when it is
        /// zero. Bit 0 shall be written as zero and bits 7-3 are reserved; a one in them is named.
        /// </summary>
        /// <param name="value">The byte written.</param>
        /// <returns>The words.</returns>
        private static string DeviceControlBits(byte value)
        {
            string text = (value & 0x04) != 0 ? "SRST, software reset held; " : string.Empty;
            text += (value & 0x02) != 0 ? "nIEN, interrupt disabled" : "interrupt enabled";
            if ((value & 0x01) != 0) text += "; bit 0 set, which shall be zero";
            if ((value & 0xF8) != 0) text += "; reserved bits " + (value & 0xF8).ToString("X2", CultureInfo.InvariantCulture) + "h set";
            return text;
        }
    }
}
