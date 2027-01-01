//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Persistence;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The last three bytes of the network card's address: random, made once and kept in the machine's home folder,
    // so two computers with a RetroCore Amiga on one network do not have the same address.
    internal sealed class A2065Address : IBatteryBackedMemory
    {
        private const int Bytes = 4;

        public uint LastBytes { get; private set; } = (uint)Random.Shared.Next(1, 0x1000000);

        public string NvramId => "a2065-address";

        public int NvramSize => Bytes;

        public bool NvramDirty { get; private set; } = true;

        public byte[] GetNvramSnapshot()
        {
            byte[] saved = new byte[Bytes];
            BinaryPrimitives.WriteUInt32BigEndian(saved, LastBytes);
            return saved;
        }

        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            if (data.Length >= Bytes) LastBytes = BinaryPrimitives.ReadUInt32BigEndian(data) & 0xFFFFFF;
        }

        public void ClearNvramDirty() => NvramDirty = false;
    }
}
