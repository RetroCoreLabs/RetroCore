//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A BIOS chosen with <c>--rom:bios=PATH</c> after the machine was built replaces the one
    /// it was built with, at 0xF0000 and at the reset alias at the top of the address space.
    /// </summary>
    /// <remarks>
    /// The bus answers a read from the FIRST fast range that holds the address, so a second
    /// BIOS installed without taking the first one off stays hidden. Found 2026-11-03: a 286
    /// built with the Award BIOS and then told to use SysVue kept running the Award BIOS.
    /// The images here are made up (every byte one value) and written to temporary files,
    /// so the tests need no real ROM.
    /// </remarks>
    [TestFixture]
    public class PcAtBiosSelectionTests
    {
        [Test]
        public void A_second_bios_replaces_the_first_at_F0000_and_at_the_reset_alias()
        {
            string a = MakeImage(0x10000, 0x11);
            string b = MakeImage(0x10000, 0x22);
            try
            {
                PcAt286Machine m = new PcAt286Machine();
                m.ConfigureFromArgs(new[] { "--rom:bios=" + a });
                Assert.That(m.Bus.ReadMemory(0xFFFF0), Is.EqualTo(0x11), "first BIOS at the reset vector");
                Assert.That(m.Bus.ReadMemory(0xFFFFF0), Is.EqualTo(0x11), "first BIOS at the reset alias");

                m.ConfigureFromArgs(new[] { "--rom:bios=" + b });
                Assert.That(m.Bus.ReadMemory(0xF0000), Is.EqualTo(0x22), "second BIOS at 0xF0000");
                Assert.That(m.Bus.ReadMemory(0xFFFF0), Is.EqualTo(0x22), "second BIOS at the reset vector");
                Assert.That(m.Bus.ReadMemory(0xFFFFF0), Is.EqualTo(0x22), "second BIOS at the reset alias");
            }
            finally
            {
                File.Delete(a);
                File.Delete(b);
            }
        }

        [Test]
        public void A_smaller_second_bios_leaves_nothing_of_the_first_below_it()
        {
            // A 128 KB image sits at 0xE0000-0xFFFFF, a 64 KB one at 0xF0000-0xFFFFF.
            string big = MakeImage(0x20000, 0x33);
            string small = MakeImage(0x10000, 0x44);
            try
            {
                PcAt486Machine m = new PcAt486Machine();
                m.ConfigureFromArgs(new[] { "--rom:bios=" + big });
                Assert.That(m.Bus.ReadMemory(0xE0000), Is.EqualTo(0x33), "128 KB BIOS from 0xE0000");

                m.ConfigureFromArgs(new[] { "--rom:bios=" + small });
                Assert.That(m.Bus.ReadMemory(0xF0000), Is.EqualTo(0x44), "64 KB BIOS from 0xF0000");
                Assert.That(m.Bus.ReadMemory(0xE0000), Is.Not.EqualTo(0x33), "no byte of the first BIOS is left at 0xE0000");
                Assert.That(m.Bus.ReadMemory(0xFFFE0000), Is.Not.EqualTo(0x33), "no byte of the first BIOS is left in the reset alias");
            }
            finally
            {
                File.Delete(big);
                File.Delete(small);
            }
        }

        private static string MakeImage(int size, byte fill)
        {
            byte[] data = new byte[size];
            System.Array.Fill(data, fill);
            string path = Path.Combine(Path.GetTempPath(), "retrocore-bios-" + System.Guid.NewGuid().ToString("N") + ".rom");
            File.WriteAllBytes(path, data);
            return path;
        }
    }
}
