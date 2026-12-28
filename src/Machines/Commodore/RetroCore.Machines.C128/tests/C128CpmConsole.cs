//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A C128 with CP/M 3.0 from a real-ROM 1571 on the 80-column screen, for the tests that type to it and
    /// read its screen.
    /// </summary>
    internal static class C128CpmConsole
    {
        /// <summary>CP/M's start disk with Turbo Pascal on it, in the C128's Disks folder of the data folder.</summary>
        public const string DiskName = "cpm.turbo-pascal.d64";

        /// <summary>Columns of the screen.</summary>
        public const int Columns = 80;

        /// <summary>Rows of the screen, CP/M's status line included.</summary>
        public const int Rows = 25;

        private const long TicksPerSecond = Geos.Geos128Bench.TicksPerSecond;

        // VDC registers: start of the picture in the VDC's own memory.
        private const int DisplayStartHigh = 12;
        private const int DisplayStartLow = 13;

        /// <summary>The full path of the disk; fails the test when it is not there. Work on a copy.</summary>
        public static string FindDisk()
        {
            string path = Path.Combine(RetroCorePaths.ResolveUserDataRoot(), "Machines", "C128", "Disks", DiskName);
            Assert.That(File.Exists(path), Is.True, "the disk is missing: " + path);
            return path;
        }

        /// <summary>Starts a machine with the disk in device 8 and waits for CP/M's prompt.</summary>
        /// <param name="disk">The disk image; programs may write to it.</param>
        public static C128Machine Start(string disk)
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            Assert.That(((IIecBusMachine)c128).AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True, "a 1571 at device 8");
            Assert.That(((IStorageMountable)c128).MountFile("drive", 0, disk, readOnly: false), Is.True, "the disk is in the drive");
            c128.ConfigureFromArgs(new[] { "--column=80" });
            c128.Reset();
            WaitForPrompt(c128, 90);
            return c128;
        }

        /// <summary>Runs the machine for a time.</summary>
        public static void Run(C128Machine c128, double seconds)
        {
            long end = c128.DeviceScheduler!.CurrentTick + (long)(seconds * TicksPerSecond);
            while (c128.DeviceScheduler.CurrentTick < end)
            {
                c128.Run(500);
            }
        }

        /// <summary>Runs until a text is on the screen; fails the test when it does not come. Gives the time it took, in seconds of machine time.</summary>
        public static double WaitFor(C128Machine c128, string text, double seconds)
        {
            long start = c128.DeviceScheduler!.CurrentTick;
            long end = start + (long)(seconds * TicksPerSecond);
            while (!Screen(c128).Contains(text, StringComparison.Ordinal))
            {
                Assert.That(c128.DeviceScheduler.CurrentTick, Is.LessThan(end),
                    $"'{text}' did not come in {seconds} s of machine time. The screen:\n{Screen(c128)}");
                Run(c128, 0.05);
            }

            return (c128.DeviceScheduler.CurrentTick - start) / (double)TicksPerSecond;
        }

        /// <summary>
        /// Runs until CP/M's prompt: the last line with text on it, the status line at the bottom left out, is A>.
        /// </summary>
        public static void WaitForPrompt(C128Machine c128, double seconds)
        {
            long end = c128.DeviceScheduler!.CurrentTick + (long)(seconds * TicksPerSecond);
            while (LastLine(c128) != "A>")
            {
                Assert.That(c128.DeviceScheduler.CurrentTick, Is.LessThan(end),
                    $"no prompt in {seconds} s of machine time. The screen:\n{Screen(c128)}");
                Run(c128, 0.05);
            }
        }

        private static string LastLine(C128Machine c128)
        {
            string[] rows = ScreenRows(c128);
            for (int row = Rows - 2; row >= 0; row--)
            {
                if (rows[row].Length > 0)
                {
                    return rows[row];
                }
            }

            return string.Empty;
        }

        /// <summary>Types text through the keyboard queue, each character when the one before has been read.</summary>
        public static void Type(C128Machine c128, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                c128.Keyboard.QueueChar(text[i]);
                long end = c128.DeviceScheduler!.CurrentTick + (5 * TicksPerSecond);
                while (c128.Keyboard.QueuedCount > 0)
                {
                    Assert.That(c128.DeviceScheduler.CurrentTick, Is.LessThan(end), $"the key {text[i]} is not read");
                    Run(c128, 0.005);
                }

                Run(c128, 0.04);
            }
        }

        /// <summary>Presses a key by itself a number of times.</summary>
        public static void Press(C128Machine c128, HostKey key, int times)
        {
            IInputMachine keyboard = c128;
            for (int i = 0; i < times; i++)
            {
                keyboard.KeyDown(key);
                Run(c128, 0.08);
                keyboard.KeyUp(key);
                Run(c128, 0.08);
            }
        }

        /// <summary>
        /// An address in the VDC's memory from a pair of its registers. PeekRegister leaves the register CP/M has
        /// chosen in the chip alone; a write to $D600 does not.
        /// </summary>
        public static int VdcAddress(C128Machine c128, int high, int low)
            => (c128.Vdc.PeekRegister(high) << 8) | c128.Vdc.PeekRegister(low);

        /// <summary>The screen as one text.</summary>
        public static string Screen(C128Machine c128) => string.Join('\n', ScreenRows(c128));

        /// <summary>The rows of the screen, spaces at the end taken off.</summary>
        public static string[] ScreenRows(C128Machine c128)
        {
            int start = VdcAddress(c128, DisplayStartHigh, DisplayStartLow);
            ReadOnlySpan<byte> memory = c128.Vdc.VideoRam;
            string[] rows = new string[Rows];
            StringBuilder line = new StringBuilder(Columns);
            for (int row = 0; row < Rows; row++)
            {
                line.Clear();
                for (int column = 0; column < Columns; column++)
                {
                    byte code = memory[(start + (row * Columns) + column) % memory.Length];
                    line.Append(code >= 0x20 && code < 0x7F ? (char)code : '?');
                }

                rows[row] = line.ToString().TrimEnd();
            }

            return rows;
        }
    }
}
