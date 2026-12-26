//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base.Console;
using RetroIO.Network.DialUp;
using RetroIO.Network.Nat;

namespace RetroCore.Network.DialUp
{
    /// <summary>
    /// The emulated ISP with SLIP (Nuget/TODO.md item 18, SLIP first): each call gets an optional
    /// text login, then its IP packets travel over SLIP to a built-in NAT of its own.
    /// </summary>
    /// <remarks>
    /// <para>The session itself is RetroIO's <see cref="SlipDialUpSession"/> on a
    /// <see cref="NatDialUpSide"/>; this class joins it to the machine's modem line
    /// (<see cref="IDialUpService"/>). Any name and password are taken.</para>
    /// <para>The NAT counts emulated time in polls (<see cref="NatRouter.PollsPerSecond"/>
    /// a second), so the machine calls <see cref="Poll"/> at that rate, from its own thread, as it
    /// polls a network card's backend. Nothing here polls on its own.</para>
    /// <para>SLIP has no login of its own; the "protocol login" Ronny asked for is PPP's
    /// (PAP/CHAP), which comes with PPP in RetroIO.Network.DialUp.</para>
    /// </remarks>
    public sealed class SlipDialUpService : IDialUpService, IDisposable
    {
        // ── Fields ──

        private readonly bool _loginPrompt;
        private readonly bool _hostLoopback;
        private SlipDialUpSession? _session;

        // ── Constructors ──

        /// <summary>
        /// Initializes the ISP.
        /// </summary>
        /// <param name="loginPrompt">
        /// True to greet each caller with a text login before SLIP starts.
        /// </param>
        /// <param name="hostLoopback">
        /// True when the NAT gateway reaches this computer's 127.0.0.1.
        /// </param>
        public SlipDialUpService(bool loginPrompt, bool hostLoopback = true)
        {
            _loginPrompt = loginPrompt;
            _hostLoopback = hostLoopback;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the call in progress, or null.
        /// </summary>
        public SlipDialUpSession? Session => _session;

        // ── Public methods ──

        /// <summary>
        /// Registers this ISP for modems whose telephone line is <c>isp</c> or <c>isp-slip</c>;
        /// the hosts call it at start-up, as they register the NAT.
        /// </summary>
        public static void RegisterFactory()
        {
            DialUpServices.Register(loginPrompt => new SlipDialUpService(loginPrompt));
        }

        /// <inheritdoc />
        public IDialUpSession Answer(string number)
        {
            _session?.CallerHungUp();
            SlipDialUpSession session = new SlipDialUpSession(
                new DialUpSettings { LoginPrompt = _loginPrompt, Greeting = "RetroCore ISP" },
                new NatDialUpSide(_hostLoopback));
            _session = session;
            session.Answer();
            return new Line(session);
        }

        /// <summary>
        /// Moves the call's network along by one poll; called by the machine
        /// <see cref="NatRouter.PollsPerSecond"/> times a second.
        /// </summary>
        public void Poll()
        {
            _session?.Poll();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _session?.CallerHungUp();
            _session = null;
        }

        // ── Nested types ──

        // The machine's modem line onto RetroIO's session.
        private sealed class Line : IDialUpSession
        {
            private readonly SlipDialUpSession _session;

            public Line(SlipDialUpSession session)
            {
                _session = session;
            }

            public bool Ended => _session.Ended;

            public bool TryTakeFromCaller(byte value)
            {
                return _session.TryTakeFromCaller(value);
            }

            public bool TryGiveToCaller(out byte value)
            {
                return _session.TryGiveToCaller(out value);
            }

            public void CallerHungUp()
            {
                _session.CallerHungUp();
            }
        }
    }
}
