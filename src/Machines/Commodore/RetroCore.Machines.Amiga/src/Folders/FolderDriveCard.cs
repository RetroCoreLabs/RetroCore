//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Folders
{
    // A made-up card that shows a folder of this computer as a disk. Kickstart finds it like any card with a driver in ROM,
    // so nothing has to be installed on the Amiga. It needs Kickstart 2.0 or newer.
    internal sealed class FolderDriveCard : IAutoconfigCard
    {
        private const int WindowBytes = 0x10000;

        // 2011 is the maker number of the example in the ROM Kernel Reference Manual: no maker has it.
        private const ushort Maker = 2011;
        private const byte Product = 1;

        // The card's memory: the nodes for the lists of AmigaDOS, their names, and then the locks.
        private const int DeviceNode = FolderDriveRom.Memory;
        private const int VolumeNode = DeviceNode + 0x40;
        private const int DeviceName = DeviceNode + 0x80;
        private const int VolumeName = DeviceNode + 0xA0;
        private const int Locks = DeviceNode + 0x100;
        private const int NameRoom = 32;

        // struct DeviceNode and struct DosList for a volume
        private const int NodeType = 4;
        private const int NodePort = 8;
        private const int NodeStackSize = 20;
        private const int NodePriority = 24;
        private const int NodeSegmentList = 32;
        private const int NodeGlobalVector = 36;
        private const int NodeName = 40;
        private const int VolumeDate = 16;
        private const int VolumeDiskType = 32;
        private const uint StackBytes = 4096;
        private const uint Priority = 10;

        private readonly byte[] _window = new byte[WindowBytes];
        private readonly AmigaMemory _memory;
        private readonly FolderVolume _volume;
        private readonly string _device;
        private FolderDriveHandler? _handler;
        private uint _address;

        public FolderDriveCard(SystemBus.SystemBus bus, FolderVolume volume, string device)
        {
            _memory = new AmigaMemory(bus);
            _volume = volume;
            _device = device;
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.RomVector | AutoconfigIdentity.SizeCode(WindowBytes));
            Identity = AutoconfigIdentity.Build(type, Product, Maker, FolderDriveRom.Start);
            for (int i = 0; i < FolderDriveRom.Words.Length; i++)
                BinaryPrimitives.WriteUInt16BigEndian(_window.AsSpan(FolderDriveRom.Start + i * 2), FolderDriveRom.Words[i]);
        }

        public byte[] Identity { get; }

        public bool HasRegisters => true;

        public void Place(uint address)
        {
            _address = address;
            _handler = new FolderDriveHandler(_memory, _volume, address + Locks, WindowBytes - Locks) { VolumeNode = address + VolumeNode };
            Array.Clear(_window, FolderDriveRom.Memory, WindowBytes - FolderDriveRom.Memory);
            Put(FolderDriveRom.VolumeRegister, address + VolumeNode);

            Put(DeviceNode + NodeStackSize, StackBytes);
            Put(DeviceNode + NodePriority, Priority);
            Put(DeviceNode + NodeSegmentList, (address + FolderDriveRom.Start + FolderDriveRom.SegmentList) >> 2);
            Put(DeviceNode + NodeGlobalVector, 0xFFFFFFFF);
            Put(DeviceNode + NodeName, (address + DeviceName) >> 2);
            PutName(DeviceName, _device);

            Put(VolumeNode + NodeType, 2);                      // DLT_VOLUME
            Put(VolumeNode + VolumeDiskType, 0x444F5300);       // ID_DOS_DISK
            Put(VolumeNode + NodeName, (address + VolumeName) >> 2);
            PutName(VolumeName, _volume.Root.Name);
        }

        public void Unplace()
        {
            _handler?.CloseAll();
            _handler = null;
            _address = 0;
        }

        // The 68020 reads words at odd addresses too, so the last byte can be asked for as one.
        public ushort Read16(uint offset) => (ushort)(_window[offset] << 8 | _window[(offset + 1) % WindowBytes]);

        public byte ReadByte(uint offset) => _window[offset];

        public byte PeekByte(uint offset) => _window[offset];

        public void WriteByte(uint offset, byte value)
        {
            if (offset >= FolderDriveRom.Memory) _window[offset] = value;
        }

        // A register is written as a long word, which comes as two words; the second one starts the work.
        public void Write16(uint offset, ushort value)
        {
            if (offset < FolderDriveRom.PacketRegister || (offset >= FolderDriveRom.VolumeRegister && offset < FolderDriveRom.Memory)) return;
            _window[offset] = (byte)(value >> 8);
            _window[(offset + 1) % WindowBytes] = (byte)value;
            if (_handler == null) return;
            if (offset == FolderDriveRom.PacketRegister + 2)
            {
                _handler.Answer(BinaryPrimitives.ReadUInt32BigEndian(_window.AsSpan(FolderDriveRom.PacketRegister)));
            }
            else if (offset == FolderDriveRom.PortRegister + 2)
            {
                // The process has started: from now on AmigaDOS finds it through both nodes.
                uint port = BinaryPrimitives.ReadUInt32BigEndian(_window.AsSpan(FolderDriveRom.PortRegister));
                _handler.Port = port;
                Put(DeviceNode + NodePort, port);
                Put(VolumeNode + NodePort, port);
                _memory.PutDate(_address + VolumeNode + VolumeDate, _volume.Root.Modified);
            }
        }

        private void Put(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(_window.AsSpan(offset), value);

        // Counted, and with a 0 at the end: expansion.library asks for both.
        private void PutName(int offset, string name)
        {
            int length = Math.Min(name.Length, NameRoom - 2);
            _window[offset] = (byte)length;
            for (int i = 0; i < length; i++) _window[offset + 1 + i] = (byte)name[i];
        }
    }
}
