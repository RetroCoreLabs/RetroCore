//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The Octobus itself - a serial message bus connecting up to 62 stations.
    ///
    /// Octobus Protocol Version 5 reference:
    ///   ND-05.020.01 EN "ND-5000 Hardware Description", Appendix 2 (pages 330-339).
    ///
    /// Station numbers are 6 bits. Station 0 and 63 (77 octal) are illegal/reserved
    /// (see NDBusOctobus wire-format documentation). All station numbers in the ND
    /// documentation are OCTAL (1-76B = 1-62 decimal).
    ///
    /// Frame routing (verified from Appendix 2, section 2.5 "Message Format"):
    /// - When SENDING a frame to the octobus, bits 13-8 contain the DESTINATION station.
    /// - When RECEIVING a frame from the octobus, bits 13-8 contain the SOURCE station.
    /// The fabric performs this dest -> source rewrite on delivery, exactly like the
    /// real bus hardware presents frames to the receiving station.
    ///
    /// Broadcast (B=1): the destination field carries "one of six station types"
    /// (BT register, 3 bits). The actual type code assignments are NOT documented in
    /// any source we have (the DOMINO manual references an "OCTObus Protocol
    /// Specification" that has not been found). EMULATOR SIMPLIFICATION: broadcast
    /// frames are delivered to ALL registered stations except the sender. This is
    /// marked clearly so it can be corrected if the type-code table ever surfaces.
    /// </summary>
    public interface IOctobusFabric
    {
        /// <summary>Register a station on the bus. Returns false for illegal station numbers (0, 63) or duplicates.</summary>
        bool RegisterStation(IOctobusStation station);

        /// <summary>Remove a station from the bus. Returns true if the station was found and removed.</summary>
        bool UnregisterStation(byte stationNumber);

        /// <summary>Check if a station is registered at the given number.</summary>
        bool HasStation(byte stationNumber);

        /// <summary>Get the station registered at the given number, or null.</summary>
        IOctobusStation? GetStation(byte stationNumber);

        /// <summary>Get all registered station numbers (ascending order).</summary>
        List<byte> GetRegisteredStations();

        /// <summary>Number of registered stations.</summary>
        int StationCount { get; }

        /// <summary>
        /// Send one 16-bit software-format frame onto the bus.
        /// The frame carries the DESTINATION in bits 13-8; the fabric rewrites this
        /// field to <paramref name="sourceStation"/> before delivery (receive format).
        /// Returns the response frame(s) from the addressed station(s), or null when
        /// no station answered (the real bus would report Ack=00 timeout).
        /// </summary>
        ushort[]? SendFrame(byte sourceStation, ushort frame);
    }

    /// <summary>
    /// Default in-memory implementation of the octobus fabric.
    /// Uses a fixed 64-slot array (6-bit station field) - no allocations on the
    /// routing path except for the response array itself.
    /// </summary>
    public class OctobusFabric : IOctobusFabric
    {
        /// <summary>Highest legal station number (76 octal = 62 decimal). 0 and 63 are illegal.</summary>
        public const byte MaxStationNumber = 62;

        // One slot per possible 6-bit station number. Index = station number.
        private readonly IOctobusStation?[] _stations = new IOctobusStation?[64];

        // Cached count so StationCount is O(1)
        private int _stationCount;

        /// <summary>
        /// Device-level trace log (enable with DEBUGTRACE 2 &lt;dest&gt;).
        /// Station numbers are logged in octal to match the ND documentation.
        /// </summary>
        private static void Log(string message)
        {
            Logger.Log($"OctobusFabric: {message}", Logger.LogLevel.Device);
        }

        /// <inheritdoc/>
        public int StationCount => _stationCount;

        /// <inheritdoc/>
        public bool RegisterStation(IOctobusStation station)
        {
            if (station == null)
                return false;

            byte number = station.StationNumber;

            // Station 0 and 63 are illegal/reserved per the octobus protocol
            if (number == 0 || number > MaxStationNumber)
            {
#if DEBUG_DETAIL
                Log($"RegisterStation REJECTED: illegal station {Numeric.Num2Str(number)} ({station.StationType})");
#endif
                return false;
            }

            // Reject duplicate registration at the same number (caller must unregister first)
            if (_stations[number] != null)
            {
#if DEBUG_DETAIL
                Log($"RegisterStation REJECTED: station {Numeric.Num2Str(number)} already occupied by {_stations[number]!.StationType}");
#endif
                return false;
            }

            _stations[number] = station;
            _stationCount++;
#if DEBUG_DETAIL
            Log($"Station {Numeric.Num2Str(number)} registered ({station.StationType}), {_stationCount} on bus");
#endif
            return true;
        }

        /// <inheritdoc/>
        public bool UnregisterStation(byte stationNumber)
        {
            if (stationNumber > MaxStationNumber)
                return false;

            if (_stations[stationNumber] == null)
                return false;

            _stations[stationNumber] = null;
            _stationCount--;
#if DEBUG_DETAIL
            Log($"Station {Numeric.Num2Str(stationNumber)} unregistered, {_stationCount} left on bus");
#endif
            return true;
        }

        /// <inheritdoc/>
        public bool HasStation(byte stationNumber)
        {
            if (stationNumber > 63)
                return false;
            return _stations[stationNumber] != null;
        }

        /// <inheritdoc/>
        public IOctobusStation? GetStation(byte stationNumber)
        {
            if (stationNumber > 63)
                return null;
            return _stations[stationNumber];
        }

        /// <inheritdoc/>
        public List<byte> GetRegisteredStations()
        {
            List<byte> result = new List<byte>(_stationCount);
            for (int i = 0; i < _stations.Length; i++)
            {
                if (_stations[i] != null)
                    result.Add((byte)i);
            }
            return result;
        }

        /// <inheritdoc/>
        public ushort[]? SendFrame(byte sourceStation, ushort frame)
        {
            int destination = (frame >> 8) & 0x3F;
            bool broadcast = (frame & (ushort)OctobusFrameBits.B_Broadcast) != 0;

            // Rewrite bits 13-8 from destination to source before delivery:
            // "When receiving a frame from octobus, this field contains source
            //  station number" (ND-05.020.01, Appendix 2 section 2.5).
            ushort deliveryFrame = (ushort)((frame & 0xC0FF) | ((sourceStation & 0x3F) << 8));

            if (!broadcast)
            {
                // Unicast: station 0 is illegal, missing station = timeout (Ack=00)
                if (destination == 0 || destination > MaxStationNumber)
                {
#if DEBUG_DETAIL
                    Log($"SendFrame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: illegal destination {Numeric.Num2Str((ushort)destination)} - timeout");
#endif
                    return null;
                }

                IOctobusStation? station = _stations[destination];
                if (station == null)
                {
#if DEBUG_DETAIL
                    Log($"SendFrame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)} to {Numeric.Num2Str((ushort)destination)}: no station - timeout (Ack=00)");
#endif
                    return null;
                }

#if DEBUG_DETAIL
                Log($"SendFrame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)} to {Numeric.Num2Str((ushort)destination)} ({station.StationType}), delivery={Numeric.Num2Str(deliveryFrame)}");
#endif
                ushort[]? reply = station.HandleFrame(deliveryFrame, sourceStation);
#if DEBUG_DETAIL
                Log(reply == null
                    ? $"SendFrame to {Numeric.Num2Str((ushort)destination)}: accepted, no response frames"
                    : $"SendFrame to {Numeric.Num2Str((ushort)destination)}: {reply.Length} response frame(s), first={Numeric.Num2Str(reply.Length > 0 ? reply[0] : (ushort)0)}");
#endif
                return reply;
            }

            // Broadcast (B=1). EMULATOR SIMPLIFICATION: the real bus matches the
            // destination field against the 3-bit broadcast TYPE (BT register).
            // The type code table is not documented anywhere we have found, so we
            // deliver to every registered station except the sender.
#if DEBUG_DETAIL
            Log($"SendFrame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: BROADCAST to all {_stationCount} station(s) (type-code matching not modelled)");
#endif
            List<ushort> collected = new List<ushort>();
            for (int i = 1; i <= MaxStationNumber; i++)
            {
                if (i == sourceStation)
                    continue;

                IOctobusStation? station = _stations[i];
                if (station == null)
                    continue;

                ushort[]? responses = station.HandleFrame(deliveryFrame, sourceStation);
                if (responses != null)
                {
                    for (int r = 0; r < responses.Length; r++)
                        collected.Add(responses[r]);
                }
            }

            if (collected.Count == 0)
            {
#if DEBUG_DETAIL
                Log("Broadcast: no responses collected");
#endif
                return null;
            }

#if DEBUG_DETAIL
            Log($"Broadcast: {collected.Count} response frame(s) collected");
#endif

            // Manual array copy (no LINQ per project rules)
            ushort[] resultArray = new ushort[collected.Count];
            for (int i = 0; i < collected.Count; i++)
                resultArray[i] = collected[i];
            return resultArray;
        }
    }
}
