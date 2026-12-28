//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Every sign that needs SHIFT, typed through the keyboard queue, in the three programs that each read the
    /// keyboard in their own way: BASIC, CP/M and GEOS. One test, so that a change for one of them that
    /// spoils another is seen. In GEOS capitals too.
    /// </summary>
    [TestFixture]
    public sealed class C128ShiftedSignsTests
    {
        // The last one twice: two like signs need the key up between them.
        private const string Signs = "!\"#$%&'()[]<>??";
        // GEOS has small letters without SHIFT and capitals with it, as CP/M has (C128CpmKeyboardTests).
        private const string GeosText = Signs + "AbCdEfZz";
        private const uint MmuRegisters = 0xFF00;   // $FF00 to $FF04 are never RAM
        private const int NativeScreen = 0x0400;
        private const int NativeScreenSize = 1000;

        /// <summary>BASIC's screen, CP/M's screen and the memory of the GEOS note pad have all the signs, in order.</summary>
        [Test]
        [Explicit("Long: boots CP/M and GEOS 128 from real disks in a real-ROM 1571. Needs the C128 and 1571 ROMs, the GEOS 128 disks and cpm.turbo-pascal.d64 in the data folder.")]
        public void ShiftedSigns_ThroughTheQueue_AreRight_InBasic_CpM_AndGeos()
        {
            Assert.Multiple(() =>
            {
                Assert.That(TypedInBasic(), Does.Contain(Signs), "BASIC");
                Assert.That(TypedInCpm(), Does.Contain(Signs), "CP/M");
                Assert.That(TypedInTheGeosNotePad(), Is.True, "the GEOS note pad has the signs in its text");
            });
        }

        private static string TypedInBasic()
        {
            using C128Machine c128 = C128TestSupport.BuildBootMachine();
            C128CpmConsole.Run(c128, 8);
            C128CpmConsole.Type(c128, Signs);
            C128CpmConsole.Run(c128, 1);
            char[] screen = new char[NativeScreenSize];
            for (int i = 0; i < screen.Length; i++)
            {
                // Screen codes: 0 to 31 are the signs from @ to the left arrow, 32 to 63 are as in ASCII.
                int code = c128.Peek((uint)(NativeScreen + i)) & 0x7F;
                screen[i] = (char)(code < 0x20 ? code + 0x40 : code);
            }

            return new string(screen);
        }

        private static string TypedInCpm()
        {
            string disk = Path.Combine(Path.GetTempPath(), "rc-c128-signs-" + Guid.NewGuid().ToString("N") + ".d64");
            File.Copy(C128CpmConsole.FindDisk(), disk);
            File.SetAttributes(disk, FileAttributes.Normal);
            try
            {
                using C128Machine c128 = C128CpmConsole.Start(disk);
                C128CpmConsole.Type(c128, Signs);
                C128CpmConsole.Run(c128, 1);
                OsTestReport.Current?.ScreenText("CP/M", C128CpmConsole.Screen(c128));
                return C128CpmConsole.Screen(c128);
            }
            finally
            {
                File.Delete(disk);
            }
        }

        private static bool TypedInTheGeosNotePad()
        {
            using Geos128Bench bench = Geos128ApplicationTests.Start(Geos128Bench.ApplicationsDisk);
            Geos128DeviceTests.BootToDeskTop(bench);
            Geos128DeviceTests.OpenDriveB(bench, "applications disk");
            Geos128ApplicationTests.Open(bench, "note pad", Geos128ApplicationTests.IconColumn1, Geos128ApplicationTests.IconRow2, 30);
            Assert.That(IsInMemory(bench.Machine), Is.False, "precondition: the signs are not in memory yet");
            C128CpmConsole.Type(bench.Machine, GeosText);
            C128CpmConsole.Run(bench.Machine, 3);
            bench.Shot("note-pad-signs", GeosText, "the signs in the note pad");
            return IsInMemory(bench.Machine);
        }

        // The note pad keeps its page as plain text. Both blocks of RAM are looked through, with every ROM and
        // the I/O chips switched off; the MMU's configuration is put back before the machine runs again.
        private static bool IsInMemory(C128Machine c128)
        {
            const uint configurationRegister = 0xFF00;
            const byte ramOnlyBlock0 = 0x3F, ramOnlyBlock1 = 0x7F;
            byte before = c128.Peek(configurationRegister);
            c128.Poke(configurationRegister, ramOnlyBlock0);
            bool found = IsInView(c128);
            c128.Poke(configurationRegister, ramOnlyBlock1);
            found |= IsInView(c128);
            c128.Poke(configurationRegister, before);
            return found;
        }

        private static bool IsInView(C128Machine c128)
        {
            for (uint start = 2; start < MmuRegisters - GeosText.Length; start++)
            {
                int same = 0;
                while (same < GeosText.Length && c128.Peek(start + (uint)same) == GeosText[same])
                {
                    same++;
                }

                if (same == GeosText.Length)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
