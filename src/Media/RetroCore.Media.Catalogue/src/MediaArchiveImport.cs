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
using System.IO.Compression;
using System.Net;
using System.Text;

using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Media.Catalogue.Providers;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Turns a whole-archive zip the user downloaded by hand into a source that is ready on
    /// every start: the zip is unpacked once under the archives folder, its own table of games
    /// is read, and the releases are written beside the files.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked for 2026-11-01. Some sites forbid programs to read them in their robots.txt but
    /// offer everything as one zip for people to download: bbcmicro.co.uk's Links page has
    /// <c>BBCMicroDiscs.zip</c> (49 MB, measured 2026-11-01), every disk under its original disc
    /// name plus <c>index.html</c>, a table of 4 559 games with title, publisher, file name,
    /// genre and year. The program does not fetch such a zip: the person does, in a browser,
    /// and picks it in the Sites window. Ronny's words: the import "populates the downloaded
    /// folder with the files and metadata ... so next time retrocore is started its ready".
    /// </para>
    /// <para>
    /// The zip is unpacked whole into <c>Media/Archives/name</c> under the RetroCore root (name =
    /// the zip's name without <c>.zip</c>), one copy shared by every machine, folders kept. The
    /// releases go into <see cref="IndexFileName"/> in that folder, which
    /// <see cref="ArchiveFolderProvider"/> reads; nothing goes to the cache, so clearing the cache
    /// never loses an import. Importing the same zip again rewrites the list and leaves files
    /// that are already there with the right size alone.
    /// </para>
    /// <para>
    /// The table is found, not declared: of the zip's HTML pages and CSV files, the one with the
    /// most cells naming a file the zip holds (by file name, without its folder, ignoring case).
    /// Its header names the other columns: title (with a separate article column such as
    /// "title article" put in front), publisher, year and genre. A row that names no file is a
    /// game the archive has no disk of; a row naming a file the zip does not hold is counted and
    /// named. Media files no row names are listed by their own names, as is every file of a zip
    /// with no table.
    /// </para>
    /// </remarks>
    public static class MediaArchiveImport
    {
        /// <summary>
        /// The file in an unpacked archive's folder that holds its releases.
        /// </summary>
        public const string IndexFileName = "retrocore-archive.json";

        /// <summary>
        /// The folder under the RetroCore root's <c>Media</c> folder that unpacked archives live in.
        /// </summary>
        public const string ArchivesFolderName = "Archives";

        /// <summary>
        /// The most an archive may unpack to: 16 GiB, far above any whole-site zip seen (the BBC
        /// one unpacks to 831 MB), and a stop for a damaged or hostile zip that would fill the disk.
        /// </summary>
        public const long MaxUnpackedBytes = 16L * 1024 * 1024 * 1024;

        private const string MediaFolderName = "Media";

        private const string PartialSuffix = ".part";

        // How many missing file names the explanation spells out.
        private const int NamedMissing = 5;

        // Files that describe an archive rather than being media of it.
        private static readonly string[] s_documentExtensions = { "html", "htm", "csv", "txt", "nfo", "diz", "md", "pdf", "json", "jpg", "jpeg", "png", "gif", "xml" };

        private static readonly string[] s_titleWords = { "title", "name", "game" };

        private static readonly string[] s_publisherWords = { "publisher", "company", "label", "developer", "group" };

        private static readonly string[] s_yearWords = { "year", "date", "released" };

        private static readonly string[] s_genreWords = { "genre", "category", "type" };

        /// <summary>
        /// The archives folder of the RetroCore root: <c>Media/Archives</c>.
        /// </summary>
        /// <returns>
        /// The absolute path; not created here.
        /// </returns>
        public static string ArchivesFolder()
        {
            return Path.Combine(RetroCorePaths.GetRoot(), MediaFolderName, ArchivesFolderName);
        }

        /// <summary>
        /// The root an archive is unpacked under: the zip's file name without <c>.zip</c>, with
        /// any character a folder name cannot hold made an underscore.
        /// </summary>
        /// <param name="zipPath">
        /// The zip.
        /// </param>
        /// <returns>
        /// The folder name.
        /// </returns>
        public static string RootFor(string zipPath)
        {
            string stem = Path.GetFileNameWithoutExtension(zipPath ?? throw new ArgumentNullException(nameof(zipPath)));
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(stem.Length);
            for (int i = 0; i < stem.Length; i++)
            {
                sb.Append(Array.IndexOf(bad, stem[i]) >= 0 ? '_' : stem[i]);
            }
            string root = sb.ToString().Trim();
            return root.Length == 0 || root == "." || root == ".." ? "archive" : root;
        }

        /// <summary>
        /// Unpacks a downloaded zip under <paramref name="archivesFolder"/>, reads its table and
        /// writes its releases beside the files.
        /// </summary>
        /// <param name="zipPath">
        /// The zip the user downloaded.
        /// </param>
        /// <param name="archivesFolder">
        /// The folder archives are unpacked under; <see cref="ArchivesFolder"/> for the program.
        /// </param>
        /// <param name="progress">
        /// Told each file unpacked, or null.
        /// </param>
        /// <returns>
        /// What was done.
        /// </returns>
        /// <exception cref="FileNotFoundException">
        /// The zip does not exist.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// The file is not a zip, a member's path would land outside the archive's folder, or the
        /// zip unpacks to more than <see cref="MaxUnpackedBytes"/>.
        /// </exception>
        public static MediaArchiveImportResult Import(string zipPath, string archivesFolder, MediaCatalogueProgress? progress)
        {
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
            {
                throw new FileNotFoundException("The downloaded archive does not exist.", zipPath);
            }
            if (string.IsNullOrEmpty(archivesFolder))
            {
                throw new ArgumentNullException(nameof(archivesFolder));
            }
            if (MediaCatalogueFile.ExtensionOf(zipPath) != MediaArchiveExtractor.ZipExtension)
            {
                throw new InvalidDataException(Path.GetFileName(zipPath) + " is not a zip. Pick the .zip file the site offers for download.");
            }
            string root = RootFor(zipPath);
            string folder = Path.GetFullPath(Path.Combine(archivesFolder, root));

            using ZipArchive zip = OpenZip(zipPath);
            List<ZipArchiveEntry> files = new List<ZipArchiveEntry>(zip.Entries.Count);
            long total = 0;
            for (int i = 0; i < zip.Entries.Count; i++)
            {
                ZipArchiveEntry entry = zip.Entries[i];
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                {
                    continue;
                }
                total += entry.Length;
                files.Add(entry);
            }
            if (total > MaxUnpackedBytes)
            {
                throw new InvalidDataException(Path.GetFileName(zipPath) + " unpacks to " + (total / (1024 * 1024)).ToString(CultureInfo.InvariantCulture)
                    + " MB, more than the " + (MaxUnpackedBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) + " MB an archive may take. Nothing was unpacked.");
            }

            // Every destination is checked before the first byte is written, so a zip with one
            // bad path unpacks nothing.
            string[] destinations = new string[files.Count];
            string[] memberPaths = new string[files.Count];
            for (int i = 0; i < files.Count; i++)
            {
                memberPaths[i] = files[i].FullName.Replace('\\', '/');
                destinations[i] = SafeDestination(folder, memberPaths[i]);
            }

            Directory.CreateDirectory(folder);
            for (int i = 0; i < files.Count; i++)
            {
                Unpack(files[i], destinations[i]);
                progress?.Invoke("Unpacking " + memberPaths[i], i + 1, files.Count);
            }

            // Members by file name without folder: the table names a disk by its file name.
            Dictionary<string, int> byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < memberPaths.Length; i++)
            {
                byName.TryAdd(MediaIndexFile.LastSegment(memberPaths[i]), i);
            }

            progress?.Invoke("Reading the table", 0, 1);
            Table? table = FindTable(files, memberPaths, byName);
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            bool[] named = new bool[files.Count];
            int rowsWithoutFile = 0;
            List<string> missing = new List<string>();
            if (table != null)
            {
                ReadRows(root, folder, table, memberPaths, files, byName, named, items, ref rowsWithoutFile, missing);
            }
            int extra = 0;
            for (int i = 0; i < files.Count; i++)
            {
                if (named[i] || (table != null && i == table.Member))
                {
                    continue;
                }
                string ext = MediaArchiveExtractor.MediaExtensionOf(MediaIndexFile.LastSegment(memberPaths[i]));
                if (ext.Length == 0 || Array.IndexOf(s_documentExtensions, ext) >= 0)
                {
                    continue;
                }
                items.Add(ItemFromName(root, folder, memberPaths[i], files[i].Length));
                extra++;
            }

            ArchiveFolderProvider.WriteIndex(folder, Path.GetFileName(zipPath), table != null ? memberPaths[table.Member] : string.Empty, items, DateTime.UtcNow);
            progress?.Invoke("Archive ready", 1, 1);
            string explanation = Explain(Path.GetFileName(zipPath), folder, files.Count, table != null ? memberPaths[table.Member] : string.Empty, items.Count - extra, rowsWithoutFile, missing, extra);
            return new MediaArchiveImportResult(root, folder, table != null ? memberPaths[table.Member] : string.Empty, items.ToArray(), files.Count, rowsWithoutFile, missing.ToArray(), extra, explanation);
        }

        /// <summary>
        /// Splits an HTML page into the rows of its tables: one array of cell texts per
        /// <c>tr</c>, header cells and data cells alike, tags removed and entities decoded.
        /// </summary>
        /// <param name="html">
        /// The page.
        /// </param>
        /// <returns>
        /// The rows in page order; empty when the page has no table row.
        /// </returns>
        public static List<string[]> ReadHtmlRows(string html)
        {
            if (html == null)
            {
                throw new ArgumentNullException(nameof(html));
            }
            List<string[]> rows = new List<string[]>();
            int at = 0;
            while (true)
            {
                int start = IndexOfTag(html, "tr", at, html.Length);
                if (start < 0)
                {
                    break;
                }
                int end = html.IndexOf("</tr", start, StringComparison.OrdinalIgnoreCase);
                int next = IndexOfTag(html, "tr", start + 3, html.Length);
                if (end < 0 || (next >= 0 && next < end))
                {
                    // A row closed by the next row, as HTML allows.
                    end = next >= 0 ? next : html.Length;
                }
                rows.Add(ReadCells(html, start, end));
                at = end;
            }
            return rows;
        }

        // ── Private ─────────────────────────────────────────────────────────

        private static ZipArchive OpenZip(string zipPath)
        {
            try
            {
                return ZipFile.OpenRead(zipPath);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException(Path.GetFileName(zipPath) + " is not a readable zip (" + ex.Message + "). Download it again.", ex);
            }
        }

        // The member's place in the folder; refuses a path that is rooted or climbs out with "..".
        private static string SafeDestination(string folder, string memberPath)
        {
            if (memberPath.Length == 0 || Path.IsPathRooted(memberPath) || memberPath.IndexOf(':') >= 0)
            {
                throw new InvalidDataException("The zip holds a member with an unsafe path (" + memberPath + "). Nothing was unpacked.");
            }
            string[] parts = memberPath.Split('/');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "..")
                {
                    throw new InvalidDataException("The zip holds a member whose path climbs out of its folder (" + memberPath + "). Nothing was unpacked.");
                }
            }
            string full = Path.GetFullPath(Path.Combine(folder, memberPath.Replace('/', Path.DirectorySeparatorChar)));
            string inside = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
            if (!full.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The zip holds a member that would land outside its folder (" + memberPath + "). Nothing was unpacked.");
            }
            return full;
        }

        // Writes one member through a ".part" file, so a crash never leaves a short disk that
        // looks finished; a file already there with the same size is left alone.
        private static void Unpack(ZipArchiveEntry entry, string destination)
        {
            FileInfo existing = new FileInfo(destination);
            if (existing.Exists && existing.Length == entry.Length)
            {
                return;
            }
            string? dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string part = destination + PartialSuffix;
            entry.ExtractToFile(part, overwrite: true);
            File.Move(part, destination, overwrite: true);
        }

        // The table of the zip: of its HTML and CSV members, the one with the most cells in one
        // column naming a member by file name.
        private static Table? FindTable(List<ZipArchiveEntry> files, string[] memberPaths, Dictionary<string, int> byName)
        {
            Table? best = null;
            for (int i = 0; i < files.Count; i++)
            {
                string ext = MediaCatalogueFile.ExtensionOf(memberPaths[i]);
                bool html = ext == "html" || ext == "htm";
                if (!html && ext != "csv")
                {
                    continue;
                }
                string text = ReadText(files[i]);
                List<string[]> rows = html ? ReadHtmlRows(text) : ReadCsvRows(text);
                if (rows.Count == 0)
                {
                    continue;
                }
                int column = PathColumn(rows, byName, out int hits);
                if (column >= 0 && (best == null || hits > best.Hits))
                {
                    best = new Table(i, rows, column, hits);
                }
            }
            return best;
        }

        // UTF-8 when the bytes are UTF-8, else Latin-1, which reads any byte.
        private static string ReadText(ZipArchiveEntry entry)
        {
            byte[] bytes;
            using (Stream s = entry.Open())
            using (MemoryStream m = new MemoryStream(entry.Length > 0 && entry.Length < int.MaxValue ? (int)entry.Length : 0))
            {
                s.CopyTo(m);
                bytes = m.ToArray();
            }
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes);
            }
        }

        private static List<string[]> ReadCsvRows(string text)
        {
            ListPageSettings found = ListPageProvider.Detect(text, new ListPageSettings { Layout = ListPageLayout.Csv });
            List<string[]> rows = new List<string[]>();
            if (found.Separator == '\0')
            {
                return rows;
            }
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Trim().Length > 0)
                {
                    rows.Add(ListPageProvider.SplitCsvRow(line, found.Separator));
                }
            }
            return rows;
        }

        // The column whose cells most often name a member; -1 when none does.
        private static int PathColumn(List<string[]> rows, Dictionary<string, int> byName, out int hits)
        {
            int width = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                width = Math.Max(width, rows[r].Length);
            }
            int best = -1;
            hits = 0;
            for (int c = 0; c < width; c++)
            {
                int count = 0;
                for (int r = 0; r < rows.Count; r++)
                {
                    if (c < rows[r].Length && rows[r][c].Length > 0 && byName.ContainsKey(FileNameOf(rows[r][c])))
                    {
                        count++;
                    }
                }
                if (count > hits)
                {
                    hits = count;
                    best = c;
                }
            }
            return best;
        }

        private static void ReadRows(string root, string folder, Table table, string[] memberPaths, List<ZipArchiveEntry> files, Dictionary<string, int> byName, bool[] named, List<MediaCatalogueItem> items, ref int rowsWithoutFile, List<string> missing)
        {
            // The first row is a header when its path cell names no member.
            string[] first = table.Rows[0];
            bool hasHeader = table.PathColumn >= first.Length || !byName.ContainsKey(FileNameOf(first[table.PathColumn]));
            int title = -1, article = -1, publisher = -1, year = -1, genre = -1;
            if (hasHeader)
            {
                title = HeaderColumn(first, s_titleWords, table.PathColumn);
                article = HeaderContaining(first, "article", table.PathColumn);
                publisher = HeaderColumn(first, s_publisherWords, table.PathColumn);
                year = HeaderColumn(first, s_yearWords, table.PathColumn);
                genre = HeaderColumn(first, s_genreWords, table.PathColumn);
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int r = hasHeader ? 1 : 0; r < table.Rows.Count; r++)
            {
                string[] row = table.Rows[r];
                string cell = table.PathColumn < row.Length ? row[table.PathColumn] : string.Empty;
                if (cell.Length == 0)
                {
                    rowsWithoutFile++;
                    continue;
                }
                if (!byName.TryGetValue(FileNameOf(cell), out int member))
                {
                    missing.Add(cell);
                    continue;
                }
                named[member] = true;
                string path = memberPaths[member];
                MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(MediaIndexFile.LastSegment(path), stripExtension: true);
                string name = Cell(row, title);
                string the = Cell(row, article);
                if (name.Length > 0 && the.Length > 0)
                {
                    name = the + " " + name;
                }
                string pub = Cell(row, publisher);
                int when = YearOf(Cell(row, year));
                string kind = Cell(row, genre);
                MediaCatalogueItem item = ArchiveFolderProvider.MakeItem(root, folder, path, files[member].Length,
                    name.Length > 0 ? name : parsed.Title,
                    pub.Length > 0 || name.Length > 0 ? pub : parsed.Publisher,
                    when != 0 ? when : (name.Length > 0 ? 0 : parsed.Year),
                    name.Length > 0 ? string.Empty : parsed.Flags,
                    kind);
                // A disk with several games is a release per game; the same game twice is one.
                if (seen.Add(item.Path + "\n" + item.Title))
                {
                    items.Add(item);
                }
            }
        }

        private static MediaCatalogueItem ItemFromName(string root, string folder, string path, long size)
        {
            MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(MediaIndexFile.LastSegment(path), stripExtension: true);
            return ArchiveFolderProvider.MakeItem(root, folder, path, size, parsed.Title, parsed.Publisher, parsed.Year, parsed.Flags, string.Empty);
        }

        // A header cell equal to one of the words, else one containing a word (but not an
        // article column, which is "title article" in the BBC table); -1 when none.
        private static int HeaderColumn(string[] header, string[] words, int pathColumn)
        {
            for (int w = 0; w < words.Length; w++)
            {
                for (int c = 0; c < header.Length; c++)
                {
                    if (c != pathColumn && string.Equals(header[c].Trim(), words[w], StringComparison.OrdinalIgnoreCase))
                    {
                        return c;
                    }
                }
            }
            for (int w = 0; w < words.Length; w++)
            {
                for (int c = 0; c < header.Length; c++)
                {
                    if (c != pathColumn
                        && header[c].IndexOf(words[w], StringComparison.OrdinalIgnoreCase) >= 0
                        && header[c].IndexOf("article", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return c;
                    }
                }
            }
            return -1;
        }

        private static int HeaderContaining(string[] header, string word, int pathColumn)
        {
            for (int c = 0; c < header.Length; c++)
            {
                if (c != pathColumn && header[c].IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return c;
                }
            }
            return -1;
        }

        private static string Cell(string[] row, int column)
        {
            return column >= 0 && column < row.Length ? row[column] : string.Empty;
        }

        // The first four digits in the cell that make a year from 1950 to 2099; 0 when none
        // ("19XX" in the BBC table means the year is not known).
        private static int YearOf(string text)
        {
            for (int i = 0; i + 4 <= text.Length; i++)
            {
                if (char.IsAsciiDigit(text[i]) && char.IsAsciiDigit(text[i + 1]) && char.IsAsciiDigit(text[i + 2]) && char.IsAsciiDigit(text[i + 3])
                    && (i + 4 == text.Length || !char.IsAsciiDigit(text[i + 4])) && (i == 0 || !char.IsAsciiDigit(text[i - 1])))
                {
                    int year = int.Parse(text.AsSpan(i, 4), NumberStyles.None, CultureInfo.InvariantCulture);
                    if (year >= 1950 && year <= 2099)
                    {
                        return year;
                    }
                }
            }
            return 0;
        }

        // A cell's file name: the text after its last slash or backslash.
        private static string FileNameOf(string cell)
        {
            int slash = Math.Max(cell.LastIndexOf('/'), cell.LastIndexOf('\\'));
            return (slash < 0 ? cell : cell.Substring(slash + 1)).Trim();
        }

        // The start of the next opening tag with this name before limit (followed by a space, a
        // slash or the closing bracket, so "tr" does not match "track"); -1 when none. The limit
        // matters: a cell looks for the next cell within its own row only, or a page of 4 559 rows
        // with no th after the header scans to its end for every cell (8.5 minutes measured).
        private static int IndexOfTag(string html, string name, int from, int limit)
        {
            int at = from;
            while (at < limit)
            {
                int lt = html.IndexOf('<', at, limit - at);
                if (lt < 0 || lt + 1 + name.Length > html.Length)
                {
                    return -1;
                }
                if (string.Compare(html, lt + 1, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    int after = lt + 1 + name.Length;
                    if (after >= html.Length || html[after] == '>' || html[after] == ' ' || html[after] == '/' || html[after] == '\t' || html[after] == '\r' || html[after] == '\n')
                    {
                        return lt;
                    }
                }
                at = lt + 1;
            }
            return -1;
        }

        // The th and td cells between start and end, in order.
        private static string[] ReadCells(string html, int start, int end)
        {
            List<string> cells = new List<string>();
            int at = start + 3;
            while (at < end)
            {
                int td = IndexOfTag(html, "td", at, end);
                int th = IndexOfTag(html, "th", at, end);
                int open = td < 0 ? th : (th < 0 ? td : Math.Min(td, th));
                if (open < 0 || open >= end)
                {
                    break;
                }
                int contentStart = html.IndexOf('>', open, end - open);
                if (contentStart < 0 || contentStart >= end)
                {
                    break;
                }
                contentStart++;
                int closeTd = html.IndexOf("</td", contentStart, end - contentStart, StringComparison.OrdinalIgnoreCase);
                int closeTh = html.IndexOf("</th", contentStart, end - contentStart, StringComparison.OrdinalIgnoreCase);
                int close = closeTd < 0 ? closeTh : (closeTh < 0 ? closeTd : Math.Min(closeTd, closeTh));
                // A cell left open runs to the next cell or the end of the row.
                int nextTd = IndexOfTag(html, "td", contentStart, end);
                int nextTh = IndexOfTag(html, "th", contentStart, end);
                int nextCell = nextTd < 0 ? nextTh : (nextTh < 0 ? nextTd : Math.Min(nextTd, nextTh));
                if (close < 0 || close > end)
                {
                    close = end;
                }
                if (nextCell >= 0 && nextCell < close)
                {
                    close = nextCell;
                }
                cells.Add(CellText(html, contentStart, close));
                at = close;
            }
            return cells.ToArray();
        }

        // The text of a cell: tags removed first, then entities decoded (so an escaped tag in
        // the BBC table's notes stays text), runs of white space made one space.
        private static string CellText(string html, int start, int end)
        {
            StringBuilder sb = new StringBuilder(end - start);
            bool inTag = false;
            for (int i = start; i < end; i++)
            {
                char c = html[i];
                if (c == '<')
                {
                    inTag = true;
                }
                else if (c == '>' && inTag)
                {
                    inTag = false;
                }
                else if (!inTag)
                {
                    sb.Append(c);
                }
            }
            string decoded = WebUtility.HtmlDecode(sb.ToString());
            StringBuilder flat = new StringBuilder(decoded.Length);
            bool space = false;
            for (int i = 0; i < decoded.Length; i++)
            {
                if (char.IsWhiteSpace(decoded[i]))
                {
                    space = flat.Length > 0;
                    continue;
                }
                if (space)
                {
                    flat.Append(' ');
                    space = false;
                }
                flat.Append(decoded[i]);
            }
            return flat.ToString();
        }

        private static string Explain(string zipName, string folder, int files, string tableMember, int fromTable, int rowsWithoutFile, List<string> missing, int extra)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Unpacked ").Append(Count(files)).Append(" files of ").Append(zipName).Append(" into ").Append(folder).Append(". ");
            if (tableMember.Length > 0)
            {
                sb.Append("Its table ").Append(tableMember).Append(" lists ").Append(Count(fromTable)).Append(" releases with their titles, publishers, years and genres.");
                if (rowsWithoutFile > 0)
                {
                    sb.Append(' ').Append(Count(rowsWithoutFile)).Append(rowsWithoutFile == 1 ? " row names" : " rows name").Append(" no file (a game the archive has no disk of).");
                }
                if (missing.Count > 0)
                {
                    sb.Append(' ').Append(Count(missing.Count)).Append(missing.Count == 1 ? " file it names is" : " files it names are").Append(" not in the zip: ");
                    for (int i = 0; i < missing.Count && i < NamedMissing; i++)
                    {
                        sb.Append(i > 0 ? ", " : string.Empty).Append(missing[i]);
                    }
                    sb.Append(missing.Count > NamedMissing ? ", ..." : ".");
                }
                if (extra > 0)
                {
                    sb.Append(' ').Append(Count(extra)).Append(" more media files are listed by their names.");
                }
            }
            else
            {
                sb.Append("It has no table of games, so its ").Append(Count(extra)).Append(" media files are listed by their names.");
            }
            return sb.ToString();
        }

        private static string Count(int n)
        {
            return n.ToString("N0", CultureInfo.InvariantCulture);
        }

        // ── Nested types ────────────────────────────────────────────────────

        /// <summary>
        /// The table found in a zip: which member, its rows, and the column naming the files.
        /// </summary>
        private sealed class Table
        {
            public Table(int member, List<string[]> rows, int pathColumn, int hits)
            {
                Member = member;
                Rows = rows;
                PathColumn = pathColumn;
                Hits = hits;
            }

            public int Member { get; }

            public List<string[]> Rows { get; }

            public int PathColumn { get; }

            public int Hits { get; }
        }
    }
}
