//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// Tells a host that a power-off from the guest is waiting to be carried out.
    /// </summary>
    /// <remarks>Raised on the machine's thread; the host carries the power-off out on its own.</remarks>
    public delegate void GuestPowerOffDue();

    /// <summary>
    /// Listens to the attached machine's "the guest switched the machine off" signal
    /// (<see cref="IGuestPowerOff"/>) for both hosts, and keeps the request until the host takes
    /// it on its own thread (<see cref="TakePending"/>) and powers the machine off the way
    /// <c>machine.poweroff</c> does: switched off, still selected, nothing restarts by itself.
    /// </summary>
    /// <remarks>
    /// The signal comes from inside the machine's run, where the machine must not be built again;
    /// so this only records it. retrocore-cli asks after each run slice; the desktop app is told
    /// through <see cref="OnPowerOffDue"/> and posts the work to its UI thread. Made by
    /// <c>CliIntegrationBootstrap</c> and put in the host's services (Nuget/TODO.md item 21,
    /// 2026-11-22).
    /// </remarks>
    public sealed class GuestPowerOffWatcher
    {
        private readonly GuestPoweredOffHandler _handler;
        private IGuestPowerOff? _hooked;
        private int _pending;
        private string _reason = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="GuestPowerOffWatcher"/> class.
        /// </summary>
        /// <param name="session">The session whose attached machine is watched.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="session"/> is null.</exception>
        public GuestPowerOffWatcher(IMachineSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            _handler = OnGuestPoweredOff;
            session.OnAttached += OnAttached;
            session.OnDetached += OnDetached;
            if (session.Current != null) Hook(session.Current);
        }

        /// <summary>
        /// Raised, on the machine's thread, when a guest power-off waits for the host.
        /// </summary>
        public event GuestPowerOffDue? OnPowerOffDue;

        /// <summary>
        /// Gets what switched the machine off, as the machine said it, for the last request.
        /// </summary>
        public string LastReason => _reason;

        /// <summary>
        /// Takes the waiting power-off request, if there is one. Call on the host's own thread.
        /// </summary>
        /// <returns>True once per request: the host now powers the machine off.</returns>
        public bool TakePending()
        {
            return Interlocked.Exchange(ref _pending, 0) == 1;
        }

        /// <summary>
        /// Carries out a waiting guest power-off with the shared <c>machine.poweroff</c> command,
        /// which every host has: the machine is built again switched off and stays selected.
        /// Call on the host's own thread, outside the machine's run (retrocore-cli does after each
        /// frame).
        /// </summary>
        /// <param name="dispatcher">The host's command dispatcher.</param>
        /// <param name="context">The host's command context.</param>
        /// <returns>True when a power-off was waiting and the command ran.</returns>
        public bool PowerOffIfDue(ICommandDispatcher dispatcher, ICommandContext context)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (!TakePending()) return false;
            context.Output.WriteLine("The machine was switched off by its software (" + _reason + "). 'machine.poweron' starts it.");
            dispatcher.InvokeText("machine.poweroff", context);
            return true;
        }

        private void OnAttached(object machine, MachineCatalogueEntry? entry)
        {
            Hook(machine);
        }

        private void OnDetached(object machine, MachineCatalogueEntry? entry)
        {
            if (ReferenceEquals(machine, _hooked)) Unhook();
        }

        private void Hook(object machine)
        {
            Unhook();
            if (machine is IGuestPowerOff power)
            {
                _hooked = power;
                power.OnGuestPoweredOff += _handler;
            }
        }

        private void Unhook()
        {
            IGuestPowerOff? old = _hooked;
            if (old == null) return;
            old.OnGuestPoweredOff -= _handler;
            _hooked = null;
        }

        // On the machine's thread: note the request and tell the host.
        private void OnGuestPoweredOff(object machine, string reason)
        {
            _reason = reason ?? string.Empty;
            Interlocked.Exchange(ref _pending, 1);
            OnPowerOffDue?.Invoke();
        }
    }
}
