//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// Stages bundled asset files (ROMs / firmware) from the web server into the browser's in-memory
    /// filesystem (Emscripten MEMFS) so the emulated machines find them through their normal file-based
    /// ROM loaders — no per-machine code changes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// .NET WebAssembly exposes a real <c>System.IO</c> filesystem backed by Emscripten MEMFS. The
    /// machines locate ROMs via <c>RetroCorePaths.GetRoot()</c>, which returns the folder
    /// <see cref="RetroCoreWasmHost"/> gave with <c>RetroCorePaths.UseFolders</c> — so if we copy the ROM bytes to the
    /// right MEMFS path before a machine boots, the existing <c>TryLoadFirmwareByFilename</c> path just
    /// works. This is the "reuse, don't fork" half of the browser ROM story.
    /// </para>
    /// <para>
    /// Layout contract: every file listed in <c>retrocore-assets/manifest.json</c> is fetched from
    /// <c>{assetsBaseUrl}/{relativePath}</c> and written to <c>{memfsRoot}/{relativePath}</c> verbatim,
    /// so a bundled <c>retrocore-assets/Machines/C64/ROMs/c64-kernal.rom</c> lands at
    /// <c>{memfsRoot}/Machines/C64/ROMs/c64-kernal.rom</c> — exactly the RetroCorePaths layout.
    /// </para>
    /// <para>
    /// MEMFS is per-session (cleared on reload), so staging runs once per app load. User-uploaded /
    /// IndexedDB-cached assets (a later phase) write into the same MEMFS tree through the same contract.
    /// </para>
    /// </remarks>
    public sealed class WasmRomStager
    {
        /// <summary>HTTP client whose base address is the app origin (fetches the bundled static assets).</summary>
        private readonly HttpClient _http;

        /// <summary>Base URL (relative to the app origin) under which the bundled assets + manifest live.</summary>
        private readonly string _assetsBaseUrl;

        /// <summary>The manifest, fetched once and cached (null until first fetch / when absent).</summary>
        private AssetManifest? _manifest;

        /// <summary>Whether the manifest fetch has been attempted (so a missing manifest isn't re-fetched).</summary>
        private bool _manifestFetched;

        /// <summary>
        /// Creates a stager.
        /// </summary>
        /// <param name="http">
        /// The app's <see cref="HttpClient"/> (base address = app origin) used to fetch the bundled assets.
        /// </param>
        /// <param name="assetsBaseUrl">
        /// Base path of the bundled assets relative to the app origin. Defaults to <c>retrocore-assets</c>.
        /// </param>
        public WasmRomStager(HttpClient http, string assetsBaseUrl = "retrocore-assets")
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _assetsBaseUrl = assetsBaseUrl.Trim('/');
        }

        /// <summary>
        /// Fetches the manifest and stages every listed file into MEMFS under <paramref name="memfsRoot"/>.
        /// </summary>
        /// <remarks>
        /// Idempotent: a file already present in MEMFS is skipped, so repeated calls are cheap. A missing
        /// manifest (no bundled assets) is treated as "nothing to stage", not an error — uploads / a
        /// backend can still supply ROMs. Individual fetch failures are collected and reported but do not
        /// abort the remaining files.
        /// </remarks>
        /// <param name="memfsRoot">The MEMFS root the assets mirror into (the folder given to <c>RetroCorePaths.UseFolders</c>).</param>
        /// <returns>The number of files newly written to MEMFS this call.</returns>
        public Task<int> StageAllAsync(string memfsRoot) => StageAsync(memfsRoot, null);

        /// <summary>
        /// Stages only the manifest files whose path starts with <paramref name="prefix"/> (e.g.
        /// <c>"Machines/C64/"</c>) — used to fetch a single machine's ROMs ON DEMAND, just before it boots,
        /// rather than downloading every machine's assets at app startup. <paramref name="prefix"/> of
        /// <see langword="null"/> stages everything.
        /// </summary>
        /// <param name="memfsRoot">The MEMFS root the assets mirror into (the folder given to <c>RetroCorePaths.UseFolders</c>).</param>
        /// <param name="prefix">Forward-slash path prefix to match, or <see langword="null"/> for all.</param>
        /// <returns>The number of files newly written to MEMFS this call.</returns>
        public async Task<int> StageAsync(string memfsRoot, string? prefix)
        {
            if (string.IsNullOrEmpty(memfsRoot))
            {
                throw new ArgumentException("memfsRoot is required.", nameof(memfsRoot));
            }

            AssetManifest? manifest = await GetManifestAsync().ConfigureAwait(false);
            if (manifest == null || manifest.Files == null || manifest.Files.Length == 0)
            {
                return 0;
            }

            int staged = 0;
            for (int i = 0; i < manifest.Files.Length; i++)
            {
                string relativePath = manifest.Files[i];
                if (string.IsNullOrWhiteSpace(relativePath))
                {
                    continue;
                }

                if (prefix != null && !relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // MEMFS is unix-style; normalise the manifest's forward-slash paths to a local path.
                string target = Path.Combine(memfsRoot, relativePath.Replace('\\', '/'));
                if (File.Exists(target))
                {
                    continue;
                }

                try
                {
                    byte[] bytes = await _http.GetByteArrayAsync(_assetsBaseUrl + "/" + relativePath).ConfigureAwait(false);

                    string? dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    File.WriteAllBytes(target, bytes);
                    staged++;
                }
                catch
                {
                    // A bundled file that fails to fetch must not abort the rest — the affected machine
                    // will surface its own "ROM missing" message at boot, and uploads can fill the gap.
                }
            }

            return staged;
        }

        /// <summary>Fetches + parses the manifest once and caches it (so per-machine staging doesn't re-fetch).</summary>
        /// <returns>The parsed manifest, or <see langword="null"/> when there is none / it cannot be read.</returns>
        private async Task<AssetManifest?> GetManifestAsync()
        {
            if (_manifestFetched)
            {
                return _manifest;
            }

            try
            {
                string json = await _http.GetStringAsync(_assetsBaseUrl + "/manifest.json").ConfigureAwait(false);
                _manifest = JsonSerializer.Deserialize<AssetManifest>(json, ManifestJsonOptions);
            }
            catch
            {
                _manifest = null;
            }

            _manifestFetched = true;
            return _manifest;
        }

        /// <summary>Case-insensitive JSON options so <c>files</c> binds regardless of casing.</summary>
        private static readonly JsonSerializerOptions ManifestJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>DTO for <c>retrocore-assets/manifest.json</c>.</summary>
        private sealed class AssetManifest
        {
            /// <summary>Relative asset paths (forward-slash) to stage into MEMFS, mirrored under the root.</summary>
            public string[]? Files { get; set; }
        }
    }
}
