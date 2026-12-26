//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// The host controller's presence on the IEC bus — the C64/C128/VIC-20 side.
    /// The machine adds one of these to the bus and drives it through
    /// <see cref="IIECHostAdapter"/> from its CIA/VIA serial-port bits.
    /// </summary>
    /// <remarks>
    /// The controller is a passive line driver: it pulls ATN/CLK/DATA low when the
    /// host asserts them and reads the wired-OR bus for the inputs. It does not run
    /// the peripheral handshake FSM (the host's KERNAL does that), so
    /// <see cref="OnBusChanged"/> is a no-op.
    /// </remarks>
    public sealed class IecController : IECDevice, IIECHostAdapter
    {
        /// <summary>Construct the controller device.</summary>
        public IecController() : base(ControllerDeviceNumber)
        {
        }

        /// <inheritdoc/>
        public void SetAtn(bool asserted) => Drive(IECLine.Atn, asserted);

        /// <inheritdoc/>
        public void SetClockOut(bool asserted) => Drive(IECLine.Clk, asserted);

        /// <inheritdoc/>
        public void SetDataOut(bool asserted) => Drive(IECLine.Data, asserted);

        /// <inheritdoc/>
        public void SetReset(bool asserted) => Drive(IECLine.Reset, asserted);

        /// <inheritdoc/>
        public void SetSrq(bool asserted) => Drive(IECLine.Srq, asserted);

        /// <summary>
        /// Drive ATN / CLK / DATA together in a single bus update.
        /// </summary>
        /// <remarks>
        /// A host port (CIA/VIA) sets all of its serial-out bits in one register
        /// write, so the lines change simultaneously. Driving them through the
        /// individual setters instead would settle the bus once per line and expose
        /// fake intermediate states (e.g. ATN asserted before CLK) that a peripheral's
        /// edge-driven FSM would mis-handle. Use this from a port-write handler so the
        /// peripherals only ever see the real, combined state.
        /// </remarks>
        /// <param name="atn">True to pull ATN low.</param>
        /// <param name="clk">True to pull CLK low.</param>
        /// <param name="data">True to pull DATA low.</param>
        public void SetLines(bool atn, bool clk, bool data)
        {
            IECLine lines = IECLine.None;
            if (atn)
            {
                lines |= IECLine.Atn;
            }
            if (clk)
            {
                lines |= IECLine.Clk;
            }
            if (data)
            {
                lines |= IECLine.Data;
            }

            // Preserve any RESET the host is independently asserting.
            lines |= OutputLines & IECLine.Reset;
            SetOutput(lines);
        }

        /// <inheritdoc/>
        public bool ClockIn => Reads(IECLine.Clk);

        /// <inheritdoc/>
        public bool DataIn => Reads(IECLine.Data);

        /// <inheritdoc/>
        public bool SrqIn => Reads(IECLine.Srq);

        /// <inheritdoc/>
        public bool AtnIn => Reads(IECLine.Atn);

        /// <inheritdoc/>
        void IIECHostAdapter.Reset() => Reset();

        /// <inheritdoc/>
        protected override void OnBusChanged(IECLine busState)
        {
            // The controller is host-driven; it does not auto-respond to edges.
        }

        private void Drive(IECLine line, bool asserted)
        {
            if (asserted)
            {
                Assert(line);
            }
            else
            {
                Release(line);
            }
        }
    }
}
