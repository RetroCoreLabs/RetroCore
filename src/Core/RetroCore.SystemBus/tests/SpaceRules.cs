//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The rules of one <see cref="MemorySpace"/> written out in the simplest way, as <see cref="BusRules"/> does for
    /// the flat bus: every access walks the ranges and then the devices in the order they were installed.
    /// </summary>
    internal sealed class SpaceRules
    {
        public readonly List<FastMemoryRange> Ranges = new List<FastMemoryRange>();
        public readonly List<RuleChip> Devices = new List<RuleChip>();
        public bool BigEndian;
        public byte Default;
        public UnmappedAccessCallback? Unmapped;
        public UnmappedSizedAccessCallback? UnmappedSized;
        public AccessAdmissionCallback? Admission;
        public WrongWidthAccessCallback? WrongWidth;
        public IOPortLogHandler? Traced;
        public bool IsTraced;

        // The bytes of the value stand in the order of the byte order.
        public uint Read(uint address, int width)
        {
            byte[] bytes = new byte[width];
            Move(address, bytes, false);
            return Value(bytes);
        }

        public void Write(uint address, int width, uint value)
        {
            byte[] bytes = new byte[width];
            Split(value, bytes);
            Move(address, bytes, true);
        }

        public byte Peek(uint address)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address >= range.StartAddress && address <= range.EndAddress) return range.Read(address);
            }
            return DeviceAt(address)?.PeekByte(address) ?? Default;
        }

        // What a listener is told answers an address.
        public string NameAt(uint address, bool isWrite)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address >= range.StartAddress && address <= range.EndAddress) return isWrite && range.IsReadOnly ? "rom-dropped" : "ram";
            }
            return "mapper";
        }

        private uint Value(byte[] bytes)
        {
            uint value = 0;
            for (int i = 0; i < bytes.Length; i++) value |= (uint)bytes[i] << 8 * (BigEndian ? bytes.Length - 1 - i : i);
            return value;
        }

        private void Split(uint value, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(value >> 8 * (BigEndian ? bytes.Length - 1 - i : i));
        }

        private void Move(uint address, byte[] bytes, bool isWrite)
        {
            int width = bytes.Length;
            if (MoveInRange(address, bytes, isWrite)) return;
            if (!isWrite) Array.Fill(bytes, Default);
            if (Admission != null && !Admission(address, 0, width, !isWrite))
            {
                WrongWidth!(address, 0, width, !isWrite);
                return;
            }
            if (width != 1 && UnmappedSized != null && !IsMapped(address))
            {
                UnmappedSized(address, 0, width, !isWrite);
                return;
            }
            RuleChip? first = DeviceAt(address);
            if (first != null && first.Refuses(address, width))
            {
                ((IWrongWidthAccessDevice)first).OnWrongWidthAccess(address, width, isWrite);
                WrongWidth!(address, 0, width, !isWrite);
                return;
            }
            if (width != 4)
            {
                MoveAtDevices(address, bytes, isWrite);
                return;
            }
            if (!HoldsHalf(address) && !HoldsHalf(address + 2) && MoveAtOneDevice(address, bytes, isWrite)) return;
            for (uint half = 0; half < 4; half += 2)
            {
                byte[] two = { bytes[half], bytes[half + 1] };
                if (!MoveInRange(address + half, two, isWrite)) MoveAtDevices(address + half, two, isWrite);
                two.CopyTo(bytes, (int)half);
            }
        }

        // The first range that holds all the bytes has them.
        private bool MoveInRange(uint address, byte[] bytes, bool isWrite)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address < range.StartAddress || address + (uint)bytes.Length - 1 > range.EndAddress) continue;
                for (uint i = 0; i < bytes.Length; i++)
                {
                    if (!isWrite) bytes[i] = range.Read(address + i);
                    else if (!range.IsReadOnly) range.Write(address + i, bytes[i]);
                }
                return true;
            }
            return false;
        }

        private bool HoldsHalf(uint address)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address >= range.StartAddress && address + 1 <= range.EndAddress) return true;
            }
            return false;
        }

        // A switched off device counts here: the space asks only whether something is built in.
        private bool IsMapped(uint address)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address >= range.StartAddress && address <= range.EndAddress) return true;
            }
            foreach (RuleChip device in Devices)
            {
                if (device.IsMappedAddress(address)) return true;
            }
            return false;
        }

        private RuleChip? DeviceAt(uint address)
        {
            foreach (RuleChip device in Devices)
            {
                if (device.IsEnabled && device.IsMappedAddress(address)) return device;
            }
            return null;
        }

        private void MoveAtDevices(uint address, byte[] bytes, bool isWrite)
        {
            if (bytes.Length == 2 && MoveAtOneDevice(address, bytes, isWrite)) return;
            for (uint i = 0; i < bytes.Length; i++)
            {
                RuleChip? device = DeviceAt(address + i);
                if (device != null && isWrite) device.WriteByte(address + i, bytes[i]);
                else if (device != null) bytes[i] = device.ReadByte(address + i);
                // The trace hears a write also when no device took it.
                if (IsTraced && (isWrite || device != null)) Traced?.Invoke(address + i, bytes[i], isWrite);
                if (device == null)
                {
                    if (!isWrite) bytes[i] = Default;
                    if (UnmappedSized != null) UnmappedSized(address + i, 0, 1, !isWrite);
                    else Unmapped?.Invoke(address + i, 0, !isWrite);
                }
            }
        }

        // The device gets the whole access when it answers every byte of it. The trace wants every byte by itself.
        private bool MoveAtOneDevice(uint address, byte[] bytes, bool isWrite)
        {
            // An access that runs over the end of the address space goes byte by byte too.
            if (IsTraced || address + (uint)bytes.Length - 1 < address) return false;
            RuleChip? device = DeviceAt(address);
            for (uint i = 1; i < bytes.Length; i++)
            {
                if (DeviceAt(address + i) != device) return false;
            }
            if (device == null) return false;
            IMemoryDevice whole = device;
            if (isWrite)
            {
                if (bytes.Length == 2) whole.Write16(address, (ushort)Value(bytes), BigEndian);
                else whole.Write32(address, Value(bytes), BigEndian);
                return true;
            }
            Split(bytes.Length == 2 ? whole.Read16(address, BigEndian) : whole.Read32(address, BigEndian), bytes);
            return true;
        }
    }
}
