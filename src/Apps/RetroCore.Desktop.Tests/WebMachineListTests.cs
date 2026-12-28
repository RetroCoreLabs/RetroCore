//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

using RetroCore.Testing;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The web app names its machine packages twice: as project references, and as a list in
    /// <c>Program.cs</c> that makes the browser load them. A package that is only a reference is
    /// carried along and never shown.
    /// </summary>
    [TestFixture]
    public sealed class WebMachineListTests
    {
        [Test]
        public void EveryMachinePackageTheWebAppCarries_IsInTheListItLoads()
        {
            string web = Path.Combine(RepoFolders.RepositoryRoot, "src", "Apps", "RetroCore.Web");
            List<string> carried = Names(File.ReadAllText(Path.Combine(web, "RetroCore.Web.csproj")), @"<ProjectReference Include=""[^""]*\\(RetroCore\.Machines\.\w+)\.csproj""");
            List<string> loaded = Names(File.ReadAllText(Path.Combine(web, "Program.cs")), @"^\s*""(RetroCore\.Machines\.\w+)""");

            Assert.That(carried, Is.Not.Empty);
            Assert.That(loaded, Is.EquivalentTo(carried));
        }

        // The names the first group of a pattern catches, line by line.
        private static List<string> Names(string text, string pattern)
        {
            List<string> names = new List<string>();
            for (Match match = Regex.Match(text, pattern, RegexOptions.Multiline); match.Success; match = match.NextMatch())
            {
                names.Add(match.Groups[1].Value);
            }
            return names;
        }
    }
}
