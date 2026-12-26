//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// Generic <see cref="IMachineConsole"/> decorator that adds an
    /// <see cref="IConsoleHistory"/> ring buffer on top of any inner port.
    /// Lets late-attaching renderers / transports replay the recent TX
    /// stream so the user sees the full boot log even when they wire up
    /// the console mid-session.
    /// </summary>
    /// <remarks>
    /// <para><b>Where this belongs.</b> History retention is a
    /// <i>host concern</i>, not a chip concern. Chip-port adapters
    /// (Z8530ChannelConsole, MC6850Channel, future 8250 / 16550 adapters)
    /// stay pure — they just bridge silicon events to <see cref="IMachineConsole"/>.
    /// Machines compose <see cref="HistoryBufferedConsole"/> on top of
    /// those adapters when they want late-attach replay; the wrapping is
    /// optional per port.</para>
    ///
    /// <para><b>Hot path.</b> Per emitted byte: one byte store, one int
    /// increment, one masked-AND for ring wrap, one bounded count++. Zero
    /// allocations. Power-of-two capacity sizing is enforced so the wrap
    /// is branch-free. At 115 200 baud (~14 KB/sec, fastest a real serial
    /// line emits) the overhead is well under 0.01 % of a 60 Hz frame.</para>
    ///
    /// <para><b>Threading.</b> Single-producer single-consumer per
    /// direction — the inner port's existing thread model applies. The
    /// ring writes happen on the chip's emit thread (typically the CPU
    /// thread); reads via <see cref="ReplayHistory"/> happen on the
    /// renderer's attach thread. Calling <see cref="ReplayHistory"/>
    /// concurrently with active TX produces well-defined behaviour (the
    /// replay sees whatever was retained at call time; subsequent bytes
    /// are observed via the normal <see cref="OnByteOutput"/> event).</para>
    /// </remarks>
    public sealed class HistoryBufferedConsole : IMachineConsole, IConsoleHistory, IConsoleInputActivity, IConsoleOutputActivity, IConsoleDisplayName, IConsolePlace, IConsoleLineFormat
    {
        /// <summary>
        /// Default ring size — 256 KB. Override per-port in the ctor when a guest
        /// emits more (or less) early-boot text.
        /// </summary>
        /// <remarks>
        /// <para>Was 16 KB, which covered the OpenBIOS / OBP banner + early POST
        /// output of every Sun / Mac / NeXT PROM tested. Raised to 256 KB when the
        /// terminal gained a 500-line scrollback: a late <c>console.show</c> replays
        /// this ring into a brand-new <c>Vt100Renderer</c>, so the ring is the hard
        /// ceiling on how much scrollback can exist after a mid-session attach.
        /// 500 lines x 80 columns is only ~40 KB of plain text, but this ring holds
        /// the RAW byte stream — every SGR sequence, cursor move and full-screen
        /// repaint counts against it, so the multiplier over plain text is large and
        /// very guest-dependent. 256 KB keeps 500 lines reachable for a
        /// repaint-heavy guest while costing a quarter-megabyte per wrapped port.</para>
        /// </remarks>
        public const int DefaultHistoryCapacity = 256 * 1024;

        // Not readonly: Retarget points a kept wrapper at the port a machine built in place of the
        // old one (the S/370 builds new console objects each time its device list is rebuilt).
        private IMachineConsole _inner;
        private readonly byte[] _ring;
        private readonly int _mask;
        private readonly int _capacity;
        private int _head;
        private int _count;
        private readonly ConsoleByteOutput _innerByteHandler;
        private readonly ConsoleBytesOutput _innerBytesHandler;

        // RX-activity forwarding. A decorator must be TRANSPARENT: the framework
        // feature-detects `port is IConsoleInputActivity` to light the serial RX
        // LED (MachineBase.WireConsoleActivity), so a wrapper that swallowed this
        // surface would silently kill the LED on every wrapped port.
        private IConsoleInputActivity? _innerInputActivity;
        private readonly ConsoleByteInput _innerInputHandler;

        // Cumulative diagnostic counters — observable via TotalBytesEmitted /
        // TotalBytesAccepted / TotalBytesRejected. Useful when the attached
        // guest doesn't echo (cold ROM stuck in init, WIP machines like
        // Sun-4m at this stage) — the user can confirm input is reaching
        // the chip's RX FIFO via the console.stats command.
        private long _totalBytesEmitted;
        private long _totalBytesAccepted;
        private long _totalBytesRejected;

        /// <summary>
        /// Wrap <paramref name="inner"/> with a TX history ring.
        /// </summary>
        /// <param name="inner">The chip-port adapter to wrap. Must not be null.</param>
        /// <param name="capacity">Ring size in bytes. Must be a power of two; pass 0 to disable history (the decorator then acts as a transparent pass-through). Defaults to <see cref="DefaultHistoryCapacity"/>.</param>
        public HistoryBufferedConsole(IMachineConsole inner, int capacity = DefaultHistoryCapacity)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            if (capacity < 0)
                throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be non-negative");
            if (capacity > 0 && (capacity & (capacity - 1)) != 0)
                throw new ArgumentException("capacity must be a power of two (or zero to disable)", nameof(capacity));

            _capacity = capacity;
            _mask = capacity > 0 ? capacity - 1 : 0;
            _ring = capacity > 0 ? new byte[capacity] : Array.Empty<byte>();

            _innerByteHandler = HandleInnerByte;
            _innerBytesHandler = HandleInnerBytes;
            _innerInputHandler = HandleInnerByteInput;
            Hook();
        }

        // ── IMachineConsole pass-through ───────────────────────────────────

        /// <inheritdoc/>
        public string Name => _inner.Name;

        /// <summary>
        /// Gets the wrapped port's <see cref="IConsoleDisplayName.DisplayName"/>, or empty when it
        /// has none.
        /// </summary>
        public string DisplayName => _inner is IConsoleDisplayName named ? named.DisplayName : string.Empty;

        /// <summary>
        /// Gets the wrapped port's <see cref="IConsolePlace.Place"/>, or empty when it has none.
        /// </summary>
        public string Place => _inner is IConsolePlace placed ? placed.Place : string.Empty;

        /// <inheritdoc/>
        public ConsoleKind Kind => _inner.Kind;

        /// <inheritdoc/>
        public int? BaudRate => _inner.BaudRate;

        /// <summary>
        /// The wrapped port's terminal format; 8N1 when the wrapped port has none. Setting it sets the
        /// wrapped port's, and does nothing when that port has no format.
        /// </summary>
        public ConsoleLineFormat LineFormat
        {
            get => ConsoleLineFormats.Of(_inner);
            set
            {
                if (_inner is IConsoleLineFormat f) f.LineFormat = value;
            }
        }

        /// <inheritdoc/>
        public Encoding Encoding => _inner.Encoding;

        /// <inheritdoc/>
        public bool CanAcceptInput => _inner.CanAcceptInput;

        /// <inheritdoc/>
        public int PendingInputCount => _inner.PendingInputCount;

        /// <inheritdoc/>
        public int PendingOutputCount => _inner.PendingOutputCount;

        /// <inheritdoc/>
        public bool TryWriteByte(byte b)
        {
            bool ok = _inner.TryWriteByte(b);
            if (ok) _totalBytesAccepted++;
            else _totalBytesRejected++;
            return ok;
        }

        /// <inheritdoc/>
        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            bool ok = _inner.TryWriteBytes(data);
            if (ok) _totalBytesAccepted += data.Length;
            else _totalBytesRejected += data.Length;
            return ok;
        }

        /// <summary>Cumulative count of bytes the chip has emitted on this port since attach. Diagnostic — drives <c>console.stats</c>.</summary>
        public long TotalBytesEmitted => _totalBytesEmitted;

        /// <summary>Cumulative count of bytes the host has successfully pushed into the chip's RX FIFO since attach. Diagnostic.</summary>
        public long TotalBytesAccepted => _totalBytesAccepted;

        /// <summary>Cumulative count of bytes the host tried to push but the chip's RX FIFO rejected (back-pressure). Diagnostic.</summary>
        public long TotalBytesRejected => _totalBytesRejected;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleBytesOutput? OnBytesOutput;

        /// <inheritdoc/>
        /// <remarks>Re-raised from the inner port. Never fires when the inner port
        /// does not implement <see cref="IConsoleInputActivity"/>.</remarks>
        public event ConsoleByteInput? OnByteInput;

        /// <inheritdoc/>
        /// <remarks>
        /// Raised from the decorator's own handlers, which receive everything the inner port delivers
        /// (it subscribes to both the single-byte and the burst event), so a byte trace on the wrapper
        /// sees the same bytes as one on the inner port.
        /// </remarks>
        public event ConsoleBytesOutput? OnBytesEmitted;

        /// <summary>The underlying port being decorated — exposed for diagnostic / debugger access. Most callers should treat the decorator as opaque.</summary>
        public IMachineConsole Inner => _inner;

        // ── IConsoleHistory ────────────────────────────────────────────────

        /// <inheritdoc/>
        public int HistoryCapacity => _capacity;

        /// <inheritdoc/>
        public int HistoryCount => _count;

        /// <inheritdoc/>
        public void ReplayHistory(ConsoleByteOutput handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (_count == 0) return;

            int start = _head - _count; // monotonic — may be negative before first wrap
            for (int i = 0; i < _count; i++)
            {
                int idx = (start + i) & _mask;
                handler(_ring[idx]);
            }
        }

        /// <inheritdoc/>
        public void ClearHistory()
        {
            _head = 0;
            _count = 0;
        }

        /// <summary>Detach from the inner port's events. Idempotent.</summary>
        public void Dispose()
        {
            Unhook();
        }

        /// <summary>
        /// Points this wrapper at a new port that took the place of the one it wraps: it lets go
        /// of the old port's events and listens to the new one's.
        /// </summary>
        /// <remarks>
        /// <para>A machine may build new console objects when its configuration changes (the S/370
        /// builds its whole device list again from <c>--args</c> or its saved settings), while
        /// <see cref="MachineBase"/> keeps the wrapper of a port with the same name so its history,
        /// activity lights, transports and the renderer on it carry on. Without this the kept
        /// wrapper went on listening to the old, discarded port: nothing the guest printed reached
        /// the screen and typed keys went to a port the machine no longer had (TK5 on the S/370,
        /// 2026-12-02).</para>
        /// <para>The history ring is kept: it is what was shown on this console so far.</para>
        /// </remarks>
        /// <param name="inner">The new port. Must not be null.</param>
        public void Retarget(IMachineConsole inner)
        {
            if (inner == null) throw new ArgumentNullException(nameof(inner));
            if (ReferenceEquals(inner, _inner)) return;
            Unhook();
            _inner = inner;
            Hook();
        }

        /// <summary>Subscribes to the inner port's output and, when it offers it, its RX activity.</summary>
        private void Hook()
        {
            _inner.OnByteOutput += _innerByteHandler;
            _inner.OnBytesOutput += _innerBytesHandler;

            // Forward the inner port's RX activity when it offers that surface.
            // Ports that don't implement IConsoleInputActivity simply leave our
            // OnByteInput permanently silent — same observable result as before.
            _innerInputActivity = _inner as IConsoleInputActivity;
            if (_innerInputActivity != null)
            {
                _innerInputActivity.OnByteInput += _innerInputHandler;
            }
        }

        /// <summary>Lets go of every event <see cref="Hook"/> subscribed to.</summary>
        private void Unhook()
        {
            _inner.OnByteOutput -= _innerByteHandler;
            _inner.OnBytesOutput -= _innerBytesHandler;
            if (_innerInputActivity != null)
            {
                _innerInputActivity.OnByteInput -= _innerInputHandler;
            }
        }

        // ── Hot path — one extra byte store per TX byte when history is on ──

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void HandleInnerByte(byte b)
        {
            if (_capacity > 0)
            {
                _ring[_head & _mask] = b;
                _head++;
                if (_count < _capacity) _count++;
            }
            _totalBytesEmitted++;
            ConsoleBytesOutput? emitted = OnBytesEmitted;
            if (emitted != null)
            {
                Span<byte> one = stackalloc byte[1];
                one[0] = b;
                emitted(one);
            }
            OnByteOutput?.Invoke(b);
        }

        /// <summary>Re-raise the inner port's RX-activity event so the decorator stays transparent.</summary>
        /// <param name="b">Byte the host delivered into the inner port.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void HandleInnerByteInput(byte b)
        {
            OnByteInput?.Invoke(b);
        }

        private void HandleInnerBytes(ReadOnlySpan<byte> data)
        {
            if (_capacity > 0)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    _ring[_head & _mask] = data[i];
                    _head++;
                    if (_count < _capacity) _count++;
                }
            }
            _totalBytesEmitted += data.Length;
            OnBytesEmitted?.Invoke(data);
            OnBytesOutput?.Invoke(data);
        }
    }
}
