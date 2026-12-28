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
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Every RISC-V lab start-up script (<c>run.txt</c>), run through the app's host on the machine
    /// its chapter names: the script must load the lab program with <c>machine.load</c>, print no
    /// error, and leave the first bytes of the program's first loaded segment in RAM.
    /// </summary>
    /// <remarks>
    /// The course repository keeps a copy of these scripts with paths from the course folder;
    /// these are RetroCore's copy, with paths from the repository root. A script in the labs folder
    /// that this table does not name fails the test, so a new lab cannot be left out.
    /// </remarks>
    [TestFixture]
    public sealed class LabScriptsTests
    {
        // Script (from the labs folder) and the machine its chapter starts it on.
        private static readonly string[][] s_scripts =
        {
            new[] { "00-registers/run.txt", "riscv32-bare" },
            new[] { "01-calls/run.txt", "riscv32-bare" },
            new[] { "02-traps/run.txt", "riscv32-bare" },
            new[] { "03-mc/run-rv32.txt", "riscv32-bare" },
            new[] { "03-mc/run-rv64.txt", "riscv64-nuttx" },
            new[] { "04-timer/run.txt", "riscv32-bare" },
            new[] { "06-priv/run.txt", "riscv64-xv6" },
            new[] { "07-paging/run.txt", "riscv64-xv6" },
            new[] { "08-virtio/run.txt", "riscv32-bare" },
            new[] { "10-float/run.txt", "riscv64-xv6" },
        };

        [Test]
        public void EveryLabScript_LoadsItsProgram_OnItsMachine()
        {
            string labs = FindLabsFolder();
            // The scripts' paths are from the repository root: the folder above src.
            string repoRoot = RetroCore.Testing.RepoFolders.RepositoryRoot;

            string[] found = Directory.GetFiles(labs, "run*.txt", SearchOption.AllDirectories);
            for (int i = 0; i < found.Length; i++)
            {
                string relative = Path.GetRelativePath(labs, found[i]).Replace('\\', '/');
                bool named = false;
                for (int j = 0; j < s_scripts.Length; j++)
                {
                    if (s_scripts[j][0] == relative) { named = true; break; }
                }
                Assert.That(named, Is.True, "lab script not in this test's table: " + relative);
            }

            string before = Environment.CurrentDirectory;
            RetroCoreHost.SuppressBackgroundServices = true;
            try
            {
                Environment.CurrentDirectory = repoRoot;
                for (int i = 0; i < s_scripts.Length; i++)
                {
                    RunOne(labs, s_scripts[i][0], s_scripts[i][1]);
                }
            }
            finally
            {
                Environment.CurrentDirectory = before;
            }
        }

        private static void RunOne(string labs, string script, string machineId)
        {
            string scriptPath = Path.Combine(labs, script);
            string elf = ProgramOf(scriptPath);
            ReadFirstSegment(Path.Combine(Environment.CurrentDirectory, elf), out ulong address, out byte[] expected);

            RetroCoreHost host = new RetroCoreHost();
            List<string> lines = new List<string>();
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) =>
            {
                lines.Add(line);
                if (isError) errors.Add(line);
            };
            try
            {
                Assert.That(host.CreateMachine(machineId), Is.True, script + ": machine.create " + machineId + " failed");
                Assert.That(host.RunScript(scriptPath), Is.True, script + ": the script failed: " + string.Join(" | ", lines));
                Assert.That(errors, Is.Empty, script + ": errors: " + string.Join(" | ", errors));
                string loaded = "machine.load: " + Path.GetFileName(elf) + " loaded by " + machineId + ".";
                Assert.That(lines, Does.Contain(loaded), script + ": " + string.Join(" | ", lines));

                lines.Clear();
                Assert.That(host.RunCommand("mem.dump 0x" + address.ToString("X") + " --count 8"), Is.True, script + ": mem.dump failed");
                StringBuilder want = new StringBuilder();
                for (int b = 0; b < 8; b++)
                {
                    if (b > 0) want.Append(' ');
                    want.Append(expected[b].ToString("X2"));
                }
                Assert.That(string.Join("\n", lines), Does.Contain(want.ToString()), script + ": RAM at 0x" + address.ToString("X") + " is not the program");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // The ELF file the script's machine.load line names, as written (relative to the repository root).
        private static string ProgramOf(string scriptPath)
        {
            string[] text = File.ReadAllLines(scriptPath);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i].StartsWith("machine.load ", StringComparison.Ordinal))
                {
                    return text[i].Substring("machine.load ".Length).Trim();
                }
            }
            Assert.Fail(scriptPath + " has no machine.load line");
            return string.Empty;
        }

        // The physical address and first 8 bytes of the first loadable segment (PT_LOAD with data).
        private static void ReadFirstSegment(string elfPath, out ulong address, out byte[] bytes)
        {
            byte[] d = File.ReadAllBytes(elfPath);
            bool is64 = d[4] == 2;
            ulong phoff = is64 ? BitConverter.ToUInt64(d, 0x20) : BitConverter.ToUInt32(d, 0x1C);
            int entrySize = BitConverter.ToUInt16(d, is64 ? 0x36 : 0x2A);
            int count = BitConverter.ToUInt16(d, is64 ? 0x38 : 0x2C);
            for (int i = 0; i < count; i++)
            {
                int o = (int)phoff + i * entrySize;
                uint type = BitConverter.ToUInt32(d, o);
                ulong offset = is64 ? BitConverter.ToUInt64(d, o + 8) : BitConverter.ToUInt32(d, o + 4);
                ulong paddr = is64 ? BitConverter.ToUInt64(d, o + 24) : BitConverter.ToUInt32(d, o + 12);
                ulong fileSize = is64 ? BitConverter.ToUInt64(d, o + 32) : BitConverter.ToUInt32(d, o + 16);
                if (type == 1 && fileSize >= 8)
                {
                    address = paddr;
                    bytes = new byte[8];
                    Array.Copy(d, (int)offset, bytes, 0, 8);
                    return;
                }
            }
            throw new InvalidDataException("no loadable segment in " + elfPath);
        }

        // The RISC-V machine package's labs folder; the package is found by its name, and a
        // missing folder throws.
        private static string FindLabsFolder()
        {
            return RetroCore.Testing.RepoFolders.PackagePath("RetroCore.Machines.RiscV", "tests", "assets", "labs");
        }
    }
}
