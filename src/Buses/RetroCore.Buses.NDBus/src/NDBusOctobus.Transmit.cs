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
    // Sending: control word changes, frames and messages.
    public partial class NDBusOctobus
    {
        #region Command Processing

        /// <summary>
        /// Process control register change
        /// </summary>
        private void ProcessControlChange(ControlWordBits control, bool isInput)
        {
            // Handle reset
            if ((control & ControlWordBits.Reset) != 0)
            {
                if (isInput)
                {
                    _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after reset (hardware behavior)
                    _inputDataRegister = 0;
                    _receiveQueue.Clear();
                    _receiveFifo.Clear();
                    _busyRetryQueue.Clear();    // parked retry frames die with the reset
                    _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too
                    _inputIrqPending = false;   // reset drops any latched request
                }
                else
                {
                    _outputStatus = TransmitStatusBits.ReadyForTransfer;
                    _outputDataRegister = 0;
                    _transmitQueue.Clear();
                    _outputIrqPending = false;  // reset drops any latched request
                }

                UpdateInterruptState(); // Clear any pending interrupt in this channel

#if DEBUG_DETAIL
                Log($"{(isInput ? "Input" : "Output")} controller reset");
#endif
            }

            // Handle test mode - enable loopback
            if ((control & ControlWordBits.TestMode) != 0)
            {
                _loopbackMode = true;
#if DEBUG_DETAIL
                Log("Test mode enabled - loopback active");
#endif
            }

            // Handle interrupt enable
            // Writing with bit 0 SET enables interrupts.
            // Writing with bit 0 CLEAR disables interrupts.
            if ((control & ControlWordBits.InterruptEnable) != 0)
            {
                if (isInput)
                {
                    _inputStatus |= ReceiveStatusBits.InterruptEnable;
                }
                else
                {
                    _outputStatus |= TransmitStatusBits.InterruptEnable;
                }
#if DEBUG_DETAIL
                Log($"{(isInput ? "Input" : "Output")} interrupt enabled");
#endif
            }
            else
            {
                // Clear interrupt enable when bit 0 is not set
                if (isInput)
                {
                    _inputStatus &= ~ReceiveStatusBits.InterruptEnable;
                }
                else
                {
                    _outputStatus &= ~TransmitStatusBits.InterruptEnable;
                }
            }
            // Always update interrupt state after control change
            UpdateInterruptState();

            // Handle master clear (CMMACLE) - clears the specific controller, not both
            // OCSTART writes 20 (octal) to BOTH +3 and +7 to clear each controller
            // The ND-500 CPU reset is done via command at +5, not control registers
            if ((control & ControlWordBits.MasterClear) != 0)
            {
                if (isInput)
                {
                    _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after MasterClear (hardware behavior)
                    _inputDataRegister = 0;
                    _receiveQueue.Clear();
                    _receiveFifo.Clear();
                    _busyRetryQueue.Clear();    // parked retry frames die with the master clear
                    _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too
                    _inputIrqPending = false;   // master clear drops any latched request
#if DEBUG_DETAIL
                    Log("Input controller cleared (MasterClear)");
#endif
                }
                else
                {
                    _outputStatus = TransmitStatusBits.ReadyForTransfer;
                    _outputDataRegister = 0;
                    _transmitQueue.Clear();
                    _outputIrqPending = false;  // master clear drops any latched request
#if DEBUG_DETAIL
                    Log("Output controller cleared (MasterClear)");
#endif
                }
                UpdateInterruptState();
            }

            // Handle continue ACCP (control-register bit 5).
            // NOTE: the NPL-verified CMACONT is an octobus FRAME sent via +5
            // (emergency code 242B), not a control-register bit. This bit is kept
            // for backward compatibility but its hardware existence is UNVERIFIED.
            if ((control & ControlWordBits.ContinueACCP) != 0)
            {
                _mudomDetected = true;
                // Leaving the idle loop = "continue ACCP"
                for (int i = 0; i < _nd5000Stations.Count; i++)
                    _nd5000Stations[i].ContinueAccp();
            }
        }

        /// <summary>
        /// Process a word written to OutputWriteCommand (+5 / 100405).
        ///
        /// The word IS a complete 16-bit software-format octobus frame
        /// (NPL-verified, PH-P2-OPPSTART.NPL:3929-3932 - see the transmit word
        /// format block at the top of this class):
        ///   Bit 15    = C (Control)           Bit 7 = E (Emergency)
        ///   Bit 14    = B (Broadcast)         Bit 6 = K (Kick)
        ///   Bits 13-8 = Destination station   Bit 5 = M (Multibyte) / Bit 4 = S
        ///   Bits 6-0 / 3-0 = CM* command code, kick/ident/OMD number, or data
        ///
        /// There are NO separate "register-level command codes" at +5: SINTRAN's
        /// CMMACLE/CMACONT are ordinary emergency frames (C=1, E=1, code 041B/042B)
        /// addressed to the SAMSON station. The old OctobusCommand switch that
        /// matched value &amp; 0xFF00 against invented power-of-two codes was dead
        /// code (the mask could never match low-byte CM* codes) and has been
        /// removed - see the DEBUNK note on OctobusCommandCode.
        /// </summary>
        private void ProcessCommand(ushort value, bool isInput)
        {
            // CRITICAL: Store the raw value FIRST before any parsing
            // This ensures loopback echoes the exact data written (for test programs)
            _outputDataRegister = (_outputDataRegister & 0xFFFF0000) | value;

#if DEBUG_DETAIL
            var (dbgDest, dbgC, dbgB, dbgData) = ParseCommand(value);
            Log($"Processing frame: value={Numeric.Num2Str(value)}, dest={dbgDest}, C={dbgC}, B={dbgB}, info=0x{dbgData:X2}");
#endif

            // Route the frame onto the octobus (registered station via the fabric,
            // or loopback echo when no station answers)
            ProcessTransmitFrame(value);

            // Signal command completion. Input RFT is NOT forced here: RFT is
            // FIFO status only (data available), verified by the TPE OCTOBUS
            // B00 interrupt-model runs. The earlier unconditional
            // "_inputStatus |= ReadyForTransfer" (CONFIG-era hack) made
            // receivers read stale input data after a transmit that produced
            // no reply - sync RFT to the actual FIFO state instead.
            UpdateReceiveFifoStatus();

            // Set source station in receive status register bits 8-13 (our own station)
            // Only set if not already set by a registered station response
            if ((((int)_inputStatus >> 8) & 0x3F) == 0)
            {
                _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                _inputStatus |= (ReceiveStatusBits)((_stationAddress & 0x3F) << 8);
            }

            // Echo command value as response data (only if not set by station response)
            if (_inputDataRegister == 0)
            {
                _inputDataRegister = value;
            }

            // Output controller: command sent OK, ReadyForTransfer (bit 3 required by CONFIG)
            // Source: PH-P2-OPPSTART.NPL line 90 - "WHILE A NBIT 3" waits for bit 3 at 100406
            //
            // EVENT-triggered interrupts: completing the transfer is the output
            // event (RaiseOutputEvent latches the request FF; the line fires if
            // the output interrupt is enabled). Guard on Busy: if the loopback
            // path applied FIFO-full back-pressure, the transfer has NOT
            // completed yet - the event fires later when the FIFO drains.
            if ((_outputStatus & TransmitStatusBits.Busy) == 0)
            {
                _outputStatus |= TransmitStatusBits.ReadyForTransfer;
                RaiseOutputEvent();
            }

#if DEBUG_DETAIL
            Log($"Command complete - ReadyForTransfer set, data={Numeric.Num2Str(value)}");
#endif
        }

        /// <summary>
        /// Route one outbound 16-bit octobus frame from the ND-100 onto the bus.
        ///
        /// The frame goes to the octobus fabric unmodified - the fabric rewrites
        /// the station field from destination to source on delivery, exactly like
        /// the real bus. When no station is registered at the destination, the
        /// legacy loopback path echoes the raw written value back to the input
        /// controller (used by the TPE/CONFIG test programs).
        ///
        /// NOTE: the old version of this method rebuilt the frame from
        /// separately-parsed header fields and dropped the E/K/M/S bits of
        /// control frames in the process (a side effect of the debunked
        /// "header word" format). The raw value IS the frame; nothing to rebuild.
        /// </summary>
        /// <returns>True if a registered station handled the frame (response already set)</returns>

        /// <summary>Total frames the ND-100 has transmitted through this card. Diagnostic observable.</summary>
        public int TxFrameCount;

        /// <summary>How many of those were KICK frames (C=1, K=1). Diagnostic observable.</summary>
        public int TxKickCount;

        /// <summary>The last kick frame transmitted, raw. 0 = none seen.</summary>
        public ushort TxLastKickFrame;

        /// <summary>Destination station of the last kick frame transmitted. -1 = none seen.</summary>
        public int TxLastKickDest = -1;

        /// <summary>
        /// Which routing branch the last transmitted kick took: "selfloop" (dest 0 or our own
        /// station), "fabric" (a station IS registered at the destination), or
        /// "NO-STATION-loopback" (nothing registered there, so the frame is only echoed back
        /// to our own input controller and the intended station never sees it).
        /// </summary>
        public string TxLastKickRoute = "(none)";

        private bool ProcessTransmitFrame(ushort txFrame)
        {
            int destination = (txFrame >> 8) & 0x3F;

            // DIAGNOSTIC TALLY of every frame the ND-100 transmits, split by whether it
            // is a kick and where it is aimed. Added 2026-07-30: the ND-5000 station
            // reported ZERO kicks received across a whole live SINTRAN boot (not just
            // kick 3 - kick 1 too), while ACCP multibyte traffic on the same station
            // worked. That leaves two possibilities - SINTRAN never emits a kick frame,
            // or it emits one aimed somewhere we do not deliver - and a Log() cannot
            // tell them apart from a test. These counters can.
            TxFrameCount++;
            if ((txFrame & (ushort)OctobusFrameBits.C_Control) != 0
                && (txFrame & (ushort)OctobusFrameBits.K_Kick) != 0)
            {
                TxKickCount++;
                TxLastKickFrame = txFrame;
                TxLastKickDest = destination;
                // Which routing branch does the kick take? The three outcomes below are
                // mutually exclusive and between them they explain any lost kick.
                TxLastKickRoute =
                    (destination == 0 || destination == _stationAddress) ? "selfloop"
                    : _fabric.GetStation((byte)destination) != null ? "fabric"
                    : "NO-STATION-loopback";
            }

#if DEBUG_DETAIL
            Log($"Transmit frame: 0x{txFrame:X4} dest={destination}");
#endif

            // Each transmit starts with a clean acknowledge state: the Error and
            // NotPresent bits report the ACK RESULT of the LAST transfer only.
            // [INFERENCE] TPE test 4 / LIST-HARDWARE-CONFIGURATION probe every
            // station 1-62 with unicast emergency frames and must be able to
            // read the timeout (Ack=00) result from the output status - exact
            // bit assignment (Error bit 4 / NotPresent bit 6) is inferred from
            // the TransmitStatusBits decode, not documented; TPE is the judge.
            _outputStatus &= ~(TransmitStatusBits.Error | TransmitStatusBits.NotPresent);

            // A frame addressed to dest 0 (the self-test loop) or to the card's OWN
            // station is a LOCAL hardware loopback: the sender's own input side
            // receives it (RFT in +2, frame in +0 with our station stamped as the
            // source). TPE's LIST-HARDWARE-CONFIGURATION self-send cross-check uses
            // dest 0; TPE test 1 uses dest = own station (carve Q4, ram:c1f2 /
            // ram:c1a3). Both are polled with a ~100-iteration window, so immediate
            // delivery is the simplest valid model. This MUST precede the fabric
            // lookup - our own adapter is registered on the fabric at _stationAddress,
            // and routing a self-send through the latency-delayed fabric would arrive
            // during the output-interrupt service instead of consistently.
            if (destination == 0 || destination == _stationAddress)
            {
                OctobusMessage selfMsg = new OctobusMessage
                {
                    DestinationStation = (byte)destination,
                    SourceStation = (byte)_stationAddress,
                    MessageType = (byte)((txFrame >> 8) & 0xC0),
                    Data = (byte)(txFrame & 0xFF)
                };
                _transmitQueue.Enqueue(selfMsg);
                ProcessTransmitQueue(); // immediate echo, source station stamped into +0
                return false;
            }

            // Send through the octobus fabric. The fabric handles unicast routing,
            // broadcast delivery and the dest -> source field rewrite.
            IOctobusStation? station = _fabric.GetStation((byte)destination);
            if (station != null)
            {
                ushort[]? responses = _fabric.SendFrame((byte)_stationAddress, txFrame);

                if (responses != null && responses.Length > 0)
                {
                    // Queue response frames to receive FIFO
                    // FIFO stores the data portion; source station goes to the status register
                    for (int i = 0; i < responses.Length; i++)
                    {
                        if (_receiveFifo.Count < ReceiveFifoMaxSize)
                        {
                            // Store just the data portion (bits 7-0) in FIFO
                            // The source station is available in the status register
                            _receiveFifo.Enqueue((ushort)(responses[i] & 0xFF));
                        }
                    }

                    // Update input data register with data portion of first response
                    // The response frame format is:
                    //   Bit 15 = C, Bit 14 = B, Bits 13-8 = Source, Bits 7-0 = Data
                    // We extract only the data field (bits 7-0)
                    _inputDataRegister = (ushort)(responses[0] & 0xFF);

                    // Set source station in status from the responding station
                    // We can also extract it from the frame: (responses[0] >> 8) & 0x3F
                    // But using station.StationNumber is more direct
                    _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                    _inputStatus |= (ReceiveStatusBits)((station.StationNumber & 0x3F) << 8);

#if DEBUG_DETAIL
                    Log($"Station {station.StationNumber} responded with {responses.Length} frame(s), first=0x{responses[0]:X4}");
#endif

                    UpdateReceiveFifoStatus();

                    // EVENT: response word(s) arrived at the input controller
                    RaiseInputEvent();
                }
                else
                {
#if DEBUG_DETAIL
                    Log($"Station {destination} acknowledged but no response data");
#endif
                }

                // Station handled the message - don't let caller overwrite response
                return true;
            }
            else
            {
#if DEBUG_DETAIL
                Log($"No station registered at {destination} - timeout (Ack=00), no echo, NotPresent+Error set");
#endif
                // No station = no response (Ack=00 timeout after 15 hardware
                // retries). The transfer attempt itself still completes (output
                // RFT/event via ProcessCommand), but nothing arrives at the
                // input controller, and the output status reports the failed
                // acknowledge so discovery can tell absent stations apart.
                _outputStatus |= TransmitStatusBits.Error | TransmitStatusBits.NotPresent;
                return false;
            }
        }

        #endregion

        #region Message Handling

        /// <summary>
        /// Queue message for transmission to SAMSON CPU
        /// When data is written to OutputWriteCommand (+5), ReadyForTransfer (bit 3) should CLEAR
        /// and Busy (bit 7) should SET to indicate transmission in progress.
        ///
        /// In loopback mode (test mode or no CPU attached), data is echoed to input controller.
        /// </summary>
        private void QueueTransmitMessage()
        {
            // Set Busy and clear ReadyForTransfer during transmission
            _outputStatus |= TransmitStatusBits.Busy;
            _outputStatus &= ~TransmitStatusBits.ReadyForTransfer;

#if DEBUG_DETAIL
            Log($"Transmit data: 0x{_outputDataRegister:X4}");
#endif

            // In a real system, the message would be sent on the Octobus
            // For emulation, we process it immediately (loopback or forward to CPU)
            ProcessTransmitQueue();
        }

        /// <summary>
        /// Process transmit queue (send messages to SAMSON)
        /// After transmission, Busy is cleared but ReadyForTransfer is NOT set here -
        /// it will be set on next status read.
        /// This simulates the hardware timing where transmission takes time.
        ///
        /// LOOPBACK MODE: When no CPU is attached or loopback is enabled,
        /// transmitted data is echoed to the input controller for test programs.
        ///
        /// EVENT-BASED INTERRUPTS:
        /// - TRANSMIT interrupt fires when transmission completes (if OUTPUT interrupt enabled)
        /// - RECEIVE interrupt fires when data arrives at input (if INPUT interrupt enabled)
        /// </summary>
        private void ProcessTransmitQueue()
        {
            // Loopback mode: echo data to input when no CPU attached or loopback enabled
            // This is used by test programs to verify the interface. A microword CpuND5000UC
            // (attached via AttachMicrocodeStation) counts as a CPU even though it is not in
            // _nd500Cpu, so it must NOT fall into loopback.
            if (_loopbackMode || (_nd500Cpu == null && !_microcodeCpuAttached))
            {
                // For loopback, the source station is our own station (the sender)
                // Set source station in receive status register bits 8-13
                // Clear existing station bits and set new value
                _inputStatus &= ~(ReceiveStatusBits.ReceiveStationMask);
                _inputStatus |= (ReceiveStatusBits)((_stationAddress & 0x3F) << 8);

                // The RECEIVED (looped-back) frame carries the SOURCE station in
                // bits 13:8 - hardware stamps the sender's own station number onto
                // every received frame (manual ch.3.2; carve Q2 step 10 decodes +0
                // bits 13:8 as the source and compares it to the +2 own-station
                // field). For a self-loopback the source is THIS card =
                // _stationAddress. Insert it into bits 13:8; keep C/B (15,14) and the
                // information byte (7:0) so TPE's pattern echo (test 2) still sees
                // its data. TPE's self-send cross-check requires this +0 source to
                // equal the static +2 own-station field (both = _stationAddress).
                ushort rawValue = (ushort)(_outputDataRegister & 0xFFFF);
                ushort dataValue = (ushort)((rawValue & 0xC0FF) | ((_stationAddress & 0x3F) << 8));
                if (_receiveFifo.Count < ReceiveFifoMaxSize)
                {
                    _receiveFifo.Enqueue(dataValue);
                    _inputDataRegister = dataValue;  // Also update register for compatibility
                }
                else
                {
                    // FIFO full - back-pressure: keep output BUSY, don't complete transfer
                    // This signals to the test that the FIFO is full
                    // The output ReadyForTransfer will NOT be set below
                    _outputStatus |= TransmitStatusBits.Busy;
                    _outputStatus &= ~TransmitStatusBits.ReadyForTransfer;
#if DEBUG_DETAIL
                    Log($"LOOPBACK: FIFO FULL - back-pressure, output blocked");
#endif
                    UpdateReceiveFifoStatus();
                    UpdateInterruptState();
                    return; // Don't complete the transfer
                }

                // Update FIFO status bits
                UpdateReceiveFifoStatus();

                // EVENT: the echoed word arrived at the input controller
                RaiseInputEvent();

#if DEBUG_DETAIL
                Log($"LOOPBACK: Data 0x{_outputDataRegister:X4} echoed to input FIFO, count={_receiveFifo.Count}, station={_stationAddress}");
#endif
            }
            else if (_nd500Cpu != null)
            {
                // Process queued messages for attached SAMSON CPU
                while (_transmitQueue.Count > 0)
                {
                    OctobusMessage msg = _transmitQueue.Dequeue();
                    // Send to attached SAMSON CPU - actual CPU communication
                }
            }

            // Clear transmit queue
            _transmitQueue.Clear();

            // Clear Busy and set ReadyForTransfer - transmission complete
            _outputStatus &= ~TransmitStatusBits.Busy;
            _outputStatus |= TransmitStatusBits.ReadyForTransfer;

            // EVENT: the transfer completed
            RaiseOutputEvent();
        }

        /// <summary>
        /// Receive message from SAMSON CPU
        /// Called when SAMSON sends a message to ND-100
        /// </summary>
        public void ReceiveMessage(OctobusMessage msg)
        {
            _receiveQueue.Enqueue(msg);

            // Set ReadyForTransfer to indicate data available
            _inputStatus |= ReceiveStatusBits.ReadyForTransfer;

#if DEBUG_DETAIL
            Log($"Message received: Src={msg.SourceStation}, Type={msg.MessageType}");
#endif

            // EVENT: a message arrived at the input controller
            RaiseInputEvent();
        }

        /// <summary>
        /// Signal that a message has been received (sets RFT, may trigger interrupt)
        /// External interface for SAMSON CPU emulator to notify message arrival
        /// </summary>
        public void SignalMessageReceived()
        {
            _inputStatus |= ReceiveStatusBits.ReadyForTransfer;
            RaiseInputEvent();
        }

        /// <summary>
        /// Signal that output buffer is ready (sets RFT, may trigger interrupt)
        /// </summary>
        public void SignalOutputReady()
        {
            _outputStatus |= TransmitStatusBits.ReadyForTransfer;
            RaiseOutputEvent();
        }

        #endregion
    }
}
