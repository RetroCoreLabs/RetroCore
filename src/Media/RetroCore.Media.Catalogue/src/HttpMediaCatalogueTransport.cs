//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The real transport: one <see cref="HttpClient"/>, synchronous <see cref="HttpClient.Send(HttpRequestMessage)"/>,
    /// a <c>User-Agent</c> that names RetroCore so archive owners can see who is asking.
    /// </summary>
    /// <remarks>
    /// Redirects are followed here, not by <see cref="HttpClient"/>, so that each address on the
    /// way can be put to <see cref="RequestCheck"/> before it is asked: a download from the
    /// Internet Archive, for one, is sent on to a storage server with its own robots.txt.
    /// The program's transport is made by <see cref="CreateObeyingRobotsTxt"/>, which sets that
    /// check to the sites' robots.txt.
    /// </remarks>
    public sealed class HttpMediaCatalogueTransport : IMediaCatalogueTransport, IDisposable
    {
        /// <summary>
        /// The name RetroCore gives in its user agent, and looks for in robots.txt.
        /// </summary>
        public const string ProductToken = "RetroCore";

        private const string UserAgent = ProductToken + "/1.0 (+https://github.com/RetroCoreLabs)";

        private const int CopyBufferBytes = 64 * 1024;

        // HttpClient's own limit when it follows redirects itself.
        private const int MaxRedirects = 50;

        // RFC 9309: a crawler should follow at least five redirects to a robots.txt.
        private const int MaxRobotsRedirects = 5;

        private readonly HttpClient? _client;

        /// <summary>
        /// Puts one address to a test before it is asked; throws to stop the request.
        /// </summary>
        /// <param name="url">
        /// The address about to be asked: the first one, or one a redirect leads to.
        /// </param>
        public delegate void RequestCheckHandler(string url);

        /// <summary>
        /// Creates the transport with a two-minute timeout per request.
        /// </summary>
        public HttpMediaCatalogueTransport()
            : this(TimeSpan.FromMinutes(2))
        {
        }

        /// <summary>
        /// Creates the transport with the given timeout per request.
        /// </summary>
        /// <param name="timeout">
        /// How long a request may take; tests pass a short one.
        /// </param>
        public HttpMediaCatalogueTransport(TimeSpan timeout)
        {
            // A web page may not wait for an answer, which is what every request here does. Without a
            // client the program still has all its other commands; a request says why it cannot run.
            if (OperatingSystem.IsBrowser()) return;

            _client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
            _client.Timeout = timeout;
            _client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }

        private HttpClient Client => _client
            ?? throw new HttpRequestException("downloads do not work in a web browser; get the file yourself and give it to the machine in the Disks panel");

        /// <summary>
        /// The test each address is put to before it is asked, or null for none.
        /// </summary>
        public RequestCheckHandler? RequestCheck { get; set; }

        /// <summary>
        /// Creates the program's transport: every address it asks, redirects included, is first
        /// put to the site's robots.txt (<see cref="RobotsTxtPolicy"/>).
        /// </summary>
        /// <returns>
        /// The transport.
        /// </returns>
        public static HttpMediaCatalogueTransport CreateObeyingRobotsTxt()
        {
            HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport();
            RobotsTxtPolicy policy = new RobotsTxtPolicy(transport.FetchRobotsTxt, ProductToken);
            transport.RequestCheck = policy.Check;
            return transport;
        }

        /// <summary>
        /// Fetches a robots.txt without putting it to <see cref="RequestCheck"/> (the file itself
        /// is always allowed), following up to five redirects.
        /// </summary>
        /// <param name="robotsUrl">
        /// The file's address.
        /// </param>
        /// <returns>
        /// The status and text, or status 0 and the error when no answer came.
        /// </returns>
        public RobotsTxtFetchResult FetchRobotsTxt(string robotsUrl)
        {
            try
            {
                string url = robotsUrl;
                for (int hop = 0; hop <= MaxRobotsRedirects; hop++)
                {
                    using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
                    using HttpResponseMessage response = Client.Send(request, HttpCompletionOption.ResponseContentRead);
                    int status = (int)response.StatusCode;
                    if (IsRedirect(status) && response.Headers.Location != null)
                    {
                        url = new Uri(new Uri(url), response.Headers.Location).AbsoluteUri;
                        continue;
                    }
                    if (status < 200 || status > 299)
                    {
                        return new RobotsTxtFetchResult(status, string.Empty, string.Empty);
                    }
                    using Stream body = response.Content.ReadAsStream();
                    using StreamReader reader = new StreamReader(body, Encoding.UTF8);
                    char[] text = new char[RobotsTxt.ParseLimitBytes];
                    int read = reader.ReadBlock(text, 0, text.Length);
                    return new RobotsTxtFetchResult(status, new string(text, 0, read), string.Empty);
                }
                // RFC 9309: more redirects than that may be taken as no file.
                return new RobotsTxtFetchResult(404, string.Empty, string.Empty);
            }
            catch (HttpRequestException ex)
            {
                return new RobotsTxtFetchResult(0, string.Empty, ex.Message);
            }
            catch (System.Threading.Tasks.TaskCanceledException ex)
            {
                return new RobotsTxtFetchResult(0, string.Empty, "no answer within " + Client.Timeout.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " s (" + ex.Message + ")");
            }
        }

        /// <inheritdoc />
        public string GetText(string url)
        {
            using HttpResponseMessage response = Send(HttpMethod.Get, url, null, null, HttpCompletionOption.ResponseContentRead);
            response.EnsureSuccessStatusCode();
            using Stream body = response.Content.ReadAsStream();
            using StreamReader reader = new StreamReader(body, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        /// <inheritdoc />
        public string PostFormText(string url, string formBody, string accept)
        {
            using HttpResponseMessage response = Send(HttpMethod.Post, url, formBody, accept, HttpCompletionOption.ResponseContentRead);
            response.EnsureSuccessStatusCode();
            using Stream body = response.Content.ReadAsStream();
            using StreamReader reader = new StreamReader(body, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        /// <inheritdoc />
        public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
        {
            using HttpResponseMessage response = Send(HttpMethod.Get, url, null, null, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;
            using Stream body = response.Content.ReadAsStream();
            byte[] buffer = new byte[CopyBufferBytes];
            long copied = 0;
            int read;
            // HttpClient.Timeout stops at the headers when the body is read as a stream (measured:
            // HttpMediaCatalogueTransportTests reads a body for 2.5 s against a 1 s timeout). That
            // lets a slow line finish a 109 MB file, but a server that stops sending would block
            // this read for ever. So a watchdog closes the response when no byte has come for one
            // timeout period, and the read then fails instead of hanging.
            long idleLimit = (long)Client.Timeout.TotalMilliseconds;
            long lastByte = Environment.TickCount64;
            int stalled = 0;
            long period = Math.Max(50, Math.Min(idleLimit / 4, 5000));
            using System.Threading.Timer watchdog = new System.Threading.Timer(_ =>
            {
                if (Environment.TickCount64 - System.Threading.Interlocked.Read(ref lastByte) > idleLimit
                    && System.Threading.Interlocked.Exchange(ref stalled, 1) == 0)
                {
                    response.Dispose();
                }
            }, null, period, period);
            try
            {
                while ((read = body.Read(buffer, 0, buffer.Length)) > 0)
                {
                    System.Threading.Interlocked.Exchange(ref lastByte, Environment.TickCount64);
                    destination.Write(buffer, 0, read);
                    copied += read;
                    progress?.Invoke("Downloading", copied, total);
                }
            }
            catch (Exception ex) when (System.Threading.Volatile.Read(ref stalled) != 0)
            {
                throw new IOException("The download from " + url + " stopped: no data for " + (idleLimit / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " s after " + copied.ToString(System.Globalization.CultureInfo.InvariantCulture) + " byte(s).", ex);
            }
            if (System.Threading.Volatile.Read(ref stalled) != 0 || (total > 0 && copied < total))
            {
                // A closed response can also end the read early without an error; a short body is
                // never a finished download.
                throw new IOException("The download from " + url + " ended after " + copied.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " of " + total.ToString(System.Globalization.CultureInfo.InvariantCulture) + " byte(s).");
            }
            return copied;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _client?.Dispose();
        }

        private static bool IsRedirect(int status)
        {
            return status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
        }

        // One request, its redirects followed here so each address is checked first. As
        // HttpClient does: 303, and 301 or 302 after a POST, go on as a GET without the body;
        // 307 and 308 repeat the request as it was.
        private HttpResponseMessage Send(HttpMethod method, string url, string? formBody, string? accept, HttpCompletionOption completion)
        {
            string current = url;
            HttpMethod currentMethod = method;
            string? currentBody = formBody;
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                RequestCheck?.Invoke(current);
                HttpRequestMessage request = new HttpRequestMessage(currentMethod, current);
                if (currentBody != null)
                {
                    request.Content = new StringContent(currentBody, Encoding.UTF8, "application/x-www-form-urlencoded");
                }
                if (accept != null)
                {
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
                }
                HttpResponseMessage response;
                try
                {
                    response = Client.Send(request, completion);
                }
                finally
                {
                    request.Dispose();
                }
                int status = (int)response.StatusCode;
                if (!IsRedirect(status) || response.Headers.Location == null)
                {
                    return response;
                }
                Uri next = new Uri(new Uri(current), response.Headers.Location);
                response.Dispose();
                if (status == 303 || ((status == 301 || status == 302) && currentMethod == HttpMethod.Post))
                {
                    currentMethod = HttpMethod.Get;
                    currentBody = null;
                }
                current = next.AbsoluteUri;
            }
            throw new HttpRequestException("More than " + MaxRedirects.ToString(System.Globalization.CultureInfo.InvariantCulture) + " redirects from " + url + ".");
        }
    }
}
