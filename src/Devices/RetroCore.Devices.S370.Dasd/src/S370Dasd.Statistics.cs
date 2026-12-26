//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// The usage counters: Read and Reset Buffered Log, and the unit check that hands them over
    /// when one of them is full.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> 3830-1 GA26-1592-5 pages 50, 73, 97 (Figure 32); 3830-2 GA26-1617-5
    /// pages 49, 99; 3880 GA26-1661-9 page 4-64 and the format 6 pages of each drive: 3330 page
    /// 8-22, 3350 page 9-23, 3340 page 10-22, 3375 page 11-24, 3380 page 12-30; 3990 Memorex
    /// 3890-2 page 3-44 and SVA reference pages 48, 182-194 (exception class 6).</para>
    /// <para><b>The level.</b> GA26-1592-5 page 73: when a counter reaches its preset level the
    /// next START I/O gets unit check, and Sense transfers and resets the counters. No manual
    /// gives the level; CHOSEN: half of what the counter holds.</para>
    /// </remarks>
    public sealed partial class S370Dasd
    {
        // Cylinder moves (3330, 3375, 3380 and 3390 count these, the others Seek commands).
        private ushort _accessMoves;
        private bool _statisticsDue;
        private bool _senseIsStatistics;

        // CHOSEN levels, see the remarks.
        private const uint BytesLevel = 0x80000000;
        private const ushort SeekLevel = 0x8000;

        /// <summary>Gets a value indicating whether the control unit keeps usage counters (the 2314 and 2841 do not).</summary>
        private bool HasStatistics => !_profile.IsSixByteSense;

        /// <summary>Gets a value indicating whether the log counts cylinder moves instead of Seek commands.</summary>
        private bool CountsAccessMoves => Is3990 || (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 && (_profile.DeviceType == 0x3330 || _profile.DeviceType == 0x3375 || _profile.DeviceType == 0x3380));

        /// <summary>Add key and data bytes read or searched to the usage counter (Figure 32 bytes 8-11).</summary>
        private void CountBytes(int n)
        {
            if (!HasStatistics) return;
            uint sum = unchecked(_bytesReadOrSearched + (uint)n);
            _bytesReadOrSearched = sum < _bytesReadOrSearched ? uint.MaxValue : sum;
            if (_bytesReadOrSearched >= BytesLevel) _statisticsDue = true;
        }

        private void CountSeekCommand()
        {
            if (!HasStatistics) return;
            if (_seekCount != ushort.MaxValue) _seekCount++;
            if (_seekCount >= SeekLevel && !CountsAccessMoves) _statisticsDue = true;
        }

        private void CountAccessMove()
        {
            if (!HasStatistics) return;
            if (_accessMoves != ushort.MaxValue) _accessMoves++;
            if (_accessMoves >= SeekLevel && CountsAccessMoves) _statisticsDue = true;
        }

        /// <summary>At the first command of a chain: the unit check that hands over full counters.</summary>
        private bool StatisticsUnitCheck(byte code, out S370UnitStatus status)
        {
            status = S370UnitStatus.None;
            if (!_statisticsDue || code == S370DasdCommand.Sense || code == S370DasdCommand.ReadAndResetBufferedLog || _image == null) return false;
            _statisticsDue = false;
            BuildStatistics(_sense);
            _senseIsStatistics = true;
            status = S370UnitStatus.UnitCheck;
            return true;
        }

        private void ResetStatistics()
        {
            _bytesReadOrSearched = 0;
            _seekCount = 0;
            _accessMoves = 0;
            _statisticsDue = false;
            _senseIsStatistics = false;
        }

        private S370UnitStatus DoReadBufferedLog(IS370DataPath data)
        {
            // Page 50: 24 bytes of usage or error information, counters reset after the
            // transfer. 3990: 32 bytes (Memorex 3890-2 page 3-44).
            Span<byte> log = stackalloc byte[32];
            BuildStatistics(log);
            Put(data, log.Slice(0, _profile.SenseLength));
            ResetStatistics();
            if (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 || Is3990)
            {
                // GA26-1661-9 page 4-64, Memorex page 3-44: orientation is reset.
                _orient = Orientation.Lost;
            }

            return CeDe;
        }

        /// <summary>The usage log in the sense layout of the control unit and drive.</summary>
        /// <param name="log">32 bytes.</param>
        private void BuildStatistics(Span<byte> log)
        {
            log.Clear();
            ushort seeks = CountsAccessMoves ? _accessMoves : _seekCount;
            if (Is3990)
            {
                // SVA reference pages 182-194, exception class 6: byte 2 storage control type 06,
                // byte 4 device, byte 5 device type code, byte 6 bit 1 device valid with format 1,
                // bytes 8-9 motion seeks, byte 22 bits 0-3 the class, byte 23 channel A (0), byte
                // 26 bit 6 "add the record to the system exception report", bytes 28-31 the bytes
                // read or searched. The time of day, maker and serial bytes are not known: zero.
                log[2] = 0x06;
                log[4] = (byte)_profile.PhysicalDrive;
                log[5] = Characteristics()[11];
                log[6] = 0x41;
                log[8] = (byte)(seeks >> 8);
                log[9] = (byte)seeks;
                log[22] = 0x60;
                log[26] = 0x02;
                PutBytesCount(log.Slice(28, 4));
                return;
            }

            // Layout: sense format 6 (Figure 32, page 97); bytes 0-7 as for every sense format
            // (page 86): byte 2 bit 3 environmental data present, bytes 4-6 the drive and seek
            // address, byte 7 format 6 (Figure 26 lists no format 6 message).
            Span<byte> kept = stackalloc byte[3];
            _sense.AsSpan(4, 3).CopyTo(kept);
            FillDeviceBytes();
            byte b4 = _sense[4];
            byte b5 = _sense[5];
            byte b6 = _sense[6];
            kept.CopyTo(_sense.AsSpan(4, 3));
            log[2] = 0x10;
            log[4] = b4;
            log[5] = b5;
            log[6] = b6;

            // 3880: message 8, "offload" of the counters (pages 8-22, 9-23, 10-22, 11-24), on a
            // 3380 the bytes read counter of channel A (page 12-30).
            log[7] = (byte)(_profile.ControlUnit == S370DasdControlUnit.Ibm3880 ? 0x68 : 0x60);

            // Bytes 8-11: bytes processed in read or search operations, key and data areas only.
            PutBytesCount(log.Slice(8, 4));

            // Bytes 12-15 (correctable / retried data errors), 19 (seek errors) and 20-23
            // (overruns) stay zero: the emulated drive and channel have no such errors.
            // Bytes 16-17: Seek commands processed, or access moves (see CountsAccessMoves).
            log[16] = (byte)(seeks >> 8);
            log[17] = (byte)seeks;

            // Byte 18 bit 0 = 0: bytes 20-23 pertain to interfaces A and B. Chosen: the drive
            // is on interface A (no two-channel switch is modeled).
        }

        private void PutBytesCount(Span<byte> into)
        {
            into[0] = (byte)(_bytesReadOrSearched >> 24);
            into[1] = (byte)(_bytesReadOrSearched >> 16);
            into[2] = (byte)(_bytesReadOrSearched >> 8);
            into[3] = (byte)_bytesReadOrSearched;
        }
    }
}
