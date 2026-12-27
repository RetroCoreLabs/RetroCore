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
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// R14 RADIX GUARD (see ND5000UC\AI-FRICTION-REVIEW-2026-08-08.md sec.4 R14).
    /// <para>
    /// Every <see cref="CsAddr"/> constant is a DECIMAL value carrying its real OCTAL control-store
    /// address in the comment (<c>public const int Name = 217;  // @000331 ...</c>). The microcode
    /// world - docs, the LABE cross-reference, mcread - is all OCTAL; the engine compares DECIMAL;
    /// and C# has no octal literal. One wrong hand-conversion silently targets a DIFFERENT routine
    /// that still looks plausible ("327 octal read as decimal -> 0o507"). It has happened.
    /// </para>
    /// <para>
    /// This test reassembles octal-&gt;decimal for every <c>@NNN</c> comment in CsAddr.cs and fails on
    /// any mismatch or any comment that is not valid octal. It reads the SOURCE (not reflection),
    /// because the octal address lives only in the comment. A new constant whose decimal does not
    /// match its stated octal address cannot pass.
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class CsAddrRadixGuardTests
    {
        [Test]
        public void EveryCsAddrConstant_DecimalMatchesItsOctalComment()
        {
            string src = ReadCsAddrSource();

            // public const int Name = 1234;   // @001234 LABEL ...   (first @<octal> after the value)
            Regex rx = new Regex(@"public\s+const\s+int\s+(\w+)\s*=\s*(\d+)\s*;\s*//\s*@(\d+)");
            MatchCollection matches = rx.Matches(src);

            List<string> failures = new List<string>();
            int checkedCount = 0;
            for (int i = 0; i < matches.Count; i++)
            {
                Match m = matches[i];
                string name = m.Groups[1].Value;
                int dec = int.Parse(m.Groups[2].Value);
                string oct = m.Groups[3].Value;

                int fromOctal;
                try
                {
                    fromOctal = Convert.ToInt32(oct, 8); // throws on an 8/9 digit - a bad "octal"
                }
                catch (Exception ex)
                {
                    failures.Add($"{name}: comment @{oct} is not valid octal ({ex.GetType().Name})");
                    continue;
                }

                if (fromOctal != dec)
                {
                    failures.Add($"{name}: decimal {dec} != octal @{oct} (= {fromOctal}) - RADIX TRAP");
                }
                checkedCount++;
            }

            // Sanity: if the regex parsed almost nothing the format drifted and the guard is blind.
            Assert.That(checkedCount, Is.GreaterThan(30),
                "parsed only " + checkedCount + " CsAddr constants - the declaration format changed, "
                + "so this guard is no longer looking at them. Update the regex.");

            Assert.That(failures, Is.Empty,
                "CsAddr octal/decimal mismatches (each is a wrong routine target):\n  "
                + string.Join("\n  ", failures));
        }

        /// <summary>Locate CsAddr.cs: the test file sits in tests\, the constant in the sibling src\.</summary>
        private static string ReadCsAddrSource([CallerFilePath] string thisFile = "")
        {
            if (!string.IsNullOrEmpty(thisFile))
            {
                string testsDir = Path.GetDirectoryName(thisFile)!;
                string candidate = Path.GetFullPath(Path.Combine(testsDir, "..", "src", "CsAddr.cs"));
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate);
                }
            }

            // Fallback for a relocated build: walk up from the test binaries looking for src\CsAddr.cs.
            string? dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "src", "CsAddr.cs");
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate);
                }
                dir = Path.GetDirectoryName(dir);
            }

            Assert.Fail("Could not locate CsAddr.cs from CallerFilePath or by walking up from "
                + AppContext.BaseDirectory);
            return "";
        }
    }
}
