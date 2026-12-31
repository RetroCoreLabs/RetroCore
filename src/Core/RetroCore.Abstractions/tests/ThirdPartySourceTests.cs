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

using RetroCore.Testing;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Source files that hold work of others say so at the top, and their package carries the licence.
    /// </summary>
    /// <remarks>
    /// Such a file has a licence other than MIT alone in its first lines, or the line that points at the
    /// notices of the package. The notices list each of these files, the holders of the copyright, and the
    /// text of the licence; the project file states the licences the package is under. A tool that puts the
    /// standard header back on a file would break this without any other sign.
    /// </remarks>
    [TestFixture]
    public class ThirdPartySourceTests
    {
        private const string NoticesFile = "THIRD-PARTY-NOTICES.txt";
        private const string Pointer = "// The licence text is in THIRD-PARTY-NOTICES.txt of this package.";
        private const string Spdx = "// SPDX-License-Identifier: ";
        private const string Holders = "copyright-holders:";

        // The part of a source file the header stands in.
        private const int HeaderLines = 25;

        [Test]
        public void EveryFileWithWorkOfOthers_IsInTheNoticesOfItsPackage()
        {
            StringBuilder problems = new StringBuilder();
            int marked = 0;
            string[] folders = RepoFolders.PackageFolders();
            for (int i = 0; i < folders.Length; i++)
            {
                string source = Path.Combine(folders[i], "src");
                if (!Directory.Exists(source)) continue;
                string noticesPath = Path.Combine(folders[i], NoticesFile);
                string notices = File.Exists(noticesPath) ? File.ReadAllText(noticesPath) : string.Empty;
                string project = ProjectText(source);
                string[] files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories);
                for (int k = 0; k < files.Length; k++)
                {
                    string inPackage = Path.GetRelativePath(source, files[k]).Replace('\\', '/');
                    if (inPackage.StartsWith("bin/", StringComparison.Ordinal) || inPackage.StartsWith("obj/", StringComparison.Ordinal)) continue;
                    if (Check(files[k], inPackage, notices, project, problems)) marked++;
                }
            }

            Assert.That(marked, Is.GreaterThan(45), "Too few files with work of others were found: the search is broken, or their headers were replaced.");
            Assert.That(problems.ToString(), Is.Empty);
        }

        [Test]
        public void EveryFileTheNoticesName_IsThere_AndMarked()
        {
            StringBuilder problems = new StringBuilder();
            int named = 0;
            string[] folders = RepoFolders.PackageFolders();
            for (int i = 0; i < folders.Length; i++)
            {
                string noticesPath = Path.Combine(folders[i], NoticesFile);
                if (!File.Exists(noticesPath)) continue;
                string[] lines = File.ReadAllLines(noticesPath);
                bool inList = false;
                for (int k = 0; k < lines.Length; k++)
                {
                    if (lines[k].EndsWith("sed in src/:", StringComparison.Ordinal))
                    {
                        inList = true;
                        continue;
                    }

                    if (!inList) continue;
                    if (!lines[k].StartsWith("    ", StringComparison.Ordinal))
                    {
                        inList = false;
                        continue;
                    }

                    named++;
                    string path = Path.Combine(folders[i], "src", lines[k].Trim());
                    if (!File.Exists(path)) problems.Append(path).AppendLine(" is named in the notices and is not there.");
                    else if (!Header(path).Contains(Pointer)) problems.Append(path).AppendLine(" is named in the notices, and its first lines do not say so.");
                }
            }

            Assert.That(named, Is.GreaterThan(45), "Too few files are named: the search is broken.");
            Assert.That(problems.ToString(), Is.Empty);
        }

        // Checks one file. True when it holds work of others.
        private static bool Check(string path, string inPackage, string notices, string project, StringBuilder problems)
        {
            List<string> header = Header(path);
            bool points = header.Contains(Pointer);
            string licence = "MIT";
            for (int i = 0; i < header.Count; i++)
            {
                if (header[i].StartsWith(Spdx, StringComparison.Ordinal)) licence = header[i].Substring(Spdx.Length).Trim();
            }

            // SoftFloat is a package under one licence of its own, stated in its LICENSE file.
            if (!points && (licence == "MIT" || project.Contains("<PackageLicenseExpression>" + licence + "</PackageLicenseExpression>", StringComparison.Ordinal))) return false;

            if (!points) problems.Append(inPackage).AppendLine(" has another licence and does not say where its text is.");
            if (!notices.Contains(inPackage, StringComparison.Ordinal)) problems.Append(inPackage).Append(" is not in the ").Append(NoticesFile).AppendLine(" of its package.");
            string[] licences = licence.Split(" AND ");
            for (int i = 0; i < licences.Length; i++)
            {
                if (licences[i] != "MIT" && !project.Contains("AND " + licences[i], StringComparison.Ordinal)) problems.Append(inPackage).Append(": the project file does not name ").Append(licences[i]).AppendLine(".");
            }

            for (int i = 0; i < header.Count; i++)
            {
                int at = header[i].IndexOf(Holders, StringComparison.Ordinal);
                if (!points || at < 0 || !header[i].StartsWith("//   ", StringComparison.Ordinal)) continue;
                string names = header[i].Substring(at + Holders.Length).Trim();
                if (!notices.Contains("Copyright " + names, StringComparison.Ordinal)) problems.Append(inPackage).Append(": the notices do not name ").Append(names).AppendLine(".");
            }

            return true;
        }

        private static List<string> Header(string path)
        {
            List<string> lines = new List<string>();
            using StreamReader reader = new StreamReader(path);
            string? line;
            while (lines.Count < HeaderLines && (line = reader.ReadLine()) != null) lines.Add(line);
            return lines;
        }

        private static string ProjectText(string source)
        {
            string[] projects = Directory.GetFiles(source, "*.csproj");
            return projects.Length == 0 ? string.Empty : File.ReadAllText(projects[0]);
        }
    }
}
