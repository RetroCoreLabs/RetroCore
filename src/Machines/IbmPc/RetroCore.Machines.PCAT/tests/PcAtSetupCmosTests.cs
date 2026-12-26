//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Makes the BIOS settings (CMOS) file of every checked-in setup of the 486 CS4031 board, the
    /// way a person sets up a new board: its own AMI BIOS setup program, driven by keys
    /// (<see cref="AmiCs4031Setup"/>), with the setup's disks in the drives.
    /// </summary>
    /// <remarks>
    /// <para>Why: the CS4031 board starts with an empty CMOS and its BIOS stops at
    /// "Press &lt;F1&gt; to RESUME" until the drives are set. A setup that carries the CMOS file
    /// the BIOS itself wrote starts straight away. The 286 and 386 boards need no file: a board
    /// that never saved its CMOS takes the drive types from the disks mounted.</para>
    /// <para>The setups are in the package's <c>setups/pcat486-cs4031/</c> folder. Each one's first
    /// hard disk (and second, when it has one) is copied from the PC/AT media folder to the
    /// temporary folder for the run, so no kept image is written. Floppy A: is set to 1.44 MB
    /// (every floppy these setups name is a 1.44 MB disk); the boot order is A: first only for the
    /// setups that install from a boot floppy onto a hard disk (Quake). The files are written to
    /// the run setting <c>SetupCmosOut</c>, or to <c>retrocore-setup-cmos</c> in the temporary
    /// folder, as <c>&lt;setup folder&gt;/Nvram/cmos-pcat486-cs4031.bin</c>, to be copied into the
    /// setups by hand after a look.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtSetupCmosTests
    {
        private const string Board = "pcat486-cs4031";

        /// <summary>
        /// Every CS4031 setup gets the CMOS its BIOS setup program saves for the setup's disks.
        /// </summary>
        [Test]
        [Explicit("runs the AMI BIOS setup once per setup, minutes; needs the setups' hard disk images in the PC/AT HardDisks folder")]
        public void EveryCs4031Setup_GetsTheCmosItsBiosSetupSaves()
        {
            string setups = Path.Combine(SetupsFolder(), Board);
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string output = TestContext.Parameters.Get("SetupCmosOut", Path.Combine(Path.GetTempPath(), "retrocore-setup-cmos"));
            string[] dirs = Directory.GetDirectories(setups);
            Array.Sort(dirs, StringComparer.Ordinal);
            Assert.That(dirs.Length, Is.GreaterThan(0), "no setups in " + setups);
            List<string> failed = new List<string>();
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                try
                {
                    byte[] cmos = MakeCmos(Path.Combine(dirs[i], "setup.json"), media);
                    string folder = Path.Combine(output, name, "Nvram");
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, "cmos-" + Board + ".bin"), cmos);
                    TestContext.Progress.WriteLine("made the CMOS of '" + name + "'");
                }
                catch (Exception ex) when (ex is AssertionException || ex is IOException || ex is InvalidOperationException)
                {
                    failed.Add(name + ": " + ex.Message);
                }
            }
            Assert.That(failed, Is.Empty, "setups whose CMOS could not be made");
        }

        /// <summary>
        /// The package's checked-in setups folder (<c>setups</c> beside <c>tests</c>).
        /// </summary>
        /// <param name="callerFile">Filled in by the compiler.</param>
        /// <returns>The folder.</returns>
        internal static string SetupsFolder([CallerFilePath] string callerFile = "")
        {
            return Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(callerFile)!)!, "setups");
        }

        // Runs the BIOS setup for one setup's disks and returns the 128 CMOS bytes it saved.
        private static byte[] MakeCmos(string setupFile, string media)
        {
            string? hardDiskC = null;
            string? hardDiskD = null;
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(setupFile)))
            {
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("Storage", out JsonElement storage) && storage.TryGetProperty("Disks", out JsonElement disks))
                {
                    int count = disks.GetArrayLength();
                    for (int i = 0; i < count; i++)
                    {
                        JsonElement disk = disks[i];
                        if (disk.GetProperty("SlotId").GetString() != "hdd") continue;
                        string path = Path.Combine(media, disk.GetProperty("Path").GetString()!);
                        if (disk.GetProperty("Unit").GetInt32() == 0) hardDiskC = path;
                        else hardDiskD = path;
                    }
                }
                bool fpu = root.TryGetProperty("Options", out JsonElement options)
                    && options.TryGetProperty("fpu", out JsonElement f) && f.GetString() == "true";
                bool floppyFirst = hardDiskC != null && Path.GetFileName(Path.GetDirectoryName(setupFile)!).StartsWith("Quake", StringComparison.Ordinal);

                PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
                List<string> copies = new List<string>();
                string nvram = Path.Combine(Path.GetTempPath(), "retrocore-setupcmos-nvram-" + Guid.NewGuid().ToString("N"));
                try
                {
                    if (fpu)
                    {
                        machine.ConfigureFromArgs(new[] { "--fpu=true" });
                    }
                    int typeC = Mount(machine, 0, hardDiskC, copies);
                    int typeD = Mount(machine, 1, hardDiskD, copies);
                    AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", typeC, typeD, floppyFirst, "Main Processor", 60);
                    // The file exactly as the machine keeps it: its own save, into a temporary folder.
                    machine.NvramDirectoryOverride = nvram;
                    Assert.That(machine.SaveNonVolatileMemory(force: true), Is.GreaterThan(0), "the board saved no battery-backed memory");
                    string file = Path.Combine(nvram, "cmos-" + Board + ".bin");
                    Assert.That(File.Exists(file), Is.True, "the board's save wrote no " + file);
                    return File.ReadAllBytes(file);
                }
                finally
                {
                    // Disposing the machine does not close a mounted disk file; unmounting does.
                    machine.UnmountHardDisk(0);
                    machine.UnmountHardDisk(1);
                    machine.Dispose();
                    if (Directory.Exists(nvram))
                    {
                        Directory.Delete(nvram, true);
                    }
                    for (int i = 0; i < copies.Count; i++)
                    {
                        File.Delete(copies[i]);
                    }
                }
            }
        }

        // Mounts a temporary copy of a kept hard disk and returns the drive type the board gave it
        // (CMOS 12h: C in the high nibble, D in the low one; 15 there means the type is in 19h / 1Ah).
        private static int Mount(PcAt486Cs4031Machine machine, int unit, string? image, List<string> copies)
        {
            if (image == null) return 0;
            Assert.That(File.Exists(image), Is.True, "The hard disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-setupcmos-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            copies.Add(copy);
            Assert.That(machine.MountHardDiskFile((byte)unit, copy), Is.True, "mount a copy of " + image);
            byte both = machine.Rtc.ReadRegisterDirect(0x12);
            int nibble = unit == 0 ? both >> 4 : both & 0x0F;
            return nibble == 15 ? machine.Rtc.ReadRegisterDirect((byte)(unit == 0 ? 0x19 : 0x1A)) : nibble;
        }
    }
}
