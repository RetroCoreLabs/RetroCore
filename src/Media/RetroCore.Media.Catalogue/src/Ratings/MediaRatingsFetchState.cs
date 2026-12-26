//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// When a ratings database was last fetched, and when a fetch was last tried, kept beside the
    /// ratings files so the picker does not fetch a 109 MB file every time it opens.
    /// </summary>
    /// <remarks>
    /// The file is <c>ratings/DATABASE/fetch-state.json</c> under the catalogue cache folder:
    /// <code>
    /// { "lastSuccessUtc": "2026-10-31T20:00:00Z", "lastAttemptUtc": "2026-10-31T20:00:00Z", "lastError": "" }
    /// </code>
    /// A missing or unreadable file reads as "never fetched", so the next due check fetches.
    /// </remarks>
    public sealed class MediaRatingsFetchState
    {
        private const string FileName = "fetch-state.json";

        /// <summary>
        /// Creates the state.
        /// </summary>
        /// <param name="lastSuccessUtc">
        /// When the last fetch and import went through, or null for never.
        /// </param>
        /// <param name="lastAttemptUtc">
        /// When a fetch was last started, or null for never.
        /// </param>
        /// <param name="lastError">
        /// What went wrong in the last try; empty when it went through.
        /// </param>
        public MediaRatingsFetchState(DateTime? lastSuccessUtc, DateTime? lastAttemptUtc, string lastError)
        {
            LastSuccessUtc = lastSuccessUtc;
            LastAttemptUtc = lastAttemptUtc;
            LastError = lastError ?? string.Empty;
        }

        /// <summary>
        /// When the last fetch and import went through, or null for never.
        /// </summary>
        public DateTime? LastSuccessUtc { get; }

        /// <summary>
        /// When a fetch was last started, or null for never.
        /// </summary>
        public DateTime? LastAttemptUtc { get; }

        /// <summary>
        /// What went wrong in the last try; empty when it went through.
        /// </summary>
        public string LastError { get; }

        /// <summary>
        /// The folder a database's downloaded file and state live in.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <param name="database">
        /// The database id.
        /// </param>
        /// <returns>
        /// The folder; not created here.
        /// </returns>
        public static string DirectoryFor(string cacheDirectory, string database)
        {
            // The same folder the platform files land in (MediaRatingIndex.PathFor), so one
            // database's files sit together.
            return Path.GetDirectoryName(MediaRatingIndex.PathFor(cacheDirectory, database, "x")) ?? MediaRatingIndex.DirectoryIn(cacheDirectory);
        }

        /// <summary>
        /// Reads the state of a database; "never fetched" when there is no readable file.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <param name="database">
        /// The database id.
        /// </param>
        /// <returns>
        /// The state.
        /// </returns>
        public static MediaRatingsFetchState Load(string cacheDirectory, string database)
        {
            string path = Path.Combine(DirectoryFor(cacheDirectory, database), FileName);
            if (!File.Exists(path))
            {
                return new MediaRatingsFetchState(null, null, string.Empty);
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                JsonElement top = doc.RootElement;
                string error = top.TryGetProperty("lastError", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;
                return new MediaRatingsFetchState(ReadTime(top, "lastSuccessUtc"), ReadTime(top, "lastAttemptUtc"), error);
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException)
            {
                // A broken state file must not stop ratings for ever: reading it as "never fetched"
                // makes the next check fetch and write a good one.
                return new MediaRatingsFetchState(null, null, string.Empty);
            }
        }

        /// <summary>
        /// Writes the state of a database, through a side file so a crash never leaves half a file.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <param name="database">
        /// The database id.
        /// </param>
        public void Save(string cacheDirectory, string database)
        {
            string folder = DirectoryFor(cacheDirectory, database);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FileName);
            string side = path + ".new";
            using (FileStream stream = new FileStream(side, FileMode.Create, FileAccess.Write, FileShare.None))
            using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                WriteTime(w, "lastSuccessUtc", LastSuccessUtc);
                WriteTime(w, "lastAttemptUtc", LastAttemptUtc);
                w.WriteString("lastError", LastError);
                w.WriteEndObject();
            }
            File.Move(side, path, true);
        }

        /// <summary>
        /// Says whether a fetch is due now.
        /// </summary>
        /// <param name="database">
        /// The database entry with its refresh and retry times.
        /// </param>
        /// <param name="nowUtc">
        /// The time now.
        /// </param>
        /// <returns>
        /// True when the database was never fetched, its copy is older than its refresh days, or
        /// the last try failed more than its retry hours ago.
        /// </returns>
        public bool IsDue(MediaRatingsDatabase database, DateTime nowUtc)
        {
            bool lastFailed = LastAttemptUtc.HasValue && (!LastSuccessUtc.HasValue || LastAttemptUtc.Value > LastSuccessUtc.Value);
            if (lastFailed)
            {
                // A failure waits its retry hours, then is tried again whatever the copy's age.
                return nowUtc - LastAttemptUtc!.Value >= TimeSpan.FromHours(database.RetryHours);
            }
            if (!LastSuccessUtc.HasValue)
            {
                return true;
            }
            return nowUtc - LastSuccessUtc.Value >= TimeSpan.FromDays(database.RefreshDays);
        }

        private static DateTime? ReadTime(JsonElement e, string name)
        {
            if (e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
                && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t))
            {
                return t;
            }
            return null;
        }

        private static void WriteTime(Utf8JsonWriter w, string name, DateTime? value)
        {
            if (value.HasValue)
            {
                w.WriteString(name, value.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            }
            else
            {
                w.WriteNull(name);
            }
        }
    }
}
