//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// <see cref="RecentInstructions"/> gives the same addresses as a plain list of every address, a repeat left out.
    /// </summary>
    [TestFixture]
    public class RecentInstructionsTests
    {
        /// <summary>
        /// Random straight pieces of 2 and 4 byte instructions, as records and one by one, some of them left in the middle.
        /// </summary>
        /// <param name="seed">
        /// Which run.
        /// </param>
        [Test]
        public void PiecesAndSingleInstructions_GiveEveryAddress([Range(1, 8)] int seed)
        {
            Random random = new Random(seed);
            RecentInstructions list = new RecentInstructions();
            List<uint> all = new List<uint>();
            uint address = 0;
            uint[] piece = new uint[RecentInstructions.MostInRecord];
            for (int step = 0; step < 20_000; step++)
            {
                if (random.Next(3) == 0) address = (uint)random.Next(64) * 2 - 64;
                if (random.Next(3) == 0)
                {
                    list.Note(address);
                    Add(all, address);
                }
                else
                {
                    int count = random.Next(1, RecentInstructions.MostInRecord + 1);
                    if (random.Next(2) == 0) count = 1;
                    uint shortOnes = (uint)random.Next();
                    uint at = address;
                    for (int i = 0; i < count; i++)
                    {
                        piece[i] = at;
                        at += ((shortOnes >> i) & 1) != 0 ? 2u : 4u;
                    }
                    int notRun = random.Next(3) == 0 ? random.Next(count + 1) : 0;
                    // As generated code writes it. The same single instruction again is a jump to itself, which looks
                    // whether it is the newest and never leaves in the middle.
                    int newest = Marshal.ReadInt32(list.Address + RecentInstructions.NewestOffset);
                    long record = (long)RecentInstructions.Record(address, count, shortOnes);
                    if (count == 1 && Marshal.ReadInt64(list.Address + (newest * 8)) == record)
                    {
                        notRun = 0;
                    }
                    else
                    {
                        newest = (newest + 1) & RecentInstructions.NewestMask;
                        Marshal.WriteInt64(list.Address + (newest * 8), record);
                        Marshal.WriteInt32(list.Address + RecentInstructions.NewestOffset, newest);
                    }
                    list.TakeBack(notRun);
                    for (int i = 0; i < count - notRun; i++) Add(all, piece[i]);
                    address = notRun == 0 ? piece[count - 1] : piece[count - notRun];
                }

                int most = random.Next(4) == 0 ? random.Next(20) : 300;
                uint[] given = new uint[most];
                int n = list.Copy(given);
                int expected = Math.Min(Math.Min(most, RecentInstructions.Capacity), all.Count);
                Assert.That(n, Is.EqualTo(expected), $"step {step}");
                for (int i = 0; i < n; i++) Assert.That(given[i], Is.EqualTo(all[all.Count - n + i]), $"step {step}, address {i}");
            }
        }

        [Test]
        public void WhatIsTakenBack_CanBeMoreThanOneRecord_AndAll()
        {
            RecentInstructions list = new RecentInstructions();
            list.Note(0);
            list.Note(4);
            list.Note(8);
            list.TakeBack(2);
            uint[] given = new uint[4];
            Assert.That(list.Copy(given), Is.EqualTo(1));
            Assert.That(given[0], Is.Zero, "address 0 is an address");
            list.TakeBack(5);
            Assert.That(list.Copy(given), Is.Zero);
        }

        [TestCase(0)]
        [TestCase(RecentInstructions.MostInRecord + 1)]
        public void ARecordOfNoneOrTooMany_IsRefused(int count)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => RecentInstructions.Record(0, count));
        }

        private static void Add(List<uint> all, uint address)
        {
            if (all.Count == 0 || all[^1] != address) all.Add(address);
        }
    }
}
