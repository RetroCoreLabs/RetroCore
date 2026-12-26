//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — FxSsh is an SSH *server* (sockets + crypto) with no browser implementation;
// excluded from the net10.0-browser build.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using FxSsh;
using FxSsh.Services;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Network;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The SSH side of a machine's shared serial server (design
    /// <c>serial-port-shared-server-design.md</c>): the same list of shared ports as the telnet
    /// side, the same menu and menu key, behind an SSH login.
    /// </summary>
    /// <remarks>
    /// <para>Built on FxSsh 1.4.0 (MIT; Ronny's choice, 2026-11-18). That version offers only
    /// current algorithms: key exchange ECDH on the NIST curves and Diffie-Hellman groups 14, 16
    /// and 18 with SHA-2; host and user keys ECDSA and RSA with SHA-2; AES in CTR and GCM; HMAC with
    /// SHA-2. Nothing with SHA-1, no CBC, no plain <c>ssh-rsa</c> signatures.</para>
    /// <para>Login: the user name and password, or a key from the key file, set in
    /// <see cref="SharedSerialServerOptions"/>. Nothing else gets in, and the server does not start
    /// without a login set. The <c>none</c> login of FxSsh stays off.</para>
    /// <para>Host key: <see cref="SshHostKeyFile"/>, made once and kept in
    /// <see cref="SharedSerialServerOptions.SshHostKeyFile"/>.</para>
    /// <para>Who may connect by address: not limited. FxSsh 1.4.0 does not tell the server a
    /// client's address (its session keeps the socket to itself), so the local-network limit of
    /// the telnet side cannot be applied here, and the port list shows an SSH client by its login
    /// name. The login is what keeps strangers out; put the port behind a firewall when that is not
    /// enough.</para>
    /// <para>After the login, a client's shell channel runs <see cref="SharedPortClient"/>, the same
    /// session the telnet side runs, on its own thread.</para>
    /// </remarks>
    public sealed class SshPortSelectorServer
    {
        private readonly ICharacterDeviceRegistry _registry;
        private readonly SharedSerialServerOptions _options;
        private readonly SharedPortTable _table;
        private readonly object _lock = new object();
        private readonly List<SharedPortClient> _clients = new List<SharedPortClient>();

        private int _port;
        // One SSH listener per address of the listen setting (a card can have several IPv4 addresses).
        private readonly List<SshServer> _servers = new List<SshServer>();
        private SshLogin? _login;
        private string _fingerprint = string.Empty;

        /// <summary>Create an SSH server for a machine's shared ports.</summary>
        /// <param name="registry">The machine's character-device registry.</param>
        /// <param name="port">TCP port to listen on (0 picks a free one when the server starts).</param>
        /// <param name="options">The login, host key file, menu key and menu top line.</param>
        /// <param name="table">Who holds which shared port; give the telnet and the SSH server of one machine the same table.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="registry"/>, <paramref name="options"/> or <paramref name="table"/> is null.</exception>
        public SshPortSelectorServer(ICharacterDeviceRegistry registry, int port, SharedSerialServerOptions options, SharedPortTable table)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _table = table ?? throw new ArgumentNullException(nameof(table));
            _port = port;
        }

        /// <summary>Gets the SSH port (the one picked when 0 was asked for, once started).</summary>
        public int Port => _port;

        /// <summary>Gets the settings the server runs with.</summary>
        public SharedSerialServerOptions Options => _options;

        /// <summary>Gets the host key's fingerprint as OpenSSH prints it, once started; empty before.</summary>
        public string HostKeyFingerprint => _fingerprint;

        /// <summary>Number of shared ports a client is on now (of this server, and of any server sharing its table).</summary>
        public int ActiveBindingCount => _table.Count;

        /// <summary>
        /// The machine's shared ports now, each with free or busy and who holds it.
        /// </summary>
        /// <returns>The list.</returns>
        public List<SharedPortEntry> SnapshotPorts()
        {
            return SharedPortMenu.List(_registry, _table);
        }

        /// <summary>Start the SSH server.</summary>
        /// <param name="problem">Why it did not start, in plain words, when it did not.</param>
        /// <returns><c>true</c> when the server is listening.</returns>
        public bool Start(out string? problem)
        {
            if (!SshLogin.TryRead(_options, out SshLogin? login, out problem)) return false;
            if (!SshHostKeyFile.LoadOrCreate(_options.SshHostKeyFile, out string pem, out problem)) return false;

            if (!HostListenAddresses.TryResolve(_options.ListenAddress, out IPAddress[] addresses, out string listenError))
            {
                problem = "listen setting: " + listenError;
                return false;
            }
            int port = _port;
            if (port == 0)
            {
                // FxSsh 1.4.0 does not say which port its listener got, so a free one is picked here.
                port = PickFreePort();
            }
            try
            {
                for (int i = 0; i < addresses.Length; i++)
                {
                    SshServer server = new SshServer(new StartingInfo(addresses[i], port, "SSH-2.0-RetroCore"));
                    server.AddHostKey(SshHostKeyFile.Algorithm, pem);
                    server.ConnectionAccepted += OnConnectionAccepted;
                    server.Start();
                    _servers.Add(server);
                }
            }
            catch (SocketException ex)
            {
                StopServers();
                problem = "Could not listen on TCP port " + port + " (" + ex.Message + ").";
                return false;
            }
            _login = login;
            _port = port;
            _fingerprint = SshHostKeyFile.Fingerprint(pem);
            problem = null;
            return true;
        }

        /// <summary>Stop the SSH server, disconnect every client and free every port they were on.</summary>
        public void Stop()
        {
            StopServers();

            SharedPortClient[] snapshot;
            lock (_lock)
            {
                snapshot = _clients.ToArray();
                _clients.Clear();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Close();
            }
        }

        private void StopServers()
        {
            for (int i = 0; i < _servers.Count; i++)
            {
                try { _servers[i].Stop(); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException || ex is SocketException)
                {
                    // Already stopped.
                }
            }
            _servers.Clear();
        }

        private static int PickFreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Any, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private void Forget(SharedPortClient client)
        {
            lock (_lock) { _clients.Remove(client); }
        }

        // One SSH connection. FxSsh registers the login service first and the connection service
        // after a login it was told is good. Not a hot path, so the handlers are closures over the
        // connection's session.
        private void OnConnectionAccepted(object? sender, Session session)
        {
            session.ServiceRegistered += (s1, service) =>
            {
                if (service is UserAuthService auth)
                {
                    auth.EnableNoneAuth = false;   // the default in 1.4.0; set so a later default cannot open it
                    auth.UserAuth += OnUserAuth;
                }
                else if (service is ConnectionService conn)
                {
                    conn.PtyReceived += OnPty;
                    conn.CommandOpened += (s2, e) => OnCommandOpened(session, e);
                }
            };
        }

        private void OnUserAuth(object? sender, UserAuthArgs args)
        {
            SshLogin? login = _login;
            if (login == null)
            {
                args.Result = false;
                return;
            }
            if (string.Equals(args.AuthMethod, "password", StringComparison.Ordinal))
            {
                args.Result = login.CheckPassword(args.Username, args.Password);
            }
            else if (string.Equals(args.AuthMethod, "publickey", StringComparison.Ordinal))
            {
                args.Result = login.CheckKey(args.Username, args.Key);
            }
            else
            {
                args.Result = false;
            }
        }

        // The client asks for a terminal; nothing to set up, the menu and the port take what comes.
        private static void OnPty(object? sender, PtyArgs e)
        {
        }

        private void OnCommandOpened(Session session, CommandRequestedArgs e)
        {
            // An interactive shell only: there is nothing to run for 'ssh host command' or a subsystem.
            if (!string.Equals(e.ShellType, "shell", StringComparison.Ordinal))
            {
                e.Agreed = false;
                return;
            }
            e.Agreed = true;
            string user = e.AttachedUserAuthArgs.Username ?? string.Empty;
            SshClientLink link = new SshClientLink(session, e.Channel, user);
            SharedPortClient client = new SharedPortClient(_registry, _table, _options, link, "shared-ssh:" + _port, Forget);
            lock (_lock) { _clients.Add(client); }
            Thread t = new Thread(client.Run) { IsBackground = true, Name = "SharedSerialServer.Ssh.Client" };
            t.Start();
        }
    }
}
#endif
