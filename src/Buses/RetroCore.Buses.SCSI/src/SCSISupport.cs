//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/lib/util/multibyte.h
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


// This file contains multiple small classes used by the SCSI classes
namespace RetroCore.Buses.SCSI
{

    // Buffered-control action codes. Lifted out of SCSIFullDevice so the
    // `Control` class below (which is referenced by the FSM's internal
    // command queue) can live in this support file without a circular
    // dependency. SCSIFullDevice consumes the same enum.
    internal enum BC
    {
        BC_MSG_OR_COMMAND,
        BC_STATUS,
        BC_MESSAGE_1,
        BC_MESSAGE_2,
        BC_DATA_IN,
        BC_DATA_OUT,
        BC_BUS_FREE
    };

    internal class sense_data
    {
        public sense_data()
        {
            invalid = false;
            deferred = false;
            filemark = false;
            eom = false;
            bad_len = false;
            sense_key = 0;
            info = 0;
            sense_key_code = 0;
        }

        internal bool invalid;
        internal bool deferred;
        internal bool filemark;
        internal bool eom;
        internal bool bad_len;
        internal byte sense_key;
        internal int info;
        internal ushort sense_key_code;
    };


    // Single buffered-control queue entry: a deferred bus action plus up to
    // two integer parameters. The FSM in SCSIFullDevice pushes/pops these
    // through a ring buffer to sequence bus phases.
    internal class Control
    {
        internal BC action;
        internal int param1, param2;

        internal void clear()
        {
            action = 0;
            param1 = param2 = 0;
        }


    };

    internal class Buffer
    {
        // Backing storage. Always assigned a non-null array by every
        // constructor; ReadByteArray may swap in a freshly sized array.
        // Initialised to an empty array so the reference is never null,
        // which keeps the indexer / byte-array helpers free of null risk.
        internal byte[] buf = Array.Empty<byte>();

        public int Length
        {
            get
            {
                // buf is always a non-null array (initialised to empty and
                // assigned by every constructor), so its Length is valid.
                // The legacy null->-1 sentinel branch is unreachable now.
                return buf.Length;
            }
        }

        public byte[] internalBuf
        {
            get
            {
                return buf;
            }
        }

        public Buffer(byte[] initialBuf)
        {
            buf = initialBuf;

        }
        public Buffer(int len)
        {
            buf = new byte[len];
        }

        public byte this[int index]
        {
            get => buf[index]; // Get the value at the specified index
            set => buf[index] = value; // Set the value at the specified index
        }

        //*** byte array operations (https://github.com/mamedev/mame/blob/master/src/lib/util/multibyte.h)
        internal void put_u16be(int pos, ushort data)
        {
            buf[pos + 0] = (byte)(data >> 8);
            buf[pos + 1] = (byte)(data >> 0);
        }


        internal void put_s32be(int pos, int data)
        {
            put_u32be(pos, (uint)data);
        }


        internal void put_u32be(int pos, uint data)
        {
            buf[pos + 0] = (byte)(data >> 24);
            buf[pos + 1] = (byte)(data >> 16);
            buf[pos + 2] = (byte)(data >> 8);
            buf[pos + 3] = (byte)(data >> 0);
        }

        internal void fill(byte data)
        {
            fill(0, this.Length, data);
        }
        internal void fill(int start, int cnt, byte data)
        {
            for (int i = start; i < cnt; i++)
            {
                buf[i + start] = data;
            }

        }
        internal void setText(int start, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                buf[i + start] = (byte)c;
            }
        }

        internal uint get_u24be(int pos)
        {
            uint val = 0;

            val |= (uint)(buf[0 + pos]) << 16;
            val |= (uint)(buf[1 + pos]) << 8;
            val |= (uint)(buf[2 + pos]) << 0;

            return val;
        }

        internal ushort get_u16be(int pos)
        {
            int val = 0;

            val |= (int)(buf[0 + pos]) << 8;
            val |= (int)(buf[1 + pos]) << 0;

            return (ushort)val;
        }


        internal int get_u32be(int pos)
        {
            int val = 0;

            val |= (int)(buf[0 + pos]) << 24;
            val |= (int)(buf[1 + pos]) << 16;
            val |= (int)(buf[2 + pos]) << 8;
            val |= (int)(buf[3 + pos]) << 0;

            return val;
        }

        internal int get_s24be(int pos)
        {
            // sign extend 24-bit value to 32 bits

            return (int)get_u24be(pos);
        }



        internal void put_u24be(int pos, uint dsize)
        {
            buf[pos + 0] = (byte)(dsize >> 16);
            buf[pos + 1] = (byte)(dsize >> 8);
            buf[pos + 2] = (byte)(dsize >> 0);
        }

        internal void CopyData(int start, int len, Buffer dest, int offset)
        {
            for (int i = 0; i < len; i++)
            {
                dest[offset + i] = buf[start + i];
            }
        }

        internal void ReadByteArray(byte[] bytes)
        {
            buf = new byte[bytes.Length];
            bytes.CopyTo(buf, 0);
        }
    }

}

