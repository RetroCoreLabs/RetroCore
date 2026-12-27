//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// Abstract base for anything that sits on the IEC bus — the host controller
    /// and every peripheral (HLE drive, printer, or a future LLE drive). A device
    /// contributes a pulled-low line set (<see cref="OutputLines"/>) and reacts to
    /// bus edges in <see cref="OnBusChanged"/>.
    /// </summary>
    /// <remarks>
    /// Templated on <c>SCSIDevice</c>. Peripherals are addressed 4-31 (drives 8-11,
    /// printers 4-7); the controller uses <see cref="ControllerDeviceNumber"/>.
    /// </remarks>
    public abstract class IECDevice
    {
        /// <summary>The device number used by the host controller (not a real peripheral address).</summary>
        public const int ControllerDeviceNumber = -1;

        private IECBus? _bus;

        /// <summary>The bus this device is attached to, or null before attachment.</summary>
        protected IECBus? Bus => _bus;

        /// <summary>Construct a device with its IEC bus address (4-31, or the controller sentinel).</summary>
        /// <param name="deviceNumber">The device address.</param>
        protected IECDevice(int deviceNumber)
        {
            DeviceNumber = deviceNumber;
        }

        /// <summary>The device's IEC bus address (4-31), or <see cref="ControllerDeviceNumber"/>.</summary>
        public int DeviceNumber { get; }

        /// <summary>The set of lines this device is currently pulling low.</summary>
        public IECLine OutputLines { get; private set; }

        /// <summary>Read whether a line (or any line in the mask) is asserted on the bus.</summary>
        /// <param name="line">Line(s) to test.</param>
        /// <returns>Whether the line is pulled low on the wired-OR bus.</returns>
        public bool Reads(IECLine line) => _bus != null && (_bus.BusState & line) != 0;

        /// <summary>Reset the device — release all lines. Override to clear protocol state too.</summary>
        public virtual void Reset()
        {
            SetOutput(IECLine.None);
        }

        /// <summary>
        /// True when this device needs to be advanced by the machine clock (an LLE
        /// drive with its own CPU). HLE peripherals return false so the scheduler
        /// can skip them.
        /// </summary>
        public virtual bool NeedsClock => false;

        /// <summary>
        /// Advance the device by one machine clock tick. HLE peripherals are a
        /// no-op; a true LLE drive (its own 6502 + ROM + VIAs) overrides this to
        /// step its CPU so it behaves exactly like real hardware, driving the bus
        /// lines from its own ROM code. The bus and the lines look identical to the
        /// controller either way, so an LLE drive drops in beside the HLE ones with
        /// no machine changes.
        /// </summary>
        public virtual void Tick()
        {
        }

        /// <summary>
        /// How many of the next calls of <see cref="Tick"/> would only count, as
        /// <see cref="IWakeableDevice.ClocksUntilWork"/> says it. Every change of a bus line asks
        /// again. A device that needs its clock and says nothing here gets every one of them.
        /// </summary>
        /// <returns>The clocks <see cref="SkipClocks"/> can take the place of.</returns>
        public virtual long ClocksUntilWork() => NeedsClock ? 0 : IWakeableDevice.NoWorkUntilWoken;

        /// <summary>Does what so many clocks do, no more than <see cref="ClocksUntilWork"/> says.</summary>
        /// <param name="clocks">The number of clocks.</param>
        public virtual void SkipClocks(long clocks)
        {
        }

        /// <summary>Attach the device to a bus (called by <see cref="IECBus.AddDevice"/>).</summary>
        /// <param name="bus">The bus.</param>
        internal void AttachBus(IECBus bus) => _bus = bus;

        /// <summary>Forward a settled bus edge to the device implementation.</summary>
        /// <param name="busState">The new bus state.</param>
        internal void NotifyBusChanged(IECLine busState) => OnBusChanged(busState);

        /// <summary>Replace the full set of pulled-low lines, triggering a bus update on change.</summary>
        /// <param name="lines">The new output line set.</param>
        protected void SetOutput(IECLine lines)
        {
            if (lines != OutputLines)
            {
                OutputLines = lines;
                _bus?.RequestUpdate();
            }
        }

        /// <summary>Pull the given line(s) low.</summary>
        /// <param name="line">Line(s) to assert.</param>
        protected void Assert(IECLine line) => SetOutput(OutputLines | line);

        /// <summary>Release the given line(s) (let them float high).</summary>
        /// <param name="line">Line(s) to release.</param>
        protected void Release(IECLine line) => SetOutput(OutputLines & ~line);

        /// <summary>
        /// React to a settled bus edge. Peripherals run their CLK/DATA handshake
        /// FSM here; the controller typically does nothing (it is driven by the
        /// host instead).
        /// </summary>
        /// <param name="busState">The new wired-OR bus state.</param>
        protected abstract void OnBusChanged(IECLine busState);
    }
}
