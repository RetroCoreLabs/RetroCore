//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Text;


namespace RetroCore.Buses.NDBus.Network
{
    public class HDLCFrame
    {


        /// <summary>
        /// Enumeration representing the state of an HDLC frame while being received.
        /// </summary>
        public enum HDLCReceiveState
        {
            HDLC_STATE_IDLE,           // Waiting for the start of a frame
            HDLC_STATE_FLAG_DETECTED,  // Detected the HDLC start flag (0x7E)
            HDLC_WAITING_FOR_SYN2,     // CCP/BISYNC
            HDLC_STATE_RECEIVING_DATA, // Receiving the data portion of the frame
            HDLC_STATE_CRC_CALC,       // Calculating/Verifying the CRC
            HDLC_STATE_FRAME_COMPLETE, // Frame fully received. 'FCSValid' will say if the frame CRC is valid
        }


        /// <summary>
        /// FCS (Frame Check Sequence) table for CRC-16-CCITT calculation.
        /// </summary>
        private readonly ushort[] _hdlcFcsTable = new ushort[256] {
        0x0000, 0x1189, 0x2312, 0x329b, 0x4624, 0x57ad, 0x6536, 0x74bf,
        0x8c48, 0x9dc1, 0xaf5a, 0xbed3, 0xca6c, 0xdbe5, 0xe97e, 0xf8f7,
        0x1081, 0x0108, 0x3393, 0x221a, 0x56a5, 0x472c, 0x75b7, 0x643e,
        0x9cc9, 0x8d40, 0xbfdb, 0xae52, 0xdaed, 0xcb64, 0xf9ff, 0xe876,
        0x2102, 0x308b, 0x0210, 0x1399, 0x6726, 0x76af, 0x4434, 0x55bd,
        0xad4a, 0xbcc3, 0x8e58, 0x9fd1, 0xeb6e, 0xfae7, 0xc87c, 0xd9f5,
        0x3183, 0x200a, 0x1291, 0x0318, 0x77a7, 0x662e, 0x54b5, 0x453c,
        0xbdcb, 0xac42, 0x9ed9, 0x8f50, 0xfbef, 0xea66, 0xd8fd, 0xc974,
        0x4204, 0x538d, 0x6116, 0x709f, 0x0420, 0x15a9, 0x2732, 0x36bb,
        0xce4c, 0xdfc5, 0xed5e, 0xfcd7, 0x8868, 0x99e1, 0xab7a, 0xbaf3,
        0x5285, 0x430c, 0x7197, 0x601e, 0x14a1, 0x0528, 0x37b3, 0x263a,
        0xdecd, 0xcf44, 0xfddf, 0xec56, 0x98e9, 0x8960, 0xbbfb, 0xaa72,
        0x6306, 0x728f, 0x4014, 0x519d, 0x2522, 0x34ab, 0x0630, 0x17b9,
        0xef4e, 0xfec7, 0xcc5c, 0xddd5, 0xa96a, 0xb8e3, 0x8a78, 0x9bf1,
        0x7387, 0x620e, 0x5095, 0x411c, 0x35a3, 0x242a, 0x16b1, 0x0738,
        0xffcf, 0xee46, 0xdcdd, 0xcd54, 0xb9eb, 0xa862, 0x9af9, 0x8b70,
        0x8408, 0x9581, 0xa71a, 0xb693, 0xc22c, 0xd3a5, 0xe13e, 0xf0b7,
        0x0840, 0x19c9, 0x2b52, 0x3adb, 0x4e64, 0x5fed, 0x6d76, 0x7cff,
        0x9489, 0x8500, 0xb79b, 0xa612, 0xd2ad, 0xc324, 0xf1bf, 0xe036,
        0x18c1, 0x0948, 0x3bd3, 0x2a5a, 0x5ee5, 0x4f6c, 0x7df7, 0x6c7e,
        0xa50a, 0xb483, 0x8618, 0x9791, 0xe32e, 0xf2a7, 0xc03c, 0xd1b5,
        0x2942, 0x38cb, 0x0a50, 0x1bd9, 0x6f66, 0x7eef, 0x4c74, 0x5dfd,
        0xb58b, 0xa402, 0x9699, 0x8710, 0xf3af, 0xe226, 0xd0bd, 0xc134,
        0x39c3, 0x284a, 0x1ad1, 0x0b58, 0x7fe7, 0x6e6e, 0x5cf5, 0x4d7c,
        0xc60c, 0xd785, 0xe51e, 0xf497, 0x8028, 0x91a1, 0xa33a, 0xb2b3,
        0x4a44, 0x5bcd, 0x6956, 0x78df, 0x0c60, 0x1de9, 0x2f72, 0x3efb,
        0xd68d, 0xc704, 0xf59f, 0xe416, 0x90a9, 0x8120, 0xb3bb, 0xa232,
        0x5ac5, 0x4b4c, 0x79d7, 0x685e, 0x1ce1, 0x0d68, 0x3ff3, 0x2e7a,
        0xe70e, 0xf687, 0xc41c, 0xd595, 0xa12a, 0xb0a3, 0x8238, 0x93b1,
        0x6b46, 0x7acf, 0x4854, 0x59dd, 0x2d62, 0x3ceb, 0x0e70, 0x1ff9,
        0xf78f, 0xe606, 0xd49d, 0xc514, 0xb1ab, 0xa022, 0x92b9, 0x8330,
        0x7bc7, 0x6a4e, 0x58d5, 0x495c, 0x3de3, 0x2c6a, 0x1ef1, 0x0f78
    };


