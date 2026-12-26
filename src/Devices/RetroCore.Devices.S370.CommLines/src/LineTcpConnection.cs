//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>Serve one TCP connection on the connection's host thread; return when it ends.</summary>
    /// <param name="client">The connection.</param>
    /// <param name="calledOut">True when this end made the call, false when it answered one.</param>
    internal delegate void LineTcpServe(TcpClient client, bool calledOut);

    /// <summary>
    /// The TCP connection of a line's far end, one at a time: either it listens on
    /// <see cref="CommLineSettings.ListenAddress"/> and <see cref="CommLineSettings.Port"/>, or, with
    /// <see cref="CommLineSettings.CallHost"/> set, it calls the far end there and calls again every
    /// <see cref="RetryMilliseconds"/> while the far end is not there or after the connection went.
    /// </summary>
    /// <remarks>
    /// Shared by <see cref="TcpLineStation"/> (bits as records) and <see cref="HdlcFrameStation"/>
    /// (frames as HDLC bytes); what goes over the connection is theirs. Everything here runs on one
    /// host thread.
    /// </remarks>
    internal sealed class LineTcpConnection : IDisposable
    {
        private readonly CommLineSettings _settings;
        private readonly LineTcpServe _serve;
        private readonly string _threadName;
        private readonly ManualResetEventSlim _stop = new ManualResetEventSlim();
        private TcpListener? _listener;
        private Thread? _thread;
        private volatile TcpClient? _client;
        private volatile bool _disposed;

        /// <summary>
        /// How long a calling end waits before it calls again. A chosen value: often enough that a
        /// far end that starts later is found within a second, seldom enough to cost nothing.
        /// </summary>
        public const int RetryMilliseconds = 1000;

        /// <summary>Make the connection; <see cref="Start"/> listens or calls.</summary>
        /// <param name="settings">The line's settings.</param>
        /// <param name="threadName">The name of the host thread.</param>
        /// <param name="serve">What to do with each connection.</param>
        public LineTcpConnection(CommLineSettings settings, string threadName, LineTcpServe serve)
        {
            _settings = settings;
            _threadName = threadName;
            _serve = serve;
        }

        /// <summary>Gets the port it listens on, or -1 (not started, or it calls).</summary>
        public int Port { get; private set; } = -1;

        /// <summary>Gets a value indicating whether <see cref="Start"/> was called.</summary>
        public bool Started => _thread != null;

        /// <summary>Gets a value indicating whether it was closed.</summary>
        public bool Disposed => _disposed;

        /// <summary>Start listening, or start calling.</summary>
        /// <exception cref="SocketException">The address or port cannot be listened on.</exception>
        public void Start()
        {
            if (_settings.CallHost == null)
            {
                TcpListener listener = new TcpListener(IPAddress.Parse(_settings.ListenAddress), _settings.Port);
                listener.Start(1);
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _listener = listener;
                _thread = new Thread(Accept) { IsBackground = true, Name = _threadName };
            }
            else
            {
                _thread = new Thread(Call) { IsBackground = true, Name = _threadName };
            }

            _thread.Start();
        }

        /// <summary>Stop listening or calling and close the connection.</summary>
        public void Dispose()
        {
            _disposed = true;
            _stop.Set();
            _listener?.Stop();
            _client?.Close();
            if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(2000);
        }

        private void Accept()
        {
            while (!_disposed)
            {
                TcpClient client;
                try
                {
                    client = _listener!.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                _client = client;
                Run(client, false);
            }
        }

        private void Call()
        {
            while (!_disposed)
            {
                TcpClient client = new TcpClient();

                // Published before the call, so that Dispose can break off a call in progress.
                _client = client;
                bool connected = false;
                try
                {
                    if (!_disposed)
                    {
                        client.Connect(_settings.CallHost!, _settings.CallPort);
                        connected = true;
                    }
                }
                catch (SocketException)
                {
                    // The far end is not there (yet): call again after the wait.
                }
                catch (ObjectDisposedException)
                {
                    // Dispose closed it while calling.
                }

                if (connected) Run(client, true);
                else client.Close();
                if (_stop.Wait(RetryMilliseconds)) return;
            }
        }

        private void Run(TcpClient client, bool calledOut)
        {
            try
            {
                client.NoDelay = true;

                // A peer that does not read cannot hold the machine thread for longer.
                client.SendTimeout = 1000;
                _serve(client, calledOut);
            }
            catch (IOException)
            {
                // The connection went (or Dispose closed it).
            }
            catch (ObjectDisposedException)
            {
                // The same.
            }
            catch (InvalidOperationException)
            {
                // Closed between the connect and the first read.
            }
            catch (SocketException)
            {
                // The same.
            }
            finally
            {
                client.Close();
            }
        }
    }
}
