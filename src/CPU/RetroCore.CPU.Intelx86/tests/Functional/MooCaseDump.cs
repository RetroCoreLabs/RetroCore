//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Prints whole SingleStepTests/80386 cases - the instruction bytes, every initial and final
    /// register by name, the initial and final memory bytes and the bus cycles the real 386
    /// made - so a failing case can be read in full instead of from the one-line summary.
    /// </summary>
    /// <remarks>
    /// Set SSTEST_DUMP_FILE to the file stem (for example 0FA3) and SSTEST_DUMP_INDEXES to a
    /// comma-separated list of case numbers. The text goes to the test output. The file is read
    /// from <c>TestData/Moo80386</c> in the RetroCore data folder; a file that is not there fails
    /// the test with a text that names the folder and the file.
    /// </remarks>
    [TestFixture]
    [Category("Functional")]
    [Explicit("Diagnostic: prints chosen SingleStepTests/80386 cases in full. Needs the 80386 MOO data set (about 0.6 GB) in "
        + "TestData/Moo80386 in the RetroCore data folder; tests/SingleStep/download-testdata.ps1 fetches it. Ask for this test by name.")]
    public sealed class MooCaseDump
    {
        private static readonly string[] s_reg32Names =
        {
            "CR0", "CR3", "EAX", "EBX", "ECX", "EDX", "ESI", "EDI", "EBP", "ESP",
            "CS", "DS", "ES", "FS", "GS", "SS", "EIP", "EFLAGS", "DR6", "DR7",
        };

        /// <summary>Print the cases named by SSTEST_DUMP_FILE / SSTEST_DUMP_INDEXES.</summary>
        [Test]
        public void Dump386Cases()
        {
            string? stem = Environment.GetEnvironmentVariable("SSTEST_DUMP_FILE");
            string? list = Environment.GetEnvironmentVariable("SSTEST_DUMP_INDEXES");
            Assert.That(string.IsNullOrEmpty(stem) || string.IsNullOrEmpty(list), Is.False, "set SSTEST_DUMP_FILE and SSTEST_DUMP_INDEXES");
            // The data set has the file packed (.MOO.gz) or plain (.MOO). When neither is
            // there, the plain name is asked for, which fails the test with the folder's name.
            const string Area = MooHarnessBase.TestDataAreaPrefix + "80386";
            string path = Path.Combine(TestDataFiles.Folder(Area), stem + ".MOO.gz");
            if (!File.Exists(path)) path = TestDataFiles.Require(Area, stem + ".MOO");

            byte[] bytes;
            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                using FileStream fs = File.OpenRead(path);
                using GZipStream gz = new GZipStream(fs, CompressionMode.Decompress);
                using MemoryStream ms = new MemoryStream();
                gz.CopyTo(ms);
                bytes = ms.ToArray();
            }
            else
            {
                bytes = File.ReadAllBytes(path);
            }
            MooFile file = MooReader.Parse(bytes);

            string[] wanted = list!.Split(',');
            StringBuilder sb = new StringBuilder();
            for (int w = 0; w < wanted.Length; w++)
            {
                uint index = uint.Parse(wanted[w].Trim());
                for (int t = 0; t < file.TestCount; t++)
                {
                    MooTest test = file.Tests[t];
                    if (test.Index != index) continue;
                    sb.Append("==== #").Append(test.Index).Append(" '").Append(test.Name).Append("' bytes:");
                    for (int b = 0; b < test.ByteCount; b++) sb.Append(' ').Append(test.Bytes[b].ToString("X2"));
                    sb.Append('\n');
                    AppendRegs(sb, "initial", test.Initial.Registers);
                    AppendRegs(sb, "final  ", test.Final.Registers);
                    AppendRam(sb, "initial ram", test.Initial);
                    AppendRam(sb, "final ram  ", test.Final);
                    sb.Append("exception: ").Append(test.Exception.Present ? "#" + test.Exception.Number : "none").Append('\n');
                    sb.Append("bus cycles (address latch, data bus, memory status):");
                    for (int c = 0; c < test.CycleCount; c++)
                    {
                        MooCycle cy = test.Cycles[c];
                        if (cy.MemoryStatus == 0 && cy.IoStatus == 0) continue;
                        sb.Append(' ').Append(cy.AddressLatch.ToString("X6")).Append('=').Append(cy.DataBus.ToString("X4"))
                          .Append('/').Append(cy.MemoryStatus.ToString("X"));
                    }
                    sb.Append('\n');
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        private static void AppendRegs(StringBuilder sb, string label, MooRegisterSet regs)
        {
            sb.Append(label).Append(':');
            for (int i = 0; i < s_reg32Names.Length; i++)
            {
                if (regs.TryGetValue(i, out uint v))
                {
                    sb.Append(' ').Append(s_reg32Names[i]).Append('=').Append(v.ToString("X8"));
                }
            }
            sb.Append('\n');
        }

        private static void AppendRam(StringBuilder sb, string label, MooState state)
        {
            sb.Append(label).Append(':');
            for (int i = 0; i < state.RamCount; i++)
            {
                sb.Append(' ').Append(state.Ram[i].Address.ToString("X6")).Append('=').Append(state.Ram[i].Value.ToString("X2"));
            }
            sb.Append('\n');
        }
    }
}
