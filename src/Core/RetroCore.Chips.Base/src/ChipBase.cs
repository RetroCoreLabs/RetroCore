//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Minimal abstract base for emulated chips. Provides sensible defaults for
    /// <see cref="IChip.Name"/>, <see cref="IChip.ChipType"/>, and
    /// <see cref="IChip.IsEnabled"/>, plus a virtual <see cref="Tick"/> that derived
    /// chips may override when they are advanced by the scheduler.
    ///
    /// Implements <see cref="ISchedulableDevice"/> so any chip can be registered
    /// directly with the machine's <c>DeviceScheduler</c> without per-machine adapter
    /// classes; the default <c>Clock(in SchedulerTick)</c> simply forwards to
    /// <c>Tick()</c>, preserving the existing parameterless override surface used by
    /// concrete chips. Chips that need access to the tick payload (emulated time,
    /// CPU-tick counter) may override <c>Clock</c> directly.
    ///
    /// This class intentionally stays small — shared chip helpers are added only when
    /// at least two concrete chip families actually need them (see PACKAGE-STANDARD.md
    /// §4 and the YAGNI note in the project plan).
    /// </summary>
    public abstract class ChipBase : IChip, ISchedulableDevice, IMovableDevice
    {
        private bool _isEnabled = true;

        /// <summary>
        /// Human-readable instance identifier (e.g., "VICII#1"). Derived chips set this
        /// in their constructor; consumers get a stable label for diagnostics and UI.
        /// </summary>
        public string Name { get; protected set; } = string.Empty;

        /// <summary>
        /// Chip class/family identifier. Defaults to the concrete type name
        /// (e.g., "MOS6526CIA") so simple chips don't need to override it; override
        /// for friendlier labels (e.g., "CIA 6526").
        /// </summary>
        public virtual string ChipType => GetType().Name;

        /// <summary>
        /// Whether the chip currently participates in the emulation. Setting this
        /// to false should make the chip quiescent without discarding state.
        /// </summary>
        public bool IsEnabled
        {
            get => _isEnabled;
            set => _isEnabled = value;
        }

        /// <inheritdoc/>
        public event AddressesChangedHandler? AddressesChanged;

        /// <summary>
        /// Reset the chip to its power-on state. Derived chips must implement this.
        /// </summary>
        public abstract void Reset();

        /// <summary>
        /// Reads one byte of the chip's memory window for a debug tool, without changing anything inside the chip.
        /// </summary>
        /// <remarks>
        /// Every debug window, command and memory view reads a chip this way. A chip on the memory bus
        /// (<see cref="IMemoryDevice"/>) writes its own: it gives the byte a real read would give and leaves out everything
        /// else that read does, such as clearing a flag or taking a byte out of a queue. This one refuses, so that a chip
        /// without its own is never read for real because somebody looked.
        /// </remarks>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <exception cref="System.NotSupportedException">
        /// The chip has no debug read for its memory window.
        /// </exception>
        public virtual byte PeekByte(uint address)
            => throw new System.NotSupportedException(ChipType + " has no debug read for its memory window.");

        /// <summary>
        /// Reads one port for a debug tool, without changing anything inside the chip.
        /// </summary>
        /// <remarks>
        /// The same as <see cref="PeekByte"/>, for a chip on the port bus (<see cref="IIODevice"/>).
        /// </remarks>
        /// <param name="port">
        /// The port on the bus.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <exception cref="System.NotSupportedException">
        /// The chip has no debug read for its ports.
        /// </exception>
        public virtual byte PeekPort(uint port)
            => throw new System.NotSupportedException(ChipType + " has no debug read for its ports.");

        /// <summary>
        /// Advance the chip by one scheduler tick. Default implementation is a no-op;
        /// derived chips override when they participate in frequency-based scheduling.
        /// </summary>
        public virtual void Tick()
        {
        }

        /// <summary>
        /// <see cref="ISchedulableDevice"/> entry point. Default implementation
        /// forwards to <see cref="Tick"/>, ignoring the tick payload — sufficient
        /// for every chip whose advance is purely "one step per scheduled tick".
        /// Override directly when the tick's emulated nanoseconds or CPU-tick
        /// counter is needed.
        /// </summary>
        public virtual void Clock(in SchedulerTick tick) => Tick();

        /// <summary>
        /// Tells the bus that the chip answers at other addresses. A method that moves the chip calls it last.
        /// </summary>
        protected void OnAddressesChanged() => AddressesChanged?.Invoke();
    }
}
