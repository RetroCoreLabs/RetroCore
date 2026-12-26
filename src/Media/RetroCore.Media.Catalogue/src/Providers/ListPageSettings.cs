//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// How a list page is laid out: its links, or the rows of a CSV file.
    /// </summary>
    public enum ListPageLayout
    {
        /// <summary>
        /// An HTML page; every link to a media file is one release.
        /// </summary>
        Links,

        /// <summary>
        /// A text file of rows split by one separator; one column holds the file's path.
        /// </summary>
        Csv,
    }

    /// <summary>
    /// The settings of one list page root: the layout, which columns mean what, and where the
    /// paths point. Read from and written to the online source entry's parameters.
    /// </summary>
    /// <remarks>
    /// The parameters, all optional:
    ///  - <c>layout</c>: <c>links</c> or <c>csv</c>; found from the page when missing.
    ///  - <c>base</c>: the address the list's paths are relative to; the page's own folder when missing.
    ///  - <c>pages</c>: more list files with the same layout, comma separated, relative to the root.
    ///  - <c>separator</c>: the CSV separator, <c>;</c> <c>,</c> <c>|</c> or <c>tab</c>; found from the rows when missing.
    ///  - <c>path</c>, <c>title</c>, <c>group</c>: CSV column numbers counted from 1; path and title are found when missing, group is read only when given.
    ///  - <c>extensions</c>: the only extensions kept, comma separated.
    ///  - <c>pause</c>: seconds between two list files.
    /// A column given as 0, or a value left empty, means "find it".
    /// </remarks>
    public sealed class ListPageSettings
    {
        /// <summary>
        /// The parameter naming the layout.
        /// </summary>
        public const string LayoutParameter = "layout";

        /// <summary>
        /// The parameter naming the address the paths are relative to.
        /// </summary>
        public const string BaseParameter = "base";

        /// <summary>
        /// The parameter listing more list files.
        /// </summary>
        public const string PagesParameter = "pages";

        /// <summary>
        /// The parameter naming the CSV separator.
        /// </summary>
        public const string SeparatorParameter = "separator";

        /// <summary>
        /// The parameter naming the CSV path column.
        /// </summary>
        public const string PathParameter = "path";

        /// <summary>
        /// The parameter naming the CSV title column.
        /// </summary>
        public const string TitleParameter = "title";

        /// <summary>
        /// The parameter naming the CSV group column, read as the publisher.
        /// </summary>
        public const string GroupParameter = "group";

        /// <summary>
        /// The parameter listing the only extensions kept.
        /// </summary>
        public const string ExtensionsParameter = "extensions";

        /// <summary>
        /// The parameter giving the seconds between two list files.
        /// </summary>
        public const string PauseParameter = "pause";

        /// <summary>
        /// The layout, or null to find it from the page.
        /// </summary>
        public ListPageLayout? Layout { get; set; }

        /// <summary>
        /// The address the list's paths are relative to, ending in a slash, or empty for the page's own folder.
        /// </summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>
        /// More list files read after the root, relative to it; empty for none.
        /// </summary>
        public string[] MorePages { get; set; } = Array.Empty<string>();

        /// <summary>
        /// The CSV separator, or the zero character to find it from the rows.
        /// </summary>
        public char Separator { get; set; }

        /// <summary>
        /// The CSV column holding the path, from 1; 0 to find it.
        /// </summary>
        public int PathColumn { get; set; }

        /// <summary>
        /// The CSV column holding the title, from 1; 0 to find it.
        /// </summary>
        public int TitleColumn { get; set; }

        /// <summary>
        /// The CSV column holding a group, read as the publisher, from 1; 0 for none.
        /// </summary>
        public int GroupColumn { get; set; }

        /// <summary>
        /// The only extensions kept, lower case, or null for every media extension.
        /// </summary>
        public string[]? OnlyExtensions { get; set; }

        /// <summary>
        /// The wait between two list files, or null for the provider's own.
        /// </summary>
        public TimeSpan? Pause { get; set; }

        /// <summary>
        /// Reads the settings from an online source entry's parameters.
        /// </summary>
        /// <param name="root">
        /// The root, named in an error.
        /// </param>
        /// <param name="parameters">
        /// The values, by name.
        /// </param>
        /// <returns>
        /// The settings.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// A name the shape does not take, or a value it cannot read.
        /// </exception>
        public static ListPageSettings FromParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }
            ListPageSettings s = new ListPageSettings();
            IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
            while (e.MoveNext())
            {
                string name = e.Current.Key;
                string value = (e.Current.Value ?? string.Empty).Trim();
                if (Is(name, LayoutParameter))
                {
                    s.Layout = ParseLayout(root, value);
                }
                else if (Is(name, BaseParameter))
                {
                    if (value.Length > 0 && !Uri.TryCreate(value, UriKind.Absolute, out _))
                    {
                        throw Bad(root, name, value, "an absolute address");
                    }
                    s.BaseUrl = value.Length == 0 || value.EndsWith("/", StringComparison.Ordinal) ? value : value + "/";
                }
                else if (Is(name, PagesParameter))
                {
                    s.MorePages = SplitList(value, false);
                }
                else if (Is(name, SeparatorParameter))
                {
                    s.Separator = ParseSeparator(root, value);
                }
                else if (Is(name, PathParameter))
                {
                    s.PathColumn = ParseColumn(root, name, value);
                }
                else if (Is(name, TitleParameter))
                {
                    s.TitleColumn = ParseColumn(root, name, value);
                }
                else if (Is(name, GroupParameter))
                {
                    s.GroupColumn = ParseColumn(root, name, value);
                }
                else if (Is(name, ExtensionsParameter))
                {
                    string[] list = SplitList(value, true);
                    s.OnlyExtensions = list.Length == 0 ? null : list;
                }
                else if (Is(name, PauseParameter))
                {
                    s.Pause = ParsePause(root, value);
                }
                else
                {
                    throw new ArgumentException("A list page does not take \"" + name + "\"; it takes " + LayoutParameter + ", " + BaseParameter + ", " + PagesParameter + ", "
                        + SeparatorParameter + ", " + PathParameter + ", " + TitleParameter + ", " + GroupParameter + ", " + ExtensionsParameter + " and " + PauseParameter + " (root " + root + ").", nameof(parameters));
                }
            }
            return s;
        }

        /// <summary>
        /// The settings as parameters, leaving out what is left to be found.
        /// </summary>
        /// <returns>
        /// The values, by name.
        /// </returns>
        public Dictionary<string, string> ToParameters()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Layout.HasValue)
            {
                map[LayoutParameter] = Layout.Value == ListPageLayout.Csv ? "csv" : "links";
            }
            if (BaseUrl.Length > 0)
            {
                map[BaseParameter] = BaseUrl;
            }
            if (MorePages.Length > 0)
            {
                map[PagesParameter] = string.Join(",", MorePages);
            }
            if (Separator != '\0')
            {
                map[SeparatorParameter] = Separator == '\t' ? "tab" : Separator.ToString();
            }
            if (PathColumn > 0)
            {
                map[PathParameter] = PathColumn.ToString(CultureInfo.InvariantCulture);
            }
            if (TitleColumn > 0)
            {
                map[TitleParameter] = TitleColumn.ToString(CultureInfo.InvariantCulture);
            }
            if (GroupColumn > 0)
            {
                map[GroupParameter] = GroupColumn.ToString(CultureInfo.InvariantCulture);
            }
            if (OnlyExtensions != null)
            {
                map[ExtensionsParameter] = string.Join(",", OnlyExtensions);
            }
            if (Pause.HasValue)
            {
                map[PauseParameter] = Pause.Value.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            }
            return map;
        }

        /// <summary>
        /// A copy, so a found layout can fill the gaps without changing the declared settings.
        /// </summary>
        /// <returns>
        /// The copy.
        /// </returns>
        public ListPageSettings Copy()
        {
            return new ListPageSettings
            {
                Layout = Layout,
                BaseUrl = BaseUrl,
                MorePages = MorePages,
                Separator = Separator,
                PathColumn = PathColumn,
                TitleColumn = TitleColumn,
                GroupColumn = GroupColumn,
                OnlyExtensions = OnlyExtensions,
                Pause = Pause,
            };
        }

        /// <summary>
        /// The settings in plain words, for the Sites window.
        /// </summary>
        /// <returns>
        /// One line.
        /// </returns>
        public string Describe()
        {
            StringBuilder sb = new StringBuilder();
            if (!Layout.HasValue)
            {
                sb.Append("layout found from the page");
            }
            else if (Layout.Value == ListPageLayout.Links)
            {
                sb.Append("links on an HTML page");
            }
            else
            {
                sb.Append("CSV rows split by ").Append(Separator == '\0' ? "a separator found from the rows" : Separator == '\t' ? "tab" : "\"" + Separator + "\"");
                sb.Append(", path in column ").Append(PathColumn > 0 ? PathColumn.ToString(CultureInfo.InvariantCulture) : "found from the rows");
                sb.Append(", title in column ").Append(TitleColumn > 0 ? TitleColumn.ToString(CultureInfo.InvariantCulture) : "found from the rows");
                if (GroupColumn > 0)
                {
                    sb.Append(", group in column ").Append(GroupColumn.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (BaseUrl.Length > 0)
            {
                sb.Append("; paths relative to ").Append(BaseUrl);
            }
            if (MorePages.Length > 0)
            {
                sb.Append("; ").Append(MorePages.Length.ToString(CultureInfo.InvariantCulture)).Append(" more list files");
            }
            return sb.ToString();
        }

        private static bool Is(string name, string parameter)
        {
            return string.Equals(name, parameter, StringComparison.OrdinalIgnoreCase);
        }

        private static ArgumentException Bad(string root, string name, string value, string wanted)
        {
            return new ArgumentException("A list page's " + name + " is " + wanted + "; \"" + value + "\" is not (root " + root + ").", "parameters");
        }

        private static ListPageLayout? ParseLayout(string root, string value)
        {
            if (value.Length == 0)
            {
                return null;
            }
            if (string.Equals(value, "links", StringComparison.OrdinalIgnoreCase))
            {
                return ListPageLayout.Links;
            }
            if (string.Equals(value, "csv", StringComparison.OrdinalIgnoreCase))
            {
                return ListPageLayout.Csv;
            }
            throw Bad(root, LayoutParameter, value, "links or csv");
        }

        private static char ParseSeparator(string root, string value)
        {
            if (value.Length == 0)
            {
                return '\0';
            }
            if (string.Equals(value, "tab", StringComparison.OrdinalIgnoreCase))
            {
                return '\t';
            }
            if (value.Length == 1 && (value[0] == ';' || value[0] == ',' || value[0] == '|'))
            {
                return value[0];
            }
            throw Bad(root, SeparatorParameter, value, "; , | or tab");
        }

        private static int ParseColumn(string root, string name, string value)
        {
            if (value.Length == 0)
            {
                return 0;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int column) || column > 100)
            {
                throw Bad(root, name, value, "a column number from 1 to 100");
            }
            return column;
        }

        private static TimeSpan? ParsePause(string root, string value)
        {
            if (value.Length == 0)
            {
                return null;
            }
            if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) || seconds > 600)
            {
                throw Bad(root, PauseParameter, value, "seconds between 0 and 600");
            }
            return TimeSpan.FromSeconds(seconds);
        }

        private static string[] SplitList(string value, bool asExtensions)
        {
            string[] parts = value.Split(',');
            List<string> list = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (asExtensions)
                {
                    p = p.TrimStart('.').ToLowerInvariant();
                }
                if (p.Length > 0)
                {
                    list.Add(p);
                }
            }
            return list.ToArray();
        }
    }
}
