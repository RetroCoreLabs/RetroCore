//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Tests.Fakes
{
    /// <summary>
    /// A transport that answers from recorded replies and counts every request, so the tests prove
    /// both what was parsed and how many times the site would have been asked.
    /// </summary>
    public sealed class FakeTransport : IMediaCatalogueTransport
    {
        private readonly Dictionary<string, string> _postReplies = new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly Dictionary<string, byte[]> _getBodies = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        private readonly Dictionary<string, Exception> _failOnce = new Dictionary<string, Exception>(StringComparer.Ordinal);

        private readonly Dictionary<string, byte[]> _replyOnce = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        /// <summary>
        /// Every form body posted, in order.
        /// </summary>
        public List<string> PostedForms { get; } = new List<string>();

        /// <summary>
        /// Every URL fetched with GET, in order.
        /// </summary>
        public List<string> FetchedUrls { get; } = new List<string>();

        /// <summary>
        /// Registers the reply for a World of Dragon folder listing.
        /// </summary>
        /// <param name="dir">The folder path as the provider sends it in the <c>dir</c> field.</param>
        /// <param name="json">The reply body.</param>
        public void OnListing(string dir, string json)
        {
            _postReplies[Providers.WorldOfDragonProvider.BuildListingForm(dir)] = json;
        }

        /// <summary>
        /// Registers the bytes a GET of the URL returns.
        /// </summary>
        /// <param name="url">The absolute URL.</param>
        /// <param name="body">The bytes.</param>
        public void OnGet(string url, byte[] body)
        {
            _getBodies[url] = body;
        }

        /// <inheritdoc />
        /// <summary>
        /// Makes the next GET of <paramref name="url"/> throw <paramref name="failure"/> once; the
        /// one after that answers normally.
        /// </summary>
        /// <param name="url">
        /// The URL.
        /// </param>
        /// <param name="failure">
        /// What the first GET throws.
        /// </param>
        public void FailOnce(string url, Exception failure)
        {
            _failOnce[url] = failure;
        }

        /// <summary>
        /// Makes the next GET of <paramref name="url"/> answer <paramref name="body"/> once (an
        /// empty body, say); the one after that answers what <see cref="OnGet"/> set.
        /// </summary>
        /// <param name="url">
        /// The URL.
        /// </param>
        /// <param name="body">
        /// The one-time body.
        /// </param>
        public void ReplyOnce(string url, byte[] body)
        {
            _replyOnce[url] = body;
        }

        public string GetText(string url)
        {
            FetchedUrls.Add(url);
            if (_failOnce.TryGetValue(url, out Exception? failure))
            {
                _failOnce.Remove(url);
                throw failure;
            }
            if (_replyOnce.TryGetValue(url, out byte[]? once))
            {
                _replyOnce.Remove(url);
                return System.Text.Encoding.UTF8.GetString(once);
            }
            if (!_getBodies.TryGetValue(url, out byte[]? body))
            {
                throw new InvalidOperationException("Unexpected GET " + url);
            }
            return System.Text.Encoding.UTF8.GetString(body);
        }

        /// <inheritdoc />
        public string PostFormText(string url, string formBody, string accept)
        {
            PostedForms.Add(formBody);
            if (!_postReplies.TryGetValue(formBody, out string? reply))
            {
                throw new InvalidOperationException("Unexpected POST " + formBody);
            }
            return reply;
        }

        /// <inheritdoc />
        public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
        {
            FetchedUrls.Add(url);
            if (_failOnce.TryGetValue(url, out Exception? failure))
            {
                _failOnce.Remove(url);
                throw failure;
            }
            if (!_getBodies.TryGetValue(url, out byte[]? body))
            {
                throw new InvalidOperationException("Unexpected GET " + url);
            }
            destination.Write(body, 0, body.Length);
            progress?.Invoke("Downloading", body.Length, body.Length);
            return body.Length;
        }
    }
}
