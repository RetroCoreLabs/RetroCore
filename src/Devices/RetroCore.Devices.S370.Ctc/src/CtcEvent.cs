//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>What a <see cref="CtcEvent"/> is. The numbers are the message types on the wire (README "Wire protocol").</summary>
    internal enum CtcEventKind : byte
    {
        /// <summary>The adapter adds status for this side (attention, device end) and raises it.</summary>
        AddStatus = 0x10,

        /// <summary>An attention not yet given to the program is withdrawn (the commands matched first).</summary>
        CancelAttention = 0x11,

        /// <summary>The operation this side is waiting in ends with the given status.</summary>
        EndOperation = 0x12,

        /// <summary>A read and a write matched: the data transfer starts; this side is the writer or the reader.</summary>
        StartTransfer = 0x13,

        /// <summary>Data transfer, reader to writer: send the next byte.</summary>
        Next = 0x20,

        /// <summary>Data transfer, writer to reader: one byte.</summary>
        Byte = 0x21,

        /// <summary>Data transfer, writer to reader: the writing channel has no more data.</summary>
        WriterEnd = 0x22,

        /// <summary>Data transfer, reader to writer: the reading channel takes no more data.</summary>
        ReaderEnd = 0x23,

        /// <summary>
        /// Never on the wire: queued by the Y side itself when a new connection comes up, ahead of
        /// anything the X side sends on it, so the count of adapter events carried out starts
        /// again from zero exactly where the X side's count does.
        /// </summary>
        LinkReset = 0xF0,
    }

    /// <summary>One thing that happens to one side, queued and carried out on that side's machine thread.</summary>
    internal readonly struct CtcEvent
    {
        /// <summary>StartTransfer value bit: this side is the writer.</summary>
        public const int StartWriter = 0x01;

        /// <summary>StartTransfer value bit: the adapter is in high-speed data mode (two bytes taken ahead, GA22-6983-0 page 13 note).</summary>
        public const int StartHighSpeed = 0x02;

        /// <summary>Make an event.</summary>
        /// <param name="kind">What it is.</param>
        /// <param name="status">The status (AddStatus, EndOperation).</param>
        /// <param name="value">The attention number (AddStatus, CancelAttention), the start-transfer bits (StartTransfer: <see cref="StartWriter"/>, <see cref="StartHighSpeed"/>), or the data byte (Byte).</param>
        public CtcEvent(CtcEventKind kind, S370UnitStatus status, int value)
        {
            Kind = kind;
            Status = status;
            Value = value;
        }

        /// <summary>Gets what it is.</summary>
        public CtcEventKind Kind { get; }

        /// <summary>Gets the status.</summary>
        public S370UnitStatus Status { get; }

        /// <summary>Gets the number that goes with it.</summary>
        public int Value { get; }
    }

    /// <summary>Where the adapter's events for one side go: that side's own queue, or the link to the other machine.</summary>
    internal interface ICtcEventSink
    {
        /// <summary>Hand over an event.</summary>
        /// <param name="e">The event.</param>
        /// <returns>False when it could not be handed over (the link is down).</returns>
        bool Post(in CtcEvent e);
    }

    /// <summary>The adapter's answer to one command at initial selection.</summary>
    internal readonly struct CtcSelectAnswer
    {
        /// <summary>Make the answer.</summary>
        /// <param name="status">The initial status.</param>
        /// <param name="kind">The decoded command.</param>
        /// <param name="data">The byte a sense command sends.</param>
        /// <param name="presentedAttention">The attention number given to the program with this status, 0 for none.</param>
        public CtcSelectAnswer(S370UnitStatus status, CtcCommandKind kind, byte data, int presentedAttention)
        {
            Status = status;
            Kind = kind;
            Data = data;
            PresentedAttention = presentedAttention;
            NotOperational = false;
        }

        /// <summary>Make a no-response answer.</summary>
        /// <param name="kind">The decoded command.</param>
        private CtcSelectAnswer(CtcCommandKind kind)
        {
            Status = S370UnitStatus.None;
            Kind = kind;
            Data = 0;
            PresentedAttention = 0;
            NotOperational = true;
        }

        /// <summary>Gets the initial status.</summary>
        public S370UnitStatus Status { get; }

        /// <summary>Gets the decoded command.</summary>
        public CtcCommandKind Kind { get; }

        /// <summary>Gets the byte a sense command sends.</summary>
        public byte Data { get; }

        /// <summary>Gets the attention number given with this status, 0 for none.</summary>
        public int PresentedAttention { get; }

        /// <summary>
        /// Gets a value indicating whether the adapter did not respond to its address: it is
        /// offline to this side (I/O interface switch, page 11), so the channel should see
        /// "device not operational" (GA22-7000-4 page 193).
        /// </summary>
        public bool NotOperational { get; }

        /// <summary>Make the answer of an adapter that does not respond to its address at all (page 11, offline to the Y side).</summary>
        /// <param name="kind">The decoded command.</param>
        /// <returns>The answer, with <see cref="NotOperational"/> true.</returns>
        public static CtcSelectAnswer NoResponse(CtcCommandKind kind) => new CtcSelectAnswer(kind);
    }
}
