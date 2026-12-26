//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// No AXAML file may paint chrome with a literal colour.
    ///
    /// <para>This is a guard for a whole class of defect rather than one instance of it. A window
    /// whose colours are hardcoded still loads, lays out and renders perfectly, so every render
    /// test passes while the app quietly ignores the user's chosen theme. The only cheap way to
    /// catch it is to look at the source.</para>
    ///
    /// <para>Deliberate exceptions are listed in <see cref="Allowed"/> with the reason. They are
    /// colours that CARRY MEANING — a lit LED, a connected badge — where the shade is the signal
    /// and theming it would erase what it says.</para>
    /// </summary>
    [TestFixture]
    public class HardcodedChromeColourTests
    {
        /// <summary>
        /// Literal colours permitted in AXAML, by the value itself, with the reason.
        /// </summary>
        private static readonly Dictionary<string, string> Allowed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["#1F3D24"] = "Connected-state badge ground — semantic, like an LED.",
        };

        /// <summary>Matches a literal colour used as a paint attribute.</summary>
        /// <remarks>
        /// Only <c>Foreground</c> / <c>Background</c> / <c>BorderBrush</c> attributes. A literal hex
        /// elsewhere is usually not a colour at all — the Terminal tab's hex-entry boxes carry
        /// <c>PlaceholderText="#33FF33"</c>, which is placeholder TEXT and must not be rewritten.
        /// </remarks>
        private static readonly Regex PaintLiteral = new Regex(
            "(Foreground|Background|BorderBrush)\\s*=\\s*\"(#[0-9A-Fa-f]{6,8})\"",
            RegexOptions.Compiled);

        /// <summary>Find the UI project directory by walking up from the test binaries.</summary>
        /// <returns>The directory holding the UI project file.</returns>
        private static string FindUiProjectDirectory()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "RetroCore.Desktop");
                if (File.Exists(Path.Combine(candidate, "RetroCore.Desktop.csproj")))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }

            // Hard failure rather than a skip: a guard that quietly stops running is worse than no
            // guard, because everyone assumes it is still watching.
            throw new DirectoryNotFoundException(
                "Could not locate the RetroCore.Desktop project from " + AppContext.BaseDirectory);
        }

        [Test]
        public void NoAxamlPaintsChromeWithALiteralColour()
        {
            string root = FindUiProjectDirectory();
            string[] files = Directory.GetFiles(root, "*.axaml", SearchOption.AllDirectories);

            List<string> offenders = new List<string>();
            int scanned = 0;

            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                {
                    continue;
                }

                // The theme files are where colours are DEFINED; literals are the whole point there.
                string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                if (relative.StartsWith("Styles" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || relative.StartsWith("Debugger" + Path.DirectorySeparatorChar + "Themes" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                string[] lines = File.ReadAllLines(file);
                for (int n = 0; n < lines.Length; n++)
                {
                    foreach (Match match in PaintLiteral.Matches(lines[n]))
                    {
                        string colour = match.Groups[2].Value;
                        if (Allowed.ContainsKey(colour)) continue;

                        offenders.Add(relative + ":" + (n + 1) + "  " + match.Value.Trim());
                    }
                }
            }

            TestContext.Out.WriteLine("scanned " + scanned + " AXAML files under " + root);

            Assert.That(scanned, Is.GreaterThan(0),
                "No AXAML was scanned, so this guard proves nothing.");
            Assert.That(offenders, Is.Empty,
                "These paint chrome with a literal colour instead of a theme brush, so they will "
                + "ignore the user's theme:" + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }
    }
}
