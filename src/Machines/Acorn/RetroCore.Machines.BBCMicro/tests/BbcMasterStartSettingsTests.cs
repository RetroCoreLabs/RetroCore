//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The start-up settings of the Master 128: their places in the battery memory, their defaults, and how they
    /// live together with a saved memory and with *CONFIGURE.
    /// </summary>
    /// <remarks>
    /// Sources: Acorn Application Note 203, "Master Series Configuration Guidelines" (the settings and their
    /// values), and the Advanced Reference Manual for the BBC Master, pages 33 to 36 (the bytes). The tests with the
    /// machine's own ROMs compare the bits with what *CONFIGURE writes.
    /// </remarks>
    [TestFixture]
    public class BbcMasterStartSettingsTests
    {
        private const int First = 0x0E;
        private const int MemorySize = 50;

        private static readonly string[] AsAcornDelivered =
        {
            "--disk-system=adfs", "--start-from-disk=off", "--capitals=on", "--bell=quiet", "--screen-mode=7", "--interlace=off",
            "--second-processor=off", "--printer=none", "--serial-speed=1200", "--serial-format=8n2",
        };

        /// <summary>
        /// Each value of each setting gives its bits, and changes no other bit of the memory. The last text is the
        /// *CONFIGURE command that means the same.
        /// </summary>
        /// <param name="name">
        /// The setting.
        /// </param>
        /// <param name="value">
        /// Its value.
        /// </param>
        /// <param name="number">
        /// The byte.
        /// </param>
        /// <param name="mask">
        /// The bits of the setting.
        /// </param>
        /// <param name="bits">
        /// What they must be.
        /// </param>
        /// <param name="command">
        /// The command.
        /// </param>
        [TestCaseSource(nameof(EveryValue))]
        public void Value_GivesItsBits(string name, string value, int number, int mask, int bits, string command)
        {
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            BbcMasterStartSettings settings = new BbcMasterStartSettings(memory);
            // All bits of the setting wrong first, so that a value that writes nothing fails.
            settings.Configure(new[] { "--" + name + "=" + OtherValue(name, value) });
            memory.WriteAddress((byte)(First + number));
            memory.WriteData((byte)(memory.PeekRegister(First + number) & ~mask | ~bits & mask));
            byte[] before = memory.GetNvramSnapshot();

            settings.Configure(new[] { "--" + name + "=" + value });

            byte[] after = memory.GetNvramSnapshot();
            for (int i = 0; i < after.Length; i++)
            {
                int expected = i == number ? before[i] & ~mask | bits : before[i];
                Assert.That((int)after[i], Is.EqualTo(expected), "byte " + i + " for " + command);
            }
        }

        /// <summary>
        /// A new machine starts with RetroCore's defaults, and there is nothing to save.
        /// </summary>
        [Test]
        public void NewMachine_HasTheDefaults()
        {
            BbcMaster128Machine machine = new BbcMaster128Machine();
            Assert.That(Byte(machine, 5), Is.EqualTo(12 << 4 | 9), "BASIC in ROM 12, DFS in ROM 9");
            Assert.That(Byte(machine, 10), Is.EqualTo(7), "MODE 7, TV 0,0");
            Assert.That(Byte(machine, 11), Is.EqualTo(0x80 | 0x40 | 0x08), "FLOPPY, NODIR, SHCAPS, FDRIVE 0");
            Assert.That(Byte(machine, 15), Is.EqualTo(1 << 5 | 3 << 2 | 1), "PRINT 1, BAUD 4, TUBE");
            Assert.That(Byte(machine, 16), Is.EqualTo(5 << 5 | 0x02), "DATA 5, NOBOOT, SCROLL, INTUBE, LOUD");
            Assert.That(machine.GetNonVolatileMemories()[0].NvramDirty, Is.False);
            Assert.That(machine.GetNonVolatileMemories()[0].NvramSize, Is.EqualTo(MemorySize));
        }

        /// <summary>
        /// What no setting names starts as Acorn delivered it, and the settings can be put that way too.
        /// </summary>
        [Test]
        public void AcornsValues_GiveTheMemoryOfADeliveredMachine()
        {
            BbcMaster128Machine machine = new BbcMaster128Machine();
            machine.ConfigureFromArgs(AsAcornDelivered);
            Assert.That(machine.Rtc!.GetNvramSnapshot(), Is.EqualTo(new BbcMasterCmosRtc().GetNvramSnapshot()));
        }

        /// <summary>
        /// The options the machine declares and the settings know the same names, values and defaults. The other BBC
        /// machines do not have them.
        /// </summary>
        [Test]
        public void DeclaredOptions_AreTheSettings()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(BbcMaster128Machine));
            Dictionary<string, string> defaults = new Dictionary<string, string>();
            int count = 0;
            for (int i = 0; i < options.Count; i++)
            {
                MachineOptionDescriptor option = options[i];
                if (option.Name.StartsWith("econet-", StringComparison.Ordinal) || !IsSetting(option.Name)) continue;
                count++;
                defaults[option.Name] = option.Default;
                Assert.That(option.Kind, Is.EqualTo(MachineOptionKind.Enum).Or.EqualTo(MachineOptionKind.Bool), option.Name);
                Assert.That(option.Description, Is.Not.Empty, option.Name);
                Assert.That(option.Values, Is.EqualTo(ValuesOf(option.Name)), option.Name);
            }
            Assert.That(count, Is.EqualTo(AsAcornDelivered.Length));

            string[] args = MachineOptionParser.BuildArgs(typeof(BbcMaster128Machine), defaults, out IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args.Length, Is.EqualTo(AsAcornDelivered.Length));
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            BbcMasterStartSettings settings = new BbcMasterStartSettings(memory);
            byte[] before = memory.GetNvramSnapshot();
            settings.Configure(args);
            Assert.That(settings.NvramDirty, Is.False, "the declared defaults are what the memory starts with");
            Assert.That(memory.GetNvramSnapshot(), Is.EqualTo(before));

            IReadOnlyList<MachineOptionDescriptor> modelB = MachineOptionParser.GetOptions(typeof(BBCMicroMachine));
            for (int i = 0; i < modelB.Count; i++) Assert.That(IsSetting(modelB[i].Name), Is.False, modelB[i].Name);
        }

        /// <summary>
        /// A value the setting does not have is refused by name, and nothing is written.
        /// </summary>
        [Test]
        public void UnknownValue_IsRefused()
        {
            BbcMaster128Machine machine = new BbcMaster128Machine();
            byte[] before = machine.Rtc!.GetNvramSnapshot();
            Assert.That(() => machine.ConfigureFromArgs(new[] { "--disk-system=adfs", "--bell=soft" }),
                Throws.ArgumentException.With.Message.Contains("bell").And.Message.Contains("loud|quiet"));
            Assert.That(machine.Rtc!.GetNvramSnapshot(), Is.EqualTo(before));
        }

        /// <summary>
        /// The memory that was saved is what the machine starts with, and the same settings given again at every
        /// start, as the programs do, change nothing in it.
        /// </summary>
        [Test]
        public void SavedMemory_Wins()
        {
            string folder = NewFolder();
            try
            {
                BbcMaster128Machine first = Start(folder, "--disk-system=dfs", "--bell=loud", "--screen-mode=7");
                Configure(first, 5, 0xCD);     // *CONFIGURE FILE 13
                Configure(first, 12, 50);      // *CONFIGURE DELAY 50
                Assert.That(first.SaveNonVolatileMemory(), Is.EqualTo(1));

                for (int start = 0; start < 3; start++)
                {
                    BbcMaster128Machine next = Start(folder, "--disk-system=dfs", "--bell=loud", "--screen-mode=7");
                    Assert.That(Byte(next, 5), Is.EqualTo(0xCD), "start " + start);
                    Assert.That(Byte(next, 12), Is.EqualTo(50), "start " + start);
                    Assert.That(next.SaveNonVolatileMemory(), Is.EqualTo(0), "nothing changed, start " + start);
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Another value for a setting is in the memory at the next start, and is the only thing that changes there.
        /// After that *CONFIGURE can change it again.
        /// </summary>
        [Test]
        public void ChangedSetting_CountsAtTheNextStart()
        {
            string folder = NewFolder();
            try
            {
                BbcMaster128Machine first = Start(folder, "--disk-system=dfs", "--bell=loud");
                Configure(first, 5, 0xCD);     // *CONFIGURE FILE 13
                first.SaveNonVolatileMemory();

                BbcMaster128Machine second = Start(folder, "--disk-system=dfs", "--bell=quiet");
                Assert.That(Byte(second, 16) & 0x02, Is.EqualTo(0), "the bell is quiet now");
                Assert.That(Byte(second, 5), Is.EqualTo(0xCD), "the disk system chosen in the machine stays");
                Configure(second, 16, Byte(second, 16) | 0x02);     // *CONFIGURE LOUD
                Assert.That(second.SaveNonVolatileMemory(), Is.EqualTo(1));

                BbcMaster128Machine third = Start(folder, "--disk-system=dfs", "--bell=quiet");
                Assert.That(Byte(third, 16) & 0x02, Is.EqualTo(0x02), "LOUD typed in the machine stays");

                BbcMaster128Machine fourth = Start(folder, "--disk-system=dfs", "--bell=loud");
                fourth.SaveNonVolatileMemory();
                BbcMaster128Machine fifth = Start(folder, "--disk-system=dfs", "--bell=quiet");
                Assert.That(Byte(fifth, 16) & 0x02, Is.EqualTo(0), "chosen again after another value: written again");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A file with the 50 bytes of the memory only counts as one that was given the defaults: a default given
        /// at the start does not touch it, another value does. The file keeps that form until a setting is not at
        /// its default.
        /// </summary>
        [Test]
        public void FileOfTheMemoryAlone_IsRead()
        {
            string folder = NewFolder();
            try
            {
                byte[] saved = new byte[MemorySize];
                for (int i = 0; i < saved.Length; i++) saved[i] = (byte)(i * 5 + 1);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "cmos.bin"), saved);

                BbcMaster128Machine machine = Start(folder, "--screen-mode=7", "--printer=parallel");
                Assert.That(machine.Rtc!.GetNvramSnapshot(), Is.EqualTo(saved));
                machine.SaveNonVolatileMemory(force: true);
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "cmos.bin")), Is.EqualTo(saved));

                machine.ConfigureFromArgs(new[] { "--screen-mode=3" });
                Assert.That(Byte(machine, 10), Is.EqualTo(saved[10] & 0xF0 | 3));
                machine.SaveNonVolatileMemory();
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "cmos.bin")).Length, Is.GreaterThan(MemorySize));
                machine.ConfigureFromArgs(new[] { "--screen-mode=7" });
                machine.SaveNonVolatileMemory();
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "cmos.bin")).Length, Is.EqualTo(MemorySize));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// With the saved memory deleted, a new one is filled with every setting as it is chosen.
        /// </summary>
        [Test]
        public void DeletedMemory_IsFilledAgain()
        {
            string folder = NewFolder();
            try
            {
                BbcMaster128Machine first = Start(folder, "--disk-system=adfs");
                Configure(first, 5, 0xC9);     // *CONFIGURE FILE 9
                first.SaveNonVolatileMemory();
                Assert.That(Byte(Start(folder, "--disk-system=adfs"), 5), Is.EqualTo(0xC9), "still there");

                Assert.That(first.DeleteNonVolatileMemory(), Is.EqualTo(1));
                Assert.That(Byte(Start(folder, "--disk-system=adfs"), 5), Is.EqualTo(0xCD));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // ── With the machine's own ROMs ──

        /// <summary>
        /// The machine starts in the disk system that was chosen.
        /// </summary>
        /// <param name="value">
        /// The setting.
        /// </param>
        /// <param name="there">
        /// What the first screen says.
        /// </param>
        /// <param name="notThere">
        /// What it does not say.
        /// </param>
        [TestCase("dfs", "Acorn 1770 DFS", "Acorn ADFS")]
        [TestCase("adfs", "Acorn ADFS", "1770 DFS")]
        public void Machine_StartsInTheDiskSystem(string value, string there, string notThere)
        {
            BbcMaster128Machine machine = Boot("--disk-system=" + value);
            string screen = Screen(machine);
            Assert.That(screen, Does.Contain(there));
            Assert.That(screen, Does.Not.Contain(notThere));
            Assert.That(screen, Does.Contain(">"));
        }

        /// <summary>
        /// The letters come as the setting says, with SHIFT and without.
        /// </summary>
        /// <param name="value">
        /// The setting.
        /// </param>
        /// <param name="expected">
        /// What the keys A and SHIFT-A give.
        /// </param>
        [TestCase("shift-small", "Aa")]
        [TestCase("on", "AA")]
        [TestCase("off", "aA")]
        public void Machine_StartsWithTheCapitals(string value, string expected)
        {
            BbcMaster128Machine machine = Boot("--capitals=" + value);
            IInputMachine keys = machine;
            Press(machine, Abstractions.Input.HostKey.A);
            keys.KeyDown(Abstractions.Input.HostKey.LeftShift);
            Frames(machine, 5);
            Press(machine, Abstractions.Input.HostKey.A);
            keys.KeyUp(Abstractions.Input.HostKey.LeftShift);
            Assert.That(Screen(machine), Does.Contain(">" + expected + " "));
        }

        /// <summary>
        /// The start file of the disk is run when the setting says so, with no key held.
        /// </summary>
        /// <param name="value">
        /// The setting.
        /// </param>
        /// <param name="runs">
        /// Whether the file is run.
        /// </param>
        [TestCase("on", true)]
        [TestCase("off", false)]
        public void Machine_StartsFromTheDisk(string value, bool runs)
        {
            RetroCore.Testing.TestRoms.Require(typeof(BbcMaster128Machine));
            BbcMaster128Machine machine = new BbcMaster128Machine();
            machine.ConfigureFromArgs(new[] { "--start-from-disk=" + value });
            Assert.That(machine.MountDisk(0, "start.ssd", DiskWithStartFile("PRINT 6*7\r")), Is.True);
            Frames(machine, 600);
            Assert.That(Screen(machine).Contains("42", StringComparison.Ordinal), Is.EqualTo(runs));
        }

        /// <summary>
        /// Every value gives the bits the operating system itself writes for the same *CONFIGURE command.
        /// </summary>
        [Test]
        public void EveryValue_IsWhatConfigureWrites()
        {
            BbcMaster128Machine machine = Boot();
            object[][] values = EveryValue();
            for (int i = 0; i < values.Length; i++)
            {
                string name = (string)values[i][0];
                string value = (string)values[i][1];
                int number = (int)values[i][2];
                int mask = (int)values[i][3];
                string command = (string)values[i][5];
                // All bits of the setting wrong first, so that a command that writes nothing fails.
                Configure(machine, number, Byte(machine, number) & ~mask | ~(int)values[i][4] & mask);
                string line = "*CONFIGURE " + command + "\r";
                for (int c = 0; c < line.Length; c++) ((IMatrixKeyboardMachine)machine).QueueChar(line[c]);
                int limit = 20 * line.Length;
                while (limit-- > 0 && (Byte(machine, number) & mask) != (int)values[i][4]) Frames(machine, 1);
                Assert.That(Byte(machine, number) & mask, Is.EqualTo((int)values[i][4]), "*CONFIGURE " + command + ", " + name + "=" + value);
                Frames(machine, 5);
            }
        }

        // ── Helpers ──

        // Name, value, byte, bits of the setting, their value, and the *CONFIGURE command.
        private static object[][] EveryValue()
        {
            List<object[]> all = new List<object[]>
            {
                new object[] { "disk-system", "dfs", 5, 0x0F, 9, "FILE 9" },
                new object[] { "disk-system", "adfs", 5, 0x0F, 13, "FILE 13" },
                new object[] { "start-from-disk", "on", 16, 0x10, 0x10, "BOOT" },
                new object[] { "start-from-disk", "off", 16, 0x10, 0, "NOBOOT" },
                new object[] { "capitals", "shift-small", 11, 0x38, 0x08, "SHCAPS" },
                new object[] { "capitals", "on", 11, 0x38, 0x20, "CAPS" },
                new object[] { "capitals", "off", 11, 0x38, 0x10, "NOCAPS" },
                new object[] { "bell", "loud", 16, 0x02, 0x02, "LOUD" },
                new object[] { "bell", "quiet", 16, 0x02, 0, "QUIET" },
                new object[] { "interlace", "on", 10, 0x10, 0, "TV 0,0" },
                new object[] { "interlace", "off", 10, 0x10, 0x10, "TV 0,1" },
                new object[] { "second-processor", "on", 15, 0x01, 1, "TUBE" },
                new object[] { "second-processor", "off", 15, 0x01, 0, "NOTUBE" },
            };
            for (int i = 0; i < 8; i++)
            {
                all.Add(new object[] { "screen-mode", i.ToString(), 10, 0x0F, i, "MODE " + i });
                all.Add(new object[] { "screen-mode", (128 + i).ToString(), 10, 0x0F, 8 + i, "MODE " + (128 + i) });
                all.Add(new object[] { "serial-speed", ValuesOf("serial-speed")[i], 15, 0x1C, i << 2, "BAUD " + (i + 1) });
                all.Add(new object[] { "serial-format", ValuesOf("serial-format")[i], 16, 0xE0, i << 5, "DATA " + i });
            }
            for (int i = 0; i < 5; i++) all.Add(new object[] { "printer", ValuesOf("printer")[i], 15, 0xE0, i << 5, "PRINT " + i });
            return all.ToArray();
        }

        // The values of the settings in Acorn's order, from Application Note 203.
        private static string[] ValuesOf(string name)
        {
            switch (name)
            {
                case "disk-system": return new[] { "dfs", "adfs" };
                case "capitals": return new[] { "shift-small", "on", "off" };
                case "bell": return new[] { "loud", "quiet" };
                case "screen-mode": return new[] { "0", "1", "2", "3", "4", "5", "6", "7", "128", "129", "130", "131", "132", "133", "134", "135" };
                case "printer": return new[] { "none", "parallel", "serial", "user", "network" };
                case "serial-speed": return new[] { "75", "150", "300", "1200", "2400", "4800", "9600", "19200" };
                case "serial-format": return new[] { "7e2", "7o2", "7e1", "7o1", "8n2", "8n1", "8e1", "8o1" };
                default: return new[] { "on", "off" };
            }
        }

        private static string OtherValue(string name, string value)
        {
            string[] values = ValuesOf(name);
            return values[0] == value ? values[1] : values[0];
        }

        private static bool IsSetting(string name)
        {
            for (int i = 0; i < AsAcornDelivered.Length; i++)
            {
                if (AsAcornDelivered[i].StartsWith("--" + name + "=", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string NewFolder() => Path.Combine(Path.GetTempPath(), "RetroCore-Master-" + Guid.NewGuid().ToString("N"));

        // A machine as the programs start it: the saved memory first, then the chosen settings.
        private static BbcMaster128Machine Start(string folder, params string[] args)
        {
            BbcMaster128Machine machine = new BbcMaster128Machine { NvramDirectoryOverride = folder };
            machine.LoadNonVolatileMemory();
            machine.ConfigureFromArgs(args);
            return machine;
        }

        private static int Byte(BbcMaster128Machine machine, int number) => machine.Rtc!.PeekRegister(First + number);

        // Writes a byte as the operating system does for *CONFIGURE.
        private static void Configure(BbcMaster128Machine machine, int number, int value)
        {
            machine.Rtc!.WriteAddress((byte)(First + number));
            machine.Rtc!.WriteData((byte)value);
        }

        private static BbcMaster128Machine Boot(params string[] args)
        {
            RetroCore.Testing.TestRoms.Require(typeof(BbcMaster128Machine));
            BbcMaster128Machine machine = new BbcMaster128Machine();
            machine.ConfigureFromArgs(args);
            Frames(machine, 200);
            return machine;
        }

        private static void Frames(BbcMaster128Machine machine, int count)
        {
            for (int i = 0; i < count; i++) machine.Run(40_000);
        }

        // Short enough that the key does not repeat.
        private static void Press(BbcMaster128Machine machine, Abstractions.Input.HostKey key)
        {
            ((IInputMachine)machine).KeyDown(key);
            Frames(machine, 2);
            ((IInputMachine)machine).KeyUp(key);
            Frames(machine, 5);
        }

        private static string Screen(BbcMaster128Machine machine)
        {
            StringBuilder text = new StringBuilder();
            for (uint address = 0x7C00; address < 0x7FE8; address++)
            {
                byte code = (byte)(machine.MasterMemory!.ReadDisplayByte(address) & 0x7F);
                text.Append(code >= 0x20 ? (char)code : ' ');
            }
            return text.ToString();
        }

        // A DFS disk of 80 tracks with one file, $.!BOOT, and the option that types its lines (*OPT 4,3). Layout:
        // Acorn Disc Filing System User Guide, the catalogue in sectors 0 and 1.
        private static byte[] DiskWithStartFile(string lines)
        {
            const int sectors = 800;
            byte[] disk = new byte[sectors * 256];
            Encoding.ASCII.GetBytes("START   ").CopyTo(disk, 0);
            Encoding.ASCII.GetBytes("!BOOT  $").CopyTo(disk, 8);
            Encoding.ASCII.GetBytes("    ").CopyTo(disk, 256);
            disk[256 + 5] = 1 * 8;                              // one file
            disk[256 + 6] = 3 << 4 | sectors >> 8;
            disk[256 + 7] = sectors & 0xFF;
            disk[256 + 8 + 4] = (byte)lines.Length;
            disk[256 + 8 + 7] = 2;                              // the file starts in sector 2
            Encoding.ASCII.GetBytes(lines).CopyTo(disk, 512);
            return disk;
        }
    }
}
