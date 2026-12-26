// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// Downloads missing SingleStepTests test data files from GitHub.
    /// Files are cached locally after first download, in
    /// <c>TestData/SingleStep68000</c> in the RetroCore data folder. Only tests
    /// marked <c>[Explicit]</c> call this, so a plain test run fetches nothing.
    /// Source: https://github.com/SingleStepTests/680x0/tree/main/68000/v1
    /// </summary>
    internal static class TestDataDownloader
    {
        private const string BaseUrl =
            "https://raw.githubusercontent.com/SingleStepTests/680x0/main/68000/v1/";

        private static readonly HttpClient Client = new HttpClient();
        private static readonly object Lock = new object();

        /// <summary>
        /// Maps our test file names to the repo's file names where they differ.
        /// The repo bundles immediate/quick variants into the parent instruction file.
        /// E.g., ADDI opcodes are in ADD.b.json.gz, ADDQ opcodes are in ADD.b.json.gz, etc.
        /// </summary>
        private static readonly Dictionary<string, string> NameTranslation = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Different naming convention
            { "MOVEQ.json.gz", "MOVE.q.json.gz" },
            { "MULU.w.json.gz", "MULU.json.gz" },
            { "MULS.w.json.gz", "MULS.json.gz" },
            { "DIVU.w.json.gz", "DIVU.json.gz" },
            { "DIVS.w.json.gz", "DIVS.json.gz" },

            // Immediate variants bundled in parent instruction files
            { "ADDI.b.json.gz", "ADD.b.json.gz" },
            { "ADDI.w.json.gz", "ADD.w.json.gz" },
            { "ADDI.l.json.gz", "ADD.l.json.gz" },
            { "ADDQ.b.json.gz", "ADD.b.json.gz" },
            { "ADDQ.w.json.gz", "ADD.w.json.gz" },
            { "ADDQ.l.json.gz", "ADD.l.json.gz" },
            { "SUBI.b.json.gz", "SUB.b.json.gz" },
            { "SUBI.w.json.gz", "SUB.w.json.gz" },
            { "SUBI.l.json.gz", "SUB.l.json.gz" },
            { "SUBQ.b.json.gz", "SUB.b.json.gz" },
            { "SUBQ.w.json.gz", "SUB.w.json.gz" },
            { "SUBQ.l.json.gz", "SUB.l.json.gz" },
            { "CMPI.b.json.gz", "CMP.b.json.gz" },
            { "CMPI.w.json.gz", "CMP.w.json.gz" },
            { "CMPI.l.json.gz", "CMP.l.json.gz" },
            { "CMPM.b.json.gz", "CMP.b.json.gz" },
            { "CMPM.w.json.gz", "CMP.w.json.gz" },
            { "CMPM.l.json.gz", "CMP.l.json.gz" },
            { "ANDI.b.json.gz", "AND.b.json.gz" },
            { "ANDI.w.json.gz", "AND.w.json.gz" },
            { "ANDI.l.json.gz", "AND.l.json.gz" },
            { "ORI.b.json.gz", "OR.b.json.gz" },
            { "ORI.w.json.gz", "OR.w.json.gz" },
            { "ORI.l.json.gz", "OR.l.json.gz" },
            { "EORI.b.json.gz", "EOR.b.json.gz" },
            { "EORI.w.json.gz", "EOR.w.json.gz" },
            { "EORI.l.json.gz", "EOR.l.json.gz" },

            // BRA is condition 0000 (always) — bundled in Bcc
            { "BRA.json.gz", "Bcc.json.gz" },

            // UNLK bundled in LINK
            { "UNLK.json.gz", "LINK.json.gz" },
        };

        /// <summary>
        /// Ensures the test data file exists at the given path.
        /// If missing, downloads it from the SingleStepTests GitHub repo.
        /// Applies name translation for files whose repo names differ from ours.
        /// Returns true if the file is available (existed or was downloaded).
        /// Returns false if download failed.
        /// </summary>
        internal static bool EnsureTestData(string filePath)
        {
            return Fetch(filePath) == null;
        }

        /// <summary>
        /// Gives the name a test file has in the SingleStepTests repo, which differs from our
        /// name for the files listed in <see cref="NameTranslation"/>.
        /// </summary>
        /// <param name="localFileName">Our name of the file, for example "MOVEQ.json.gz".</param>
        /// <returns>The repo's name of the file, for example "MOVE.q.json.gz".</returns>
        private static string RepoFileNameOf(string localFileName)
        {
            // Translate to repo file name if needed
            if (!NameTranslation.TryGetValue(localFileName, out string? translated))
            {
                return localFileName;
            }
            return translated;
        }

        /// <summary>
        /// Gives the address one test file is fetched from, for the text of a failure.
        /// </summary>
        /// <param name="localFileName">Our name of the file, for example "NOP.json.gz".</param>
        /// <returns>The full address of the file in the SingleStepTests repo.</returns>
        internal static string AddressOf(string localFileName)
        {
            return BaseUrl + RepoFileNameOf(localFileName);
        }

        /// <summary>
        /// Does the work of <see cref="EnsureTestData"/>, and says why when the file could not
        /// be fetched, so the test can fail with the reason in its text.
        /// </summary>
        /// <param name="filePath">The full path the file is written to.</param>
        /// <returns>Null when the file is there (it was, or it was fetched); else a short text saying why it is not.</returns>
        internal static string? Fetch(string filePath)
        {
            if (File.Exists(filePath))
                return null;

            string localFileName = Path.GetFileName(filePath);
            string repoFileName = RepoFileNameOf(localFileName);

            lock (Lock)
            {
                // Double-check after acquiring lock (another thread may have downloaded it)
                if (File.Exists(filePath))
                    return null;

                // Ensure directory exists
                string? dir = Path.GetDirectoryName(filePath);
                if (dir != null && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                // If translated, check if the parent file already exists locally
                if (repoFileName != localFileName && dir != null)
                {
                    string parentPath = Path.Combine(dir, repoFileName);
                    if (File.Exists(parentPath))
                    {
                        Console.WriteLine($"  Linking {localFileName} -> {repoFileName} (same test data)");
                        File.Copy(parentPath, filePath);
                        return null;
                    }
                }

                // Download from repo
                string url = BaseUrl + repoFileName;
                try
                {
                    if (repoFileName != localFileName)
                    {
                        Console.WriteLine($"  Downloading test data: {localFileName} (repo: {repoFileName}) ...");
                    }
                    else
                    {
                        Console.WriteLine($"  Downloading test data: {localFileName} ...");
                    }

                    // Download synchronously (NUnit test context)
                    byte[] data = Client.GetByteArrayAsync(url).GetAwaiter().GetResult();

                    // Save with our local file name (not the repo name)
                    File.WriteAllBytes(filePath, data);

                    Console.WriteLine($"  Downloaded: {localFileName} ({data.Length:N0} bytes)");
                    return null;
                }
                catch (HttpRequestException ex)
                {
                    Console.WriteLine($"  Download failed for {localFileName}: {ex.Message}");
                    return "download failed: " + ex.Message;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Error downloading {localFileName}: {ex.Message}");
                    return ex.GetType().Name + ": " + ex.Message;
                }
            }
        }
    }
}
