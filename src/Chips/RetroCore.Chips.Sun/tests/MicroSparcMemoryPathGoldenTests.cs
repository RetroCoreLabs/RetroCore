//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Sun.Sun4mBus;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The memory path of the microSPARC (caches, memory, parity, data bus lanes, read time) in a long random run of
    /// every operation it has. The numbers were taken before the path was made faster; they may only change together
    /// with what the hardware model does.
    /// </summary>
    [TestFixture]
    public class MicroSparcMemoryPathGoldenTests
    {
        private const uint BankBytes = 0x4000;
        private const uint EmptyBank = 0x0400_0000;

        [TestCase(1, false, 0xE7A9_A119_610A_CB85ul)]
        [TestCase(2, true, 0xE909_FE02_9C9A_3C42ul)]
        public void ARandomRunOfEveryOperation_GivesTheSameResults(int seed, bool everyWordWritten, ulong expected)
        {
            byte[]?[] banks = { new byte[BankBytes], new byte[BankBytes], null, null };
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            MicroSparcMemoryDataBus lanes = new MicroSparcMemoryDataBus();
            MicroSparcMemorySystem memory = new MicroSparcMemorySystem(banks, caches, lanes) { CountReadWaits = true };
            int storeBytes = 1;
            memory.CpuStoreBytes = () => storeBytes;
            Random random = new Random(seed);
            ulong hash = 14695981039346656037;
            for (uint at = 0; everyWordWritten && at < BankBytes; at += 4)
            {
                memory.WriteData(at, 4, at, cached: false);
                memory.WriteData(0x0200_0000 + at, 4, ~at, cached: false);
            }

            int refused = 0;
            for (int step = 0; step < 300_000; step++)
            {
                uint bank = random.Next(20) == 0 ? EmptyBank : (uint)random.Next(2) << 25;
                uint address = bank | (uint)random.Next((int)BankBytes);
                int width = 1 << random.Next(3);
                address &= ~((uint)width - 1);
                uint value = (uint)random.NextInt64();
                bool cached = random.Next(4) != 0;
                storeBytes = width;
                uint result = 0;
                try
                {
                    switch (random.Next(16))
                    {
                        case 0: case 1: case 2: case 3:
                            result = width == 1 ? memory.ReadData(address, cached) : memory.ReadData(address, width, cached);
                            break;
                        case 4: case 5: case 6:
                            result = memory.ReadInstruction(address & ~3u, 4, cached);
                            break;
                        case 7:
                            result = width == 4 ? memory.ReadInstruction(address, cached) : memory.ReadInstruction(address & ~1u, 2, cached);
                            break;
                        case 8: case 9: case 10: case 11:
                            if (width == 1) memory.WriteData(address, (byte)value, cached);
                            else memory.WriteData(address, width, value & (width == 4 ? 0xFFFF_FFFFu : 0xFFFFu), cached);
                            break;
                        case 12:
                            result = memory.ReadForDma(address);
                            break;
                        case 13:
                            memory.WriteForDma(address, (byte)value);
                            break;
                        case 14:
                            if ((value & 1) != 0) result = memory.ReadWordForTableWalk(address & ~3u);
                            else memory.WriteWordForTableWalk(address & ~3u, value);
                            break;
                        default:
                            switch (random.Next(12))
                            {
                                case 0: caches.FlashClearData(); break;
                                case 1: caches.FlashClearInstruction(); break;
                                case 2: memory.SetParityControl(random.Next(2) == 0, random.Next(4) == 0); break;
                                case 3: caches.WriteDataTag(address, value); break;
                                case 4: caches.WriteInstructionTag(address, value); break;
                                case 5: caches.FlushInstructionLine(address); break;
                                case 6: caches.WriteDataByte(address, (byte)value); break;
                                case 7: caches.WriteInstructionWord(address, value); break;
                                case 8: caches.UpdateByte(address, (byte)value); break;
                                default: result = memory.PeekData(address) | ((uint)memory.PeekInstruction(address) << 8); break;
                            }
                            break;
                    }
                }
                catch (NotSupportedException)
                {
                    // An access the documents do not settle: a word with bad parity, lanes nobody drove.
                    refused++;
                }

                Mix(result);
                Mix((uint)memory.TakeReadWaitClocks());
                Mix(caches.ReadDataTag(address) ^ (caches.ReadInstructionTag(address) << 1));
                for (uint lane = 0; lane < 8; lane++) Mix(lanes.TryReadHeld(lane, out byte held) ? held : 0x100u);
            }

            Mix((uint)refused);
            Mix((uint)memory.DmaWritesToCachedLines);
            for (int i = 0; i < BankBytes; i++) Mix(banks[0]![i] | ((uint)banks[1]![i] << 8));
            Assert.That(refused, Is.GreaterThan(100), "some accesses are refused");
            Assert.That(hash, Is.EqualTo(expected), "0x" + hash.ToString("X16"));

            void Mix(uint value) => hash = (hash ^ value) * 1099511628211;
        }
    }
}
