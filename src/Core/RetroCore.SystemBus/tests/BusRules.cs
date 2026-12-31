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
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The rules of the bus written out in the simplest way: every access asks the intercept, then each overlay, each
    /// range and each device in the order they were installed, and the first that answers has it. It is what
    /// <see cref="BusAgainstItsRulesTests"/> measures <see cref="SystemBus"/> by, so it must stay this plain.
    /// </summary>
    internal sealed class BusRules
    {
        public readonly List<MemoryOverlay> Overlays = new List<MemoryOverlay>();
        public readonly List<FastMemoryRange> Ranges = new List<FastMemoryRange>();
        public readonly List<IMemoryDevice> Devices = new List<IMemoryDevice>();
        public uint Mask = 0xFFFFFFFF;
        public bool BigEndian;
        public IMemoryIntercept? Intercept;
        public IMemoryStreamer? Streamer;
        public MemoryAccessedHandler? Accessed;
        public UnmappedAccessCallback? Unmapped;
        public byte UnmappedDefault = 0xFF;
        public bool MapperLogs;
        public IOPortLogHandler? MapperAccessed;

        public byte Read8(uint address) => ReadByte(address, true);

        public void Write8(uint address, byte value) => WriteByte(address, value, true);

        public ushort Read16(uint address) => ReadHalf(address, true);

        public void Write16(uint address, ushort value) => WriteHalf(address, value, true);

        public uint Read32(uint address)
        {
            address &= Mask;
            IWordBusDevice? device = LongDevice(address);
            if (device != null)
            {
                uint whole = device.Read32(address, BigEndian);
                Streamer?.RecordMemoryAccess(address, whole, MemoryAccessType.Read);
                TellLong(address, whole, false);
                return whole;
            }
            uint first = ReadHalf(address, false);
            uint second = ReadHalf(address + 2, false);
            uint value = BigEndian ? first << 16 | second : second << 16 | first;
            Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        public void Write32(uint address, uint value)
        {
            address &= Mask;
            Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);
            IWordBusDevice? device = LongDevice(address);
            if (device != null)
            {
                device.Write32(address, value, BigEndian);
                TellLong(address, value, true);
                return;
            }
            WriteHalf(address, (ushort)(BigEndian ? value >> 16 : value), false);
            WriteHalf(address + 2, (ushort)(BigEndian ? value : value >> 16), false);
        }

        // A look: no events and no side effects.
        public byte Peek(uint address)
        {
            address &= Mask;
            if (Intercept != null && Intercept.TryPeekMemory(address, out byte value)) return value;
            foreach (MemoryOverlay overlay in Overlays)
            {
                if (overlay.Enabled && address >= overlay.StartAddress && address <= overlay.EndAddress) return overlay.Data[address - overlay.StartAddress];
            }
            foreach (FastMemoryRange range in Ranges)
            {
                if (address >= range.StartAddress && address <= range.EndAddress) return range.Read(address);
            }
            return DeviceAt(address)?.PeekByte(address) ?? UnmappedDefault;
        }

        private IMemoryDevice? DeviceAt(uint address)
        {
            foreach (IMemoryDevice device in Devices)
            {
                if (device.IsEnabled && device.IsMappedAddress(address)) return device;
            }
            return null;
        }

        private byte ReadByte(uint address, bool report)
        {
            address &= Mask;
            byte value;
            string who;
            if (Intercept != null && Intercept.TryReadMemory(address, out value)) who = "intercept";
            else if (ReadOverlay(address, out value)) who = "overlay";
            else if (ReadRange(address, out value)) who = "ram";
            else
            {
                who = "mapper";
                IMemoryDevice? device = DeviceAt(address);
                if (device != null)
                {
                    value = device.ReadByte(address);
                    if (MapperLogs) MapperAccessed?.Invoke(address, value, false);
                }
                else
                {
                    Unmapped?.Invoke(address, 0, isRead: true);
                    value = UnmappedDefault;
                }
            }
            if (report) Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            Accessed?.Invoke(address, 0, value, isWrite: false, who, MemoryAccessType.Read);
            return value;
        }

        private bool ReadOverlay(uint address, out byte value)
        {
            foreach (MemoryOverlay overlay in Overlays)
            {
                if (!overlay.Enabled || address < overlay.StartAddress || address > overlay.EndAddress) continue;
                value = overlay.Data[address - overlay.StartAddress];
                return true;
            }
            value = 0;
            return false;
        }

        private bool ReadRange(uint address, out byte value)
        {
            foreach (FastMemoryRange range in Ranges)
            {
                if (address < range.StartAddress || address > range.EndAddress) continue;
                value = range.Read(address);
                return true;
            }
            value = 0;
            return false;
        }

        private void WriteByte(uint address, byte value, bool report)
        {
            address &= Mask;
            if (report) Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);
            string who = Store(address, value);
            Accessed?.Invoke(address, 0, value, isWrite: true, who, MemoryAccessType.Write);
        }

        // Stores the byte where it belongs and names who had it.
        private string Store(uint address, byte value)
        {
            if (Intercept != null && Intercept.TryWriteMemory(address, value)) return "intercept";
            for (int i = 0; i < Overlays.Count; i++)
            {
                MemoryOverlay overlay = Overlays[i];
                if (!overlay.Enabled || address < overlay.StartAddress || address > overlay.EndAddress) continue;
                if (!overlay.ReadOnly)
                {
                    overlay.Data[address - overlay.StartAddress] = value;
                    return "overlay";
                }
                if (overlay.DisableOnWrite)
                {
                    overlay.Enabled = false;
                    Overlays[i] = overlay;
                }
                if (overlay.DropsWrites) return "overlay";
                break;
            }
            bool rom = false;
            foreach (FastMemoryRange range in Ranges)
            {
                if (address < range.StartAddress || address > range.EndAddress) continue;
                rom = range.IsReadOnly;
                if (rom) continue;
                range.Write(address, value);
                return "ram";
            }
            if (rom) return "rom-dropped";
            IMemoryDevice? device = DeviceAt(address);
            device?.WriteByte(address, value);
            if (MapperLogs) MapperAccessed?.Invoke(address, value, true);
            if (device == null) Unmapped?.Invoke(address, 0, isRead: false);
            return "mapper";
        }

        // A device with 16-bit registers gets an aligned word in one piece when nothing in front of it has a part.
        private IWordBusDevice? WordDevice(uint address)
        {
            if ((address & 1) != 0 || Intercept != null || MapperLogs) return null;
            foreach (MemoryOverlay overlay in Overlays)
            {
                if (overlay.Enabled && address + 1 >= overlay.StartAddress && address <= overlay.EndAddress) return null;
            }
            foreach (FastMemoryRange range in Ranges)
            {
                if (address + 1 >= range.StartAddress && address <= range.EndAddress) return null;
            }
            IMemoryDevice? device = DeviceAt(address);
            return device == DeviceAt(address + 1) ? device as IWordBusDevice : null;
        }

        // One with 32-bit registers gets an aligned long in one piece on the same terms.
        private IWordBusDevice? LongDevice(uint address)
        {
            if ((address & 3) != 0) return null;
            IWordBusDevice? device = WordDevice(address);
            return device != null && device.TakesLongs && WordDevice(address + 2) == device ? device : null;
        }

        private void TellLong(uint address, uint value, bool isWrite)
        {
            TellBytes(address, (ushort)(BigEndian ? value >> 16 : value), isWrite);
            TellBytes(address + 2, (ushort)(BigEndian ? value : value >> 16), isWrite);
        }

        private ushort ReadHalf(uint address, bool report)
        {
            address &= Mask;
            ushort value;
            IWordBusDevice? device = WordDevice(address);
            if (device != null)
            {
                value = device.Read16(address, BigEndian);
                if (report) Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
                TellBytes(address, value, false);
                return value;
            }
            byte first = ReadByte(address, false);
            byte second = ReadByte(address + 1, false);
            value = (ushort)(BigEndian ? first << 8 | second : second << 8 | first);
            if (report) Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        private void WriteHalf(uint address, ushort value, bool report)
        {
            address &= Mask;
            if (report) Streamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);
            IWordBusDevice? device = WordDevice(address);
            if (device != null)
            {
                device.Write16(address, value, BigEndian);
                TellBytes(address, value, true);
                return;
            }
            WriteByte(address, (byte)(BigEndian ? value >> 8 : value), false);
            WriteByte(address + 1, (byte)(BigEndian ? value : value >> 8), false);
        }

        private void TellBytes(uint address, ushort value, bool isWrite)
        {
            MemoryAccessType type = isWrite ? MemoryAccessType.Write : MemoryAccessType.Read;
            Accessed?.Invoke(address, 0, (byte)(BigEndian ? value >> 8 : value), isWrite, "mapper", type);
            Accessed?.Invoke(address + 1, 0, (byte)(BigEndian ? value : value >> 8), isWrite, "mapper", type);
        }
    }
}
