//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// What fetching a robots.txt gave.
    /// </summary>
    public readonly struct RobotsTxtFetchResult
    {
        /// <summary>
        /// Creates a result.
        /// </summary>
        /// <param name="statusCode">
        /// The HTTP status of the last answer, or 0 when no answer came.
        /// </param>
        /// <param name="text">
        /// The body of a successful answer, else empty.
        /// </param>
        /// <param name="error">
        /// Why no answer came, else empty.
        /// </param>
        public RobotsTxtFetchResult(int statusCode, string text, string error)
        {
            StatusCode = statusCode;
            Text = text ?? string.Empty;
            Error = error ?? string.Empty;
        }

        /// <summary>
        /// The HTTP status of the last answer, or 0 when no answer came.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// The body of a successful answer, else empty.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Why no answer came, else empty.
        /// </summary>
        public string Error { get; }
    }

    /// <summary>
    /// The request a site's robots.txt forbids; nothing was sent.
    /// </summary>
    public sealed class RobotsTxtRefusedException : IOException
    {
        /// <summary>
        /// Creates the error.
        /// </summary>
        /// <param name="url">
        /// The address that was not read.
        /// </param>
        /// <param name="reason">
        /// The rule that forbids it, or why the site's robots.txt could not be read.
        /// </param>
        public RobotsTxtRefusedException(string url, string reason)
            : base("Not read: " + url + ". The site's robots.txt does not allow it (" + reason + ").")
        {
            Url = url;
            Reason = reason;
        }

        /// <summary>
        /// The address that was not read.
        /// </summary>
        public string Url { get; }

        /// <summary>
        /// The rule that forbids it, or why the site's robots.txt could not be read.
        /// </summary>
        public string Reason { get; }
    }

    /// <summary>
    /// Asks each site's robots.txt before the catalogue reads from it, by the rules of RFC 9309.
    /// </summary>
    /// <remarks>
    /// Per site (scheme, host and port), the file is fetched once and kept:
    ///  - read (HTTP 2xx): its rules apply, for <see cref="Lifetime"/> (24 hours, the RFC's limit).
    ///  - missing (HTTP 4xx): everything is allowed, for the same time.
    ///  - no answer, or HTTP 5xx: the RFC says to assume everything is forbidden; that is kept
    ///    only for <see cref="UnreachableLifetime"/>, so a site that was down is asked again soon.
    /// A crawl-delay line is not part of RFC 9309 and is not read here; the folder index's
    /// <c>pause</c> setting is where a site's asked-for pause is kept.
    /// </remarks>
    public sealed class RobotsTxtPolicy
    {
        private readonly object _lock = new object();

        private readonly Dictionary<string, Entry> _sites = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        private readonly RobotsTxtFetch _fetch;

        private readonly string _productToken;

        /// <summary>
        /// Fetches one robots.txt.
        /// </summary>
        /// <param name="robotsUrl">
        /// The file's address.
        /// </param>
        /// <returns>
        /// What came back.
        /// </returns>
        public delegate RobotsTxtFetchResult RobotsTxtFetch(string robotsUrl);

        /// <summary>
        /// Gives the time now, in UTC.
        /// </summary>
        /// <returns>
        /// The time.
        /// </returns>
        public delegate DateTime UtcClock();

        /// <summary>
        /// Creates the policy.
        /// </summary>
        /// <param name="fetch">
        /// Fetches a robots.txt; the real one is <see cref="HttpMediaCatalogueTransport.FetchRobotsTxt"/>.
        /// </param>
        /// <param name="productToken">
        /// The program's name in its user agent, matched against the user-agent lines.
        /// </param>
        public RobotsTxtPolicy(RobotsTxtFetch fetch, string productToken)
        {
            _fetch = fetch ?? throw new ArgumentNullException(nameof(fetch));
            _productToken = string.IsNullOrEmpty(productToken) ? throw new ArgumentException("A product token is needed.", nameof(productToken)) : productToken;
        }

        /// <summary>
        /// How long a site's file, or its absence, is kept.
        /// </summary>
        public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(24);

        /// <summary>
        /// How long a site that gave no robots.txt answer stays refused before it is asked again.
        /// </summary>
        public TimeSpan UnreachableLifetime { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The clock; tests set their own.
        /// </summary>
        public UtcClock Clock { get; set; } = UtcNow;

        /// <summary>
        /// True when the site's robots.txt lets this program read the address.
        /// </summary>
        /// <param name="url">
        /// An absolute http or https address.
        /// </param>
        /// <param name="reason">
        /// The deciding rule, or why the site could not be asked.
        /// </param>
        /// <returns>
        /// True when the address may be read.
        /// </returns>
        public bool IsAllowed(string url, out string reason)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                // Not a web address: robots.txt has nothing to say about it.
                reason = "not an http or https address";
                return true;
            }
            Entry entry = EntryFor(uri);
            if (entry.Unreachable)
            {
                reason = entry.Note;
                return false;
            }
            return entry.Rules.IsAllowed(_productToken, uri.PathAndQuery, out reason);
        }

        /// <summary>
        /// Throws when the site's robots.txt does not let this program read the address.
        /// </summary>
        /// <param name="url">
        /// An absolute http or https address.
        /// </param>
        /// <exception cref="RobotsTxtRefusedException">
        /// The address may not be read.
        /// </exception>
        public void Check(string url)
        {
            if (!IsAllowed(url, out string reason))
            {
                throw new RobotsTxtRefusedException(url, reason);
            }
        }

        private static DateTime UtcNow()
        {
            return DateTime.UtcNow;
        }

        private Entry EntryFor(Uri uri)
        {
            string site = uri.GetLeftPart(UriPartial.Authority);
            DateTime now = Clock();
            lock (_lock)
            {
                if (_sites.TryGetValue(site, out Entry? kept) && now < kept.Until)
                {
                    return kept;
                }
                // Fetched under the lock, so two workers asking about one site fetch it once.
                RobotsTxtFetchResult result = _fetch(site + "/robots.txt");
                Entry entry;
                if (result.StatusCode >= 200 && result.StatusCode <= 299)
                {
                    entry = new Entry(RobotsTxt.Parse(result.Text), false, string.Empty, now + Lifetime);
                }
                else if (result.StatusCode >= 400 && result.StatusCode <= 499)
                {
                    entry = new Entry(RobotsTxt.AllowAll, false, string.Empty, now + Lifetime);
                }
                else
                {
                    string why = result.StatusCode == 0
                        ? "its robots.txt did not answer: " + result.Error
                        : "its robots.txt answered HTTP " + result.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    entry = new Entry(RobotsTxt.AllowAll, true, why + "; RFC 9309 says to read nothing then", now + UnreachableLifetime);
                }
                _sites[site] = entry;
                return entry;
            }
        }

        private sealed class Entry
        {
            public readonly RobotsTxt Rules;

            public readonly bool Unreachable;

            public readonly string Note;

            public readonly DateTime Until;

            public Entry(RobotsTxt rules, bool unreachable, string note, DateTime until)
            {
                Rules = rules;
                Unreachable = unreachable;
                Note = note;
                Until = until;
            }
        }
    }
}
