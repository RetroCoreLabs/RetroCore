//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The ND-100 as a station on the octobus: frames sent to it.
    public partial class NDBusOctobus
    {
        #region ND-100 Station Adapter (talk-back path)

        /// <summary>
        /// Called when a frame arrives from the octobus fabric addressed to this
        /// ND-100 interface (station 1). This is the ND-5000 -> ND-100 talk-back
        /// path: the frame lands in the receive FIFO with the source station in
        /// the status register, and the input interrupt fires (SINTRAN's octobus
        /// input ident dispatches to the XN500 driver which then drains the
        /// shared-memory FIFO - data itself never travels over the octobus).
        /// </summary>
        /// <summary>
        /// Move frames parked by the busy-retry model into the receive FIFO
        /// while space is available. Each landed frame updates the input data
        /// register / source-station status bits and latches an input event,
        /// exactly as if the sender's hardware retry had just succeeded.
        /// </summary>
        private void PumpBusyRetryQueue()
        {
            while (_busyRetryQueue.Count > 0 && _receiveFifo.Count < ReceiveFifoMaxSize)
            {
                ushort frame = _busyRetryQueue.Dequeue();
                _receiveFifo.Enqueue(frame);

                _inputDataRegister = frame;

                // Receive-format frames carry the source station in bits 13-8
                _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                _inputStatus |= (ReceiveStatusBits)(frame & (ushort)ReceiveStatusBits.ReceiveStationMask);

                UpdateReceiveFifoStatus();

                // EVENT: the retried frame has now arrived
                RaiseInputEvent();

#if DEBUG_DETAIL
                Log($"Busy-retry frame 0x{frame:X4} landed in FIFO ({_busyRetryQueue.Count} still waiting, FIFO={_receiveFifo.Count})");
#endif
            }
        }

        /// <summary>
        /// A frame arrived from the octobus fabric (the ND-5000/station talk-back
        /// path). It is NOT delivered to the receive FIFO immediately: it is queued
        /// and released one-per-Clock()-tick after a short latency, so a station's
        /// reply lands AFTER the ND-100's sending IOX has returned (see the
        /// _inboundDelay field comment). This is the fix for the synchronous-reply
        /// interrupt-timing bug that produced "No answer from Octobus station 10".
        /// </summary>
        /// <param name="frame">Receive-format frame (source station in bits 13-8)</param>
        /// <param name="sourceStation">Station number of the sender</param>
        internal void OnFrameFromOctobus(ushort frame, byte sourceStation)
        {
            // DIAGNOSTIC: capture every frame the octobus fabric delivers TO the ND-100
            // (station -> SINTRAN, what 5OMBREAD reads) so the harness can find which of
            // our replies SINTRAN decodes as the "Wrong microprogram" OCB fault.
            if (TraceInboundFrames)
            {
                lock (_mpmWriteLock)
                {
                    if (_inboundFrameTrace.Count < 16384)
                        _inboundFrameTrace.Add((frame, sourceStation));
                }
            }

            // First frame of a fresh burst arms the initial latency; subsequent
            // frames keep their strict arrival order behind it.
            if (_inboundDelay.Count == 0 && _inboundTicksToNext <= 0)
                _inboundTicksToNext = INBOUND_LATENCY;

            InboundFrame entry;
            entry.Frame = frame;
            entry.Source = sourceStation;
            _inboundDelay.Enqueue(entry);
#if DEBUG_DETAIL
            Log($"Frame from octobus queued (latency): 0x{frame:X4} from station {sourceStation}, {_inboundDelay.Count} pending");
#endif
        }

        /// <summary>
        /// Tick: release at most one latency-queued inbound frame into the receive
        /// FIFO. base.Clock() drives the shared QueueIODelay machinery first.
        /// </summary>
        public override void Clock()
        {
            base.Clock();

            // Model the ND-5000 microcode IDLE poll loop when the SAMSON CPU run thread is parked
            // (diagnostic harness, Task #12). The microcode continuously reads X5ACT and, on X5ACT==0,
            // walks the ex-queue + answers; here the card's tick stands in for that loop. Off the
            // memory-write path, so the servicer's window writes defer safely (no re-entrancy). With a
            // live run thread ServiceMailboxOnClock stays false and the CPU thread does the poll. [reg §2.1e]
            for (int i = 0; i < _nd5000Stations.Count; i++)
            {
                if (_nd5000Stations[i].ServiceMailboxOnClock)
                    _nd5000Stations[i].DrainDoorbells();
            }

            // CLOCK-DRIVEN microword CPU: tick the real SAMSON microcode a bounded number of microwords
            // per ND-100 clock, on THIS single thread (mirrors the ACCP's AccpInstructionsPerClock below).
            // This is the deterministic replacement for the microword CPU's old free-running run thread:
            // one clock drives everything, so the microcode can never be "off doing other work" and there
            // is no race with the ND-100. Self-gates on MicrowordInstructionsPerClock and _microprogramRunning.
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].ServiceMicrocodeOnClock();

            // Advance the real ACCP, if one is attached. Null in every setup that has not
            // opted in, so this costs one null test on the normal path. Without it the card
            // takes frames into its 16-deep FIFO and never answers - which reads exactly like
            // a powered but hung card, hence AccpOctobusStation.FramesDropped.
            if (_accpStation != null && AccpInstructionsPerClock > 0)
                _accpStation.Run(AccpInstructionsPerClock);

            if (_inboundDelay.Count == 0)
                return;

            if (_inboundTicksToNext > 0)
                _inboundTicksToNext--;

            if (_inboundTicksToNext <= 0)
            {
                InboundFrame entry = _inboundDelay.Dequeue();
                DeliverInboundFrame(entry.Frame, entry.Source);
                // Space out remaining frames; when the burst is fully drained,
                // reset to 0 so the NEXT burst re-arms the full initial latency.
                _inboundTicksToNext = _inboundDelay.Count > 0 ? INBOUND_INTERVAL : 0;
            }
        }

        /// <summary>
        /// Actually place an inbound frame into the receive FIFO (or the busy-retry
        /// queue when the FIFO is full) and latch the input event/interrupt. Called
        /// only from Clock() via the latency queue - never synchronously from the
        /// fabric delivery path.
        /// </summary>
        /// <param name="frame">Receive-format frame (source station in bits 13-8)</param>
        /// <param name="sourceStation">Station number of the sender</param>
        private void DeliverInboundFrame(ushort frame, byte sourceStation)
        {
            // FIFO full (or older frames already waiting): the real receiver
            // answers Ack=10 (destination busy) and the sender's hardware
            // retries. Model: park the frame in arrival order; it is delivered
            // when the software drains the FIFO (see PumpBusyRetryQueue).
            // No event and no register update yet - the frame has NOT landed.
            if (_busyRetryQueue.Count > 0 || _receiveFifo.Count >= ReceiveFifoMaxSize)
            {
                _busyRetryQueue.Enqueue(frame);
#if DEBUG_DETAIL
                Log($"Frame from octobus: 0x{frame:X4} from station {sourceStation} - FIFO busy, parked for retry ({_busyRetryQueue.Count} waiting)");
#endif
                return;
            }

            // Store the full 16-bit receive-format frame in the FIFO. SINTRAN
            // reads the whole frame from InputReadData and decodes C/B/E/K/M/S.
            _receiveFifo.Enqueue(frame);

            _inputDataRegister = frame;

            // Source station into receive status bits 8-13
            _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
            _inputStatus |= (ReceiveStatusBits)((sourceStation & 0x3F) << 8);

            // Data available: RFT + interrupt evaluation
            UpdateReceiveFifoStatus();

            // EVENT: a frame arrived from the octobus at the input controller
            RaiseInputEvent();

#if DEBUG_DETAIL
            Log($"Frame from octobus: 0x{frame:X4} from station {sourceStation}, FIFO={_receiveFifo.Count}");
#endif
        }

        /// <summary>
        /// Fabric adapter that makes this ND-100 interface card a station on the
        /// octobus (station 1 = ND-120 CPU). All frames the fabric delivers to
        /// station 1 are forwarded to OnFrameFromOctobus.
        /// </summary>
        private sealed class ND100StationAdapter : OctobusStationBase
        {
            private readonly NDBusOctobus _owner;

            public ND100StationAdapter(NDBusOctobus owner, byte stationNumber)
                : base(stationNumber, OctobusStationType.ND120_CPU)
            {
                _owner = owner;
            }

            /// <inheritdoc/>
            public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
            {
                _owner.OnFrameFromOctobus(frame, sourceStation);

                // The ND-100 driver answers asynchronously (via SINTRAN), never
                // with an immediate bus-level response frame
                return null;
            }
        }

        #endregion
    }
}
