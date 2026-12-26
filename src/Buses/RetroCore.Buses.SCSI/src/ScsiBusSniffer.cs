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
    /// High-level protocol monitor the SCSI bus feeds every control-signal edge. A concrete monitor
    /// reconstructs the information-transfer phases and the CDB / data / status / message bytes from
    /// the REQ/ACK handshake. The SCSI analogue of the IEC <c>IIecBusMonitor</c> — an opt-in
    /// diagnostic hook the bus calls only when one is attached.
    /// </summary>
    public interface IScsiBusMonitor
    {
        /// <summary>
        /// Called by the bus on every control-signal edge.
        /// </summary>
        /// <param name="previous">The wired-OR control state before this change.</param>
        /// <param name="current">The wired-OR control state after this change.</param>
        /// <param name="data">The data byte currently on the bus.</param>
        void OnBusEdge(SCSIControl previous, SCSIControl current, byte data);
    }

    /// <summary>
    /// The eight SCSI information-transfer phases, named from the MSG / C-D / I-O control bits.
    /// </summary>
    public enum ScsiPhase
    {
        /// <summary>Initiator → target data (no phase bits set).</summary>
        DataOut,

        /// <summary>Target → initiator data (I/O).</summary>
        DataIn,

        /// <summary>Initiator → target command descriptor block (C/D).</summary>
        Command,

        /// <summary>Target → initiator status byte (C/D + I/O).</summary>
        Status,

        /// <summary>Initiator → target message (MSG + C/D).</summary>
        MessageOut,

        /// <summary>Target → initiator message (MSG + C/D + I/O).</summary>
        MessageIn,

        /// <summary>An undefined phase-bit combination (4 or 5).</summary>
        Unknown
    }

    /// <summary>
    /// Raised when the sniffer observes a SCSI bus phase transition.
    /// </summary>
    /// <param name="phase">The new information-transfer phase.</param>
    public delegate void ScsiPhaseObserved(ScsiPhase phase);

    /// <summary>
    /// Raised when the sniffer decodes one byte transferred over the REQ/ACK handshake.
    /// </summary>
    /// <param name="data">The transferred byte.</param>
    /// <param name="phase">The phase the byte was transferred in (gives its meaning + direction).</param>
    /// <param name="indexInPhase">Zero-based position of the byte within the current phase run (the
    /// CDB byte index in COMMAND, the data offset in DATA IN/OUT, etc.).</param>
    public delegate void ScsiByteObserved(byte data, ScsiPhase phase, int indexInPhase);

    /// <summary>
    /// A passive, read-only SCSI protocol analyzer. Attach it with <see cref="SCSIBus.AttachMonitor"/>
    /// and subscribe to <see cref="OnPhase"/> / <see cref="OnByte"/> to get a high-level decode of the
    /// bus traffic for debugging, unit tests and the Avalonia bus-debug UI.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The phase is the MSG / C-D / I-O bit triple (<c>ctrl &amp; 7</c>). A byte is sampled on the
    /// REQ/ACK handshake — specifically on the ACK rising edge while REQ is asserted, at which point
    /// the data byte is valid for both target-driven (IN) and initiator-driven (OUT) phases. The
    /// sniffer never drives a line, so it observes any pair of devices on the bus.
    /// </para>
    /// </remarks>
    public sealed class ScsiBusSniffer : IScsiBusMonitor
    {
        private ScsiPhase _phase = ScsiPhase.Unknown;
        private bool _havePhase;
        private int _indexInPhase;

        /// <summary>Raised when the information-transfer phase changes.</summary>
        public event ScsiPhaseObserved? OnPhase;

        /// <summary>Raised for each byte transferred over the REQ/ACK handshake.</summary>
        public event ScsiByteObserved? OnByte;

        /// <summary>Drop all decode state back to idle (e.g. on a bus reset between tests).</summary>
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
            if ((current & SCSIControl.S_RST) != 0)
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
            bool ackRising = (current & SCSIControl.S_ACK) != 0 && (previous & SCSIControl.S_ACK) == 0;
            if (ackRising && (current & SCSIControl.S_REQ) != 0)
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
            int bits = (int)ctrl & 0x07; // S_MSG (4) | S_CTL (2) | S_INP (1)
            switch (bits)
            {
                case 0: return ScsiPhase.DataOut;
                case 1: return ScsiPhase.DataIn;     // S_INP
                case 2: return ScsiPhase.Command;    // S_CTL
                case 3: return ScsiPhase.Status;     // S_CTL | S_INP
                case 6: return ScsiPhase.MessageOut; // S_MSG | S_CTL
                case 7: return ScsiPhase.MessageIn;  // S_MSG | S_CTL | S_INP
                default: return ScsiPhase.Unknown;   // 4, 5 — undefined
            }
        }
    }
}
