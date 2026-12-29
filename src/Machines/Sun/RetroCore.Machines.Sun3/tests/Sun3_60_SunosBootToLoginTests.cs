//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Boots the SunOS 4.1.1 root disk on a Sun-3/60 with the console on ttya
    /// and checks that the kernel reaches the multi-user <c>login:</c> prompt.
    /// </summary>
    /// <remarks>
    /// <para>The disk image is local test data (gitignored, see
    /// <c>test-fixtures/.gitignore</c>). The test is ignored when it is absent.
    /// SunOS writes to the disk while it boots, so the working copy must be a
    /// fresh copy of the read-only master before each run.</para>
    /// <para>Everything the machine printed on ttya is written to
    /// <c>Sun3_SunOS_BootToLogin_ttya.txt</c> next to the test binary, so a
    /// failure can be read in order rather than guessed at.</para>
    /// </remarks>
    [TestFixture]
    [Category("SunOS")]
    public sealed class Sun3_60_SunosBootToLoginTests
    {
        /// <summary>SunOS 4.1.1 working-copy image path. Gitignored; absent on CI.</summary>
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        /// <summary>Instruction budget for PROM POST, autoboot, kernel probe, fsck and rc scripts.</summary>
        private const long MaxInstructions = 4_000_000_000L;

        /// <summary>Instructions per Run() call.</summary>
        private const int BatchSize = 4096;

        /// <summary>
        /// Sun-3/60, eed_console = ttya, SunOS 4.1.1 on sd0: the kernel must
        /// print its banner and the system must reach <c>login:</c>.
        /// </summary>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_BootsToLoginPrompt()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            // getty sends its herald and "login:" prompt with even parity in
            // bit 7 (BSD gettytab default when neither ep nor op is set), so
            // "italy login: " arrives as "it\xE1l\xF9\xA0lo\xE7i\xEE:\xA0".
            // A 7-bit terminal drops that bit; so does this capture.
            StringBuilder ttya = new StringBuilder(65536);
            machine.SccConsole.OnChannelATransmit += raw =>
            {
                byte b = (byte)(raw & 0x7F);
                if (b == (byte)'\r') return;
                if (b == (byte)'\n' || (b >= 0x20 && b < 0x7F)) ttya.Append((char)b);
                else ttya.Append("<" + b.ToString("X2") + ">");
            };

            long retired = 0;
            string stop = "budget used up";
            bool sawLogin = false;
            while (retired < MaxInstructions)
            {
                long n = machine.Run(BatchSize);
                retired += n;
                if (n == 0) { stop = "Run() retired nothing"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stop = "CPU halted"; break; }
                if (ttya.Length >= 6 && (retired & 0xFFFFF) < BatchSize
                    && ttya.ToString().Contains("login:"))
                {
                    sawLogin = true;
                    stop = "login: seen";
                    break;
                }
            }

            string report = "instructions=" + retired.ToString("N0")
                + " stop=" + stop
                + " PC=0x" + machine.M68K.State.PC.ToString("X8")
                + "\n---- ttya ----\n" + ttya.ToString();
            string reportPath = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "Sun3_SunOS_BootToLogin_ttya.txt");
            File.WriteAllText(reportPath, report);
            TestContext.Out.WriteLine(report);

            Assert.That(ttya.ToString(), Does.Contain("SunOS Release 4.1.1"),
                "kernel banner missing. Report: " + reportPath);
            Assert.That(sawLogin, Is.True, "no login: prompt. Report: " + reportPath);
        }

        /// <summary>
        /// Sun-3/60 with the default bwtwo console, SunOS 4.1.1 on sd0. Runs the
        /// same budget as the ttya test, then writes the kernel message buffer
        /// and a PNG of the screen next to the test binary so the result can be
        /// read rather than guessed.
        /// </summary>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_BwTwoConsole_Diagnostic()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            long retired = 0;
            string stop = "budget used up";
            while (retired < MaxInstructions)
            {
                long n = machine.Run(BatchSize);
                retired += n;
                if (n == 0) { stop = "Run() retired nothing"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stop = "CPU halted"; break; }
            }

            string msgbuf = ReadKernelMessageBuffer(machine);
            string report = "instructions=" + retired.ToString("N0")
                + " stop=" + stop
                + " PC=0x" + machine.M68K.State.PC.ToString("X8")
                + " Enable=0x" + machine.EnableRegister.Register.ToString("X2")
                + "\n---- kernel msgbuf ----\n" + msgbuf;
            string dir = TestContext.CurrentContext.TestDirectory;
            File.WriteAllText(Path.Combine(dir, "Sun3_SunOS_BwTwo_msgbuf.txt"), report);
            uint[]? pixels = machine.Screens.BuiltIn.GetDisplayBuffer();
            if (pixels != null)
            {
                Sun3ScreenPng.Write(Path.Combine(dir, "Sun3_SunOS_BwTwo_screen.png"), pixels, 1152, 900);
            }
            TestContext.Out.WriteLine(report);
            Assert.Pass("Diagnostic. See " + dir);
        }

        /// <summary>
        /// Sun-3/60 with only a CG4 (CG4 Type B in the P4 slot), SunOS 4.1.1 on
        /// sd0. Runs the same budget as the ttya test, writes the kernel message
        /// buffer and a PNG of the CG4 screen next to the test binary, and requires
        /// the kernel to start and attach the colour card as cgfour0.
        /// </summary>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_CgFourConsole_AttachesCgFour()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            long retired = 0;
            string stop = "budget used up";
            while (retired < MaxInstructions)
            {
                long n = machine.Run(BatchSize);
                retired += n;
                if (n == 0) { stop = "Run() retired nothing"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stop = "CPU halted"; break; }
            }

            string msgbuf = ReadKernelMessageBuffer(machine);
            string report = "instructions=" + retired.ToString("N0")
                + " stop=" + stop
                + " PC=0x" + machine.M68K.State.PC.ToString("X8")
                + " Enable=0x" + machine.EnableRegister.Register.ToString("X2")
                + "\n---- kernel msgbuf ----\n" + msgbuf;
            string dir = TestContext.CurrentContext.TestDirectory;
            File.WriteAllText(Path.Combine(dir, "Sun3_SunOS_CgFour_msgbuf.txt"), report);
            uint[]? pixels = machine.Screens.CgFour!.GetDisplayBuffer();
            if (pixels != null)
            {
                Sun3ScreenPng.Write(Path.Combine(dir, "Sun3_SunOS_CgFour_screen.png"), pixels, 1152, 900);
            }
            TestContext.Out.WriteLine(report);

            Assert.That(msgbuf, Does.Contain("SunOS Release 4.1.1"), "kernel banner missing. See " + dir);
            Assert.That(msgbuf, Does.Contain("cgfour0"), "the kernel did not attach the CG4. See " + dir);
        }

        /// <summary>
        /// Read the SunOS kernel <c>msgbuf</c> ring (struct msgbuf: magic, bufx,
        /// bufr, then the text) at kernel VA 0x0E002000, which the Sun-3 kernel
        /// maps onto physical 0x2000. Returns an explanation instead of text
        /// when the magic word 0x063062 is not there.
        /// </summary>
        /// <param name="machine">The machine to read.</param>
        /// <returns>The buffer text in ring order, or a one-line explanation.</returns>
        private static string ReadKernelMessageBuffer(Sun3Machine machine)
        {
            const uint MsgBufPa = 0x2000;
            const uint MsgMagic = 0x063062;
            const int MsgBufSize = 8192 - 12;
            uint magic = machine.M68K.State.PhysicalBus!.ReadPhysical32(MsgBufPa, Sun3Machine.SpaceObmem);
            if (magic != MsgMagic)
            {
                return "(no msgbuf: magic at PA 0x2000 is 0x" + magic.ToString("X8") + ")";
            }
            int bufx = (int)machine.M68K.State.PhysicalBus!.ReadPhysical32(MsgBufPa + 4, Sun3Machine.SpaceObmem);
            StringBuilder sb = new StringBuilder(MsgBufSize);
            for (int i = 0; i < MsgBufSize; i++)
            {
                int idx = (bufx + i) % MsgBufSize;
                byte b = machine.M68K.State.PhysicalBus!.ReadPhysical(MsgBufPa + 12 + (uint)idx, Sun3Machine.SpaceObmem);
                if (b == 0) continue;
                if (b == (byte)'\n' || (b >= 0x20 && b < 0x7F)) sb.Append((char)b);
            }
            return sb.ToString();
        }
    }
}
