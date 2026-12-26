//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Common;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Each compact Mac must be given the ROM ITS model takes, never another model's.
    ///
    /// <para>The defect this exists for: the deferred-ROM loader accepted ANY image of a plausible
    /// size whatever the configured model, so a Mac SE could be handed a Plus ROM. The size gate
    /// stops that.</para>
    /// <para>The 128K and 512K take their own 64 KB ROM. While no such ROM was on this box they
    /// were run on the 128 KB Plus image, as the legacy emulator did; since 2026-11-02 the real ROM
    /// is in the ROMs folder and the Plus image, which expects an 800K drive and a SCSI chip, is
    /// refused for them.</para>
    /// </summary>
    [TestFixture]
    public class MacRomSizeByModelTests
    {
        /// <summary>Size of the Mac Plus V3 image.</summary>
        private const int MacPlusRomBytes = 128 * 1024;

        /// <summary>Size of the 128K/512K ROM.</summary>
        private const int Mac128RomBytes = 64 * 1024;

        /// <summary>A scratch directory holding one fake ROM of the given size.</summary>
        /// <param name="size">Bytes to write.</param>
        /// <returns>The directory path.</returns>
        private static string MakeRomDir(int size)
        {
            string dir = Path.Combine(Path.GetTempPath(), "mac-rom-size-" + Path.GetRandomFileName());
            Directory.CreateDirectory(Path.Combine(dir, "ROMs"));
            File.WriteAllBytes(Path.Combine(dir, "ROMs", "fake.rom"), new byte[size]);
            return dir;
        }

        [Test]
        public void TheFailureMessageNamesWhatItActuallyFound()
        {
            // "No ROM found" in a folder that visibly contains ROMs is the least useful message a
            // loader can produce — it sent us hunting through directories today. The message has to
            // name the size wanted, the model, where it looked, and the candidates it rejected
            // WITH their sizes, so the mismatch is obvious without opening a file manager.
            string dir = MakeRomDir(256 * 1024);
            List<string> logged = new List<string>();
            void Capture(Logger.CoreLogMessage m) => logged.Add(m.LogMessage);

            Logger.LogDestination savedDst = Logger.GetDestination();
            Logger.LogLevel savedLvl = Logger.GetLogLevel();
            Logger.OnLogDebugMessage += Capture;
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Error);
            try
            {
                new Mac128Machine().TryLoadRomFromDirectory(dir);
            }
            finally
            {
                Logger.OnLogDebugMessage -= Capture;
                Logger.SetDestination(savedDst);
                Logger.SetLogLevel(savedLvl);
                Directory.Delete(dir, recursive: true);
            }

            string all = string.Join(" | ", logged);
            TestContext.Out.WriteLine(all);

            Assert.That(all, Does.Contain("64 KB"), "must say the size it needs");
            Assert.That(all, Does.Contain("Mac128"), "must say which model");
            Assert.That(all, Does.Contain("fake.rom"), "must name the candidate it rejected");
            Assert.That(all, Does.Contain("256 KB"), "must say how big the rejected candidate was");
            Assert.That(all, Does.Contain(dir), "must say where it looked");
        }

        [Test]
        public void AMac128TakesItsOwn64KRom()
        {
            // The 128K's ROM is 64 KB (28BA61CE; the 512K's is 28BA4E50). Both are in the
            // Macintosh ROM Archive on the Internet Archive, and since 2026-11-02 in the ROMs
            // folder here, booting System 2.1 from a 400K floppy through the IWM.
            string dir = MakeRomDir(Mac128RomBytes);
            try
            {
                Mac128Machine machine = new Mac128Machine();

                Assert.That(machine.TryLoadRomFromDirectory(dir), Is.True,
                    "A Macintosh 128K must accept a 64 KB ROM - that is what it runs.");
                Assert.That(machine.IsRomLoaded, Is.True);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void AMac128RefusesThePlusRom()
        {
            // The Plus ROM drives an 800K drive and a SCSI chip the 128K does not have. It was the
            // stand-in while no 64 KB ROM was on this box; it is not what the machine runs.
            string dir = MakeRomDir(MacPlusRomBytes);
            try
            {
                Mac128Machine machine = new Mac128Machine();

                Assert.That(machine.TryLoadRomFromDirectory(dir), Is.False,
                    "A Macintosh 128K takes a 64 KB ROM, not the Plus's 128 KB.");
                Assert.That(machine.IsRomLoaded, Is.False);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void AMac128RefusesAnSeSizedRom()
        {
            // The size gate still has a job: a compact Mac must not silently accept a 256 KB SE
            // ROM.
            string dir = MakeRomDir(256 * 1024);
            try
            {
                Mac128Machine machine = new Mac128Machine();

                Assert.That(machine.TryLoadRomFromDirectory(dir), Is.False,
                    "A Macintosh 128K accepted a 256 KB Mac SE ROM.");
                Assert.That(machine.IsRomLoaded, Is.False);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void APlusStillTakesIts128KRom()
        {
            // The model that worked before must keep working.
            string dir = MakeRomDir(128 * 1024);
            try
            {
                MacClassicMachine machine = new MacClassicMachine();

                Assert.That(machine.TryLoadRomFromDirectory(dir), Is.True,
                    "A Macintosh Plus must still take a 128 KB ROM.");
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void AnSeRefusesAPlusRom()
        {
            string dir = MakeRomDir(128 * 1024);
            try
            {
                MacSEMachine machine = new MacSEMachine();

                Assert.That(machine.TryLoadRomFromDirectory(dir), Is.False,
                    "A Macintosh SE takes a 256 KB ROM, not the Plus's 128 KB.");
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
