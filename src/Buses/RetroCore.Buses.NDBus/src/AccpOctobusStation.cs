//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Accp;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Puts a REAL ACCP - an MC68000 running the dumped ND-324716 firmware - on the octobus
    /// fabric, so frames are answered by ND's own code instead of our model of it.
    /// </summary>
    /// <remarks>
    /// <para><b>What this replaces</b></para>
    /// <see cref="OctobusND5000Station"/> answers octobus commands from a C# reimplementation
    /// of the ACCP command layer. That model is what every ACCP fact has had to be inferred
    /// against, and inference there has already produced claims that had to be retracted. This
    /// station instead hands each frame to the firmware and lets the card answer.
    /// <para><b>Replies are asynchronous, and that is the real difference</b></para>
    /// <see cref="HandleFrame"/> always returns null. A modelled station computes its reply
    /// inside the call; a real card takes the frame into its receive FIFO, and its firmware
    /// transmits an answer some number of instructions later - which arrives here as
    /// <see cref="NDOBCON.OnFrameTransmitted"/> and goes out through the fabric. Any caller
    /// expecting a reply value from HandleFrame is assuming the modelled shape.
    /// <para><b>Something must run the CPU</b></para>
    /// A real card runs continuously; this one only advances when <see cref="Run"/> is called.
    /// Frames queue in the FIFO meanwhile (16 deep) and are processed once it runs, so a host
    /// that never runs it looks exactly like a card that is powered but hung.
    /// </remarks>
    public sealed class AccpOctobusStation : OctobusStationBase
    {
        private readonly AccpMachine _machine;

        /// <summary>
        /// Frames the card has transmitted, counted for diagnostics.
        /// </summary>
        private long _framesOut;

        /// <summary>
        /// Frames handed to the card's receive FIFO.
        /// </summary>
        private long _framesIn;

        /// <summary>
        /// Frames the FIFO refused because it was full.
        /// </summary>
        private long _framesDropped;

        /// <summary>
        /// Instructions executed, accumulated across every <see cref="Run"/> call.
        /// </summary>
        private long _instructionsRun;

        /// <summary>
        /// Put a real ACCP on the fabric.
        /// </summary>
        /// <param name="machine">
        /// The ACCP machine, already built (see <see cref="Nd5000AccpAttachment"/>).
        /// </param>
        /// <param name="stationNumber">
        /// This card's octobus station number.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="machine"/> is null.
        /// </exception>
        public AccpOctobusStation(AccpMachine machine, byte stationNumber)
            : base(stationNumber, OctobusStationType.ND5000_CPU)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }

            _machine = machine;

            // The card's own station number must match the one the fabric routes to, or it
            // will reject frames addressed to it as somebody else's.
            _machine.Obcon.StationNumber = stationNumber;

            // The firmware answers by transmitting; that is the only reply path.
            _machine.Obcon.OnFrameTransmitted += OnCardTransmitted;
        }

        /// <summary>
        /// The ACCP machine behind this station.
        /// </summary>
        public AccpMachine Machine => _machine;

        /// <summary>
        /// Frames handed to the card.
        /// </summary>
        public long FramesIn => _framesIn;

        /// <summary>
        /// Frames the card transmitted onto the fabric.
        /// </summary>
        public long FramesOut => _framesOut;

        /// <summary>
        /// Frames dropped because the card's receive FIFO was full.
        /// </summary>
        /// <remarks>
        /// Non-zero means the host is not running the card often enough. Worth checking before
        /// blaming a protocol: a full FIFO looks exactly like a card ignoring a command.
        /// </remarks>
        public long FramesDropped => _framesDropped;

        /// <summary>
        /// Instructions the card has executed since it was attached.
        /// </summary>
        /// <remarks>
        /// The machine itself keeps no running total, so this accumulates what
        /// <see cref="Run"/> reports. It is the only way to tell a card that is being advanced
        /// from one that is merely registered - and those two look identical from the outside.
        /// </remarks>
        public long InstructionsRun => _instructionsRun;

        /// <summary>
        /// Advance the card's CPU.
        /// </summary>
        /// <param name="maxInstructions">
        /// Upper bound on instructions to execute.
        /// </param>
        /// <returns>
        /// Instructions actually executed.
        /// </returns>
        /// <remarks>
        /// The underlying machine counts INSTRUCTIONS, not clock cycles. Calling the budget
        /// "cycles" would read as a timing figure it is not.
        /// </remarks>
        public long Run(int maxInstructions)
        {
            long ran = _machine.Run(maxInstructions);
            _instructionsRun += ran;
            return ran;
        }

        /// <summary>
        /// Hand an incoming frame to the card's receive FIFO.
        /// </summary>
        /// <param name="frame">
        /// The frame word.
        /// </param>
        /// <param name="sourceStation">
        /// Station that sent it. Unused: the source is already encoded in the frame the fabric
        /// rewrote, and the card reads it from there.
        /// </param>
        /// <returns>
        /// Always null - see the class remarks; this card answers by transmitting, not by
        /// returning.
        /// </returns>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            if (_machine.Obcon.QueueReceiveFrame(frame))
            {
                _framesIn++;
            }
            else
            {
                _framesDropped++;
            }

            return null;
        }

        /// <summary>
        /// Forward a frame the firmware transmitted onto the fabric.
        /// </summary>
        /// <param name="frame">
        /// The frame the card sent.
        /// </param>
        private void OnCardTransmitted(ushort frame)
        {
            _framesOut++;
            Fabric?.SendFrame(StationNumber, frame);
        }
    }
}
