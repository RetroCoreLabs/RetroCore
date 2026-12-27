//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// One ND HDLC card (thumbwheel 1, IOX 1640, ident 150) with its own ND memory, driven only
    /// through IOX, IDENT and that memory, in the order SINTRAN K was measured to use.
    /// </summary>
    /// <remarks>
    /// The order and every recorded value come from DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md
    /// section 2 (measured on nd100x running SINTRAN K, BIGDISK0-K-100.IMG) and from nd100x
    /// tests/test_hdlc_loki_interop.c, which replays the same recording: parameter block at
    /// 0121376 (mode, sync, length 0, displacements 0, maximum receive block 001160 bytes), a
    /// receive ring of 48 empty blocks at 0121416 ending in a new-list pointer, receive blocks in
    /// bank 5, the send list at 0152221 in bank 4.
    ///
    /// All ND values are octal, as in the recording. C# has no octal literals, so they are written
    /// as strings and converted by <see cref="Oct"/>.
    ///
    /// Memory is one flat array of 2^20 words: a 4-bit bank above a 16-bit address, as the card's
    /// DMA address (bank bits from IOX+17, low address from IOX+15) and its block descriptions
    /// (most significant address word, least significant address word) give it.
    /// </remarks>
    internal sealed class HdlcSintranRig : IDisposable
    {
        // ---- IOX offsets (octal), card at 1640 --------------------------------------------------
        public const int RRDR = 0;   // read receiver data register (programmed I/O)
        public const int WPCR = 1;   // write parameter control (chip mode)
        public const int RRSR = 2;   // read receiver status register
        public const int WSAR = 3;   // write sync/address register
        public const int RCHL = 4;   // read character length (the "WRITE_CharacterLength" offset)
        public const int WTDR = 5;   // write transmitter data register (programmed I/O)
        public const int RTSR = 6;   // read transmitter status/control register
        public const int WTCR = 7;   // write transmitter control register
        public const int RRTS = 8;   // 010: read receiver transfer status
        public const int WRTC = 9;   // 011: write receiver transfer control
        public const int RTTS = 10;  // 012: read transmitter transfer status
        public const int WTTC = 11;  // 013: write transmitter transfer control
        public const int RDMA = 12;  // 014: read DMA address
        public const int WDMA = 13;  // 015: write DMA address
        public const int RDCR = 14;  // 016: read DMA command
        public const int WDCR = 15;  // 017: write DMA command

        // ---- Bits (octal) -----------------------------------------------------------------------
        public static readonly ushort RsFrameEnd = Oct16("1000");
        public static readonly ushort RsListEmpty = Oct16("4000");
        public static readonly ushort RsOverrun = Oct16("100000");
        public static readonly ushort TsFinished = Oct16("4000");

        // ---- Block keys (octal) -----------------------------------------------------------------
        public static readonly ushort KeyMask = Oct16("3400");
        public static readonly ushort KeyEmptyRx = Oct16("1000");
        public static readonly ushort KeyFullRx = Oct16("1400");
        public static readonly ushort KeyToSend = Oct16("2000");
        public static readonly ushort KeySent = Oct16("2400");
        public static readonly ushort KeyNewList = Oct16("3000");
        public const ushort KeyRsom = 1;
        public const ushort KeyReom = 2;

        // ---- The recorded SINTRAN K layout -----------------------------------------------------
        public static readonly uint RecParam = Oct("121376");
        public static readonly ushort RecMaxRxBlock = Oct16("1160"); // 624 bytes
        public const ushort RecDispl1 = 0;
        public const ushort RecDispl2 = 0;
        public static readonly uint RxList = Oct("121416");          // bank 0
        public const uint RxRing = 48;                                // empty blocks, then a new-list pointer
        public static readonly uint RxBufBase = Bank(5);              // the recording's receive blocks were in bank 5
        public static readonly uint RxBufWords = (uint)((Oct16("1160") + 1) / 2);
        public static readonly uint TxList = Oct("152221");           // in bank 4
        public const uint TxBank = 4;
        public static readonly uint TxData = Bank(TxBank) + Oct("160000");

        /// <summary>Largest frame nd100x and LOKI take: 1024-byte receive buffer including the 2 CRC bytes.</summary>
        public const int MaxFrame = 1022;

        /// <summary>Ident code of thumbwheel 1 (octal 150).</summary>
        public static readonly ushort IdentCode = Oct16("150");

        public const int MemWords = 1 << 20;

        private readonly ushort[] mem = new ushort[MemWords];

        /// <param name="name">Name used in assert messages ("A", "B").</param>
        /// <param name="proxy">The card's line string, as in the machine configuration:
        /// "CLIENT;host;port", "SERVER;host;port", or "" for no line.</param>
        /// <param name="modem">Optional modem to use instead of the one the card makes itself.</param>
        public HdlcSintranRig(string name, string proxy, IModem? modem = null)
        {
            Name = name;
            Card = new NDBusHDLC(1, proxy, modem: modem);
            Card.OnReadWordByVirtualAddress += ReadWord;
            Card.OnWriteWordByVirtualAddress += WriteWord;
        }

        /// <summary>Name used in assert messages.</summary>
        public string Name { get; }

        /// <summary>The card under test.</summary>
        public NDBusHDLC Card { get; }

        /// <summary>The card's ND memory, word addressed (bank &lt;&lt; 16 | address).</summary>
        public ushort[] Mem => mem;

        /// <summary>How many words the card wrote by DMA (to see that a step wrote nothing).</summary>
        public int DmaWrites { get; private set; }

        public static uint Oct(string octal) => Convert.ToUInt32(octal, 8);

        public static ushort Oct16(string octal) => Convert.ToUInt16(octal, 8);

        public static uint Bank(uint bank) => bank << 16;

        /// <summary>An octal string of a value, six digits, as SINTRAN listings print them.</summary>
        public static string O(int value) => Convert.ToString(value & 0xFFFF, 8).PadLeft(6, '0');

        public ushort Rd(int reg) => Card.Read(reg);

        public void Wr(int reg, ushort value) => Card.Write(reg, value);

        public ushort Ident(int level) => Card.Identify((ushort)level);

        public bool Level(int level) => ((Card.InterruptBits >> level) & 1) != 0;

        public void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                Card.Clock();
            }
        }

        public void PutEntry(uint at, ushort key, ushort count, uint address)
        {
            mem[at & (MemWords - 1)] = key;
            mem[(at + 1) & (MemWords - 1)] = count;
            mem[(at + 2) & (MemWords - 1)] = (ushort)((address >> 16) & 0xFF);
            mem[(at + 3) & (MemWords - 1)] = (ushort)(address & 0xFFFF);
        }

        public uint EntryAddress(uint at) =>
            ((uint)(mem[(at + 2) & (MemWords - 1)] & 0xFF) << 16) | mem[(at + 3) & (MemWords - 1)];

        /// <summary>Byte <paramref name="index"/> of a byte string at a word address (high byte of a word first).</summary>
        public byte MemByte(uint wordAddress, uint index)
        {
            ushort w = mem[(wordAddress + index / 2) & (MemWords - 1)];
            return (index % 2) == 0 ? (byte)(w >> 8) : (byte)(w & 0xFF);
        }

        public void PutBytes(uint wordAddress, ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                uint a = (uint)((wordAddress + i / 2) & (MemWords - 1));
                if ((i % 2) == 0)
                {
                    mem[a] = (ushort)((mem[a] & 0x00FF) | (data[i] << 8));
                }
                else
                {
                    mem[a] = (ushort)((mem[a] & 0xFF00) | data[i]);
                }
            }
        }

        // ---- SINTRAN K's recorded sequences ----------------------------------------------------

        /// <summary>
        /// Section 2 "Start-up", steps 1 to 12. Returns the value the first IOX+10 read gave
        /// (recorded on nd100x: 000140).
        /// </summary>
        public ushort SintranStartUp()
        {
            mem[RecParam + 0] = 0;              // parameter control (mode)
            mem[RecParam + 1] = 0;              // sync/address
            mem[RecParam + 2] = 0;              // character length
            mem[RecParam + 3] = RecDispl1;
            mem[RecParam + 4] = RecDispl2;
            mem[RecParam + 5] = RecMaxRxBlock;
            mem[RecParam + 6] = 0;              // the card writes the checksum 0102164 back here

            ushort first = Rd(RRTS);            // 1
            Wr(WSAR, Oct16("20"));              // 2
            Wr(WTCR, Oct16("20"));              // 3
            Wr(WTTC, Oct16("20"));              // 4
            Wr(WDCR, Oct16("20"));              // 5  DEVICE CLEAR
            Wr(WTCR, Oct16("2"));               // 6
            Wr(WRTC, Oct16("100"));             // 7  DTR
            Wr(WRTC, Oct16("140"));             // 8  DTR + device clear / maintenance
            Wr(WDCR, Oct16("140"));             // 9  DEVICE CLEAR
            Wr(WRTC, Oct16("100"));             // 10 DTR
            Wr(WDMA, (ushort)RecParam);         // 11 INITIALIZE
            Wr(WDCR, Oct16("400"));
            return first;                       // step 12 (+16) is read by the caller
        }

        /// <summary>
        /// Section 2 "Receiver set-up" up to (not including) the 001734 write: a ring of 48 empty
        /// blocks ending in a new-list pointer, then +11 = 000100, +15 = list, +17 = 001000.
        /// </summary>
        public void SintranReceiverStart()
        {
            for (uint i = 0; i < RxRing; i++)
            {
                PutEntry(RxList + i * 4, KeyEmptyRx, 0, RxBufBase + i * RxBufWords);
            }
            PutEntry(RxList + RxRing * 4, KeyNewList, 0, RxList);
            RxCursor = 0;

            Wr(WRTC, Oct16("100"));
            Wr(WDMA, (ushort)RxList);
            Wr(WDCR, Oct16("1000"));            // RECEIVER START, bank 0
        }

        /// <summary>Next receive ring entry SINTRAN looks at.</summary>
        public uint RxCursor { get; private set; }

        /// <summary>
        /// Section 2 "Each send": one frame put in a send list in bank 4 (in blocks of at most
        /// <paramref name="split"/> bytes, RSOM on the first, REOM on the last), then
        /// +11 = 001734, +15 = list, +17 = 002004. The caller reads +16 and writes +13 = 001134.
        /// </summary>
        /// <returns>The low key bits (RSOM/REOM) of each list entry, to check the written-back keys.</returns>
        public ushort[] SintranPutSendList(ReadOnlySpan<byte> payload, int split)
        {
            var lows = new List<ushort>();
            uint data = TxData;
            int e = 0;
            int len = payload.Length;
            for (int off = 0; off < len; off += split)
            {
                int n = Math.Min(split, len - off);
                ushort low = 0;
                if (off == 0) low |= KeyRsom;
                if (off + n == len) low |= KeyReom;
                PutBytes(data, payload.Slice(off, n));
                PutEntry(Bank(TxBank) + TxList + (uint)e * 4, (ushort)(KeyToSend | low), (ushort)n, data);
                lows.Add(low);
                e++;
                data += (uint)((n + 1) / 2);
            }
            mem[Bank(TxBank) + TxList + (uint)e * 4] = 0; // end of list

            Wr(WRTC, Oct16("1734"));
            Wr(WDMA, (ushort)TxList);
            Wr(WDCR, (ushort)(Oct16("2000") | TxBank)); // TRANSMITTER START, bank 4
            return lows.ToArray();
        }

        /// <summary>Key written back into send list entry <paramref name="entry"/>.</summary>
        public ushort SendKey(int entry) => mem[Bank(TxBank) + TxList + (uint)entry * 4];

        /// <summary>
        /// Take the next complete frame from the receive ring the way SINTRAN does: consecutive
        /// full blocks up to the one with REOM, bytes read through each block's byte count and
        /// displacement, every block given back as empty. Returns null if no complete frame is
        /// waiting. <paramref name="keys"/> gets the keys the card wrote into the frame's blocks.
        /// </summary>
        public byte[]? TakeFrame(List<ushort> keys)
        {
            uint idx = RxCursor;
            uint nblocks = 0;
            bool complete = false;
            while (nblocks < RxRing)
            {
                ushort key = mem[RxList + idx * 4];
                if ((key & KeyMask) != KeyFullRx)
                {
                    break;
                }
                nblocks++;
                if ((key & KeyReom) != 0)
                {
                    complete = true;
                    break;
                }
                idx = (idx + 1) % RxRing;
            }
            if (!complete)
            {
                return null;
            }

            var bytes = new List<byte>(MaxFrame);
            idx = RxCursor;
            for (uint k = 0; k < nblocks; k++)
            {
                uint at = RxList + idx * 4;
                keys.Add(mem[at]);
                uint displ = k == 0 ? RecDispl1 : RecDispl2;
                uint count = mem[at + 1];
                uint buf = EntryAddress(at);
                for (uint i = 0; i < count; i++)
                {
                    bytes.Add(MemByte(buf, displ + i));
                }
                // SINTRAN gives the block back.
                PutEntry(at, KeyEmptyRx, 0, RxBufBase + idx * RxBufWords);
                idx = (idx + 1) % RxRing;
            }
            RxCursor = idx;
            return bytes.ToArray();
        }

        public void Dispose()
        {
            Card.OnReadWordByVirtualAddress -= ReadWord;
            Card.OnWriteWordByVirtualAddress -= WriteWord;
            Card.Modem?.Dispose();
        }

        private void ReadWord(uint address, out int data)
        {
            data = mem[address & (MemWords - 1)];
        }

        private void WriteWord(uint address, ushort data)
        {
            mem[address & (MemWords - 1)] = data;
            DmaWrites++;
        }
    }
}
