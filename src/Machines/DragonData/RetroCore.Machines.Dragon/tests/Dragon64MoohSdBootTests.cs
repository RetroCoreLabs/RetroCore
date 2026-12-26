//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Boots NitrOS-9 Level 2 from an SD card on the Dragon 64 with the MOOH cartridge.
    /// </summary>
    /// <remarks>
    /// The SD image and the SDBOOT boot ROM are not in the repository. The test looks for them in the folder named by
    /// DRAGON_MOOH_FILES: sdcard.img (the MOOH dual-boot FUZIX + NitrOS-9 card) and sdbdos-eprom8-all-v1.rom
    /// ("SDBOOT ROM V1"). It skips when either is missing. The image is mounted read-only, so it is never changed.
    ///
    /// The cartridge is fitted the way a user fits it, through the machine's command-line options
    /// (IConfigurableMachine): --cart=mooh --cart-rom=... --sd=... --sd-readonly=true.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("MOOH")]
    [Category("Boot")]
    public class Dragon64MoohSdBootTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        private const string ImageName = "sdcard.img";
        private const string RomName = "sdbdos-eprom8-all-v1.rom";

        // The Shell+ prompt of this NitrOS-9 Level 2 build: the current data directory /DD, then a colon.
        private const string Prompt = "/DD:";

        /// <summary>
        /// Powers on, waits for the setime prompt, answers it, waits for the shell and runs dir.
        /// </summary>
        [Test]
        public void Boot_SdCard_ReachesNitrOS9Level2Shell_AndRunsDir()
        {
            string? folder = Environment.GetEnvironmentVariable("DRAGON_MOOH_FILES");
            if (string.IsNullOrEmpty(folder)
                || !File.Exists(Path.Combine(folder, ImageName))
                || !File.Exists(Path.Combine(folder, RomName)))
            {
                Assert.Ignore("Set DRAGON_MOOH_FILES to a folder holding " + ImageName + " and " + RomName + ".");
                return;
            }

            Dragon64Machine machine = new Dragon64Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ConfigureFromArgs(new[]
            {
                "--cart=mooh",
                "--cart-rom=" + Path.Combine(folder, RomName),
                "--sd=" + Path.Combine(folder, ImageName),
                "--sd-readonly=true",
            });
            Assert.That(machine.Mooh, Is.Not.Null);

            List<string> commands = new List<string>();
            machine.Mooh!.SdCard.CommandReceived += (index, app, arg, r1) =>
            {
                string name = (app ? "ACMD" : "CMD") + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!commands.Contains(name))
                {
                    commands.Add(name);
                }
            };

            int frames = Dragon64NitrOS9FloppyBootTests.RunUntilScreenContains(machine, new[] { "Time ?", Prompt }, 6000);
            string screen = Dragon64NitrOS9FloppyBootTests.ScreenText(machine);
            TestContext.Out.WriteLine("Screen after power-on (" + frames.ToString() + " fields, PC $"
                + machine.Cpu6809.Registers.PC.ToString("X4") + "):");
            TestContext.Out.WriteLine(screen);
            TestContext.Out.WriteLine("SD commands seen: " + string.Join(" ", commands));
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "NitrOS-9 never asked for the time");
            Assert.That(screen, Does.Contain("NitrOS-9/6809 Level 2"));
            Assert.That(screen, Does.Contain("MOOH"));
            Assert.That(machine.Mooh.SdCard.UnsupportedCommands.Count, Is.EqualTo(0),
                "the boot sent an SD command the card does not model: " + string.Join(" ", machine.Mooh.SdCard.UnsupportedCommands));

            if (screen.IndexOf(Prompt, StringComparison.Ordinal) < 0)
            {
                Dragon64NitrOS9FloppyBootTests.TypeText(machine, "2026/10/21 12:00:00\r");
                frames = Dragon64NitrOS9FloppyBootTests.RunUntilScreenContains(machine, new[] { Prompt }, 3000);
                screen = Dragon64NitrOS9FloppyBootTests.ScreenText(machine);
                TestContext.Out.WriteLine("Screen after the time was typed (" + frames.ToString() + " fields):");
                TestContext.Out.WriteLine(screen);
            }

            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "NitrOS-9 never showed its shell prompt");

            Dragon64NitrOS9FloppyBootTests.TypeText(machine, "dir\r");
            frames = RunUntilPromptAfter(machine, Prompt + "dir", 3000);
            screen = Dragon64NitrOS9FloppyBootTests.ScreenText(machine);
            TestContext.Out.WriteLine("Screen after dir (" + frames.ToString() + " fields):");
            TestContext.Out.WriteLine(screen);
            TestContext.Out.WriteLine("SD commands seen: " + string.Join(" ", commands));
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "dir never returned to the shell prompt");
            int command = screen.LastIndexOf(Prompt + "dir", StringComparison.Ordinal);
            string output = screen.Substring(command);
            Assert.That(output, Does.Contain("Directory of .").IgnoreCase);
            // The root directory of the NitrOS-9 partition (LBA 512 of the card), read from the image with a
            // separate RBF reader: OS9Boot CMDS SYS DEFS ccbkrn sysgo startup NITROS9.
            string[] names = { "OS9Boot", "CMDS", "SYS", "DEFS", "ccbkrn", "sysgo", "startup", "NITROS9" };
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(output, Does.Contain(names[i]), "dir did not list " + names[i]);
            }

            // Every SD command the boot ROM and the NitrOS-9 driver sent is one the card models.
            Assert.That(machine.Mooh.SdCard.UnsupportedCommands.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Runs whole fields until a new prompt shows below the line that echoed the command.
        /// </summary>
        /// <returns>
        /// The number of fields run, or -1 when that never happened.
        /// </returns>
        private static int RunUntilPromptAfter(Dragon64Machine machine, string commandLine, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                machine.Run(Dragon64NitrOS9FloppyBootTests.FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                string screen = Dragon64NitrOS9FloppyBootTests.ScreenText(machine);
                int command = screen.LastIndexOf(commandLine, StringComparison.Ordinal);
                if (command >= 0 && screen.IndexOf(Prompt, command + commandLine.Length, StringComparison.Ordinal) >= 0)
                {
                    return frame + 1;
                }
            }

            return -1;
        }
    }
}
