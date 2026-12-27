//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Shared helpers for the C64 test suite — building a booted
    /// machine, synthesising folder/PRG/PC64 media, typing into the matrix, and
    /// scanning memory. Centralised here so the individual fixtures never duplicate
    /// this scaffolding.
    /// </summary>
    internal static class C64TestSupport
    {
        /// <summary>A tiny PRG image: load address $C000 followed by three sentinel bytes.</summary>
        public static readonly byte[] SentinelPrg = { 0x00, 0xC0, 0xAA, 0xBB, 0xCC };

        /// <summary>The address the <see cref="SentinelPrg"/> body lands at, and its first/last sentinel bytes.</summary>
        public const uint SentinelAddress = 0xC000;
        public const byte SentinelFirst = 0xAA;
        public const byte SentinelLast = 0xCC;

        // 10 POKE 49152,42 — a minimal BASIC program tokenised by hand (PRG at $0801).
        //   0F 08            link to next line ($080F)
        //   0A 00            line number 10
        //   97               POKE token
        //   34 39 31 35 32   "49152"
        //   2C 34 32         ",42"
        //   00 00 00         end of line + null link
        public static readonly byte[] BasicPokeProgram =
        {
            0x01, 0x08,
            0x0F, 0x08,
            0x0A, 0x00,
            0x97,
            0x34, 0x39, 0x31, 0x35, 0x32,
            0x2C,
            0x34, 0x32,
            0x00,
            0x00, 0x00,
        };

        /// <summary>The RAM byte and value that <see cref="BasicPokeProgram"/> writes when RUN.</summary>
        public const uint BasicPokeTarget = 0xC000;
        public const byte BasicPokeValue = 42;

        /// <summary>
        /// Builds a C64 with the genuine BASIC/KERNAL/CHARGEN ROMs, which the machine finds
        /// itself through its normal ROM lookup (the C64 ROM folder of the data folder in use).
        /// When a ROM is not installed the test FAILS with the ROM helper's text, which names
        /// the slot, the files wanted and the folder searched; it is never skipped.
        /// </summary>
        /// <returns>The machine, never <c>null</c>.</returns>
        public static C64Machine BuildBootMachine()
        {
            // The (Commodore-copyright) ROMs are not kept in the repository. Require fails the
            // test here when one of the three is missing, so the machine below never comes up
            // on empty ROM bytes.
            TestRoms.Require(typeof(C64Machine));
            return new C64Machine();
        }

        /// <summary>Creates a fresh temp folder containing a single file, and returns its path.</summary>
        public static string MakeFolderWithFile(string fileName, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "c64test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), data);
            return dir;
        }

        /// <summary>Wraps a CBM file in a PC64 (<c>.P00</c>-style) container: signature + 16-byte name + data.</summary>
        public static byte[] BuildPc64Container(string cbmName, byte[] data)
        {
            byte[] sig = { 0x43, 0x36, 0x34, 0x46, 0x69, 0x6C, 0x65, 0x00 }; // "C64File\0"
            byte[] container = new byte[26 + data.Length];
            Array.Copy(sig, container, sig.Length);
            for (int i = 0; i < cbmName.Length && i < 16; i++)
            {
                container[8 + i] = (byte)cbmName[i];
            }
            // bytes 24,25 = record size + reserved, left 0.
            Array.Copy(data, 0, container, 26, data.Length);
            return container;
        }

        /// <summary>Boots to the READY prompt, types a command (+ RETURN) through the matrix, then runs a while.</summary>
        public static void TypeCommand(C64Machine c64, string command)
        {
            for (int i = 0; i < 40; i++)
            {
                c64.Run(100_000);
            }
            IMatrixKeyboardMachine kb = c64;
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }
            for (int i = 0; i < 60; i++)
            {
                c64.Run(100_000);
            }
        }

        /// <summary>Scans a memory range for an ASCII/PETSCII substring; returns the start address or -1.</summary>
        public static int FindAscii(C64Machine c64, int from, int to, string text)
        {
            for (int baseAddr = from; baseAddr <= to - text.Length; baseAddr++)
            {
                bool match = true;
                for (int j = 0; j < text.Length; j++)
                {
                    if (c64.Peek((uint)(baseAddr + j)) != (byte)text[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    return baseAddr;
                }
            }
            return -1;
        }

        /// <summary>Scans the 1000-byte screen matrix at $0400 for a screen-code sequence.</summary>
        public static bool ScreenContains(C64Machine c64, byte[] codes) => CountOnScreen(c64, codes) > 0;

        /// <summary>Counts how often a screen-code sequence is in the 1000-byte screen matrix at $0400.</summary>
        public static int CountOnScreen(C64Machine c64, byte[] codes)
        {
            int count = 0;
            const int screenBase = 0x0400;
            for (int baseAddr = screenBase; baseAddr <= screenBase + 1000 - codes.Length; baseAddr++)
            {
                bool match = true;
                for (int j = 0; j < codes.Length; j++)
                {
                    if (c64.Peek((uint)(baseAddr + j)) != codes[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    count++;
                }
            }
            return count;
        }
    }
}
