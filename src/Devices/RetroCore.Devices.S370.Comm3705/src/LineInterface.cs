//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// The line interface of a line set 1D in a type 1 line interface base: its control registers,
    /// its data buffers and the bit service trigger (SY27-0107-6 pages C-200 and C-210).
    /// </summary>
    internal sealed class LineInterface
    {
        /// <summary>The scan positions until this interface is scanned next, from each scan counter value.</summary>
        public readonly byte[] ScanDistance = new byte[96];

        /// <summary>The position in the scanner's control words.</summary>
        public readonly int Index;

        /// <summary>The line with its modem.</summary>
        public readonly CommLine Line;

        /// <summary>Data terminal ready, A register.</summary>
        public bool DataTerminalReady;

        /// <summary>External clock, A register.</summary>
        public bool ExternalClock;

        /// <summary>The selected business machine clock, A register.</summary>
        public int Oscillator;

        /// <summary>Transmit mode, B register.</summary>
        public bool TransmitMode;

        /// <summary>Request to send, B register.</summary>
        public bool RequestToSend;

        /// <summary>Send data, B register.</summary>
        public bool SendData = true;

        /// <summary>The received bit.</summary>
        public bool ReceiveBuffer = true;

        /// <summary>The bit service trigger.</summary>
        public bool BitService;

        /// <summary>A set mode waits for a scan.</summary>
        public bool SetMode;

        /// <summary>The flag character that state D repeats has been taken once.</summary>
        public bool TurnaroundTaken;

        /// <summary>When the next strobe is.</summary>
        public long Strobe = long.MaxValue;

        /// <summary>When the next scan with something to do is.</summary>
        public long Scan = long.MaxValue;

        /// <summary>Make an interface.</summary>
        /// <param name="index">Its position in the scanner's control words.</param>
        /// <param name="line">The line.</param>
        public LineInterface(int index, CommLine line)
        {
            Index = index;
            Line = line;
        }

        /// <summary>Gets the line interface base position, 0 to 5.</summary>
        public int Base => Index >> 4;

        /// <summary>Reset the A and B registers.</summary>
        public void Reset()
        {
            DataTerminalReady = false;
            ExternalClock = false;
            Oscillator = 0;
            ResetTransmit();
        }

        /// <summary>Reset the B register.</summary>
        public void ResetTransmit()
        {
            TransmitMode = false;
            RequestToSend = false;
            SendData = true;
        }
    }
}
