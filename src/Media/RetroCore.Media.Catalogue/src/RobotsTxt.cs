//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One site's robots.txt, read by the rules of RFC 9309 (the Robots Exclusion Protocol), and
    /// the answer to "may this program read this path".
    /// </summary>
    /// <remarks>
    /// <para><b>What RFC 9309 says, and how it is done here</b></para>
    /// Groups and lines:
    ///  - a group starts with one or more user-agent lines; a user-agent line after a group's
    ///    rules starts the next group.
    ///  - allow and disallow lines outside any group are ignored.
    ///  - other lines (sitemap, crawl-delay, content signals) are skipped and do not end a group.
    ///  - a hash starts a comment, on its own line or at the end of one.
    ///  - the first 512 KiB are read; the RFC asks for a limit of at least 500 KiB.
    /// Which group applies:
    ///  - the groups naming the product token, matched without regard to case, all combined;
    ///    a line naming the token with a version after a slash also counts.
    ///  - else every group naming the star, combined.
    ///  - else no rule applies and everything is allowed.
    /// Which rule wins:
    ///  - a rule matches from the first octet of the path (path and query); a star stands for
    ///    any run of characters and a dollar at the end ties the rule to the end of the path.
    ///  - the matching rule with the most octets wins; between an allow and a disallow of the
    ///    same length the allow wins.
    ///  - an empty allow or disallow value is no rule.
    ///  - <c>/robots.txt</c> itself is always allowed.
    /// Percent-encoding: both sides are brought to one form before they are compared. Octets
    /// outside US-ASCII are percent-encoded; an encoded unreserved character (letters, digits
    /// and <c>-._~</c>) is decoded; the hex digits of the rest are made upper case.
    /// </remarks>
    public sealed class RobotsTxt
    {
        /// <summary>
        /// The most of a robots.txt that is read.
        /// </summary>
        public const int ParseLimitBytes = 512 * 1024;

        private const string RobotsPath = "/robots.txt";

        private readonly List<Group> _groups;

        private RobotsTxt(List<Group> groups)
        {
            _groups = groups;
        }

        /// <summary>
        /// A robots.txt that allows everything: what a site with no file (HTTP 4xx) gives.
        /// </summary>
        public static RobotsTxt AllowAll { get; } = new RobotsTxt(new List<Group>());

        /// <summary>
        /// Reads a robots.txt.
        /// </summary>
        /// <param name="text">
        /// The file as text.
        /// </param>
        /// <returns>
        /// The parsed file.
        /// </returns>
        public static RobotsTxt Parse(string text)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }
            if (text.Length > ParseLimitBytes)
            {
                text = text.Substring(0, ParseLimitBytes);
            }
            List<Group> groups = new List<Group>();
            Group? current = null;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0)
                {
                    line = line.Substring(0, hash);
                }
                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }
                string key = line.Substring(0, colon).Trim().ToLowerInvariant();
                string value = line.Substring(colon + 1).Trim();
                if (key == "user-agent")
                {
                    if (current == null || current.HasRuleLines)
                    {
                        current = new Group();
                        groups.Add(current);
                    }
                    current.Agents.Add(value.ToLowerInvariant());
                }
                else if (key == "allow" || key == "disallow")
                {
                    if (current == null)
                    {
                        continue;
                    }
                    // An empty value is no rule, but it is still a rule line: a user-agent line
                    // after it starts a new group (bbcmicro.co.uk gives each bot "Disallow:").
                    current.HasRuleLines = true;
                    if (value.Length == 0)
                    {
                        continue;
                    }
                    current.Rules.Add(new Rule(key == "allow", Normalize(value), (key == "allow" ? "Allow: " : "Disallow: ") + value));
                }
            }
            return new RobotsTxt(groups);
        }

        /// <summary>
        /// True when the file lets this program read the path.
        /// </summary>
        /// <param name="productToken">
        /// The program's name in its user agent, such as <c>RetroCore</c>.
        /// </param>
        /// <param name="pathAndQuery">
        /// The path and query of the address, starting with a slash.
        /// </param>
        /// <param name="reason">
        /// The deciding rule and the group it came from, or why no rule applied.
        /// </param>
        /// <returns>
        /// True when reading is allowed.
        /// </returns>
        public bool IsAllowed(string productToken, string pathAndQuery, out string reason)
        {
            if (string.IsNullOrEmpty(pathAndQuery))
            {
                pathAndQuery = "/";
            }
            if (string.Equals(pathAndQuery, RobotsPath, StringComparison.Ordinal))
            {
                reason = "robots.txt itself is always allowed";
                return true;
            }
            string token = productToken.ToLowerInvariant();
            List<Rule> rules = new List<Rule>();
            string group = CollectRules(token, rules);
            if (group.Length == 0)
            {
                reason = "no group names " + productToken + " or *";
                return true;
            }
            string path = Normalize(pathAndQuery);
            int bestLength = -1;
            bool bestAllow = true;
            string bestText = string.Empty;
            for (int i = 0; i < rules.Count; i++)
            {
                Rule rule = rules[i];
                if (!Matches(rule.Pattern, path))
                {
                    continue;
                }
                int length = rule.Pattern.Length;
                if (length > bestLength || (length == bestLength && rule.Allow && !bestAllow))
                {
                    bestLength = length;
                    bestAllow = rule.Allow;
                    bestText = rule.Text;
                }
            }
            if (bestLength < 0)
            {
                reason = "no rule in the group for User-agent: " + group + " matches";
                return true;
            }
            reason = "\"" + bestText + "\" in the group for User-agent: " + group;
            return bestAllow;
        }

        // The rules of the groups naming the token; else of the star groups. Returns the agent
        // that was used, or empty when neither is there.
        private string CollectRules(string token, List<Rule> rules)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                bool found = false;
                for (int g = 0; g < _groups.Count; g++)
                {
                    Group group = _groups[g];
                    if (pass == 0 ? NamesToken(group, token) : group.Agents.Contains("*"))
                    {
                        found = true;
                        rules.AddRange(group.Rules);
                    }
                }
                if (found)
                {
                    return pass == 0 ? token : "*";
                }
            }
            return string.Empty;
        }

        private static bool NamesToken(Group group, string token)
        {
            for (int i = 0; i < group.Agents.Count; i++)
            {
                string agent = group.Agents[i];
                int slash = agent.IndexOf('/');
                if (string.Equals(slash < 0 ? agent : agent.Substring(0, slash), token, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // Matches a normalized rule against a normalized path from its first octet: a star is any
        // run, a dollar at the end of the rule ties it to the end of the path, and otherwise the
        // rule only has to be used up. Backtracks to the last star, so it takes time in proportion
        // to rule times path at worst.
        private static bool Matches(string pattern, string path)
        {
            bool anchored = pattern.Length > 0 && pattern[pattern.Length - 1] == '$';
            int end = anchored ? pattern.Length - 1 : pattern.Length;
            int p = 0;
            int s = 0;
            int starP = -1;
            int starS = 0;
            while (true)
            {
                if (p == end)
                {
                    if (!anchored || s == path.Length)
                    {
                        return true;
                    }
                }
                else if (pattern[p] == '*')
                {
                    starP = p++;
                    starS = s;
                    continue;
                }
                else if (s < path.Length && pattern[p] == path[s])
                {
                    p++;
                    s++;
                    continue;
                }
                if (starP < 0 || starS >= path.Length)
                {
                    return false;
                }
                p = starP + 1;
                s = ++starS;
            }
        }

        // One form for both sides of a comparison (see the class remarks). A star and a dollar
        // are plain ASCII and pass through, so in a rule they keep their meaning for Matches.
        private static string Normalize(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            StringBuilder sb = new StringBuilder(bytes.Length + 8);
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b == (byte)'%' && i + 2 < bytes.Length && IsHex(bytes[i + 1]) && IsHex(bytes[i + 2]))
                {
                    int decoded = (HexValue(bytes[i + 1]) << 4) | HexValue(bytes[i + 2]);
                    if (IsUnreserved(decoded))
                    {
                        sb.Append((char)decoded);
                    }
                    else
                    {
                        sb.Append('%').Append(char.ToUpperInvariant((char)bytes[i + 1])).Append(char.ToUpperInvariant((char)bytes[i + 2]));
                    }
                    i += 2;
                }
                else if (b >= 0x80)
                {
                    sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append((char)b);
                }
            }
            return sb.ToString();
        }

        private static bool IsHex(byte b)
        {
            return (b >= (byte)'0' && b <= (byte)'9') || (b >= (byte)'a' && b <= (byte)'f') || (b >= (byte)'A' && b <= (byte)'F');
        }

        private static int HexValue(byte b)
        {
            return b <= (byte)'9' ? b - '0' : (b | 0x20) - 'a' + 10;
        }

        // RFC 3986 unreserved: letters, digits, "-", ".", "_" and "~".
        private static bool IsUnreserved(int c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '.' || c == '_' || c == '~';
        }

        private sealed class Group
        {
            public readonly List<string> Agents = new List<string>();

            public readonly List<Rule> Rules = new List<Rule>();

            public bool HasRuleLines;
        }

        private readonly struct Rule
        {
            public readonly bool Allow;

            public readonly string Pattern;

            public readonly string Text;

            public Rule(bool allow, string pattern, string text)
            {
                Allow = allow;
                Pattern = pattern;
                Text = text;
            }
        }
    }
}
