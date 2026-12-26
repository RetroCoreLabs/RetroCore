//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NATS.Net;

namespace RetroCore.Logging.Nats
{
    /// <summary>
    /// Connects and publishes for <see cref="NatsLogSink"/>.
    /// </summary>
    /// <remarks>
    /// Kept apart from the sink so its queue and drop counting can be tested without a server.
    /// Called only from the sink's sender thread.
    /// </remarks>
    internal interface INatsLinePublisher : IDisposable
    {
        /// <summary>
        /// Connect to the server; throws when it cannot.
        /// </summary>
        void Connect();

        /// <summary>
        /// Publish one message; throws when it cannot.
        /// </summary>
        /// <param name="subject">
        /// The topic.
        /// </param>
        /// <param name="payload">
        /// The message bytes.
        /// </param>
        void Publish(string subject, byte[] payload);

        /// <summary>
        /// Drop the connection after a failure, so the next <see cref="Connect"/> starts again.
        /// </summary>
        void Disconnect();
    }

    /// <summary>
    /// The real publisher, on the NATS.Net client.
    /// </summary>
    /// <remarks>
    /// NATS.Net only offers asynchronous calls. This class runs on the sink's own sender thread and
    /// waits on each call there, so the waiting never reaches the emulation thread.
    /// </remarks>
    internal sealed class NatsClientPublisher : INatsLinePublisher
    {
        private readonly string _server;
        private NatsClient? _client;

        /// <summary>
        /// Create a publisher for a server.
        /// </summary>
        /// <param name="server">
        /// The server URL.
        /// </param>
        public NatsClientPublisher(string server)
        {
            _server = server;
        }

        /// <inheritdoc/>
        public void Connect()
        {
            if (_client != null) return;

            NatsClient client = new NatsClient(_server);
            try
            {
                client.ConnectAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
                client.DisposeAsync().AsTask().GetAwaiter().GetResult();
                throw;
            }
            _client = client;
        }

        /// <inheritdoc/>
        public void Publish(string subject, byte[] payload)
        {
            NatsClient client = _client ?? throw new InvalidOperationException("Not connected.");
            client.PublishAsync(subject, payload).AsTask().GetAwaiter().GetResult();
        }

        /// <inheritdoc/>
        public void Disconnect()
        {
            NatsClient? client = _client;
            _client = null;
            if (client == null) return;

            try
            {
                client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                // The connection is already broken; closing it is only tidying up. The failure
                // that broke it was recorded by the sink.
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Disconnect();
        }
    }
}
