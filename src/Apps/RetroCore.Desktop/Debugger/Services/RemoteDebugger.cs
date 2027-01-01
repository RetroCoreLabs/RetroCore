//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>How another program is reached.</summary>
    public enum DebuggerRoute
    {
        /// <summary>A port of a computer on the network, or of this one.</summary>
        Network,

        /// <summary>A named pipe of this computer.</summary>
        Pipe,

        /// <summary>A Unix socket: a file of this computer.</summary>
        Socket,
    }

    /// <summary>Which debugger to connect to, and what to do there.</summary>
    public sealed class DebuggerPlace
    {
        /// <summary>Gets or sets how it is reached.</summary>
        public DebuggerRoute Route { get; set; }

        /// <summary>Gets or sets the computer's name or address, for the network.</summary>
        public string Host { get; set; } = "localhost";

        /// <summary>Gets or sets the port, for the network.</summary>
        public int Port { get; set; } = DapProtocolVersion.DefaultTcpPort;

        /// <summary>Gets or sets the name of the pipe or the path of the socket.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the program to start there, or null to look at what runs.</summary>
        public LaunchRequest? Launch { get; set; }

        /// <summary>Reads a place as a command writes it.</summary>
        /// <param name="text"><c>computer:port</c>, a computer alone, <c>pipe:name</c> or <c>socket:path</c>.</param>
        /// <param name="place">The place.</param>
        /// <param name="problem">What is wrong, or an empty text.</param>
        /// <returns>True when it is a place.</returns>
        public static bool TryRead(string text, out DebuggerPlace place, out string problem)
        {
            string words = text.Trim();
            place = new DebuggerPlace();
            problem = string.Empty;
            bool pipe = words.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase);
            bool socket = words.StartsWith("socket:", StringComparison.OrdinalIgnoreCase);
            if (pipe || socket)
            {
                place.Route = pipe ? DebuggerRoute.Pipe : DebuggerRoute.Socket;
                place.Name = words.Substring(pipe ? 5 : 7).Trim();
                if (place.Name.Length == 0) problem = pipe ? "the pipe has no name." : "the socket has no path.";
                return problem.Length == 0;
            }

            int colon = words.LastIndexOf(':');
            place.Host = colon < 0 ? words : words.Substring(0, colon);
            if (place.Host.Length == 0) problem = "say which computer, for example localhost:4712.";
            else if (colon >= 0)
            {
                if (int.TryParse(words.Substring(colon + 1), out int port) && port > 0 && port <= 65535) place.Port = port;
                else problem = "the port is a number from 1 to 65535.";
            }
            return problem.Length == 0;
        }

        /// <summary>Says the place in words.</summary>
        /// <returns>For example <c>localhost:4712</c>.</returns>
        public override string ToString()
        {
            return Route == DebuggerRoute.Network ? Host + ":" + DapReader.Number(Port) : (Route == DebuggerRoute.Pipe ? "pipe " : "socket ") + Name;
        }
    }

    /// <summary>
    /// The debugger of a machine in another program, reached with the debug protocol. Its requests are sent one after
    /// the other on a thread of their own, so that a slow answer never holds the window.
    /// </summary>
    internal sealed class RemoteDebugger : IDisposable
    {
        private const int GoodbyeMs = 2000;

        private readonly DapClient _client;
        private readonly object _queueLock = new object();
        private Task _queue = Task.CompletedTask;
        private int _closed;

        private RemoteDebugger(DebuggerPlace place, IDapTransport transport)
        {
            Place = place.ToString();
            _client = new DapClient(transport);
            transport.Closed += OnClosed;
        }

        /// <summary>Is told when the connection ends without the window asking for it.</summary>
        /// <param name="remote">The connection.</param>
        internal delegate void Lost(RemoteDebugger remote);

        /// <summary>A piece of work for the connection's thread.</summary>
        internal delegate void Work();

        /// <summary>Raised on a thread of the connection.</summary>
        internal event Lost? ConnectionLost;

        /// <summary>Gets the place in words.</summary>
        internal string Place { get; }

        /// <summary>Gets what the debugger says it can do.</summary>
        internal Capabilities Capabilities { get; private set; } = new Capabilities();

        /// <summary>Gets what it said about stops.</summary>
        internal StopNotes Stops { get; } = new StopNotes();

        /// <summary>Gets its messages.</summary>
        internal DapClient Client => _client;

        /// <summary>Gets the name it gave the program it debugs, or an empty text.</summary>
        internal string Process { get; private set; } = string.Empty;

        /// <summary>Gets or sets whether the panels are being read now.</summary>
        internal bool Reading { get; set; }

        /// <summary>Gets or sets whether something has happened since the panels were read.</summary>
        internal bool ReadWanted { get; set; } = true;

        /// <summary>Gets or sets when the panels were read, in the milliseconds of <see cref="Environment.TickCount64"/>.</summary>
        internal long LastRead { get; set; }

        /// <summary>Connects, says hello, and starts a program or joins the one that runs. Blocks.</summary>
        /// <param name="place">Where.</param>
        /// <param name="problem">Receives why it did not work.</param>
        /// <returns>The connection, or null.</returns>
        internal static RemoteDebugger? Open(DebuggerPlace place, out string problem)
        {
            problem = string.Empty;
            IDapTransport transport = place.Route switch
            {
                DebuggerRoute.Pipe => new NamedPipeTransport(place.Name),
                DebuggerRoute.Socket => new UnixSocketTransport(place.Name),
                _ => new TcpTransport(place.Host, place.Port),
            };
            RemoteDebugger remote = new RemoteDebugger(place, transport);
            try
            {
                remote.Stops.Hear(remote._client.EventDispatcher);
                remote._client.ProcessStarted += body => remote.Process = body.Name;
                remote._client.Open();
                problem = remote.Begin(place);
            }
            catch (Exception failed) when (failed is SocketException or System.IO.IOException or TimeoutException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                problem = "No debugger answers at " + place + ": " + (failed.InnerException ?? failed).Message;
            }
            if (problem.Length == 0) return remote;
            remote.Dispose();
            return null;
        }

        /// <summary>Sends a request and waits for the answer. A request that could not be sent is a refused one.</summary>
        /// <param name="command">The request.</param>
        /// <param name="arguments">Its arguments, or null.</param>
        /// <returns>The answer.</returns>
        internal DapResponse Send(string command, object? arguments)
        {
            try
            {
                return _client.SendRequest<object>(command, arguments);
            }
            catch (Exception failed) when (failed is System.IO.IOException or TimeoutException or InvalidOperationException or ObjectDisposedException)
            {
                return new DapResponse { Command = command, Success = false, Message = (failed.InnerException ?? failed).Message };
            }
        }

        /// <summary>Puts work at the end of the queue.</summary>
        /// <param name="work">The work.</param>
        internal void Post(Work work)
        {
            lock (_queueLock) _queue = _queue.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        /// <summary>Says goodbye, so that the machine there runs on, and closes the connection. Does not block.</summary>
        internal void Leave()
        {
            Interlocked.Exchange(ref _closed, 1);
            Post(() =>
            {
                try
                {
                    _client.SendRequest(DapCommands.Disconnect, new DisconnectRequest { TerminateDebuggee = false }, GoodbyeMs);
                }
                catch (Exception failed) when (failed is System.IO.IOException or TimeoutException or InvalidOperationException or ObjectDisposedException)
                {
                    RetroCore.Common.Logger.Dbg("Debugger window: goodbye to " + Place + " was not answered: " + failed.Message);
                }
                Dispose();
            });
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Interlocked.Exchange(ref _closed, 1);
            _client.Dispose();
        }

        private string Begin(DebuggerPlace place)
        {
            DapResponse hello = Send(DapCommands.Initialize, new InitializeRequest
            {
                ClientId = "retrocore",
                ClientName = "RetroCore",
                AdapterId = "retrocore",
                SupportsVariableType = true,
                SupportsMemoryReferences = true,
            });
            if (!hello.Success) return Refused("It did not take the greeting", hello);
            if (hello.Body != null) Capabilities = DapClient.DeserializeBody<Capabilities>(hello);
            DapResponse begun = place.Launch == null
                ? Send(DapCommands.Attach, new AttachRequest())
                : Send(DapCommands.Launch, place.Launch);
            if (!begun.Success) return Refused(place.Launch == null ? "It could not join the machine" : "It could not start the program", begun);
            if (!Capabilities.SupportsConfigurationDoneRequest) return string.Empty;
            DapResponse ready = Send(DapCommands.ConfigurationDone, new ConfigurationDoneRequest());
            return ready.Success ? string.Empty : Refused("It could not begin", ready);
        }

        private static string Refused(string what, DapResponse answer)
        {
            return what + (string.IsNullOrEmpty(answer.Message) ? "." : ": " + answer.Message);
        }

        private void OnClosed(string reason)
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0) ConnectionLost?.Invoke(this);
        }
    }
}