        //const ushort HDLC_MAX_FRAME_LENGTH = 128;
        const ushort HDLC_MAX_FRAME_LENGTH = 1024;
        const ushort HDLC_INPUT_BUFFER_SIZE = HDLC_MAX_FRAME_LENGTH;
        public const ushort HDLC_CRCINIT = (0xffff);
        public const ushort HDLC_CRCGOOD = (0xf0b8);


        /// <summary>
        /// The HDLC frame delimiter byte (01111110), used to indicate the beginning and end of a frame.
        /// This byte sequence is critical for establishing synchronization between sender and receiver
        /// in HDLC communication protocols, ensuring data integrity and framing accuracy.
        /// </summary>
        public const byte FLAG = 0x7E;

        /// <summary>
        /// Defines the Escape Octet used to flag data octets that might be interpreted as control octets
        /// (like the Frame Boundary Octet). Its binary representation is 01111101, equivalent to hexadecimal 0x7D.
        /// </summary>
        public const byte ESCAPE = 0x7D;

        /// <summary>
        /// Specifies the value used to invert bit 5 of a data octet when it is being escaped.
        /// This value, 0x20 in hexadecimal, corresponds to the binary representation 00100000.
        /// </summary>
        public const byte ESCAPE_MASK = 0x20;


        /// <summary>
        /// Represents the HDLC frame abort sequence (11111111), used to signal an abnormal termination of a frame.
        /// This sequence is utilized within the HDLC protocol to indicate that the frame currently being transmitted is to be aborted.
        /// 
        /// 7 or more contiguous 1's
        /// </summary>
        public const byte ABORT = 0xFF; // Abort frame, used to indicate an error or interruption in the communication.

        /// <summary>
        /// CCITT valid CRC for a frame.
        /// </summary>
        public const ushort CCITT_ValidCrc = 0xF0B8;

        // Buffer to hold the HDLC frame data (which is BYTE-STUFFED)
        private List<byte> _buffer = new();
        private byte prevByte = 0x00;
        private bool _expectingEscapedByte = false;

        /// <summary>
        /// Byte buffer to hold a complete decoded HDLC frame (without FLAG and ESCAPE bytes).
        /// </summary>
        // Made once per frame object; Clear() empties it instead of allocating a new one for every frame.
        readonly byte[] hdlc_msg = new byte[HDLC_INPUT_BUFFER_SIZE];


