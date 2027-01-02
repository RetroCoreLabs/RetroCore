//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A passive, read-only SCSI protocol analyzer. Attach it with <see cref="SCSIBus.AttachMonitor"/>
    /// and subscribe to <see cref="OnPhase"/> / <see cref="OnByte"/> to get a high-level decode of the
    /// bus traffic for debugging, unit tests and the Avalonia bus-debug UI.
    /// </summary>
    /// <remarks>
    /// The phase is the MSG / C-D / I-O bit triple, the lowest three bits of the control lines. A byte is sampled on the
    /// REQ/ACK handshake — specifically on the ACK rising edge while REQ is asserted, at which point
    /// the data byte is valid for both target-driven (IN) and initiator-driven (OUT) phases. The
    /// sniffer never drives a line, so it observes any pair of devices on the bus.
    /// </remarks>
    public sealed class ScsiBusSniffer : IScsiBusMonitor
    {
        private ScsiPhase _phase = ScsiPhase.Unknown;
        private bool _havePhase;
        private int _indexInPhase;

        /// <summary>
        /// Raised when the information-transfer phase changes.
        /// </summary>
        public event ScsiPhaseObserved? OnPhase;

        /// <summary>
        /// Raised for each byte transferred over the REQ/ACK handshake.
        /// </summary>
        public event ScsiByteObserved? OnByte;

        /// <summary>
        /// Drop all decode state back to idle (e.g. on a bus reset between tests).
        /// </summary>
        public void Reset()
        {
            _phase = ScsiPhase.Unknown;
            _havePhase = false;
            _indexInPhase = 0;
        }

        /// <inheritdoc/>
        public void OnBusEdge(SCSIControl previous, SCSIControl current, byte data)
        {
            // A bus reset clears decode state.
            if ((current & SCSIControl.Reset) != 0)
            {
                Reset();
                return;
            }

            // Phase transition: the MSG / C-D / I-O triple changed.
            ScsiPhase phaseNow = DecodePhase(current);
            ScsiPhase phaseWas = DecodePhase(previous);
            if (!_havePhase || phaseNow != phaseWas)
            {
                _phase = phaseNow;
                _havePhase = true;
                _indexInPhase = 0;
                OnPhase?.Invoke(phaseNow);
            }

            // Byte transfer: sample on the ACK rising edge while REQ is asserted. At that instant the
            // data byte is valid in both directions (target holds it through ACK on IN phases; the
            // initiator has placed it before asserting ACK on OUT phases).
            bool ackRising = (current & SCSIControl.Acknowledge) != 0 && (previous & SCSIControl.Acknowledge) == 0;
            if (ackRising && (current & SCSIControl.Request) != 0)
            {
                OnByte?.Invoke(data, _phase, _indexInPhase);
                _indexInPhase++;
            }
        }

        // Map the MSG / C-D / I-O control bits to the named transfer phase. Bitwise + switch only —
        // no Enum.HasFlag (which would box). Inlined: it is called twice per control-signal edge.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ScsiPhase DecodePhase(SCSIControl ctrl)
        {
            int bits = (int)ctrl & 0x07; // SCSIControl.Message (4) | SCSIControl.Control (2) | SCSIControl.Input (1)
            switch (bits)
            {
                case 0: return ScsiPhase.DataOut;
                case 1: return ScsiPhase.DataIn;     // SCSIControl.Input
                case 2: return ScsiPhase.Command;    // SCSIControl.Control
                case 3: return ScsiPhase.Status;     // SCSIControl.Control | SCSIControl.Input
                case 6: return ScsiPhase.MessageOut; // SCSIControl.Message | SCSIControl.Control
                case 7: return ScsiPhase.MessageIn;  // SCSIControl.Message | SCSIControl.Control | SCSIControl.Input
                default: return ScsiPhase.Unknown;   // 4, 5 — undefined
            }
        }
    }
}
