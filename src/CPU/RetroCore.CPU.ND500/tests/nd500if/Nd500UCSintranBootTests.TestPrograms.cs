//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable disable
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using RetroIO.Storage.Formats.BlockDevices;
using RetroIO.Storage.Ndfs.BlockDevices;
using RetroIO.Storage.Ndfs.FileSystems;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Norsk Data's own test programs, put on the disk in memory: one zip file in the test data folder for each SINTRAN user.
    /// </summary>
    public partial class Nd500UCSintranBootTests
    {
        private const string UserOfDesmodur = "N500-VERIFY-DOM";
        private const string UserOfFlotilje = "N500-USER-TEST";

        // Every user may do everything with the files: the programs are started by SYSTEM and not by their owner.
        private const ushort AllAccess = 0x7FFF;

        // DESMODUR opens these without a user name, so the user who runs it must have them too.
        private static readonly string[] s_sharedFiles = ["VERSION:DATA", "SDATA1:DATA", "SDATA2:DATA", "SDATA3:DATA", "SDATA4:DATA", "SDATA5:DATA", "SDATA6:DATA"];

        /// <summary>
        /// Puts the user that the running test needs on the disk.
        /// </summary>
        /// <param name="disk">
        /// The disk, which is changed.
        /// </param>
        private static void AddTestPrograms(byte[] disk)
        {
            string test = TestContext.CurrentContext.Test.Name;
            bool desmodur = test.StartsWith("Program_Desmodur", StringComparison.Ordinal);
            if (!desmodur && !test.StartsWith("Program_Flotilje", StringComparison.Ordinal))
            {
                return;
            }

            string user = desmodur ? UserOfDesmodur : UserOfFlotilje;
            using MemoryStream stream = new MemoryStream(disk);
            GenericBlockDevice device = new GenericBlockDevice(NdfsBlockDeviceDescriptor.Create(disk.Length));
            device.Mount(stream, false);
            using NdfsFileSystem files = new NdfsFileSystem();
            files.Initialize(device);

            // Room for the files and for what the programs write.
            Assert.That(files.AddUser(user, 2600), Is.True, "The disk has no room for the user " + user);
            using ZipArchive programs = ZipFile.OpenRead(TestDataFiles.Require("Nd500TestPrograms", user + ".zip"));
            ReadOnlyCollection<ZipArchiveEntry> entries = programs.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                byte[] content = new byte[entries[i].Length];
                using (Stream packed = entries[i].Open())
                {
                    packed.ReadExactly(content);
                }

                string path = user + "/" + entries[i].FullName;
                files.WriteFile(path, content);
                files.SetFileAccess(path, AllAccess);
                if (desmodur && Array.IndexOf(s_sharedFiles, entries[i].FullName) >= 0)
                {
                    files.WriteFile("SYSTEM/" + entries[i].FullName, content);
                }
            }
        }
    }
}