        ushort crc16;
        ushort received_crc;

        byte msg_now, msg_received;

        byte protocol_flag = FLAG;
        int bitCount = 0;
        byte frameByte = 0;
        ushort msg_ptr = 0;
        int oneCounter = 0;
        int frameCount = 0;
        bool isFlag = false;


        public HDLCReceiveState ReceiveState { get; internal set; } = HDLCReceiveState.HDLC_STATE_IDLE;

        /// <summary>
        /// Is the FCS valid for the this frame
        /// </summary>
        public bool FCSValid { get; internal set; }

        /// <summary>
        /// The frame being received had more than <see cref="HDLC_MAX_FRAME_LENGTH"/> bytes
        /// (payload and FCS). The bytes past the limit were not kept; the frame ends at its
        /// closing flag as usual, with <see cref="FCSValid"/> false, and is to be dropped and counted.
        /// </summary>
        public bool TooLong { get; private set; }


        public HDLCFrame()
        {
            Clear();
        }

        public void Clear()
        {
            Array.Clear(hdlc_msg, 0, HDLC_INPUT_BUFFER_SIZE);

            crc16 = 0xFFFF; // Start with all 1's
            received_crc = 0;
            msg_now = 0;
            msg_received = 0;

            bitCount = 0;
            frameByte = 0;
            msg_ptr = 0;
            frameCount = 0;
            isFlag = false;
            _expectingEscapedByte = false;
            ReceiveState = HDLCReceiveState.HDLC_STATE_IDLE;
            _buffer.Clear();
            TooLong = false;
            prevByte = 0x00; // Reset prevByte to prevent consecutive flag detection between frames

            FCSValid = false;
        }

        /// <summary>
        /// Start the next received frame after one has ended on its closing flag. That flag may also be the next
        /// frame's opening flag: RFC 1662 section 3.1, "only one Flag Sequence is required between two frames". So
        /// the receiver goes straight to receiving data, as if it had just seen an opening flag, instead of back to
        /// waiting for one (which <see cref="Clear"/> does, and which lost the second of two frames sharing a flag).
        /// A second flag right after it is the usual separate opening flag, and is skipped as a repeated flag.
        /// </summary>
        public void StartNextFrame()
        {
            Clear();
            ReceiveState = HDLCReceiveState.HDLC_STATE_RECEIVING_DATA;
            prevByte = FLAG;
        }

        /// <summary>
        /// Iterate the CRC calculation with a new byte.
        /// </summary>
        /// <param name="crc"></param>
        /// <param name="b"></param>
        /// <returns></returns>
        private ushort CrcIteration(ushort crc, byte b)
        {
            return (ushort)((crc >> 8) ^ _hdlcFcsTable[(crc ^ b) & 0xff]);
        }


        /// <summary>
        /// Write a byte to the HDLC frame buffer and optionally calculate the CRC.
        /// Used for creating HDLC frames for sending
        /// </summary>
        /// <param name="data"></param>
        /// <param name="calcCrc"></param>
        public void RawWrite(byte data, bool calcCrc)
        {
            if (msg_ptr >= HDLC_MAX_FRAME_LENGTH)
            {
                throw new InvalidOperationException($"HDLC frame exceeds maximum length of {HDLC_MAX_FRAME_LENGTH} bytes");
            }

            hdlc_msg[msg_ptr++] = data;
            if (calcCrc)
            {
                crc16 = CrcIteration(crc16, data);
            }
        }

