//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Calls the host side of the floppy driver as the small driver in the ROM does: a call record in memory,
    /// and its address written to the device.
    /// </summary>
    internal static class HostFloppyCall
    {
        // Between low memory and the blocks the tests use.
        private const int Record = 0x0E00;

        /// <summary>
        /// Makes one call and checks that the host changes nothing in the record but the answer.
        /// </summary>
        /// <param name="driver">
        /// The host side.
        /// </param>
        /// <param name="ram">
        /// The memory it was given.
        /// </param>
        /// <param name="request">
        /// The request.
        /// </param>
        /// <param name="block">
        /// Parameter block or drive status record.
        /// </param>
        /// <param name="deviceControlEntry">
        /// Device control entry.
        /// </param>
        /// <param name="connector">
        /// The connector, for Open.
        /// </param>
        /// <returns>
        /// The answer.
        /// </returns>
        public static uint Make(HostFloppyDriver driver, byte[] ram, HostFloppyRequest request, uint block, uint deviceControlEntry, uint connector = 0)
        {
            Span<byte> record = ram.AsSpan(Record, HostFloppyCallRecord.Length);
            BinaryPrimitives.WriteUInt32BigEndian(record.Slice((int)HostFloppyCallRecord.Request), (uint)request);
            BinaryPrimitives.WriteUInt32BigEndian(record.Slice((int)HostFloppyCallRecord.Connector), connector);
            BinaryPrimitives.WriteUInt32BigEndian(record.Slice((int)HostFloppyCallRecord.Block), block);
            BinaryPrimitives.WriteUInt32BigEndian(record.Slice((int)HostFloppyCallRecord.DeviceControlEntry), deviceControlEntry);
            byte[] before = record.Slice(4).ToArray();
            for (int i = 0; i < 4; i++) driver.WriteByte(driver.StartAddress + (uint)i, (byte)(Record >> (24 - i * 8)));
            Assert.That(record.Slice(4).SequenceEqual(before), Is.True, "the host writes the answer and nothing else");
            return BinaryPrimitives.ReadUInt32BigEndian(record);
        }
    }
}
