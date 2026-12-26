//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Downloads the Tom Harte SingleStepTests/65x02 v1 corpus from GitHub on demand.
    /// JSON files are large (~1.1 GB total) — they are NOT committed; this downloader
    /// fetches missing files into the local test-data directory the first time a
    /// test asks for them. Subsequent runs read the cached copies. The directory is
    /// <c>TestData/SingleStep6502</c> or <c>TestData/SingleStep65C02</c> in the
    /// RetroCore data folder; the tests that fetch are all marked <c>[Explicit]</c>.
    /// </summary>
    public static class TestDataDownloader
    {
        /// <summary>Raw base URL for the NMOS 6502 corpus (SingleStepTests/65x02 <c>6502/v1</c>).</summary>
        public const string Nmos6502BaseUrl = "https://raw.githubusercontent.com/SingleStepTests/65x02/main/6502/v1/";

        /// <summary>Raw base URL for the WDC 65C02 corpus (SingleStepTests/65x02 <c>wdc65c02/v1</c>).</summary>
        public const string Cmos65C02BaseUrl = "https://raw.githubusercontent.com/SingleStepTests/65x02/main/wdc65c02/v1/";

        private const int TotalOpcodes = 256;
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        /// <summary>
        /// Ensure a single opcode's JSON file exists locally. Downloads from GitHub when missing.
        /// Defaults to the NMOS corpus for backward compatibility.
        /// </summary>
        /// <param name="testDataPath">Local directory holding the JSON corpus.</param>
        /// <param name="opcodeHex">Opcode in lower-hex (e.g. <c>"a9"</c>, <c>"00"</c>, <c>"ff"</c>).</param>
        /// <returns><see langword="true"/> when the file is present (cached or just downloaded).</returns>
        public static bool EnsureOpcodeTestFile(string testDataPath, string opcodeHex)
            => EnsureOpcodeTestFile(testDataPath, opcodeHex, Nmos6502BaseUrl);

        /// <summary>
        /// Ensure a single opcode's JSON file exists locally, fetching from the given
        /// raw corpus base URL when missing. Lets the 65C02 fixture target the
        /// <c>wdc65c02/v1</c> directory while the 6502 fixture targets <c>6502/v1</c>.
        /// </summary>
        /// <param name="testDataPath">Local directory holding the JSON corpus.</param>
        /// <param name="opcodeHex">Opcode in lower-hex (e.g. <c>"89"</c>).</param>
        /// <param name="baseUrl">Raw GitHub base URL ending in '/'; the filename is appended.</param>
        /// <returns><see langword="true"/> when the file is present (cached or just downloaded).</returns>
        public static bool EnsureOpcodeTestFile(string testDataPath, string opcodeHex, string baseUrl)
        {
            string filename = opcodeHex.ToLowerInvariant() + ".json";
            string localPath = Path.Combine(testDataPath, filename);
            if (File.Exists(localPath)) return true;

            return FetchFile(localPath, baseUrl + filename) == null;
        }

        /// <summary>
        /// Fetches one file from its address and writes it to the given path, making the folder
        /// when it is not there. Says why when it could not, so the test can fail with the reason
        /// in its text instead of a bare "not available".
        /// </summary>
        /// <param name="localPath">The full path the file is written to.</param>
        /// <param name="address">The full address the file is fetched from.</param>
        /// <returns>Null when the file was written; else a short text saying why it was not.</returns>
        public static string? FetchFile(string localPath, string address)
        {
            try
            {
                string? folder = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) Directory.CreateDirectory(folder);

                string content = _httpClient.GetStringAsync(address).GetAwaiter().GetResult();
                File.WriteAllText(localPath, content);
                return null;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>
        /// Ensure all 256 opcode JSON files exist locally (NMOS corpus). Slow on first run; cached afterwards.
        /// </summary>
        public static bool EnsureAllTestData(string testDataPath)
        {
            string GitHubBaseUrl = Nmos6502BaseUrl;
            if (!Directory.Exists(testDataPath)) Directory.CreateDirectory(testDataPath);

            int downloaded = 0;
            int failed = 0;
            for (int opcode = 0; opcode < TotalOpcodes; opcode++)
            {
                string filename = opcode.ToString("x2") + ".json";
                string localPath = Path.Combine(testDataPath, filename);
                if (File.Exists(localPath)) continue;

                try
                {
                    string content = _httpClient.GetStringAsync(GitHubBaseUrl + filename).GetAwaiter().GetResult();
                    File.WriteAllText(localPath, content);
                    downloaded++;
                }
                catch
                {
                    failed++;
                }
            }
            return failed < TotalOpcodes;
        }
    }
}
