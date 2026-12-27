//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A C128 with its real ROMs talking to a 1581 with its real ROM as device 8: the
    /// directory, and a BASIC program saved and loaded again, typed at the keyboard as a
    /// user would. Once over the slow serial lines only, once with the fast serial (burst)
    /// lines wired.
    /// </summary>
    /// <remarks>
    /// <para>The machine has no <c>lle1581</c> device kind yet (that entry and the machine's
    /// own burst wiring for it are changes in shared files, listed in the track report). So
    /// the test puts the drive on the machine's serial bus itself, through public members
    /// only: it takes the built-in drive 8 off the bus, adds the 1581, turns the KERNAL trap
    /// off, and for burst does what <c>C128Machine.WireLleBurst</c> does for the 1571.</para>
    /// <para>Long tests on a booted system: run by hand, they write a report and pictures
    /// under <c>Machines/C128/Reports</c> in the data folder.</para>
    /// </remarks>
    [TestFixture]
    public class C128RealRom1581Tests
    {
        // ── C128 KERNAL and screen addresses ──
        // Keyboard buffer and its count: KERNAL ROM (kernal.bin offset $0244) takes a key
        // with LDY $034A / LDA $034B,X / STA $034A,X / INX / CPX $D0 / ... / DEC $D0.
        private const uint KeyBuffer = 0x034A;
        private const uint KeyCount = 0x00D0;
        private const int KeyBufferSize = 10;

        // The 40-column text screen of the C128 mode: 25 lines of 40 screen codes.
        private const uint Screen = 0x0400;
        private const int Columns = 40;
        private const int Lines = 25;

        private const int InstructionsPerSlice = 100_000;

        [TestCase(false, TestName = "DirectoryAndSaveLoad_SlowSerial")]
        [TestCase(true, TestName = "DirectoryAndSaveLoad_Burst")]
        [Explicit("Boots a C128 and runs LOAD, SAVE and LOAD against a real-ROM 1581: minutes.")]
        public void DirectoryAndSaveLoad(bool burst)
        {
            // The C128 ROMs: C128TestSupport fails the test with the standard text when they
            // are not installed, so the machine is never null here.
            C128Machine c128 = C128TestSupport.BuildBootMachine()!;
            byte[] driveRom = Require1581Rom();

            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "c128-1581-" + Path.GetRandomFileName());
            Directory.CreateDirectory(folder);
            try
            {
                // A disk made by the repository's own image code, with one file on it.
                string imagePath = Path.Combine(folder, "test.d81");
                byte[] image = D81PhysicalDisk.NewFormattedImage("RETROCORE 1581", "RC");
                Assert.That(new D81DiskImage(image).WriteFile("ON DISK", new byte[] { 0x01, 0x1C, 0x00, 0x00 }), Is.True);
                File.WriteAllBytes(imagePath, image);
                // The file name only: the folder is a temporary one of this run.
                OsTestReport.Current?.Media("1581 disk (made for the test)", Path.GetFileName(imagePath) + " in a temporary folder");
                OsTestReport.Current?.Option("Fast serial (burst) wired", burst ? "yes" : "no");

                // The 1581 in place of the built-in drive 8.
                Lle1581Drive drive = new Lle1581Drive(driveRom, 8);
                c128.IecBus.RemoveDevice(c128.Drive);
                c128.IecBus.AddDevice(drive);
                c128.KernalTrapEnabled = false;
                BurstWires wires = new BurstWires(c128, drive);
                if (burst)
                {
                    wires.Connect();
                }
                drive.Reset();
                drive.MountFile(imagePath);

                IDisplayChip display = ((IGraphicsMachine)c128).Display;
                c128.Run(1);
                WaitFor(c128, "READY.", 400, "the C128 start-up screen");
                Step(display, c128, "power on", "start-up");

                // The directory.
                TypeLine(c128, "\u0093LOAD\"$\",8");
                WaitFor(c128, "READY.", 3000, "LOAD\"$\",8");
                Step(display, c128, "LOAD\"$\",8", "directory-loaded");
                Assert.That(ScreenText(c128), Does.Not.Contain("ERROR"), "LOAD\"$\",8 gave an error");
                TypeLine(c128, "\u0093LIST");
                WaitFor(c128, "BLOCKS FREE.", 600, "LIST of the directory");
                string listing = ScreenText(c128);
                Step(display, c128, "LIST", "directory-listed");
                Assert.That(listing, Does.Contain("\"RETROCORE 1581  \" RC 3D"));
                Assert.That(listing, Does.Contain("\"ON DISK\""));
                Assert.That(listing, Does.Contain("3159 BLOCKS FREE."));

                // A program typed in, saved, thrown away, loaded again.
                // Each command line starts by clearing the screen (CHR$(147)), so a "READY."
                // seen afterwards is the one of that command.
                TypeLine(c128, "\u0093NEW");
                WaitFor(c128, "READY.", 600, "NEW");
                TypeLine(c128, "10 REM SAVED ON A REAL-ROM 1581");
                TypeLine(c128, "\u0093SAVE\"ROUNDTRIP\",8");
                WaitFor(c128, "READY.", 3000, "SAVE\"ROUNDTRIP\",8");
                Step(display, c128, "SAVE\"ROUNDTRIP\",8", "saved");
                Assert.That(ScreenText(c128), Does.Not.Contain("ERROR"), "SAVE gave an error");

                TypeLine(c128, "\u0093NEW");
                WaitFor(c128, "READY.", 600, "NEW");
                TypeLine(c128, "\u0093LOAD\"ROUNDTRIP\",8");
                WaitFor(c128, "READY.", 3000, "LOAD\"ROUNDTRIP\",8");
                Step(display, c128, "LOAD\"ROUNDTRIP\",8", "loaded");
                Assert.That(ScreenText(c128), Does.Not.Contain("ERROR"), "LOAD gave an error");
                TypeLine(c128, "\u0093LIST");
                WaitFor(c128, "READY.", 600, "LIST of the loaded program");
                string program = ScreenText(c128);
                Step(display, c128, "LIST", "listed-again");
                Assert.That(program, Does.Contain("10 REM SAVED ON A REAL-ROM 1581"));

                // The image file, read afresh from disk by the file-level image code.
                Assert.That(drive.SettleWrites(), Is.True, "the drive ROM wrote its track cache");
                D81DiskImage fresh = new D81DiskImage(File.ReadAllBytes(imagePath));
                byte[]? saved = fresh.ReadFile("ROUNDTRIP");
                Assert.That(saved, Is.Not.Null, "ROUNDTRIP is in the directory of the image file");
                Assert.That(Encoding.ASCII.GetString(saved!), Does.Contain("SAVED ON A REAL-ROM 1581"));

                // Which lines carried the data: the drive's CIA serial port sends bytes only
                // in fast serial mode.
                OsTestReport.Current?.Measure("bytes the drive sent on its fast serial port",
                    burst ? "more than 0" : "0", wires.DriveBytes.ToString(), burst ? wires.DriveBytes > 0 : wires.DriveBytes == 0);
                if (burst)
                {
                    Assert.That(wires.DriveBytes, Is.GreaterThan(0), "with burst wired the drive sent bytes on its fast serial port");
                }
                else
                {
                    Assert.That(wires.DriveBytes, Is.EqualTo(0), "without burst the drive sent nothing on its fast serial port");
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // ── Fast serial wiring, as C128Machine.WireLleBurst does it for the 1571 ──

        // Whole bytes handed from one CIA's serial port to the other's, in the direction the
        // machine's FSDIR bit allows; counts what the drive sent. With Connect() not called
        // it only counts.
        private sealed class BurstWires
        {
            private readonly C128Machine _machine;
            private readonly Lle1581Drive _drive;

            public BurstWires(C128Machine machine, Lle1581Drive drive)
            {
                _machine = machine;
                _drive = drive;
                _drive.Cia.OnSdrWrite += OnDriveByte;
            }

            public int DriveBytes { get; private set; }

            public bool Connected { get; private set; }

            public void Connect()
            {
                Connected = true;
                _machine.BurstFastSerialInputsEnabled = true;
                _machine.BurstReceiveWholeByte = true;
                _drive.BurstWiringEnabled = true;
                _drive.BurstReceiveWholeByte = true;
                _machine.Cia1.OnSdrWrite += OnMachineByte;
            }

            private void OnMachineByte(byte data)
            {
                if (_machine.FsDir)
                {
                    _drive.Cia.DeliverFastSerialByte(data);
                }
            }

            private void OnDriveByte(byte data)
            {
                DriveBytes++;
                if (Connected)
                {
                    _machine.Cia1.DeliverFastSerialByte(data);
                }
            }
        }

        // ── Keyboard and screen ──

        // Types a line and RETURN by putting the characters into the KERNAL's keyboard
        // buffer, ten at a time, waiting until the KERNAL has taken them.
        private static void TypeLine(C128Machine c128, string text)
        {
            string line = text + "\r";
            int pos = 0;
            while (pos < line.Length)
            {
                int count = line.Length - pos < KeyBufferSize ? line.Length - pos : KeyBufferSize;
                for (int i = 0; i < count; i++)
                {
                    c128.Poke(KeyBuffer + (uint)i, (byte)line[pos + i]);
                }
                c128.Poke(KeyCount, (byte)count);
                pos += count;
                for (int slice = 0; slice < 200 && c128.Peek(KeyCount) != 0; slice++)
                {
                    c128.Run(InstructionsPerSlice);
                }
                Assert.That(c128.Peek(KeyCount), Is.EqualTo(0), "the KERNAL did not take the typed keys: \"" + text + "\"");
            }
        }

        // Runs until the text is on the screen and the keyboard buffer is empty.
        private static void WaitFor(C128Machine c128, string text, int maxSlices, string what)
        {
            for (int slice = 0; slice < maxSlices; slice++)
            {
                c128.Run(InstructionsPerSlice);
                if (c128.Peek(KeyCount) == 0 && ScreenText(c128).Contains(text))
                {
                    // Once more, so the KERNAL is back at its cursor.
                    c128.Run(InstructionsPerSlice);
                    return;
                }
            }
            string screen = ScreenText(c128);
            OsTestReport.Current?.ScreenText("Screen when the wait for \"" + text + "\" ran out (" + what + ")", screen);
            Assert.Fail("\"" + text + "\" did not come on the screen after " + what + ". Screen:\n" + screen);
        }

        // The 40-column screen as text: screen codes 1-26 are A-Z, 32-63 are the same as ASCII.
        private static string ScreenText(C128Machine c128)
        {
            StringBuilder text = new StringBuilder(Lines * (Columns + 1));
            for (int line = 0; line < Lines; line++)
            {
                for (int column = 0; column < Columns; column++)
                {
                    int code = c128.Peek(Screen + (uint)(line * Columns + column)) & 0x7F;
                    char c = code >= 1 && code <= 26 ? (char)('A' + code - 1) : code >= 32 && code < 64 ? (char)code : code == 0 ? '@' : '?';
                    text.Append(c);
                }
                text.Append('\n');
            }
            return text.ToString();
        }

        private static void Step(IDisplayChip display, C128Machine c128, string sent, string pictureName)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            string? picture = report.SaveScreen(display, pictureName);
            report.Step(sent, FirstLines(ScreenText(c128)), picture);
        }

        // The screen lines that hold anything, for the report's "seen" column.
        private static string FirstLines(string screen)
        {
            StringBuilder kept = new StringBuilder();
            string[] lines = screen.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd();
                if (line.Length > 0)
                {
                    kept.Append(line).Append(" / ");
                }
            }
            return kept.ToString();
        }

        // The 1581 ROM file this test runs, and its size (32 KB at $8000-$FFFF in the drive).
        private const string DriveRomFileName = "1581-rom.318045-02.bin";
        private const int DriveRomSize = 0x8000;

        // The 1581 ROM from the installed drive ROM folder, Drives/1581/ROMs under a data
        // folder (TestRoms.InstalledFolder lists the folders tried); fails the test when the
        // file is not there. The bytes go to the drive's constructor: the drive's own lookup
        // (Lle1581Drive.ResolveDefaultRom) reads only the platform's data folder inside a
        // test process, which need not be the user's.
        private static byte[] Require1581Rom()
        {
            return TestRoms.DriveRomBytes(Lle1581Drive.DriveDisplayName, Lle1581Drive.DriveFolderName,
                Lle1581Drive.RomFileNames, Lle1581Drive.RomImageSize);
        }
    }
}