        /// <summary>
        /// Create an HDLC frame from a byte array.
        /// Also calculates the CRC and appends it to the frame.
        /// </summary>
        /// <param name="dataArray"></param>
        /// <param name="data_len"></param>
        /// <remarks>
        /// No length limit: the HDLC card sends whatever its send list holds, as the real card's
        /// sender has no frame length limit of its own. The 1024-byte limit belongs to the
        /// RECEIVING card's frame buffer, which drops and counts a longer frame (see
        /// <see cref="TooLong"/>). Ronny's choice, 2026-12-21; before, a longer send list threw out of
        /// the card's Clock() and stopped the emulator.
        /// </remarks>
        public void CreateFrame(byte[] dataArray, ushort data_len)
        {
            Clear();
            crc16 = 0xFFFF;

            // The frame is built straight into _buffer (payload, then FCS low byte first), not
            // through the fixed-size receive buffer hdlc_msg.
            for (int i = 0; i < data_len; i++)
            {
                byte b = dataArray[i];
                _buffer.Add(b);
                crc16 = CrcIteration(crc16, b);
            }

            // Add FCS
            received_crc = (ushort)(crc16 ^ 0xFFFF);
            _buffer.Add((byte)(received_crc & 0xFF));
            _buffer.Add((byte)((received_crc >> 8) & 0xFF));

            FCSValid = true;
            ReceiveState = HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE;
        }



        /// <summary>
        /// Returns the length of the current buffer.
        /// </summary>
        public int BufferLength
        {
            get { return _buffer.Count; }
        }

        public ushort FCS
        {
            get { return crc16; }
        }

        /// <summary>
        /// Add array of bytes to a frame buffer.
        /// Handles byte stuffing
        /// </summary>
        /// <param name="data"></param>
        /// <param name="length"></param>
        public void AddBytes(byte[] data, int length)
        {
            for (int i = 0; i < length; i++)
            {
                AddByte(data[i]);
            }
        }

        /// <summary>
        /// Add bytes to a frame buffer.
        /// DATA/FRAME Bytes must be byte stuffed, i.e., FLAG and ESCAPE bytes must be escaped.
        ///
        /// Expects to receive the FCS bytes at the end of the frame.
        /// </summary>
        /// <param name="b"></param>
        public void AddByte(byte b)
        {

            if (b == FLAG)
            {
                if (prevByte == FLAG)
                {
                    return;
                }

                if (ReceiveState == HDLCReceiveState.HDLC_STATE_RECEIVING_DATA)
                {
                    ReceiveState = HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE;
                    // Validate FCS
                    FCSValid = !TooLong && (crc16 == CCITT_ValidCrc);
                }
                else
                {
                    // Start a new frame (whether previous frame was complete or not)
                    ReceiveState = HDLCReceiveState.HDLC_STATE_RECEIVING_DATA;
                    _buffer.Clear();
                    TooLong = false;
                    crc16 = 0xFFFF; // Reset CRC for new frame
                    _expectingEscapedByte = false; // Reset escape state for new frame
                }
            }
            else if (ReceiveState == HDLCReceiveState.HDLC_STATE_RECEIVING_DATA)
            {
                if (_expectingEscapedByte)
                {
                    // Check if adding this byte would exceed maximum frame length
                    if (_buffer.Count >= HDLC_MAX_FRAME_LENGTH)
                    {
                        // Too long: keep reading to the closing flag, keep nothing more.
                        TooLong = true;
                        _expectingEscapedByte = false;
                        return;
                    }

                    // Destuff: Remove ESCAPE_MASK from the escaped byte
                    byte destuffedByte = (byte)(b ^ ESCAPE_MASK);
                    _buffer.Add(destuffedByte);
                    // Calculate CRC on the destuffed byte
                    crc16 = CrcIteration(crc16, destuffedByte);
                    _expectingEscapedByte = false;
                }
                else if (b == ESCAPE)
                {
                    // Found escape byte - next byte will be destuffed
                    _expectingEscapedByte = true;
                    // Don't add ESCAPE byte to buffer or CRC calculation
                }
                else
                {
                    // Check if adding this byte would exceed maximum frame length
                    if (_buffer.Count >= HDLC_MAX_FRAME_LENGTH)
                    {
                        // Too long: keep reading to the closing flag, keep nothing more.
                        TooLong = true;
                        return;
                    }

                    // Normal data byte
                    _buffer.Add(b);
                    // Calculate CRC
                    // By calculating CRC over all bytes (including the received FCS), we can compare the final CRC against the residue 0xF0B8 (CCITT_ValidCrc)
                    crc16 = CrcIteration(crc16, b);
                }
            }
            prevByte = b;
        }

