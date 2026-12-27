//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// HDLC transmission mode. The card sends and receives whole frames by DMA (byte-stuffed on the line); the
    /// character-at-a-time mode through the COM5025 chip (UART) is gone, since the chip model is not part of the card.
    /// </summary>
    public enum TransmissionMode
    {
        BURST_BYTE_STUFFED
    }


    /// <summary>
    /// Transport mode for HDLC communication
    /// </summary>
    public enum TransportMode
    {
        /// <summary>Mock/In-Memory mode - No TCP traffic</summary>
        IN_MEMORY,

        /// <summary>TCP with HDLC - FLAGS (0x7E) and byte stuffing</summary>
        TCP_LEGACY,

        /// <summary>
        /// SerialModem on both machines over two cross-wired in-memory serial ports
        /// (FakeSerialLine) - the same bytes as TCP_LEGACY, through the serial transport, no real
        /// COM port. Runs on background threads like TCP, so the tests treat it like TCP.
        /// </summary>
        SERIAL_FAKE,
    }


    public enum TestModes
    {
        UART,
        IN_MEMORY,
        TCP_LEGACY
    }



    /// <summary>
    /// Test configuration for bidirectional communication
    /// </summary>
    public class TestConfiguration
    {
        public TransportMode Transport { get; set; } = TransportMode.TCP_LEGACY;
        public TransmissionMode Mode { get; set; } = TransmissionMode.BURST_BYTE_STUFFED;
        public int TestDataSize { get; set; } = 6;
        public int BufferSize { get; set; } = 512;
        public int MaxTicks { get; set; } = 100000;
        public int TestPort { get; set; } = 9951;
    }
}
