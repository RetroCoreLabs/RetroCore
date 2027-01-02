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

using RetroCore.Desktop.Hosting;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base.Help;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The help of every machine in the program: its files are inside the packages, its marks are known and its
    /// links lead somewhere, in the program and on GitHub.
    /// </summary>
    [TestFixture]
    public sealed class EveryMachineHelpTests
    {
        private const string FieldStart = "<!--=";
        private const string OnlyStart = "<!--only:";

        /// <summary>Works on one machine of the catalogue.</summary>
        /// <param name="entry">The machine.</param>
        /// <param name="type">Its class.</param>
        private delegate void MachineCheck(MachineCatalogueEntry entry, Type type);

        /// <summary>Every machine can be asked for help, and the two written first have their chapters.</summary>
        [Test]
        public void EveryMachine_HasHelp()
        {
            Dictionary<string, string> chapters = new Dictionary<string, string>();
            ForEachMachine((entry, type) =>
            {
                MachineHelp help = new MachineHelp(type);
                string keys = string.Empty;
                for (int i = 0; i < help.Chapters.Count; i++)
                {
                    Assert.That(help.ToPlainText(help.Chapters[i]), Is.Not.Empty, entry.Id + " " + help.Chapters[i].Key);
                    keys += help.Chapters[i].Key + " ";
                }

                chapters[entry.Id] = keys.Trim();
            });

            Assert.That(chapters["commodorelcd"], Is.EqualTo("about start problems reference"));
            string[] sparcstations =
            {
                "sun4m-lx", "sun4m-ss4", "sun4m-ss5", "sun4m-ss10", "sun4m-ss20", "sun4m-classic",
                "sun4c", "sun4c-ipx", "sun4c-ss1", "sun4c-ss1p", "sun4c-ipc",
            };
            for (int i = 0; i < sparcstations.Length; i++)
            {
                Assert.That(chapters[sparcstations[i]], Is.EqualTo("about start media install login network problems reference"), sparcstations[i]);
            }

            Assert.That(chapters["c64"], Is.EqualTo("about start media problems reference"));
            Assert.That(chapters["c128"], Is.EqualTo("about start media install problems reference"));
            Assert.That(chapters["sun3"], Is.EqualTo("about start media login network problems reference"));
            Assert.That(chapters["sun2"], Is.EqualTo("about start media network problems reference"));
            string[] personalComputers = { "pcxt", "pcat286", "pcat386", "pcat486", "pcat486-cs4031" };
            for (int i = 0; i < personalComputers.Length; i++)
            {
                Assert.That(chapters[personalComputers[i]], Is.EqualTo("about start media install network problems reference"), personalComputers[i]);
            }

            string[] homeComputers =
            {
                "mac128", "mac512", "macclassic", "macse", "macIIci", "amiga500", "atarist", "megast",
                "bbcmicro", "bbcmicroa", "bbcmicrobplus64", "bbcmicrobplus128", "bbcmaster128", "applei",
                "dragon32", "dragon64", "coco1", "coco2", "coco3", "zxspectrum", "zxspectrumplus", "zxspectrum128", "zxspectrumplus2",
                "zxspectrumplus2a", "zxspectrumplus3", "zxspectrum16k", "tiki100",
            };
            for (int i = 0; i < homeComputers.Length; i++)
            {
                Assert.That(chapters[homeComputers[i]], Is.EqualTo("about start media problems reference"), homeComputers[i]);
            }

            string[] withCards =
            {
                "appleii-original", "appleiiplus", "appleii-jplus", "appleiie", "appleiie-enhanced", "appleii-clone",
            };
            for (int i = 0; i < withCards.Length; i++)
            {
                Assert.That(chapters[withCards[i]], Is.EqualTo("about start media cards problems reference"), withCards[i]);
            }

            string[] startOnly = { "accp", "tinybasic68k", "cpm80" };
            for (int i = 0; i < startOnly.Length; i++)
            {
                Assert.That(chapters[startOnly[i]], Is.EqualTo("about start reference"), startOnly[i]);
            }

            Assert.That(chapters["nd100"], Is.EqualTo("about start media network problems reference"), "nd100");
            Assert.That(chapters["nd500"], Is.EqualTo("about start reference"), "nd500");
            Assert.That(chapters["cpmz80"], Is.EqualTo("about start media reference"), "cpmz80");

            string[] others =
            {
                "tdv2200", "tdv2215", "s360-generic", "s370-generic", "riscv32-bare", "riscv32-rtos", "riscv64-xv6",
                "riscv64-nuttx", "riscv64-linux", "riscv64-linux-screen", "riscv64-debian", "riscv64-debian-desktop",
            };
            for (int i = 0; i < others.Length; i++)
            {
                Assert.That(chapters[others[i]], Is.EqualTo("about start problems reference"), others[i]);
            }
        }

        /// <summary>A help set a machine names has at least one file in its package, and every file is a chapter.</summary>
        [Test]
        public void EverySetNamed_IsInThePackage_AndEveryFileIsAChapter()
        {
            ForEachMachine((entry, type) =>
            {
                IReadOnlyList<string> sets = MachineHelpText.SetsOf(type);
                string[] names = type.Assembly.GetManifestResourceNames();
                for (int s = 0; s < sets.Count; s++)
                {
                    int found = 0;
                    string start = MachineHelpText.ResourcePrefix + sets[s] + "/";
                    for (int n = 0; n < names.Length; n++)
                    {
                        if (!names[n].StartsWith(start, StringComparison.Ordinal)) continue;
                        found++;
                        MachineHelpChapter? chapter = MachineHelpChapters.FromLink(names[n]);
                        Assert.That(chapter, Is.Not.Null.And.Not.SameAs(MachineHelpChapters.Reference), names[n] + " is not the file of a chapter");
                    }

                    Assert.That(found, Is.GreaterThan(0), entry.Id + ": no file of the help set " + sets[s] + " is in " + type.Assembly.GetName().Name);
                }
            });
        }

        /// <summary>Every field in a help file is known and stated by the machine, and every id in an "only" mark is a machine.</summary>
        [Test]
        public void EveryMark_IsKnown()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                ForEachFile((entry, type, name, text) =>
                {
                    for (int at = text.IndexOf(FieldStart, StringComparison.Ordinal); at >= 0; at = text.IndexOf(FieldStart, at + 1, StringComparison.Ordinal))
                    {
                        int end = text.IndexOf("-->", at, StringComparison.Ordinal);
                        string field = text.Substring(at + FieldStart.Length, end - at - FieldStart.Length);
                        if (field == "roms")
                        {
                            Assert.That(MachineHelpMarks.Apply("<!--=roms-->\nas written in the file\n<!--/-->", type), Does.Not.Contain("as written in the file"), name + ": " + entry.Id + " states no ROM");
                            continue;
                        }

                        Assert.That(MachineHelpMarks.Field(field, type), Is.Not.Null, name + ": the field '" + field + "' for " + entry.Id);
                    }

                    for (int at = text.IndexOf(OnlyStart, StringComparison.Ordinal); at >= 0; at = text.IndexOf(OnlyStart, at + 1, StringComparison.Ordinal))
                    {
                        int end = text.IndexOf("-->", at, StringComparison.Ordinal);
                        string[] ids = text.Substring(at + OnlyStart.Length, end - at - OnlyStart.Length).Split(',');
                        for (int i = 0; i < ids.Length; i++)
                        {
                            Assert.That(host.Catalogue.FindById(ids[i].Trim()), Is.Not.Null, name + ": no machine '" + ids[i].Trim() + "'");
                        }
                    }
                });
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// Every link of a chapter leads to a chapter this machine has (and to a heading in it), or to a full https address.
        /// </summary>
        [Test]
        public void EveryLink_LeadsSomewhere()
        {
            ForEachMachine((entry, type) =>
            {
                MachineHelp help = new MachineHelp(type);
                for (int c = 0; c < help.Chapters.Count; c++)
                {
                    if (help.Chapters[c] == MachineHelpChapters.Reference) continue;
                    List<HelpInline> links = LinksOf(help.Read(help.Chapters[c]));
                    for (int i = 0; i < links.Count; i++)
                    {
                        string where = entry.Id + " " + help.Chapters[c].Key + ": " + links[i].Target;
                        if (links[i].Target.StartsWith("https://", StringComparison.Ordinal)) continue;
                        Assert.That(links[i].Kind, Is.EqualTo(HelpInlineKind.Link), where + " is a picture, which needs a full address");
                        MachineHelpChapter chapter = links[i].Target[0] == '#' ? help.Chapters[c] : MachineHelpChapters.FromLink(links[i].Target)!;
                        Assert.That(help.Chapters, Does.Contain(chapter), where);
                        string anchor = HelpAnchor.FromLink(links[i].Target);
                        if (anchor.Length > 0) Assert.That(AnchorsOf(help.Read(chapter)), Does.Contain(anchor), where);
                    }
                }
            });
        }

        /// <summary>The same links work on GitHub: the file a link names lies there, counted from the file it is in.</summary>
        [Test]
        public void EveryFileLink_IsRightInTheRepository()
        {
            string[] files = Directory.GetFiles(Path.Combine(RepoFolders.Src, "Machines"), "*.md", SearchOption.AllDirectories);
            int checkedLinks = 0;
            for (int f = 0; f < files.Length; f++)
            {
                string path = files[f].Replace('\\', '/');
                if (!path.Contains("/Help/", StringComparison.Ordinal)) continue;
                List<HelpInline> links = LinksOf(HelpMarkdownReader.Read(File.ReadAllText(files[f])));
                for (int i = 0; i < links.Count; i++)
                {
                    string target = links[i].Target.Split('#')[0];
                    if (target.Length == 0 || target.Contains("://", StringComparison.Ordinal)) continue;
                    Assert.That(File.Exists(Path.GetFullPath(target, Path.GetDirectoryName(files[f])!)), Is.True, path + ": " + links[i].Target);
                    checkedLinks++;
                }
            }

            Assert.That(checkedLinks, Is.GreaterThan(0), "no help file was found: the test looks in the wrong folder");
        }

        /// <summary>machine.help shows any machine's help while none runs, and the running one's without naming it.</summary>
        [Test]
        public void MachineHelpCommand_NeedsNoRunningMachine()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                Assert.That(Run(host, "machine.help"), Does.Contain("No machine is running"));
                Assert.That(Run(host, "machine.help sun4m-lx"), Does.Contain("machine.help sun4m-lx install").And.Contain("Install the operating system"));
                Assert.That(Run(host, "machine.help sun4m-lx install"), Does.Contain("boot cdrom").And.Contain("suninstall").And.Not.Contain("<!--"));
                Assert.That(Run(host, "machine.help sun4m-lx start"), Does.Contain("lx.bin").And.Not.Contain("ss5.bin"), "only this machine's ROM");
                Assert.That(Run(host, "machine.help commodorelcd network"), Does.Contain("Commodore LCD has no chapter 'network'").And.Contain("machine.help commodorelcd start"));
                Assert.That(Run(host, "machine.help nosuch"), Does.Contain("'nosuch' is not a chapter and not a machine"));
                Assert.That(Run(host, "machine.help commodorelcd all"), Does.Contain("Left Alt").And.Contain("Named keys"));
                Assert.That(Run(host, "machine.about commodorelcd"), Does.Contain("Winter CES"));
            }
            finally
            {
                host.Shutdown();
            }
        }

        private delegate void FileCheck(MachineCatalogueEntry entry, Type type, string name, string text);

        private static void ForEachFile(FileCheck check)
        {
            ForEachMachine((entry, type) =>
            {
                IReadOnlyList<string> sets = MachineHelpText.SetsOf(type);
                for (int s = 0; s < sets.Count; s++)
                {
                    for (int c = 0; c < MachineHelpChapters.All.Count; c++)
                    {
                        string? text = MachineHelpText.ReadFile(type, sets[s], MachineHelpChapters.All[c].Key);
                        if (text != null) check(entry, type, sets[s] + "/" + MachineHelpChapters.All[c].Key + ".md", text);
                    }
                }
            });
        }

        private static void ForEachMachine(MachineCheck check)
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                Assert.That(host.Catalogue.Entries, Is.Not.Empty);
                for (int i = 0; i < host.Catalogue.Entries.Count; i++)
                {
                    MachineCatalogueEntry entry = host.Catalogue.Entries[i];
                    Type? type = MachineTypes.Find(entry);
                    Assert.That(type, Is.Not.Null, entry.Id);
                    check(entry, type!);
                }
            }
            finally
            {
                host.Shutdown();
            }
        }

        private static List<HelpInline> LinksOf(IReadOnlyList<HelpBlock> blocks)
        {
            List<HelpInline> links = new List<HelpInline>();
            for (int b = 0; b < blocks.Count; b++)
            {
                AddLinks(links, blocks[b].Text);
                for (int r = 0; r < blocks[b].Rows.Count; r++)
                {
                    for (int c = 0; c < blocks[b].Rows[r].Count; c++) AddLinks(links, blocks[b].Rows[r][c]);
                }
            }

            return links;
        }

        private static void AddLinks(List<HelpInline> links, IReadOnlyList<HelpInline> text)
        {
            for (int i = 0; i < text.Count; i++)
            {
                if (text[i].Target.Length > 0) links.Add(text[i]);
            }
        }

        private static List<string> AnchorsOf(IReadOnlyList<HelpBlock> blocks)
        {
            List<string> anchors = new List<string>();
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i].Kind == HelpBlockKind.Heading) anchors.Add(HelpAnchor.Of(HelpConsoleText.PlainText(blocks[i].Text)));
            }

            return anchors;
        }

        private static string Run(RetroCoreHost host, string commandLine)
        {
            List<string> lines = new List<string>();
            void Capture(string line, bool isError) => lines.Add(line);
            host.Output.LineEmitted += Capture;
            try
            {
                host.RunCommand(commandLine);
            }
            finally
            {
                host.Output.LineEmitted -= Capture;
            }

            return string.Join("\n", lines);
        }
    }
}
