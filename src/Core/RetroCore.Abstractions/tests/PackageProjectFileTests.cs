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
    /// Pins the package details standard: what every package project file must say itself, and
    /// what only the shared build file may say.
    /// </summary>
    /// <remarks>
    /// <para>The rule (see <c>docs/PACKAGE-STANDARD.md</c>): a project file that makes a NuGet
    /// package carries its own <c>PackageId</c>, <c>Description</c>, <c>PackageTags</c> and
    /// <c>PackageReadmeFile</c>, and packs a README that exists. Author, company, licence, icon,
    /// project page and repository address are the same for every package and are set once, in
    /// <c>eng/build/Directory.Build.props</c>. All packages live in one repository, so no project
    /// file may name a repository of its own: SourceLink and the package page would then point
    /// at a place that does not hold the code.</para>
    /// <para>The tests read the project files as text. They do not build anything.</para>
    /// </remarks>
    [TestFixture]
    public class PackageProjectFileTests
    {
        /// <summary>The one repository every package comes from.</summary>
        private const string RepositoryAddress = "https://github.com/RetroCoreLabs/RetroCore";

        /// <summary>
        /// Elements a package project file must carry itself.
        /// </summary>
        private static readonly string[] s_requiredInProject =
        {
            "PackageId", "Description", "PackageTags", "PackageReadmeFile",
        };

        /// <summary>
        /// Elements that are set once in the shared build file and must not be repeated per project.
        /// </summary>
        /// <remarks>
        /// Licence and copyright are not in this list on purpose: a package that carries code
        /// under another licence (SoftFloat, BSD-3-Clause) states its own.
        /// </remarks>
        private static readonly string[] s_sharedOnly =
        {
            "RepositoryUrl", "RepositoryType", "PackageProjectUrl", "Authors", "Company", "PackageIcon",

            // The SourceLink and symbol switches. Four CPU packages once switched SourceLink off
            // themselves ("nested inside monorepo"); their packages then carried no commit.
            "EnableSourceLink", "EnableSourceControlManagerQueries", "PublishRepositoryUrl",
            "EmbedUntrackedSources", "IncludeSymbols", "SymbolPackageFormat",
        };

        [Test]
        public void EveryPackageProject_CarriesItsOwnDetails_AndNoneOfTheSharedOnes()
        {
            List<string> projects = ProjectFiles();
            Assert.That(projects.Count, Is.GreaterThan(100), "The search for project files found too few: the folder lookup is broken.");

            StringBuilder problems = new StringBuilder();
            int packages = 0;

            for (int i = 0; i < projects.Count; i++)
            {
                string path = projects[i];
                string text = File.ReadAllText(path);
                string shown = Path.GetRelativePath(RepoFolders.Src, path);

                for (int k = 0; k < s_sharedOnly.Length; k++)
                {
                    if (text.Contains("<" + s_sharedOnly[k] + ">", StringComparison.Ordinal))
                    {
                        problems.Append(shown).Append(": sets <").Append(s_sharedOnly[k])
                            .AppendLine(">, which belongs in eng/build/Directory.Build.props only.");
                    }
                }

                if (!text.Contains("<PackageId>", StringComparison.Ordinal))
                {
                    continue;
                }

                packages++;
                for (int k = 0; k < s_requiredInProject.Length; k++)
                {
                    string value = ElementValue(text, s_requiredInProject[k]);
                    if (value.Length == 0)
                    {
                        problems.Append(shown).Append(": <").Append(s_requiredInProject[k]).AppendLine("> is missing or empty.");
                    }
                }

                string readme = ElementValue(text, "PackageReadmeFile");
                if (readme.Length != 0)
                {
                    string packed = PackedFile(text, readme);
                    if (packed.Length == 0)
                    {
                        problems.Append(shown).Append(": names ").Append(readme).AppendLine(" as the package README but packs no such file.");
                    }
                    else if (!File.Exists(ProjectPath(path, packed)))
                    {
                        problems.Append(shown).Append(": packs ").Append(packed).AppendLine(", which does not exist.");
                    }
                }
            }

            Assert.That(packages, Is.GreaterThan(100), "Too few package projects were found: the PackageId search is broken.");
            Assert.That(problems.ToString(), Is.Empty, "Package project files that break the package details standard:" + Environment.NewLine + problems);
        }

        [Test]
        public void SharedBuildFile_SetsTheOneRepositoryAddress_AndTheGitHubSourceLinkProviderOnly()
        {
            string path = Path.Combine(RepoFolders.Src, "eng", "build", "Directory.Build.props");
            string text = File.ReadAllText(path);

            Assert.Multiple(() =>
            {
                Assert.That(ElementValue(text, "RepositoryUrl"), Is.EqualTo(RepositoryAddress));
                Assert.That(ElementValue(text, "PackageProjectUrl"), Is.EqualTo(RepositoryAddress));
                Assert.That(ElementValue(text, "RepositoryType"), Is.EqualTo("git"));
                Assert.That(ElementValue(text, "PublishRepositoryUrl"), Is.EqualTo("true"));
                Assert.That(ElementValue(text, "EmbedUntrackedSources"), Is.EqualTo("true"));
                Assert.That(ElementValue(text, "IncludeSymbols"), Is.EqualTo("true"));
                Assert.That(ElementValue(text, "SymbolPackageFormat"), Is.EqualTo("snupkg"));
                Assert.That(ElementValue(text, "Authors"), Is.Not.Empty);
                Assert.That(ElementValue(text, "Company"), Is.Not.Empty);
                Assert.That(ElementValue(text, "PackageLicenseExpression"), Is.EqualTo("MIT"));
                Assert.That(ElementValue(text, "PackageIcon"), Is.Not.Empty);
                Assert.That(text, Does.Contain("Include=\"Microsoft.SourceLink.GitHub\""));
                Assert.That(text, Does.Not.Contain("Microsoft.SourceLink.AzureRepos"), "The repository lives on GitHub only.");
            });
        }

        /// <summary>
        /// Finds every project file in every package folder, leaving out build output.
        /// </summary>
        /// <returns>Full paths.</returns>
        private static List<string> ProjectFiles()
        {
            List<string> found = new List<string>();
            string[] folders = RepoFolders.PackageFolders();
            string bin = Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar;
            string obj = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;

            for (int i = 0; i < folders.Length; i++)
            {
                string[] files = Directory.GetFiles(folders[i], "*.csproj", SearchOption.AllDirectories);
                for (int k = 0; k < files.Length; k++)
                {
                    if (files[k].Contains(bin, StringComparison.OrdinalIgnoreCase) || files[k].Contains(obj, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!found.Contains(files[k]))
                    {
                        found.Add(files[k]);
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// Gets the trimmed text of the first <c>&lt;name&gt;...&lt;/name&gt;</c> element.
        /// </summary>
        /// <param name="text">The project file text.</param>
        /// <param name="name">The element name.</param>
        /// <returns>The text, or an empty string when the element is not there.</returns>
        private static string ElementValue(string text, string name)
        {
            string open = "<" + name + ">";
            int start = text.IndexOf(open, StringComparison.Ordinal);
            if (start < 0)
            {
                return string.Empty;
            }
            start += open.Length;
            int end = text.IndexOf("</" + name + ">", start, StringComparison.Ordinal);
            if (end < 0)
            {
                return string.Empty;
            }
            return text.Substring(start, end - start).Trim();
        }

        /// <summary>
        /// Turns a path written in a project file into a full path on this computer.
        /// </summary>
        /// <remarks>
        /// Project files here write folders with a backslash, and the build takes that on every
        /// system. Linux and macOS do not: there a backslash is an ordinary character in a file
        /// name, so <c>..\README.md</c> would name one file in the project's own folder.
        /// </remarks>
        /// <param name="projectFile">The project file, full path.</param>
        /// <param name="written">The path as written in the project file.</param>
        /// <returns>The full path.</returns>
        private static string ProjectPath(string projectFile, string written)
        {
            string local = written.Replace('\\', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectFile)!, local));
        }

        /// <summary>
        /// Finds the path of the packed file with the given file name: the <c>Include</c> of a
        /// line that has <c>Pack="true"</c>.
        /// </summary>
        /// <param name="text">The project file text.</param>
        /// <param name="fileName">The file name to look for, for example <c>README.md</c>.</param>
        /// <returns>The path as written in the project file, or an empty string.</returns>
        private static string PackedFile(string text, string fileName)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (!line.Contains("Pack=\"true\"", StringComparison.Ordinal))
                {
                    continue;
                }
                int at = line.IndexOf("Include=\"", StringComparison.Ordinal);
                if (at < 0)
                {
                    continue;
                }
                at += "Include=\"".Length;
                int end = line.IndexOf('"', at);
                if (end < 0)
                {
                    continue;
                }
                string include = line.Substring(at, end - at);
                // A file may be packed under another name: PackagePath="\README.md" makes PACKAGE.md the package README.
                if (include.EndsWith(fileName, StringComparison.OrdinalIgnoreCase)
                    || line.Contains("PackagePath=\"\\" + fileName + "\"", StringComparison.OrdinalIgnoreCase))
                {
                    return include;
                }
            }
            return string.Empty;
        }
    }
}
