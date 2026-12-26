//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Booting a SunOS install tape on the Sun-3/60 the way a user does on the default
    /// bwtwo console: the tape on SCSI target 4, Stop-A (host F11 + A) when auto-boot
    /// starts, <c>b st(0,4,0)</c> typed on the keyboard.
    /// </summary>
    /// <remarks>
    /// The tape image is the user's own (Documents/RetroCore/Machines/Sun3/Media/Tapes);
    /// the tests are ignored when it is not there. The SunOS 4.0.3 tape "sunos403-1" in the
    /// same folder is a Sun-3x tape (its boot program reads the Sun-3x PROM vector at
    /// 0xFEFE0038) and does not boot a 3/60.
    /// </remarks>
    [TestFixture]
    [Category("SunOS")]
    public sealed class Sun3_60TapeBootTests
    {
        /// <summary>The SunOS 4.0 Sun-3 install tape 1 (CPTP, 512-byte records as dumped from QIC).</summary>
        private static readonly string TapePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "Sun3", "Media", "Tapes", "sunos40_sun3_tape1.cptp");

        /// <summary>
        /// The PROM must load the whole first tape file (32768 bytes) at PA 0x4000 and run it.
        /// Before the MT-02 was made fixed-block-only only the first 512-byte record arrived,
        /// the rest of the boot program was zeros, and it died with an address error.
        /// </summary>
        [Test]
        [Explicit("Needs the user's SunOS 4.0 Sun-3 tape image and about two billion instructions.")]
        public void BSt040_FromKeyboard_LoadsTapeFile1AndRunsIt()
        {
            if (!File.Exists(TapePath))
            {
                Assert.Ignore("SunOS install tape not present at " + TapePath);
                return;
            }

            byte[] file1 = ReadCptpFile1(TapePath);
            Assert.That(file1.Length, Is.EqualTo(32768), "tape file 1 of this image");

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.Storage.MountFile("scsi", 4, TapePath, readOnly: true), Is.True);
            Assert.That(machine.GetScsiTargetDeviceType(4), Is.EqualTo("tape"));
            machine.Reset();

            RunFor(machine, 120_000_000);
            machine.KeyDown(HostKey.F11);
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            machine.KeyUp(HostKey.F11);
            RunFor(machine, 60_000_000);

            string cmd = "b st(0,4,0)\n";
            for (int c = 0; c < cmd.Length; c++)
            {
                if (cmd[c] == '\n') { machine.KeyDown(HostKey.Enter); machine.KeyUp(HostKey.Enter); }
                else machine.TextInput(cmd[c]);
                RunFor(machine, 20 * 65536);
            }
            RunFor(machine, 1_500_000_000);

            string dir = TestContext.CurrentContext.TestDirectory;
            Sun3ScreenPng.Write(Path.Combine(dir, "Sun3_TapeBoot_screen.png"), machine.Framebuffer.GetDisplayBuffer()!, 1152, 900);

            Assert.That(machine.M68K.State.HaltedFlag, Is.EqualTo(0), "CPU halted");
            RetroCore.SystemBus.SystemBus bus = machine.M68K.State.PhysicalBus!;
            for (int i = 0; i < file1.Length; i++)
            {
                byte b = bus.ReadPhysical(0x4000u + (uint)i, Sun3Machine.SpaceObmem);
                if (b != file1[i])
                {
                    Assert.Fail("PA 0x" + (0x4000 + i).ToString("X6") + " is 0x" + b.ToString("X2")
                        + ", tape file 1 has 0x" + file1[i].ToString("X2") + ". Screen: " + dir);
                }
            }
        }

        /// <summary>
        /// Stop-A at the start of auto-boot with the console on ttya (bwtwo off the bus),
        /// then every instruction to the halt. Records the double fault described in
        /// Nuget/BUGS.md ("Sun-3 Stop-A on a ttya console").
        /// </summary>
        [Test]
        [Explicit("Diagnostic for the Stop-A double fault on a ttya console.")]
        public void StopA_TtyaConsole_TraceToHalt_Diagnostic()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.TryApplyDisplayMode("serial-a"), Is.True);
            machine.Reset();
            StringBuilder ttya = new StringBuilder(16384);
            machine.SccConsole.OnChannelATransmit += raw =>
            {
                byte b = (byte)(raw & 0x7F);
                if (b == (byte)'\n' || (b >= 0x20 && b < 0x7F)) ttya.Append((char)b);
                else ttya.Append("<" + raw.ToString("X2") + ">");
            };
            long n = 0;
            while (n < 400_000_000 && !ttya.ToString().Contains("Auto-boot in progress", StringComparison.Ordinal))
            {
                machine.Run(65536);
                n += 65536;
            }

            machine.KeyDown(HostKey.F11);
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            machine.KeyUp(HostKey.F11);
            StringBuilder steps = new StringBuilder(1 << 22);
            long after = 0;
            while (after < 50_000_000 && machine.M68K.State.HaltedFlag == 0)
            {
                steps.Append(after).Append(" PC=").Append(machine.M68K.State.PC.ToString("X8"))
                     .Append(" SSP=").Append(machine.M68K.State.SSP.ToString("X8"))
                     .Append(" A0=").Append(machine.M68K.State.A0.ToString("X8"))
                     .Append(" A6=").Append(machine.M68K.State.A6.ToString("X8")).Append('\n');
                if (steps.Length > (1 << 24)) steps.Clear();
                machine.Run(1);
                after++;
            }
            string dir = TestContext.CurrentContext.TestDirectory;
            File.WriteAllText(Path.Combine(dir, "Sun3_StopA_ttya_steps.txt"), steps.ToString());
            Assert.Pass("halted=" + machine.M68K.State.HaltedFlag + " after " + after
                + " instructions, PC=0x" + machine.M68K.State.PC.ToString("X8") + "\n" + ttya);
        }

        private static void RunFor(Sun3Machine machine, long instructions)
        {
            for (long i = 0; i < instructions && machine.M68K.State.HaltedFlag == 0; i += 65536)
            {
                machine.Run(65536);
            }
        }

        /// <summary>Concatenate the data records before the first filemark of a CPTP image.</summary>
        private static byte[] ReadCptpFile1(string path)
        {
            using FileStream fs = File.OpenRead(path);
            using MemoryStream file = new MemoryStream();
            byte[] head = new byte[9];
            while (fs.Read(head, 0, 9) == 9 && Encoding.ASCII.GetString(head) == "CPTP:BLK ")
            {
                byte[] num = new byte[7];
                fs.ReadExactly(num, 0, 7); // six digits and the newline
                int len = int.Parse(Encoding.ASCII.GetString(num, 0, 6));
                byte[] data = new byte[len];
                fs.ReadExactly(data, 0, len);
                file.Write(data, 0, len);
                fs.ReadByte(); // newline after the data
            }
            return file.ToArray();
        }
    }
}
