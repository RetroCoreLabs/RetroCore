//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Every ROM image in the package is the size of the chip it came off, and is byte for byte
    /// the dump it claims to be.
    /// </summary>
    /// <remarks>
    /// U67 was a bad paste: 4096 bytes copied from the character generator U63, where the real
    /// 74S471 holds 256. Nothing read it, so nothing failed, and it sat there for months waiting
    /// to be trusted. The checksums are of the dumps in the TDV-2200 hardware archive, from
    /// "ROM-Files/TDV-2200 Base Unit TDV-2215": 961125.82S129.u27, 961264-10.2764.u31,
    /// 49032-2-11.2764.u32, 49032-11-3-.2716.u33, 961127.82S131.u55, "961133 0.2732.u63" and
    /// 961126.74S471.u67. A checksum here failing means an image was edited: fetch the dump again
    /// rather than adjusting the number.
    /// <para>
    /// No image is an array in the code any more. U27, U31, U32, U33, U55 and U63 are files in
    /// the machine's ROMs folder, read here through the ROM lookup
    /// (<see cref="RetroCore.Testing.TestRoms"/>); the test fails with the standard text when one
    /// is not installed. U67 is not read by the machine, has no ROM slot and is no longer in the
    /// code, so it is not checked here any more.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Tdv2215RomImageTests
    {
        private static string Md5(byte[] image)
        {
            byte[] hash = MD5.HashData(image);
            StringBuilder text = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                text.Append(hash[i].ToString("x2"));
            }
            return text.ToString();
        }

        private static void Check(string name, byte[] image, int size, string md5)
        {
            Assert.That(image, Is.Not.Null, name);
            Assert.That(image.Length, Is.EqualTo(size), name + " is the size of its chip");
            Assert.That(Md5(image), Is.EqualTo(md5), name + " is the dump it claims to be");
        }

        [Test]
        public void EveryRomImage_IsItsChipsSizeAndItsOwnDump()
        {
            Type machine = typeof(TDV2215Machine);
            Check("U27 mapper PROM 961125 (82S129)", RetroCore.Testing.TestRoms.Bytes(machine, "u27"), 256, "73092bda107fc93dc4d823965200c77c");
            Check("U31 firmware 961264-10 (2764)", RetroCore.Testing.TestRoms.Bytes(machine, "u31"), 8192, "05eea96a41fac2df9d013993e93b620d");
            Check("U32 firmware 49032-2-11 (2764)", RetroCore.Testing.TestRoms.Bytes(machine, "u32"), 8192, "a4a2204128035f625e55728d9ceac725");
            Check("U33 firmware 49032-11-3 (2716)", RetroCore.Testing.TestRoms.Bytes(machine, "u33"), 2048, "3b9944985133412bfb48144aafe3e53c");
            Check("U55 PROM 961127 (82S131)", RetroCore.Testing.TestRoms.Bytes(machine, "u55"), 512, "da55c95b991b2360f144ed4d3f61df85");
            Check("U63 character generator 961133 (2732)", Tdv2215TestRoms.U63, 4096, "096a19fea6b4adff899852b7b1660747");
        }
    }
}