        public byte[] ToArray()
        {
            var unescaped_frame = UnescapeFrame(_buffer.ToArray());
            return unescaped_frame;
        }


        /// <summary>
        /// Convert byte-stuffed HDLC frame to a byte array without FLAG and ESCAPE bytes.
        /// </summary>
        /// <param name="frame"></param>
        /// <returns></returns>
        public byte[] UnescapeFrame(byte[] frame)
        {
            var unescaped_frame = new List<byte>();
            bool escape_next = false;

            for (int i = 0; i < frame.Length; i++)
            {
                if (frame[i] == FLAG)
                    continue;

                if (escape_next)
                {
                    unescaped_frame.Add((byte)(frame[i] ^ ESCAPE_MASK));
                    escape_next = false;
                }
                else if (frame[i] == ESCAPE)
                {
                    escape_next = true;
                }
                else
                {
                    unescaped_frame.Add(frame[i]);
                }
            }

            return unescaped_frame.ToArray();
        }


        /// <summary>
        /// Convert a byte array to an escaped HDLC frame.
        /// Using Byte Stuffing to ensure that FLAG and ESCAPE bytes are properly escaped.
        /// </summary>
        /// <param name="frame"></param>
        /// <param name="enableByteStuffing">False puts the bytes between the flags without escaping any.</param>
        /// <returns></returns>
        public byte[] EscapeFrame(byte[] frame, bool enableByteStuffing = true)
        {
            // First count the bytes that need an escape, so the result is made once at its exact size.
            int length = frame.Length + 2;
            if (enableByteStuffing)
            {
                for (int i = 0; i < frame.Length; i++)
                {
                    byte b = frame[i];
                    if (b == FLAG || b == ESCAPE)//|| b < 0x20)
                    {
                        length++;
                    }
                }
            }

            byte[] escaped_frame = new byte[length];
            int at = 0;
            escaped_frame[at++] = FLAG;
            for (int i = 0; i < frame.Length; i++)
            {
                byte b = frame[i];
                if ((b == FLAG || b == ESCAPE) && (enableByteStuffing))
                {
                    escaped_frame[at++] = ESCAPE;
                    escaped_frame[at++] = (byte)(b ^ ESCAPE_MASK);
                }
                else
                {
                    escaped_frame[at++] = b;
                }
            }

            escaped_frame[at] = FLAG;
            return escaped_frame;
        }



        /// <summary>
        /// Get a byte stuffed array ready for sending over the wire.
        /// </summary>
        /// <returns></returns>
        internal byte[]? ToByteStuffedArray()
        {
            if (_buffer.Count > 0)
            {

                byte[] result = _buffer.ToArray();
                return EscapeFrame(result);
            }

            return null;

        }

        /// <summary>
        /// Get a complete HDLC frame with FCS (but no flags)
        /// </summary>
        /// <returns></returns>
        internal byte[]? GetFrameBytesNoFCS()
        {
            // _buffer contains already-destuffed data from AddByte()
            // DO NOT call UnescapeFrame() - it would incorrectly skip any literal 0x7E bytes
            // that were destuffed from 0x7D 0x5E escape sequences (e.g., in the FCS)
            if (_buffer.Count > 2)
            {
                byte[] result = _buffer.ToArray();
                // Remove last two bytes (FCS)
                Array.Resize(ref result, result.Length - 2);
                return result;
            }

            return null;
        }


    }
}
