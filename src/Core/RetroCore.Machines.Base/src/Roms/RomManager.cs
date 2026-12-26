//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Generic ROM resolver for the RetroCore machine ecosystem. Reflects the
    /// <see cref="MachineRomAttribute"/> slots declared on a machine type,
    /// locates each slot's file under the machine's ROM directories
    /// (<see cref="MediaDirectoryAttribute"/> + <see cref="RetroCorePaths.GetMachineHome(System.Type)"/>),
    /// verifies size + MD5, honours per-slot overrides, and returns a structured
    /// per-slot report.
    ///
    /// <para>This centralises ROM handling that machines previously each
    /// re-implemented (ad-hoc candidate lists + silent fallbacks). The machine
    /// calls <see cref="Resolve(System.Type,System.Collections.Generic.IReadOnlyDictionary{string,string},string)"/>
    /// during construction, feeds the resolved bytes to its bus, and stores the
    /// report via <see cref="MachineBase.SetRomReport"/>. The host inspects the
    /// report to surface missing / wrong ROMs to the user.</para>
    ///
    /// <para><b>Override precedence</b> (highest first):</para>
    /// <list type="number">
    ///   <item><description>The <c>overrides</c> dictionary passed by the caller (e.g. CLI <c>--rom:&lt;slot&gt;=&lt;path&gt;</c>).</description></item>
    ///   <item><description>A <c>roms.override.json</c> file in the machine home — a JSON object of <c>{ "slot": "absolute\\path" }</c> for persistent, GUI-writable overrides. Several models can share one machine home (the four PC/AT models share one folder), so an entry whose value is an object named after a model's <c>[Machine]</c> Id applies to that model only and wins over a plain line, which every model in the folder shares. An empty path in a model's section switches the shared line off for that model.</description></item>
    ///   <item><description>Normal resolution: the slot's candidate filenames under the declared ROM directories.</description></item>
    /// </list>
    /// </summary>
    public static class RomManager
    {
        /// <summary>Name of the optional persistent per-slot override file, read from the machine home.</summary>
        public const string OverrideFileName = "roms.override.json";

        /// <summary>
        /// Resolve every <see cref="MachineRomAttribute"/> slot declared on
        /// <paramref name="machineType"/>.
        /// </summary>
        /// <param name="machineType">Concrete machine type. Must be a <see cref="MachineBase"/> subclass.</param>
        /// <param name="overrides">Optional highest-precedence per-slot path overrides (slot id → file path). Case-insensitive keys recommended.</param>
        /// <param name="romsRootOverride">Optional override for the machine-home root (mainly for tests). When null, <see cref="RetroCorePaths.GetMachineHome(System.Type)"/> is used.</param>
        /// <returns>One <see cref="RomSlotResult"/> per declared slot, in attribute-declaration order. Empty when the machine declares no slots.</returns>
        public static IReadOnlyList<RomSlotResult> Resolve(
            Type machineType,
            IReadOnlyDictionary<string, string>? overrides = null,
            string? romsRootOverride = null)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            if (!typeof(MachineBase).IsAssignableFrom(machineType))
                throw new ArgumentException($"Type '{machineType.FullName}' is not a MachineBase subclass.", nameof(machineType));

            object[] romAttrs = machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: true);
            if (romAttrs.Length == 0) return Array.Empty<RomSlotResult>();

            string machineHome = romsRootOverride ?? RetroCorePaths.GetMachineHome(machineType);

            // Persistent overrides from roms.override.json (lower precedence than the caller's dictionary).
            Dictionary<string, string> fileOverrides = LoadOverrides(machineType, machineHome);

            List<RomSlotResult> results = new List<RomSlotResult>(romAttrs.Length);
            for (int i = 0; i < romAttrs.Length; i++)
            {
                if (romAttrs[i] is not MachineRomAttribute slot) continue;

                // Caller-supplied override wins over the file override.
                string? overridePath = null;
                if (overrides != null && TryGetIgnoreCase(overrides, slot.Slot, out string? cliPath)) overridePath = cliPath;
                else if (fileOverrides.Count > 0 && TryGetIgnoreCase(fileOverrides, slot.Slot, out string? filePath)) overridePath = filePath;

                results.Add(overridePath != null
                    ? ResolveOverride(slot, overridePath)
                    : ResolveFromDirectories(machineType, machineHome, slot));
            }
            return results;
        }

        /// <summary>
        /// Resolve one ROM slot that is not declared on the machine class: a ROM of a plug-in card
        /// (for an ISA card, the slot is named card id, a dot and the card's own slot name, for
        /// example <c>sb20.dsp</c>).
        /// </summary>
        /// <remarks>
        /// <para>The search order is the one <see cref="Resolve(System.Type,System.Collections.Generic.IReadOnlyDictionary{string,string},string)"/>
        /// uses: the caller's overrides (for example <c>--rom:sb20.dsp=PATH</c>), then
        /// <c>roms.override.json</c> in the machine home, then the machine's ROM folders, and
        /// after them <paramref name="extraDirectories"/> (for the PC cards, a ROM folder shared
        /// by every PC model).</para>
        /// <para>With <paramref name="searchSubfolders"/> each folder is searched first and then
        /// every folder under it, in name order, so a user may keep each card's ROMs in a folder of
        /// its own (for example <c>ROMs/sb20/</c>). The first file that passes the size and MD5
        /// checks wins.</para>
        /// </remarks>
        /// <param name="machineType">
        /// Concrete machine type. Must be a <see cref="MachineBase"/> subclass.
        /// </param>
        /// <param name="slot">
        /// The slot: its name, file names, sizes, MD5 sums, whether it is required, and what it is.
        /// </param>
        /// <param name="overrides">
        /// Optional highest-precedence per-slot path overrides (slot name to file path).
        /// </param>
        /// <param name="extraDirectories">
        /// Folders searched after the machine's own ROM folders; null for none.
        /// </param>
        /// <param name="searchSubfolders">
        /// True to search every folder under each folder as well.
        /// </param>
        /// <param name="romsRootOverride">
        /// Optional override for the machine-home root (mainly for tests).
        /// </param>
        /// <returns>
        /// The result for the slot: the bytes when found, else why not and where it looked.
        /// </returns>
        public static RomSlotResult ResolveSlot(
            Type machineType,
            MachineRomAttribute slot,
            IReadOnlyDictionary<string, string>? overrides,
            IReadOnlyList<string>? extraDirectories,
            bool searchSubfolders,
            string? romsRootOverride = null)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (!typeof(MachineBase).IsAssignableFrom(machineType))
                throw new ArgumentException($"Type '{machineType.FullName}' is not a MachineBase subclass.", nameof(machineType));

            string machineHome = romsRootOverride ?? RetroCorePaths.GetMachineHome(machineType);
            if (overrides != null && TryGetIgnoreCase(overrides, slot.Slot, out string? cliPath) && cliPath != null)
            {
                return ResolveOverride(slot, cliPath);
            }
            Dictionary<string, string> fileOverrides = LoadOverrides(machineType, machineHome);
            if (fileOverrides.Count > 0 && TryGetIgnoreCase(fileOverrides, slot.Slot, out string? filePath) && filePath != null)
            {
                return ResolveOverride(slot, filePath);
            }

            List<string> dirs = ResolveRomDirectories(machineType, machineHome, slot.MediaType);
            if (extraDirectories != null)
            {
                for (int i = 0; i < extraDirectories.Count; i++)
                {
                    dirs.Add(extraDirectories[i]);
                }
            }
            if (searchSubfolders)
            {
                dirs = WithSubfolders(dirs);
            }
            return ResolveFromDirectoryList(dirs, slot);
        }

        /// <summary>Compute the lowercase-hex MD5 of <paramref name="data"/>. Public so machines/tests can print a file's hash to fill in a slot's accepted list.</summary>
        /// <param name="data">Bytes to hash. Null is treated as empty.</param>
        /// <returns>
        /// 32-character lowercase hex string, or <see cref="string.Empty"/> when the platform provides no
        /// MD5 implementation (notably browser/WebAssembly, where hashing routes through JS SubtleCrypto
        /// which deliberately omits MD5). MD5 here is advisory — a slot only rejects a file on an MD5 list
        /// it explicitly declares (<see cref="MachineRomAttribute.Md5"/>) — so callers treat an empty hash
        /// as "could not verify" rather than a failure, keeping ROM loading working where MD5 is absent.
        /// </returns>
        public static string ComputeMd5(byte[]? data)
        {
            byte[] hash;
            try
            {
                hash = MD5.HashData(data ?? Array.Empty<byte>());
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException || ex is CryptographicException)
            {
                // Browser-wasm has no MD5 (SubtleCrypto omits it). The hash is advisory, so degrade to an
                // empty string instead of aborting the whole ROM load. Log once-ish at Device level.
                Logger.Log("[RomManager] MD5 unavailable on this platform; ROM checksum verification skipped.", Logger.LogLevel.Device);
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // ── Override resolution ───────────────────────────────────────────────

        private static RomSlotResult ResolveOverride(MachineRomAttribute slot, string path)
        {
            if (!File.Exists(path))
            {
                return new RomSlotResult(slot.Slot, RomSlotState.Missing, slot.Required, slot.Description,
                    null, Array.Empty<byte>(), null,
                    $"Override file not found: {path}");
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                string md5 = ComputeMd5(data);
                // Overrides are an explicit user decision — we load them as-is.
                // Size / MD5 expectations are reported as advisory notes only.
                string note = DescribeAdvisory(slot, data.Length, md5);
                Logger.Log($"[RomManager] slot '{slot.Slot}': using override {path} ({data.Length} bytes, md5 {md5})", Logger.LogLevel.Device);
                return new RomSlotResult(slot.Slot, RomSlotState.Overridden, slot.Required, slot.Description,
                    path, data, md5,
                    $"Override: {path} ({data.Length} bytes){note}");
            }
            catch (Exception ex)
            {
                return new RomSlotResult(slot.Slot, RomSlotState.ReadError, slot.Required, slot.Description,
                    path, Array.Empty<byte>(), null,
                    $"Error reading override {path}: {ex.Message}");
            }
        }

        // ── Directory resolution ──────────────────────────────────────────────

        private static RomSlotResult ResolveFromDirectories(Type machineType, string machineHome, MachineRomAttribute slot)
        {
            return ResolveFromDirectoryList(ResolveRomDirectories(machineType, machineHome, slot.MediaType), slot);
        }

        // Each folder of the list followed by every folder under it, in name order, each folder
        // once. A folder that does not exist stays in the list (the "looked in" message names it).
        private static List<string> WithSubfolders(List<string> dirs)
        {
            List<string> result = new List<string>(dirs.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < dirs.Count; d++)
            {
                string dir = dirs[d];
                if (seen.Add(dir)) result.Add(dir);
                if (!Directory.Exists(dir)) continue;
                string[] below;
                try { below = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories); }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    Logger.Log($"[RomManager] cannot list the folders under {dir}: {ex.Message}", Logger.LogLevel.Device);
                    continue;
                }
                Array.Sort(below, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < below.Length; i++)
                {
                    if (seen.Add(below[i])) result.Add(below[i]);
                }
            }
            return result;
        }

        private static RomSlotResult ResolveFromDirectoryList(List<string> dirs, MachineRomAttribute slot)
        {
            // Track the most-informative failure so the report explains WHY,
            // not just "missing". A found-but-wrong file beats not-found.
            RomSlotResult? bestFailure = null;

            for (int d = 0; d < dirs.Count; d++)
            {
                string dir = dirs[d];
                if (!Directory.Exists(dir)) continue;

                for (int f = 0; f < slot.Files.Length; f++)
                {
                    string candidate = Path.Combine(dir, slot.Files[f]);
                    if (!File.Exists(candidate)) continue;

                    byte[] data;
                    try { data = File.ReadAllBytes(candidate); }
                    catch (Exception ex)
                    {
                        bestFailure = Promote(bestFailure, new RomSlotResult(slot.Slot, RomSlotState.ReadError, slot.Required, slot.Description,
                            candidate, Array.Empty<byte>(), null, $"Error reading {candidate}: {ex.Message}"));
                        continue;
                    }

                    string md5 = ComputeMd5(data);

                    if (slot.Sizes.Length > 0 && !ContainsInt(slot.Sizes, data.Length))
                    {
                        bestFailure = Promote(bestFailure, new RomSlotResult(slot.Slot, RomSlotState.SizeMismatch, slot.Required, slot.Description,
                            candidate, Array.Empty<byte>(), md5,
                            $"{Path.GetFileName(candidate)} is {data.Length} bytes; expected one of [{FormatSizes(slot.Sizes)}]"));
                        continue;
                    }

                    if (slot.Md5.Length > 0 && !ContainsStringIgnoreCase(slot.Md5, md5))
                    {
                        bestFailure = Promote(bestFailure, new RomSlotResult(slot.Slot, RomSlotState.ChecksumMismatch, slot.Required, slot.Description,
                            candidate, Array.Empty<byte>(), md5,
                            $"{Path.GetFileName(candidate)} md5 {md5} not in accepted list"));
                        continue;
                    }

                    Logger.Log($"[RomManager] slot '{slot.Slot}': loaded {Path.GetFileName(candidate)} ({data.Length} bytes, md5 {md5}) from {dir}", Logger.LogLevel.Device);
                    return new RomSlotResult(slot.Slot, RomSlotState.Resolved, slot.Required, slot.Description,
                        candidate, data, md5,
                        $"Loaded {Path.GetFileName(candidate)} ({data.Length} bytes)");
                }
            }

            if (bestFailure != null)
            {
                LogProblem(slot, bestFailure);
                return bestFailure;
            }

            string searched = dirs.Count > 0 ? string.Join("; ", dirs) : "(no ROM directory declared)";
            string wanted = slot.Files.Length > 0 ? string.Join(", ", slot.Files) : "(no candidate filenames)";
            RomSlotResult missing = new RomSlotResult(slot.Slot, RomSlotState.Missing, slot.Required, slot.Description,
                null, Array.Empty<byte>(), null,
                $"No file found for slot '{slot.Slot}'. Looked for [{wanted}] in: {searched}");
            LogProblem(slot, missing);
            return missing;
        }

        /// <summary>
        /// Resolve every <see cref="MediaDirectoryAttribute"/> on
        /// <paramref name="machineType"/> matching <paramref name="mediaType"/>
        /// into absolute directories rooted at <paramref name="machineHome"/>.
        /// Mirrors the firmware-loader directory resolution in <see cref="MachineBase"/>.
        /// </summary>
        private static List<string> ResolveRomDirectories(Type machineType, string machineHome, MachineMediaType mediaType)
        {
            // One rule for every reader of a slot's folders: the ROM version list
            // (RomVariantCatalogue) searches exactly the folders this resolver does, including the
            // fallback to <MachineHome>/ROMs and then the machine home itself.
            return MachineRomAttribute.SearchFolders(machineType, machineHome, mediaType);
        }

        // ── roms.override.json ────────────────────────────────────────────────

        /// <summary>
        /// Reads the overrides in <c>roms.override.json</c> that apply to one model: the plain
        /// lines every model in the folder shares, then that model's own section on top.
        /// </summary>
        /// <remarks>
        /// <para>The model's section is the object-valued entry named after its
        /// <c>[Machine]</c> Id (compared without case). An empty path in it removes the shared
        /// line for that slot, so the slot is searched for as normal. A model with no Id sees
        /// only the shared lines.</para>
        /// <para>Several models can share one machine home: the PC/AT 286, 386 and both 486
        /// boards all use one folder. Until 2026-11-10 the file had only the shared form, and
        /// a BIOS picked for the 286 was also loaded by the 486 boards.</para>
        /// </remarks>
        /// <param name="machineType">The model.</param>
        /// <param name="machineHome">Its machine home folder.</param>
        /// <returns>Slot to path, without case in the slot name; empty when there is no file.</returns>
        public static Dictionary<string, string> LoadOverrides(Type machineType, string machineHome)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            return LoadOverrides(MachineIdOf(machineType), machineHome);
        }

        /// <summary>
        /// Reads the overrides in <c>roms.override.json</c> that apply to one model named by its
        /// <c>[Machine]</c> Id: the plain lines every model in the folder shares, then that model's
        /// own section on top. The same reading as <see cref="LoadOverrides(Type, string)"/>, for a
        /// caller that knows the model by its Id only (a saved machine setup).
        /// </summary>
        /// <param name="modelId">The model's <c>[Machine]</c> Id, or null for the shared lines only.</param>
        /// <param name="machineHome">Its machine home folder.</param>
        /// <returns>Slot to path, without case in the slot name; empty when there is no file.</returns>
        public static Dictionary<string, string> LoadOverrides(string? modelId, string machineHome)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string path = Path.Combine(machineHome, OverrideFileName);
            if (!File.Exists(path)) return map;

            try
            {
                string json = File.ReadAllText(path);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    JsonElement modelSection = default;
                    bool hasModelSection = false;
                    JsonElement.ObjectEnumerator top = doc.RootElement.EnumerateObject();
                    while (top.MoveNext())
                    {
                        JsonProperty prop = top.Current;
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            string? v = prop.Value.GetString();
                            if (!string.IsNullOrWhiteSpace(v)) map[prop.Name] = v!;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Object && modelId != null
                            && string.Equals(prop.Name, modelId, StringComparison.OrdinalIgnoreCase))
                        {
                            modelSection = prop.Value;
                            hasModelSection = true;
                        }
                    }

                    if (hasModelSection)
                    {
                        JsonElement.ObjectEnumerator own = modelSection.EnumerateObject();
                        while (own.MoveNext())
                        {
                            JsonProperty prop = own.Current;
                            if (prop.Value.ValueKind != JsonValueKind.String) continue;
                            string? v = prop.Value.GetString();
                            if (string.IsNullOrWhiteSpace(v)) map.Remove(prop.Name);
                            else map[prop.Name] = v!;
                        }
                    }
                }
                Logger.Log($"[RomManager] {modelId ?? "shared"}: loaded {map.Count} override(s) from {path}", Logger.LogLevel.Device);
            }
            catch (Exception ex)
            {
                Logger.Log($"[RomManager] {modelId ?? "shared"}: failed to parse {path}: {ex.Message}", Logger.LogLevel.Warning);
            }
            return map;
        }

        /// <summary>
        /// Writes one model's overrides into <c>roms.override.json</c>, keeping the shared lines
        /// and every other model's section as they are.
        /// </summary>
        /// <remarks>
        /// The model's section becomes exactly <paramref name="overrides"/>, plus an empty path
        /// for each shared line the model is not given, so that what the caller chose is what
        /// the model gets. A model with no <c>[Machine]</c> Id writes the shared lines instead,
        /// as before. The file is deleted when nothing is left in it.
        /// </remarks>
        /// <param name="machineType">The model.</param>
        /// <param name="machineHome">Its machine home folder.</param>
        /// <param name="overrides">Slot to path for this model; slots left out use the normal search.</param>
        public static void SaveModelOverrides(Type machineType, string machineHome, IReadOnlyDictionary<string, string> overrides)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            SaveModelOverrides(MachineIdOf(machineType), machineHome, overrides);
        }

        /// <summary>
        /// Writes the overrides of one model named by its <c>[Machine]</c> Id into
        /// <c>roms.override.json</c>, keeping the shared lines and every other model's section as
        /// they are. The same writing as <see cref="SaveModelOverrides(Type, string, IReadOnlyDictionary{string, string})"/>,
        /// for a caller that knows the model by its Id only (loading a saved machine setup).
        /// </summary>
        /// <param name="modelId">The model's <c>[Machine]</c> Id, or null to write the shared lines.</param>
        /// <param name="machineHome">Its machine home folder.</param>
        /// <param name="overrides">Slot to path for this model; slots left out use the normal search.</param>
        public static void SaveModelOverrides(string? modelId, string machineHome, IReadOnlyDictionary<string, string> overrides)
        {
            if (overrides == null) throw new ArgumentNullException(nameof(overrides));
            string path = Path.Combine(machineHome, OverrideFileName);

            // What is in the file now: the shared lines, and the raw text of every other section.
            List<KeyValuePair<string, string>> shared = new List<KeyValuePair<string, string>>();
            List<KeyValuePair<string, string>> sections = new List<KeyValuePair<string, string>>();
            if (File.Exists(path))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    JsonElement.ObjectEnumerator top = doc.RootElement.EnumerateObject();
                    while (top.MoveNext())
                    {
                        JsonProperty prop = top.Current;
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            shared.Add(new KeyValuePair<string, string>(prop.Name, prop.Value.GetString() ?? string.Empty));
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Object
                            && !(modelId != null && string.Equals(prop.Name, modelId, StringComparison.OrdinalIgnoreCase)))
                        {
                            sections.Add(new KeyValuePair<string, string>(prop.Name, prop.Value.GetRawText()));
                        }
                    }
                }
            }

            // The chosen overrides as a list, so they can be walked without an enumerator.
            List<KeyValuePair<string, string>> chosen = new List<KeyValuePair<string, string>>(overrides);

            using MemoryStream buffer = new MemoryStream();
            int written = 0;
            using (Utf8JsonWriter w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                if (modelId == null)
                {
                    // No Id to name a section after: the chosen overrides are the shared lines.
                    for (int i = 0; i < chosen.Count; i++)
                    {
                        w.WriteString(chosen[i].Key, chosen[i].Value);
                        written++;
                    }
                }
                else
                {
                    for (int i = 0; i < shared.Count; i++)
                    {
                        w.WriteString(shared[i].Key, shared[i].Value);
                        written++;
                    }
                    int own = chosen.Count;
                    for (int i = 0; i < shared.Count; i++)
                    {
                        if (!TryGetIgnoreCase(overrides, shared[i].Key, out _)) own++;
                    }
                    if (own > 0)
                    {
                        w.WriteStartObject(modelId);
                        for (int i = 0; i < chosen.Count; i++)
                        {
                            w.WriteString(chosen[i].Key, chosen[i].Value);
                        }
                        for (int i = 0; i < shared.Count; i++)
                        {
                            if (!TryGetIgnoreCase(overrides, shared[i].Key, out _))
                            {
                                // Switches the shared line off for this model.
                                w.WriteString(shared[i].Key, string.Empty);
                            }
                        }
                        w.WriteEndObject();
                        written++;
                    }
                }
                for (int i = 0; i < sections.Count; i++)
                {
                    w.WritePropertyName(sections[i].Key);
                    w.WriteRawValue(sections[i].Value);
                    written++;
                }
                w.WriteEndObject();
            }

            if (written == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            Directory.CreateDirectory(machineHome);
            File.WriteAllBytes(path, buffer.ToArray());
        }

        // The model's [Machine] Id, or null when it has none.
        private static string? MachineIdOf(Type machineType)
        {
            object[] attrs = machineType.GetCustomAttributes(typeof(MachineAttribute), inherit: false);
            if (attrs.Length == 0 || attrs[0] is not MachineAttribute m || string.IsNullOrWhiteSpace(m.Id)) return null;
            return m.Id;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void LogProblem(MachineRomAttribute slot, RomSlotResult r)
        {
            Logger.LogLevel level = slot.Required ? Logger.LogLevel.Error : Logger.LogLevel.Warning;
            string kind = slot.Required ? "REQUIRED" : "optional";
            Logger.Log($"[RomManager] {kind} slot '{slot.Slot}' unresolved ({r.State}): {r.Message}", level);
        }

        // Keep the failure that explains the most. A wrong-but-present file
        // (size/checksum/read error) is more actionable than "missing".
        private static RomSlotResult Promote(RomSlotResult? current, RomSlotResult candidate)
        {
            if (current == null) return candidate;
            return Rank(candidate.State) < Rank(current.State) ? candidate : current;
        }

        private static int Rank(RomSlotState s) => s switch
        {
            RomSlotState.ChecksumMismatch => 0,
            RomSlotState.SizeMismatch => 1,
            RomSlotState.ReadError => 2,
            RomSlotState.Missing => 3,
            _ => 4,
        };

        private static string DescribeAdvisory(MachineRomAttribute slot, int size, string md5)
        {
            List<string> notes = new List<string>(2);
            if (slot.Sizes.Length > 0 && !ContainsInt(slot.Sizes, size))
                notes.Add($"note: size {size} not in expected [{FormatSizes(slot.Sizes)}]");
            if (slot.Md5.Length > 0 && !ContainsStringIgnoreCase(slot.Md5, md5))
                notes.Add($"note: md5 {md5} not in accepted list");
            return notes.Count == 0 ? string.Empty : " — " + string.Join("; ", notes);
        }

        private static bool TryGetIgnoreCase(IReadOnlyDictionary<string, string> map, string key, out string? value)
        {
            // The dictionary may already be case-insensitive; this loop guarantees it regardless of the comparer.
            foreach (KeyValuePair<string, string> kv in map)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { value = kv.Value; return true; }
            }
            value = null;
            return false;
        }

        private static bool ContainsInt(int[] arr, int value)
        {
            for (int i = 0; i < arr.Length; i++) if (arr[i] == value) return true;
            return false;
        }

        private static bool ContainsStringIgnoreCase(string[] arr, string value)
        {
            for (int i = 0; i < arr.Length; i++) if (string.Equals(arr[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string FormatSizes(int[] sizes)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < sizes.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(sizes[i]);
            }
            return sb.ToString();
        }
    }
}
