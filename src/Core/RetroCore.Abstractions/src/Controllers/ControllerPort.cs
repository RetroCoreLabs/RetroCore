//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Tells a machine that what one of its controller ports sees has changed.
    /// </summary>
    /// <param name="port">
    /// The port; its <see cref="ControllerPort.State"/> is the new state.
    /// </param>
    public delegate void ControllerPortChangedHandler(ControllerPort port);

    /// <summary>
    /// One controller port of a running machine: what it is, how the host's pads or keys are
    /// mapped onto it, and what it sees now.
    /// </summary>
    /// <remarks>
    /// <para><b>Who does what.</b> The machine builds the port from its
    /// <see cref="ControllerPortInfo"/> and a <see cref="ControllerPortChangedHandler"/>, and from
    /// then on only reads <see cref="State"/> when told it changed. The host's
    /// <see cref="ControllerRouter"/> maps the pads and keys each frame and calls
    /// <see cref="Set"/>; the settings code (<see cref="ControllerPortSettings.ApplyTo"/>) sets the
    /// mapping.</para>
    /// <para><b>Threads.</b> <see cref="Set"/>, <see cref="Release"/> and the handler run on the
    /// machine's thread. <see cref="Settings"/> is replaced, never changed in place, so a window on
    /// another thread that reads it sees either the old mapping or the new one.</para>
    /// </remarks>
    public sealed class ControllerPort
    {
        // ── Fields ──

        private readonly ControllerPortChangedHandler? _changed;
        private ControllerPortSettings _settings;
        private ControllerPortState _state = ControllerPortState.Idle;

        // False until the first Set: the machine has not been told anything yet, so the first
        // state a source gives (a centred pad, which equals Idle) still reaches it once.
        private bool _delivered;

        // ── Constructors ──

        /// <summary>
        /// Builds a controller port with the default mapping.
        /// </summary>
        /// <param name="info">
        /// What the port is.
        /// </param>
        /// <param name="index">
        /// The port's place in the machine's list, counted from 0; the default mapping gives port
        /// 0 pad 1, port 1 pad 2, and so on.
        /// </param>
        /// <param name="changed">
        /// Called on the machine's thread when what the port sees changes; null for none.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="info"/> is null.
        /// </exception>
        public ControllerPort(ControllerPortInfo info, int index, ControllerPortChangedHandler? changed)
        {
            Info = info ?? throw new ArgumentNullException(nameof(info));
            Index = index;
            _changed = changed;
            _settings = ControllerPortSettings.DefaultFor(info, index);
        }

        // ── Properties ──

        /// <summary>
        /// Gets what the port is.
        /// </summary>
        public ControllerPortInfo Info { get; }

        /// <summary>
        /// Gets the port's id (<see cref="ControllerPortInfo.Id"/>).
        /// </summary>
        public string Id => Info.Id;

        /// <summary>
        /// Gets the port's place in the machine's list, counted from 0.
        /// </summary>
        public int Index { get; }

        /// <summary>
        /// Gets the mapping in use: the default until settings are applied.
        /// </summary>
        public ControllerPortSettings Settings => _settings;

        /// <summary>
        /// Gets a value indicating whether settings were applied to this port (saved settings or a
        /// <c>machine.controller.setup</c> line), as opposed to it running on its default.
        /// </summary>
        public bool IsSetUp { get; private set; }

        /// <summary>
        /// Gets what the port sees now.
        /// </summary>
        public ControllerPortState State => _state;

        // ── Public methods ──

        /// <summary>
        /// Sets what the port sees, and tells the machine when it changed (and the first time, so a
        /// centred pad still reaches the machine once).
        /// </summary>
        /// <param name="state">
        /// The new state.
        /// </param>
        public void Set(in ControllerPortState state)
        {
            if (_delivered && state == _state)
            {
                return;
            }
            _state = state;
            _delivered = true;
            _changed?.Invoke(this);
        }

        /// <summary>
        /// Lets go of the controller: the port reads centred with no button down. A port nothing
        /// was ever given to stays untouched, so a machine with no controller attached sees nothing
        /// at all, as before any pad was plugged in.
        /// </summary>
        public void Release()
        {
            if (_state == ControllerPortState.Idle)
            {
                return;
            }
            _state = ControllerPortState.Idle;
            _changed?.Invoke(this);
        }

        // ── Internal methods ──

        // Puts a new mapping in use. The settings are a private copy, never changed after this.
        internal void UseSettings(ControllerPortSettings settings, bool setUp)
        {
            _settings = settings;
            IsSetUp = setUp;
        }
    }
}
