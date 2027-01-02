//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using NUnit.Framework;
using RetroCore.Chips.Sun.Sun4mBus;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// A word or doubleword put on <see cref="MicroSparcMemoryDataBus"/> as one leaves the same lanes as its bytes put
    /// there one by one.
    /// </summary>
    [TestFixture]
    public class MicroSparcMemoryDataBusTests
    {
        /// <summary>
        /// A debug read of an empty bank gives 0xFF while the byte on the data lines is not known, where a real read stops
        /// the program, and the held byte as soon as it is known.
        /// </summary>
        [Test]
        public void ADebugReadOfAnEmptyBank_DoesNotStopTheProgram()
        {
            MicroSparcMemoryDataBus bus = new MicroSparcMemoryDataBus();
            MicroSparcEmptyDramBank bank = new MicroSparcEmptyDramBank("Empty", 0, 0x100, bus);

            Assert.Throws<NotSupportedException>(() => bank.ReadByte(3));
            Assert.That(bank.PeekByte(3), Is.EqualTo(0xFF));

            bus.Drive(3, 0x5A);
            Assert.That(bank.PeekByte(3), Is.EqualTo(0x5A));
        }

        [Test]
        public void AWideDrive_LeavesTheLanesOfItsBytes()
        {
            MicroSparcMemoryDataBus wide = new MicroSparcMemoryDataBus(), bytes = new MicroSparcMemoryDataBus();
            Random random = new Random(7);
            byte[] data = new byte[8];
            for (int step = 0; step < 5000; step++)
            {
                random.NextBytes(data);
                uint word = (uint)random.Next(2) * 4;
                switch (random.Next(7))
                {
                    case 0:
                        wide.DriveDoubleword(BinaryPrimitives.ReadUInt64BigEndian(data));
                        for (uint lane = 0; lane < 8; lane++) bytes.Drive(lane, data[lane]);
                        break;
                    case 1:
                        wide.DriveOnlyWord(word, BinaryPrimitives.ReadUInt32BigEndian(data));
                        for (uint i = 0; i < 4; i++) bytes.Drive(word + i, data[i]);
                        bytes.ForgetOtherWord(word);
                        break;
                    case 2:
                        wide.DriveWord(word, BinaryPrimitives.ReadUInt32BigEndian(data));
                        for (uint i = 0; i < 4; i++) bytes.Drive(word + i, data[i]);
                        break;
                    case 3:
                        wide.ForgetOtherWord(word);
                        bytes.ForgetOtherWord(word);
                        break;
                    case 4:
                        uint both = (uint)random.Next(8);
                        wide.DriveOnBothWords(both, data[0]);
                        bytes.Drive(both, data[0]);
                        bytes.Drive(both ^ 4, data[0]);
                        break;
                    case 5:
                        wide.Reset();
                        bytes.Reset();
                        break;
                    default:
                        uint one = (uint)random.Next(8);
                        wide.Drive(one, data[0]);
                        bytes.Drive(one, data[0]);
                        break;
                }

                for (uint lane = 0; lane < 8; lane++)
                {
                    bool known = bytes.TryReadHeld(lane, out byte expected);
                    Assert.That(wide.TryReadHeld(lane, out byte held), Is.EqualTo(known), $"step {step}, lane {lane}");
                    Assert.That(held, Is.EqualTo(expected), $"step {step}, lane {lane}");
                }
            }
        }
    }
}
