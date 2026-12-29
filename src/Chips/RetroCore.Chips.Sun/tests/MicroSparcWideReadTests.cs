//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// A halfword or word fetch, load or store handed to <see cref="MicroSparcMemoryPort"/> as one access
    /// ends with the same value, cache contents and data-bus lanes as the same access handed over
    /// byte by byte.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparcWideReadTests
    {
        // Bank 0 is 64 KB; bank 1 (PA 0x02000000) is empty.
        private const uint EmptyBank = 0x0200_0000u;
        private const int BankBytes = 64 * 1024;

        [TestCase(MicroSparcMemoryAccess.InstructionFetch)]
        [TestCase(MicroSparcMemoryAccess.InstructionFetchCached)]
        [TestCase(MicroSparcMemoryAccess.Data)]
        [TestCase(MicroSparcMemoryAccess.DataCached)]
        public void OneAccess_EndsLikeItsBytes(MicroSparcMemoryAccess access)
        {
            Side bytes = new Side(access);
            Side wide = new Side(access);
            Random random = new Random(1234);
            uint[] lines = { 0x0000u, 0x0020u, 0x0400u, 0x0420u, 0x8000u, 0x8800u };

            for (int step = 0; step < 4000; step++)
            {
                uint pa = lines[random.Next(lines.Length)] + (uint)random.Next(32);
                int kind = random.Next(3);
                if (kind == 0)
                {
                    pa &= ~3u;
                    Assert.That(((IMemoryDevice)wide.Port).Read32(pa, bigEndian: true), Is.EqualTo(bytes.Bytes(pa, 4)), $"step {step}: word at PA 0x{pa:X8}");
                }
                else if (kind == 1)
                {
                    pa &= ~1u;
                    Assert.That((uint)((IMemoryDevice)wide.Port).Read16(pa, bigEndian: true), Is.EqualTo(bytes.Bytes(pa, 2)), $"step {step}: halfword at PA 0x{pa:X8}");
                }
                else
                {
                    // Memory changes behind the caches, the same on both sides.
                    byte value = (byte)random.Next(256);
                    bytes.Bank[pa] = value;
                    wide.Bank[pa] = value;
                }
            }

            for (uint lane = 0; lane < 8; lane++)
            {
                bool heldBytes = bytes.DataBus.TryReadHeld(lane, out byte b);
                bool heldWide = wide.DataBus.TryReadHeld(lane, out byte w);
                Assert.That(heldWide, Is.EqualTo(heldBytes), $"lane {lane} held");
                Assert.That(w, Is.EqualTo(b), $"lane {lane}");
            }
            for (uint a = 0; a < 2048; a++)
            {
                Assert.That(wide.Caches.ReadDataByte(a), Is.EqualTo(bytes.Caches.ReadDataByte(a)), $"data cache byte {a}");
            }
            for (uint a = 0; a < 4096; a += 4)
            {
                Assert.That(wide.Caches.ReadInstructionWord(a), Is.EqualTo(bytes.Caches.ReadInstructionWord(a)), $"instruction cache word {a}");
            }
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(wide.Caches.DataHit(lines[i]), Is.EqualTo(bytes.Caches.DataHit(lines[i])), $"data line 0x{lines[i]:X}");
                Assert.That(wide.Caches.InstructionHit(lines[i]), Is.EqualTo(bytes.Caches.InstructionHit(lines[i])), $"instruction line 0x{lines[i]:X}");
            }
        }

        [TestCase(MicroSparcMemoryAccess.Data, false)]
        [TestCase(MicroSparcMemoryAccess.Data, true)]
        [TestCase(MicroSparcMemoryAccess.DataCached, false)]
        [TestCase(MicroSparcMemoryAccess.DataCached, true)]
        public void OneStore_EndsLikeItsBytes(MicroSparcMemoryAccess access, bool parityCheck)
        {
            Side bytes = new Side(access);
            Side wide = new Side(access);
            // The empty bank is stored to only without a parity check: with one its loads throw.
            uint[] lines = { 0x0000u, 0x0020u, 0x0400u, 0x8000u, 0x8800u, parityCheck ? 0x0040u : EmptyBank };
            for (uint a = 0; a < BankBytes; a += 4)
            {
                // Every word written once, so that a parity check has nothing to refuse.
                bytes.Store(a, 4, a * 0x01010101u);
                ((IMemoryDevice)wide.Port).Write32(a, a * 0x01010101u, bigEndian: true);
            }
            Random random = new Random(4321);
            for (int step = 0; step < 4000; step++)
            {
                if (step % 500 == 0)
                {
                    // The sense changes with every word bad in the new one until it is stored.
                    bytes.Memory.SetParityControl(checkParity: false, oddParity: step % 1000 == 0);
                    wide.Memory.SetParityControl(checkParity: false, oddParity: step % 1000 == 0);
                }
                else if (parityCheck && step % 500 == 1)
                {
                    for (uint a = 0; a < BankBytes; a += 4)
                    {
                        bytes.Store(a, 4, a);
                        ((IMemoryDevice)wide.Port).Write32(a, a, bigEndian: true);
                    }
                    bytes.Memory.SetParityControl(checkParity: true, oddParity: step % 1000 == 1);
                    wide.Memory.SetParityControl(checkParity: true, oddParity: step % 1000 == 1);
                }
                uint pa = lines[random.Next(lines.Length)] + (uint)random.Next(32);
                uint value = (uint)random.Next();
                switch (random.Next(3))
                {
                    case 0:
                        pa &= ~3u;
                        bytes.Store(pa, 4, value);
                        ((IMemoryDevice)wide.Port).Write32(pa, value, bigEndian: true);
                        break;
                    case 1:
                        pa &= ~1u;
                        bytes.Store(pa, 2, value & 0xFFFFu);
                        ((IMemoryDevice)wide.Port).Write16(pa, (ushort)value, bigEndian: true);
                        break;
                    default:
                        if (pa < EmptyBank)
                        {
                            Assert.That(wide.Port.ReadByte(pa), Is.EqualTo(bytes.Port.ReadByte(pa)), $"step {step}: byte at PA 0x{pa:X8}");
                        }
                        break;
                }
                for (uint lane = 0; lane < 8; lane++)
                {
                    bool heldBytes = bytes.DataBus.TryReadHeld(lane, out byte b);
                    bool heldWide = wide.DataBus.TryReadHeld(lane, out byte w);
                    Assert.That(heldWide, Is.EqualTo(heldBytes), $"step {step}: lane {lane} held");
                    Assert.That(!heldWide || w == b, Is.True, $"step {step}: lane {lane}");
                }
                Assert.That(wide.Memory.BadParityWords, Is.EqualTo(bytes.Memory.BadParityWords), $"step {step}: words with bad parity");
            }

            Assert.That(wide.Bank, Is.EqualTo(bytes.Bank), "memory");
            for (uint a = 0; a < 2048; a++)
            {
                Assert.That(wide.Caches.ReadDataByte(a), Is.EqualTo(bytes.Caches.ReadDataByte(a)), $"data cache byte {a}");
            }
        }

        [Test]
        public void HalfwordStoreToAWordWithBadParity_IsRefused()
        {
            Side side = new Side(MicroSparcMemoryAccess.Data);
            side.Memory.CpuStoreBytes = () => 2;
            side.Memory.SetParityControl(checkParity: true, oddParity: false);
            Assert.That(() => ((IMemoryDevice)side.Port).Write16(0x100u, 1, bigEndian: true), Throws.TypeOf<NotSupportedException>(),
                "the word was never written, and the store's read half checks it (7.0.4)");
        }

        [TestCase(MicroSparcMemoryAccess.InstructionFetch)]
        [TestCase(MicroSparcMemoryAccess.Data)]
        public void UncachedWordOfAnEmptyBank_IsWhatTheLanesHold(MicroSparcMemoryAccess access)
        {
            Side bytes = new Side(access);
            Side wide = new Side(access);
            for (uint i = 0; i < 8; i++)
            {
                bytes.Bank[0x100 + i] = (byte)(0x90 + i);
                wide.Bank[0x100 + i] = (byte)(0x90 + i);
            }
            bytes.Bytes(0x100u, 4);
            ((IMemoryDevice)wide.Port).Read32(0x100u, bigEndian: true);

            uint expected = bytes.Bytes(EmptyBank + 4, 4);
            Assert.That(expected, Is.EqualTo(0x9495_9697u), "the lanes the last doubleword drove");
            Assert.That(((IMemoryDevice)wide.Port).Read32(EmptyBank + 4, bigEndian: true), Is.EqualTo(expected));
            Assert.That((uint)((IMemoryDevice)wide.Port).Read16(EmptyBank + 2, bigEndian: true), Is.EqualTo(bytes.Bytes(EmptyBank + 2, 2)));
        }

        // One memory path with its port, over a bank of the same contents as the other side's.
        private sealed class Side
        {
            public readonly byte[] Bank;
            public readonly MicroSparcCacheArrays Caches;
            public readonly MicroSparcMemoryDataBus DataBus;
            public readonly MicroSparcMemorySystem Memory;
            public readonly MicroSparcMemoryPort Port;

            public Side(MicroSparcMemoryAccess access)
            {
                Bank = new byte[BankBytes];
                for (int i = 0; i < Bank.Length; i++)
                {
                    Bank[i] = (byte)(i * 7 + (i >> 8));
                }
                Caches = new MicroSparcCacheArrays();
                DataBus = new MicroSparcMemoryDataBus();
                Memory = new MicroSparcMemorySystem(new byte[]?[] { Bank, null, null, null }, Caches, DataBus);
                Port = new MicroSparcMemoryPort(Memory, access);
            }

            // A store as the bus hands it over byte by byte.
            public void Store(uint pa, int width, uint value)
            {
                for (int i = 0; i < width; i++)
                {
                    Port.WriteByte(pa + (uint)i, (byte)(value >> (8 * (width - 1 - i))));
                }
            }

            // The access as the bus handed it over before it had wide accesses: byte by byte.
            public uint Bytes(uint pa, int width)
            {
                uint value = 0;
                for (uint i = 0; i < (uint)width; i++)
                {
                    value = (value << 8) | Port.ReadByte(pa + i);
                }
                return value;
            }
        }
    }
}
