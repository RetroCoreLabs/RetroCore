//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The HTTP seam the site providers talk through. The real one wraps <c>HttpClient</c>; tests
    /// use a fake fed with recorded replies so no unit test touches the network.
    /// </summary>
    public interface IMediaCatalogueTransport
    {
        /// <summary>
        /// Fetches a URL with GET and returns the body as text.
        /// </summary>
        /// <param name="url">The absolute URL.</param>
        /// <returns>The response body decoded as UTF-8.</returns>
        string GetText(string url);

        /// <summary>
        /// Posts a form body and returns the reply as text.
        /// </summary>
        /// <param name="url">The absolute URL.</param>
        /// <param name="formBody">The URL-encoded form fields, for example the two fields <c>action=files</c> and <c>dir=...</c> joined the usual way.</param>
        /// <param name="accept">The value for the Accept header, such as <c>application/json</c>.</param>
        /// <returns>The response body decoded as UTF-8.</returns>
        string PostFormText(string url, string formBody, string accept);

        /// <summary>
        /// Fetches a URL with GET and copies the body to a stream, reporting progress.
        /// </summary>
        /// <param name="url">The absolute URL.</param>
        /// <param name="destination">Where the bytes go.</param>
        /// <param name="progress">Where to report bytes copied, or null.</param>
        /// <returns>The number of bytes copied.</returns>
        long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress);
    }
}
