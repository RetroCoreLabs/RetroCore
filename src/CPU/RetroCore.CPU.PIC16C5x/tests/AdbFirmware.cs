//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// The program of Apple's 342S0440-B, the PIC1654S between a Macintosh and its keyboard line (ADB).
    /// It is not in the repository: it is read from the Macintosh ROM folder in the user's data folder.
    /// </summary>
    internal static class AdbFirmware
    {
        private const string FileName = "342s0440-b.bin";
        private const string FolderUnderDataRoot = "Machines/Macintosh/ROMs";
        private const uint GoodCrc32 = 0xCFFB33EB;

        /// <summary>
        /// Gives the program, 512 words of two bytes; fails the test when the file is not there or is
        /// another one. The environment variable PIC1654S_ROM can name the file instead.
        /// </summary>
        /// <returns>The 1024 bytes.</returns>
        public static byte[] Bytes()
        {
            string path = Wanted();
            if (!File.Exists(path)) Assert.Fail("ROM not installed. Wanted: " + path + ". Put the file there to run this test.");
            byte[] image = File.ReadAllBytes(path);
            Assert.That(Crc32(image), Is.EqualTo(GoodCrc32), path + " is not the 342S0440-B program");
            return image;
        }

        /// <summary>Where the program belongs, whether it is there or not.</summary>
        /// <returns>The full path.</returns>
        public static string Wanted()
        {
            string? path = Environment.GetEnvironmentVariable("PIC1654S_ROM");
            return string.IsNullOrWhiteSpace(path) ? Path.Combine(RetroCorePaths.GetRoot(), FolderUnderDataRoot, FileName) : path;
        }

        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = 0; i < data.Length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            return ~crc;
        }
    }
}
