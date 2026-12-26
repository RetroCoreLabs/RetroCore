//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// The far end of a dial-up call to the emulated ISP: what answers the modem, speaks the
    /// login and the line protocol (SLIP first, then PPP) and carries the guest's packets on.
    /// </summary>
    /// <remarks>
    /// Every member is called on the machine thread, from the modem's own calls into
    /// <see cref="IModemCall"/>. An implementation that needs time of its own (a protocol
    /// timer) keeps its own count of calls; it never calls into the modem.
    /// </remarks>
    public interface IDialUpSession
    {
        /// <summary>
        /// Gets a value indicating whether the ISP ended the call (logged the caller off, or
        /// gave up on it).
        /// </summary>
        bool Ended { get; }

        /// <summary>
        /// Takes one byte the caller's modem sent.
        /// </summary>
        /// <param name="value">The byte.</param>
        /// <returns><c>true</c> when it was taken; <c>false</c> when the ISP's input is full.</returns>
        bool TryTakeFromCaller(byte value);

        /// <summary>
        /// Gives the next byte the ISP sends to the caller, if any.
        /// </summary>
        /// <param name="value">The byte.</param>
        /// <returns><c>true</c> when a byte was given.</returns>
        bool TryGiveToCaller(out byte value);

        /// <summary>
        /// The caller hung up: the ISP ends the session.
        /// </summary>
        void CallerHungUp();
    }

    /// <summary>
    /// The emulated ISP: answers each call the <see cref="IspPhoneLine"/> places with a new
    /// session.
    /// </summary>
    public interface IDialUpService
    {
        /// <summary>
        /// Answers a call.
        /// </summary>
        /// <param name="number">What the modem dialled; any number reaches the ISP.</param>
        /// <returns>The session for this call.</returns>
        IDialUpSession Answer(string number);

        /// <summary>
        /// Moves the ISP's network along by one step; the machine calls it once a frame (60 times
        /// a second) on its own thread, as it polls a network card's backend.
        /// </summary>
        void Poll();
    }

    /// <summary>
    /// Makes the emulated ISP for a modem whose telephone line is <c>isp</c>.
    /// </summary>
    /// <param name="loginPrompt">True when each caller first gets a text login.</param>
    /// <returns>The ISP.</returns>
    public delegate IDialUpService DialUpServiceFactory(bool loginPrompt);

    /// <summary>
    /// Where the host registers the emulated ISP (the RetroCore.Network.DialUp package), so the
    /// machine packages need no reference to it, the same way the NAT registers as an Ethernet
    /// backend.
    /// </summary>
    public static class DialUpServices
    {
        // ── Fields ──

        private static DialUpServiceFactory? _factory;

        // ── Public methods ──

        /// <summary>
        /// Registers the ISP; a second call replaces the first.
        /// </summary>
        /// <param name="factory">Makes the ISP.</param>
        public static void Register(DialUpServiceFactory factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        /// <summary>
        /// Makes the ISP, when one is registered.
        /// </summary>
        /// <param name="loginPrompt">True when each caller first gets a text login.</param>
        /// <param name="service">The ISP, or null.</param>
        /// <returns>True when an ISP is registered.</returns>
        public static bool TryCreate(bool loginPrompt, out IDialUpService? service)
        {
            DialUpServiceFactory? factory = _factory;
            service = factory?.Invoke(loginPrompt);
            return service != null;
        }
    }

    /// <summary>
    /// A telephone line on which every number reaches the emulated ISP inside RetroCore
    /// (Nuget/TODO.md item 18, Ronny's decision of 2026-11-22: any dialled number connects).
    /// </summary>
    /// <remarks>
    /// <para>A call rings once and the ISP answers at the first look after it: the modem's
    /// first look at the call sees it ringing, as on a real exchange, and the next look sees the
    /// ISP's carrier. The line takes no incoming calls: the ISP never calls the guest.</para>
    /// <para>Threads: the line and its calls are used from the machine thread only; nothing runs
    /// on a thread of its own here.</para>
    /// </remarks>
    public sealed class IspPhoneLine : IModemPhoneLine, IDisposable
    {
        // ── Fields ──

        private readonly IDialUpService _service;

        // ── Constructors ──

        /// <summary>
        /// Initializes a line to the ISP.
        /// </summary>
        /// <param name="service">The ISP that answers the calls.</param>
        public IspPhoneLine(IDialUpService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
        }

        // ── Properties ──

        /// <inheritdoc />
        public IModemCall? RingingCall => null;

        // ── Public methods ──

        /// <inheritdoc />
        public IModemCall Dial(string number)
        {
            return new IspCall(_service, number ?? string.Empty);
        }

        /// <inheritdoc />
        public void SetOffHook(bool offHook)
        {
            // The ISP never rings the guest, so being off the hook changes nothing here.
        }

        /// <summary>
        /// Takes the line out: the ISP ends the call in progress, if it can be disposed.
        /// </summary>
        public void Dispose()
        {
            (_service as IDisposable)?.Dispose();
        }

        // ── Nested types ──

        /// <summary>
        /// One call to the ISP.
        /// </summary>
        private sealed class IspCall : IModemCall
        {
            private readonly IDialUpService _service;
            private readonly string _number;
            private IDialUpSession? _session;
            private bool _ringSeen;
            private bool _ended;

            public IspCall(IDialUpService service, string number)
            {
                _service = service;
                _number = number;
            }

            public ModemCallState State
            {
                get
                {
                    if (_ended)
                    {
                        return ModemCallState.Ended;
                    }
                    if (_session == null)
                    {
                        if (!_ringSeen)
                        {
                            _ringSeen = true;
                            return ModemCallState.Ringing;
                        }
                        _session = _service.Answer(_number);
                    }
                    if (_session.Ended)
                    {
                        _ended = true;
                        return ModemCallState.Ended;
                    }
                    return ModemCallState.Connected;
                }
            }

            public void Answer()
            {
                // Only an incoming call is answered, and the ISP never calls in.
            }

            public bool TrySend(byte value)
            {
                return State == ModemCallState.Connected && _session!.TryTakeFromCaller(value);
            }

            public bool TryReceive(out byte value)
            {
                if (State != ModemCallState.Connected)
                {
                    value = 0;
                    return false;
                }
                return _session!.TryGiveToCaller(out value);
            }

            public void HangUp()
            {
                if (_ended)
                {
                    return;
                }
                _ended = true;
                _session?.CallerHungUp();
            }
        }
    }
}
