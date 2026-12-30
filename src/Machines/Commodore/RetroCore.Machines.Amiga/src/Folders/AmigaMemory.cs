//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Machines.Amiga.Folders
{
    // The Amiga's memory as its programs see it. Names there are a length byte and the letters, and a BPTR is an address
    // divided by 4.
    internal sealed class AmigaMemory
    {
        private static readonly DateTime s_firstDay = new DateTime(1978, 1, 1);

        private readonly SystemBus.SystemBus _bus;

        public AmigaMemory(SystemBus.SystemBus bus) => _bus = bus;

        public uint Long(uint address) => (uint)(_bus.ReadMemory16(address) << 16 | _bus.ReadMemory16(address + 2));

        public void PutLong(uint address, uint value)
        {
            _bus.WriteMemory16(address, (ushort)(value >> 16));
            _bus.WriteMemory16(address + 2, (ushort)value);
        }

        public void PutWord(uint address, ushort value) => _bus.WriteMemory16(address, value);

        public void Read(uint address, Span<byte> into)
        {
            for (int i = 0; i < into.Length; i++) into[i] = _bus.ReadMemory(address + (uint)i);
        }

        public void Write(uint address, ReadOnlySpan<byte> from)
        {
            int i = 0;
            // Buffers are nearly always at an even address; then two bytes go at once.
            if ((address & 1) == 0)
            {
                for (; i + 1 < from.Length; i += 2) _bus.WriteMemory16(address + (uint)i, (ushort)(from[i] << 8 | from[i + 1]));
            }
            for (; i < from.Length; i++) _bus.WriteMemory(address + (uint)i, from[i]);
        }

        public void Clear(uint address, int bytes)
        {
            for (int i = 0; i < bytes; i++) _bus.WriteMemory(address + (uint)i, 0);
        }

        public string Name(uint bptr)
        {
            uint address = bptr << 2;
            Span<byte> letters = stackalloc byte[_bus.ReadMemory(address)];
            Read(address + 1, letters);
            return Encoding.Latin1.GetString(letters);
        }

        public void PutName(uint address, string name, int room)
        {
            int length = Math.Min(name.Length, room - 1);
            _bus.WriteMemory(address, (byte)length);
            for (int i = 0; i < length; i++) _bus.WriteMemory(address + 1 + (uint)i, (byte)name[i]);
        }

        // A DateStamp: days from 1 January 1978, minutes, and fiftieths of a second.
        public DateTime Date(uint address)
        {
            long ticks = Long(address) * TimeSpan.TicksPerDay + Long(address + 4) * TimeSpan.TicksPerMinute + Long(address + 8) * (TimeSpan.TicksPerSecond / 50);
            return ticks > (DateTime.MaxValue - s_firstDay).Ticks ? s_firstDay : s_firstDay.AddTicks(ticks);
        }

        public void PutDate(uint address, DateTime date)
        {
            TimeSpan since = date > s_firstDay ? date - s_firstDay : TimeSpan.Zero;
            PutLong(address, (uint)since.Days);
            PutLong(address + 4, (uint)(since.Hours * 60 + since.Minutes));
            PutLong(address + 8, (uint)(since.Ticks % TimeSpan.TicksPerMinute / (TimeSpan.TicksPerSecond / 50)));
        }
    }
}
