//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>What is at the far end of a line.</summary>
    public enum CommLineStationKind
    {
        /// <summary>Nothing.</summary>
        None,

        /// <summary>An IBM 3274 as SDLC secondary station.</summary>
        Ibm3274,

        /// <summary>A connection over TCP: the line's bits and request to send as records.</summary>
        Tcp,

        /// <summary>
        /// A connection over TCP for an SDLC line: each frame the line carries goes as one HDLC frame,
        /// byte-stuffed (RetroIO.Protocols.Hdlc), as nd100x --hdlc and the HDLC gateway send them
        /// (<see cref="HdlcFrameStation"/>).
        /// </summary>
        Hdlc,
    }

    /// <summary>The settings of one line. The defaults are chosen values.</summary>
    public sealed class CommLineSettings
    {
        /// <summary>Gets the speed of the modem's clock.</summary>
        public int BitsPerSecond { get; init; } = 9600;

        /// <summary>
        /// Gets the speed in thousandths of a bit a second, for a speed that is no whole number
        /// (the 2741's 134.5 bits a second is 134500); 0, the default, takes
        /// <see cref="BitsPerSecond"/>.
        /// </summary>
        public long MilliBitsPerSecond { get; init; }

        /// <summary>Gets the speed the line's clock runs at, in thousandths of a bit a second.</summary>
        public long ClockMilliBitsPerSecond => MilliBitsPerSecond > 0 ? MilliBitsPerSecond : BitsPerSecond * 1000L;

        /// <summary>Gets a value indicating whether the line is switched (dialled), not leased.</summary>
        public bool Switched { get; init; }

        /// <summary>Gets the time from request to send to clear to send, at both ends.</summary>
        public long TurnaroundNanoseconds { get; init; } = 10_000_000;

        /// <summary>Gets what is at the far end.</summary>
        public CommLineStationKind Station { get; init; }

        /// <summary>Gets the SDLC address of the 3274.</summary>
        public byte StationAddress { get; init; } = 0xC1;

        /// <summary>Gets the 3274's terminal identification, 20 bits.</summary>
        public uint TerminalId { get; init; }

        /// <summary>Gets a value indicating whether the 3274, or the line of an HDLC far end, uses NRZI.</summary>
        public bool Nrzi { get; init; }

        /// <summary>
        /// Gets how many display logical units (LU type 2, local addresses 2 and up) the 3274 has
        /// on its SNA side; 0 leaves the SNA side out, and the first information frame stops the
        /// station. 1 to 32 (GA23-0061-2 chapter 5: LU addresses 2 to 33).
        /// </summary>
        public int Units { get; init; }

        /// <summary>Gets the 3278 model of every display behind the 3274: 2 (24 x 80), 3 (32 x 80), 4 (43 x 80) or 5 (27 x 132).</summary>
        public int DisplayModel { get; init; } = 2;

        /// <summary>Gets the address the TCP connection listens on.</summary>
        public string ListenAddress { get; init; } = "127.0.0.1";

        /// <summary>Gets the port the TCP connection listens on; 0 takes a free one.</summary>
        public int Port { get; init; }

        /// <summary>
        /// Gets the host (a name or an address) the TCP connection calls, in place of listening; null,
        /// the default, listens. It calls again every second while the far end is not there.
        /// </summary>
        public string? CallHost { get; init; }

        /// <summary>Gets the port the TCP connection calls, with <see cref="CallHost"/>.</summary>
        public int CallPort { get; init; }

        /// <summary>Gets a far end the caller made, in place of <see cref="Station"/>; or null.</summary>
        public ILineStation? FarEnd { get; init; }

        /// <summary>Make the line's far end.</summary>
        /// <returns>The station, or null for none.</returns>
        public ILineStation? CreateStation()
        {
            if (FarEnd != null) return FarEnd;
            switch (Station)
            {
                case CommLineStationKind.Ibm3274:
                    Ibm3274SdlcStation station = new Ibm3274SdlcStation(this);
                    if (Units > 0) station.Sna = new Ibm3274Sna(station, Units, DisplayModel);
                    return station;
                case CommLineStationKind.Tcp: return new TcpLineStation(this);
                case CommLineStationKind.Hdlc: return new HdlcFrameStation(this);
                default: return null;
            }
        }
    }
}
