//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Listens to the tape output (MIC) of the Spectrum and turns what the ROM's SAVE sends into the bytes of tape
    /// blocks.
    /// </summary>
    /// <remarks>
    /// <para><b>What is recognised</b></para>
    /// A block as the ROM saves it: a pilot tone of pulses about 2168 T-states long, a sync pulse of 667 and one of
    /// 735, then two equal pulses for each bit, 855 each for a 0 and 1710 each for a 1 ("TZX format", revision 1.20,
    /// ID 11: "the default values that are used in the Spectrum ROM saving routines"). A saving routine with other
    /// pulse lengths is not recognised, and nothing is recorded for it.
    /// <para><b>Tolerance</b></para>
    /// The time of an edge is known only to the instruction that made it, so each length is taken with some room: a
    /// pilot pulse is 1850 to 2500 T-states, a sync pulse 300 to 1200, and a bit pulse counts as a 1 from 1283 on, the
    /// middle between 855 and 1710.
    /// <para><b>End of a block</b></para>
    /// A block ends when no edge has come for longer than any bit pulse lasts. Bits that do not fill a byte are
    /// dropped.
    /// </remarks>
    public sealed class TapeRecorder
    {
        // Pilot pulses that must be seen before sync pulses are looked for. The shortest pilot the ROM saves has 3223
        // pulses; 256 is enough to tell a pilot from the sound of a game and leaves room for a recording that starts late.
        private const int MinPilotPulses = 256;
        private const int PilotMin = 1850;
        private const int PilotMax = 2500;
        private const int SyncMin = 300;
        private const int SyncMax = 1200;

        // Two pulses of a bit together: below this the bit is 0 (2 x 855 = 1710), from it on 1 (2 x 1710 = 3420).
        private const int OneBitFrom = 2566;

        // No bit pulse is this long (a 1 is 1710): an edge after more than this, or no edge at all, ends the block.
        private const int LongestBitPulse = 2600;

        private readonly List<byte> _bytes = new List<byte>();
        private Phase _phase;
        private long _lastEdge = -1;
        private int _pilotPulses;
        private int _firstHalf;
        private int _bitsInByte;
        private int _currentByte;

        /// <summary>
        /// Receives the bytes of a block that has been saved.
        /// </summary>
        /// <param name="block">
        /// The bytes as they went to the tape: flag, content and checksum.
        /// </param>
        public delegate void TapeBlockRecordedHandler(byte[] block);

        /// <summary>
        /// Raised when a block has been saved and its last pulse is over.
        /// </summary>
        public event TapeBlockRecordedHandler? OnBlockRecorded;

        /// <summary>
        /// Gets a value indicating whether a pilot tone has been found and the recorder is inside a block, so that
        /// <see cref="Poll"/> must be called for its end to be seen.
        /// </summary>
        public bool IsInBlock => _phase != Phase.Pilot;

        /// <summary>
        /// Forgets everything heard so far.
        /// </summary>
        public void Reset()
        {
            _phase = Phase.Pilot;
            _lastEdge = -1;
            _pilotPulses = 0;
            _bytes.Clear();
            _bitsInByte = 0;
            _currentByte = 0;
            _firstHalf = 0;
        }

        /// <summary>
        /// Tells the recorder that the tape output changed its level.
        /// </summary>
        /// <param name="tState">
        /// The time of the change, in T-states of the machine.
        /// </param>
        public void Edge(long tState)
        {
            long since = tState - _lastEdge;
            bool first = _lastEdge < 0 || since < 0;
            _lastEdge = tState;
            if (first)
            {
                // The first edge, or a clock that started again at zero: there is no pulse to measure yet.
                CloseBlock();
                _pilotPulses = 0;
                return;
            }

            switch (_phase)
            {
                case Phase.Pilot:
                    if (since >= PilotMin && since <= PilotMax)
                    {
                        _pilotPulses++;
                    }
                    else if (_pilotPulses >= MinPilotPulses && since >= SyncMin && since <= SyncMax)
                    {
                        _phase = Phase.SecondSync;
                    }
                    else
                    {
                        _pilotPulses = 0;
                    }
                    break;

                case Phase.SecondSync:
                    if (since >= SyncMin && since <= SyncMax)
                    {
                        _phase = Phase.FirstHalf;
                        _bytes.Clear();
                        _bitsInByte = 0;
                        _currentByte = 0;
                    }
                    else
                    {
                        _phase = Phase.Pilot;
                        _pilotPulses = 0;
                    }
                    break;

                case Phase.FirstHalf:
                    if (since > LongestBitPulse)
                    {
                        // A pause and then an edge: the block was over, and this edge starts something new.
                        CloseBlock();
                        _pilotPulses = 0;
                        break;
                    }
                    _firstHalf = (int)since;
                    _phase = Phase.SecondHalf;
                    break;

                case Phase.SecondHalf:
                    if (since > LongestBitPulse)
                    {
                        CloseBlock();
                        _pilotPulses = 0;
                        break;
                    }
                    _currentByte = (_currentByte << 1) | (_firstHalf + (int)since >= OneBitFrom ? 1 : 0);
                    if (++_bitsInByte == 8)
                    {
                        _bytes.Add((byte)_currentByte);
                        _bitsInByte = 0;
                        _currentByte = 0;
                    }
                    _phase = Phase.FirstHalf;
                    break;
            }
        }

        /// <summary>
        /// Lets the recorder see that time has passed without an edge, which is how a block ends.
        /// </summary>
        /// <param name="tState">
        /// The time now, in T-states of the machine.
        /// </param>
        public void Poll(long tState)
        {
            if (_phase == Phase.Pilot) return;
            long since = tState - _lastEdge;
            if (since < 0 || since > LongestBitPulse)
            {
                CloseBlock();
                _pilotPulses = 0;
            }
        }

        private void CloseBlock()
        {
            bool hadData = _phase == Phase.FirstHalf || _phase == Phase.SecondHalf;
            _phase = Phase.Pilot;
            if (!hadData || _bytes.Count == 0) return;
            byte[] block = _bytes.ToArray();
            _bytes.Clear();
            OnBlockRecorded?.Invoke(block);
        }

        private enum Phase
        {
            Pilot = 0,
            SecondSync = 1,
            FirstHalf = 2,
            SecondHalf = 3,
        }
    }
}
