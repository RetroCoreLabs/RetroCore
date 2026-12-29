//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Simple Octobus station that responds to Ident requests and serves the
    /// OMD-0 Octobus Test Protocol (via the shared responder in the base class).
    /// Used for testing station discovery and basic protocol verification.
    /// </summary>
    public class OctobusSimpleStation : OctobusStationBase
    {
        // OMD-0 multibyte message collection. TPE OCTOBUS B00 test 4 sends
        // identify/get-present-stations to EVERY station that acks presence;
        // a present-but-mute station produces "No answer from Octobus station
        // number: NN" (live run 2026-07-17, station 10). The SOMB/EOMB
        // reassembly itself is the shared OctobusMultibyteCollector.
        private readonly OctobusMultibyteCollector _testMessage = new OctobusMultibyteCollector();

        /// <summary>
        /// Create a simple station that responds to Ident requests.
        /// </summary>
        /// <param name="stationNumber">Station number (e.g., 10 for SCSI controller)</param>
        /// <param name="stationType">Type of station</param>
        public OctobusSimpleStation(byte stationNumber, OctobusStationType stationType)
            : base(stationNumber, stationType)
        {
        }

        /// <inheritdoc/>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            bool isControl = (frame & (ushort)OctobusFrameBits.C_Control) != 0;
            bool isEmergency = (frame & (ushort)OctobusFrameBits.E_Emergency) != 0;
            bool isKick = (frame & (ushort)OctobusFrameBits.K_Kick) != 0;
            bool isMultibyte = (frame & (ushort)OctobusFrameBits.M_Multibyte) != 0;

            if (isControl && !isEmergency && !isKick && !isMultibyte)
            {
                // This is an Ident message (C=1, E=0, K=0, M=0) - respond with our identity
                byte identNumber = (byte)(frame & (ushort)OctobusFrameBits.NumberMask);
                return new ushort[] { HandleIdentRequest(identNumber, sourceStation) };
            }

            if (isControl && isEmergency)
            {
                // Emergency message - acknowledge but no data response
                // Hardware typically handles these
                return null;
            }

            if (isControl && isKick)
            {
                // Kick message - acknowledge receipt
                // The kick number is in bits 5-0
                return null;
            }

            if (isControl && isMultibyte)
            {
                // SOMB (S=1) or EOMB (S=0), OMD number in bits 3-0. Only OMD 0
                // (the Octobus Test Protocol) is served here; other OMDs are
                // acked and dropped (a simple station has no message consumers).
                bool isStart = (frame & (ushort)OctobusFrameBits.S_StartStop) != 0;
                int omd = frame & 0x0F;

                if (omd == 0)
                {
                    if (isStart)
                    {
                        _testMessage.Begin(sourceStation);
                    }
                    else if (_testMessage.IsOpen)
                    {
                        // EOMB: message complete - answer via the shared responder
                        byte[] message = _testMessage.Complete();
                        AnswerTestProtocolMessage(message, _testMessage.Source);
                    }
                }
                return null;
            }

            // C=0: data byte - body of the OMD-0 message in progress, if any
            _testMessage.AddByte((byte)(frame & 0xFF));
            return null;
        }
    }
}
