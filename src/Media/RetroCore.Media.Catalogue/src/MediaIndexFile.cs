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
using System.Text;
using System.Text.Json;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The on-disk form of one release in a site's cached index, shared by every provider that
    /// keeps an index: World of Dragon and the folder index.
    /// </summary>
    /// <remarks>
    /// One release is a JSON object with <c>path</c>, <c>title</c>, <c>publisher</c>, <c>year</c>
    /// and <c>flags</c>, then either <c>file</c> (a single-file release: <c>path</c>, <c>name</c>,
    /// <c>size</c>, <c>url</c>) or <c>ext</c> (the media types a folder release was found to hold).
    /// The category is not written: a provider that has one derives it from the path when it
    /// reads the index back, so an index written before categories existed gets them too.
    /// </remarks>
    public static class MediaIndexFile
    {
        /// <summary>
        /// The delegate that gives a stored file its download URL when the index holds none.
        /// </summary>
        /// <param name="filePath">
        /// The file's path on the site.
        /// </param>
        /// <returns>
        /// The absolute URL.
        /// </returns>
        public delegate string DownloadUrlOf(string filePath);

        /// <summary>
        /// The cache file for a root: a flat, stable name made from the site id and the root.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The cache folder.
        /// </param>
        /// <param name="siteId">
        /// The provider's id.
        /// </param>
        /// <param name="root">
        /// The root, any characters.
        /// </param>
        /// <returns>
        /// The path of the JSON file.
        /// </returns>
        public static string PathFor(string cacheDirectory, string siteId, string root)
        {
            StringBuilder sb = new StringBuilder(siteId + "-", root.Length + siteId.Length + 12);
            for (int i = 0; i < root.Length; i++)
            {
                char c = root[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                sb.Append(ok ? c : '_');
            }
            sb.Append(".json");
            return Path.Combine(cacheDirectory, sb.ToString());
        }

        /// <summary>
        /// Writes one release.
        /// </summary>
        /// <param name="w">
        /// The writer, inside an array.
        /// </param>
        /// <param name="it">
        /// The release.
        /// </param>
        public static void WriteItem(Utf8JsonWriter w, MediaCatalogueItem it)
        {
            w.WriteStartObject();
            w.WriteString("path", it.Path);
            w.WriteString("title", it.Title);
            w.WriteString("publisher", it.Publisher);
            w.WriteNumber("year", it.Year);
            w.WriteString("flags", it.Flags);
            if (it.SingleFile != null)
            {
                w.WriteStartObject("file");
                w.WriteString("path", it.SingleFile.Path);
                w.WriteString("name", it.SingleFile.FileName);
                w.WriteNumber("size", it.SingleFile.SizeBytes);
                w.WriteString("url", it.SingleFile.DownloadUrl);
                w.WriteEndObject();
            }
            else if (it.KnownExtensions != null)
            {
                // A file release's type is its own extension; a folder release's types are recorded here once listed.
                w.WriteStartArray("ext");
                for (int j = 0; j < it.KnownExtensions.Length; j++)
                {
                    w.WriteStringValue(it.KnownExtensions[j]);
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }

        /// <summary>
        /// Reads one release back, with no category; the caller adds one if its site has them.
        /// </summary>
        /// <param name="it">
        /// The JSON object.
        /// </param>
        /// <param name="siteId">
        /// The provider's id.
        /// </param>
        /// <param name="root">
        /// The root the index belongs to.
        /// </param>
        /// <param name="urlOf">
        /// Gives a stored file its download URL when the index holds none (indexes written
        /// before the URL was stored).
        /// </param>
        /// <returns>
        /// The release.
        /// </returns>
        public static MediaCatalogueItem ReadItem(JsonElement it, string siteId, string root, DownloadUrlOf urlOf)
        {
            MediaCatalogueFile? file = null;
            if (it.TryGetProperty("file", out JsonElement fe) && fe.ValueKind == JsonValueKind.Object)
            {
                string fPath = GetString(fe, "path") ?? string.Empty;
                file = new MediaCatalogueFile(siteId, fPath, GetString(fe, "name") ?? LastSegment(fPath),
                    fe.TryGetProperty("size", out JsonElement sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : -1,
                    null, GetString(fe, "url") ?? urlOf(fPath));
            }
            string[]? extensions = null;
            if (it.TryGetProperty("ext", out JsonElement ex) && ex.ValueKind == JsonValueKind.Array)
            {
                List<string> list = new List<string>(ex.GetArrayLength());
                JsonElement.ArrayEnumerator xe = ex.EnumerateArray();
                while (xe.MoveNext())
                {
                    if (xe.Current.ValueKind == JsonValueKind.String)
                    {
                        list.Add(xe.Current.GetString() ?? string.Empty);
                    }
                }
                extensions = list.ToArray();
            }
            else if (file != null)
            {
                extensions = new[] { file.Extension };
            }
            return new MediaCatalogueItem(siteId, root,
                GetString(it, "path") ?? string.Empty,
                GetString(it, "title") ?? string.Empty,
                GetString(it, "publisher") ?? string.Empty,
                it.TryGetProperty("year", out JsonElement y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : 0,
                GetString(it, "flags") ?? string.Empty,
                file,
                extensions,
                null,
                string.Empty);
        }

        /// <summary>
        /// Reads the <c>checkedAtUtc</c> stamp of an index, or the older <c>fetchedAtUtc</c>.
        /// </summary>
        /// <param name="top">
        /// The index object.
        /// </param>
        /// <param name="when">
        /// The stamp, in UTC.
        /// </param>
        /// <returns>
        /// False when the index has no usable stamp.
        /// </returns>
        public static bool TryReadCheckedAt(JsonElement top, out DateTime when)
        {
            // Indexes written before the change check have only fetchedAtUtc; that counts as the last check.
            string? checkedAt = GetString(top, "checkedAtUtc") ?? GetString(top, "fetchedAtUtc");
            if (checkedAt != null
                && DateTime.TryParse(checkedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when))
            {
                return true;
            }
            when = default;
            return false;
        }

        /// <summary>
        /// The last segment of a slash-separated path.
        /// </summary>
        /// <param name="path">
        /// The path.
        /// </param>
        /// <returns>
        /// The text after the last slash, or the whole path.
        /// </returns>
        public static string LastSegment(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        private static string? GetString(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
    }
}
