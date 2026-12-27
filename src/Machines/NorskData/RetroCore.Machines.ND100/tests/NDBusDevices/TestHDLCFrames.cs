//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Collection of real HDLC frames captured from actual ND devices for testing
    /// These frames have been extracted from device logs and verified to have valid FCS
    /// </summary>
    public static class TestHDLCFrames
    {
        /// <summary>
        /// Short control frames (4-6 bytes of payload)
        /// </summary>
        public static class ShortFrames
        {
            // Basic control frame from device ID 100
            public static readonly byte[] BasicControl_ID100 = new byte[]
            {
                0x7E, 0x01, 0x3F, 0x00, 0x64, 0x2E, 0x09, 0x7E
            };

            // Basic control frame from device ID 102
            public static readonly byte[] BasicControl_ID102 = new byte[]
            {
                0x7E, 0x01, 0x3F, 0x00, 0x66, 0x3C, 0x2A, 0x7E
            };

            // Response frame from device ID 100
            public static readonly byte[] Response_ID100 = new byte[]
            {
                0x7E, 0x01, 0x73, 0x00, 0x64, 0xFB, 0xAA, 0x7E
            };

            // Response frame from device ID 102
            public static readonly byte[] Response_ID102 = new byte[]
            {
                0x7E, 0x01, 0x73, 0x00, 0x66, 0xE9, 0x89, 0x7E
            };

            // Simple command frame from device ID 100
            public static readonly byte[] Command_ID100 = new byte[]
            {
                0x7E, 0x09, 0x01, 0x00, 0x64, 0x43, 0x7A, 0x7E
            };

            // Simple command frame from device ID 102
            public static readonly byte[] Command_ID102 = new byte[]
            {
                0x7E, 0x09, 0x01, 0x00, 0x66, 0x51, 0x59, 0x7E
            };

            // Status query frame from device ID 100
            public static readonly byte[] StatusQuery_ID100 = new byte[]
            {
                0x7E, 0x09, 0x09, 0x00, 0x64, 0x81, 0xBC, 0x7E
            };
        }

        /// <summary>
        /// Medium frames (10-25 bytes of payload)
        /// </summary>
        public static class MediumFrames
        {
            // Medium data frame from device ID 100
            public static readonly byte[] DataRequest_ID100 = new byte[]
            {
                0x7E, 0x09, 0x00, 0x21, 0x13, 0x00, 0x19, 0x00, 0x66, 0x00, 0x64, 0xFF, 0xFF, 0x00, 0x01, 0xDE, 0x08, 0x08, 0x03, 0x7E
            };

            // Medium data frame with byte stuffing from device ID 102
            public static readonly byte[] DataWithStuffing_ID102 = new byte[]
            {
                0x7E, 0x09, 0x26, 0x21, 0x13, 0x00, 0x19, 0x00, 0x64, 0x00, 0x66, 0xFF, 0xFF, 0x00, 0x01, 0xDE, 0x08, 0x7D, 0x5D, 0x5A, 0x7E
            };
        }

        /// <summary>
        /// Long frames (30+ bytes of payload) - typically multi-packet data
        /// </summary>
        public static class LongFrames
        {
            // Long data frame variant 1 from device ID 102
            public static readonly byte[] LongData_Seq20_ID102 = new byte[]
            {
                0x7E, 0x07, 0x20, 0x21, 0x13, 0x00, 0x0E, 0x00, 0x64, 0x00, 0x66, 0x00, 0x01, 0x01, 0x00, 0xDD, 0x13, 0x21, 0x00, 0x86, 0xC4, 0x00, 0x64, 0x00, 0x00, 0x00, 0x66, 0x02, 0xD8, 0x01, 0x00, 0x00, 0x07, 0xB7, 0xF0, 0x01, 0x02, 0x00, 0x00, 0x00, 0xF9, 0x7E
            };

            // Long data frame variant 2 from device ID 102
            public static readonly byte[] LongData_Seq22_ID102 = new byte[]
            {
                0x7E, 0x09, 0x22, 0x21, 0x13, 0x00, 0x0E, 0x00, 0x64, 0x00, 0x66, 0x00, 0x01, 0x01, 0x00, 0xDD, 0x13, 0x21, 0x00, 0x86, 0xC4, 0x00, 0x64, 0x00, 0x00, 0x00, 0x66, 0x02, 0xD8, 0x01, 0x00, 0x00, 0x07, 0xB7, 0xF0, 0x01, 0x02, 0x00, 0x00, 0x39, 0x1D, 0x7E
            };

            // Long data frame variant 3 from device ID 102
            public static readonly byte[] LongData_Seq24_ID102 = new byte[]
            {
                0x7E, 0x09, 0x24, 0x21, 0x13, 0x00, 0x0E, 0x00, 0x64, 0x00, 0x66, 0x00, 0x01, 0x01, 0x00, 0xDD, 0x13, 0x21, 0x00, 0x86, 0xC4, 0x00, 0x64, 0x00, 0x00, 0x00, 0x66, 0x02, 0xD8, 0x01, 0x00, 0x00, 0x07, 0xB7, 0xF0, 0x01, 0x02, 0x00, 0x00, 0xC8, 0x98, 0x7E
            };
        }

        /// <summary>
        /// Get all unique frames as a single collection for comprehensive testing
        /// </summary>
        public static byte[][] GetAllFrames()
        {
            return new byte[][]
            {
                // Short frames
                ShortFrames.BasicControl_ID100,
                ShortFrames.BasicControl_ID102,
                ShortFrames.Response_ID100,
                ShortFrames.Response_ID102,
                ShortFrames.Command_ID100,
                ShortFrames.Command_ID102,
                ShortFrames.StatusQuery_ID100,

                // Medium frames
                MediumFrames.DataRequest_ID100,
                MediumFrames.DataWithStuffing_ID102,

                // Long frames
                LongFrames.LongData_Seq20_ID102,
                LongFrames.LongData_Seq22_ID102,
                LongFrames.LongData_Seq24_ID102
            };
        }

        /// <summary>
        /// Get frames suitable for basic testing (short and medium frames)
        /// </summary>
        public static byte[][] GetBasicTestFrames()
        {
            return new byte[][]
            {
                ShortFrames.BasicControl_ID100,
                ShortFrames.Response_ID102,
                MediumFrames.DataRequest_ID100
            };
        }

        /// <summary>
        /// Get frames of different sizes for size-based testing
        /// </summary>
        public static byte[][] GetFramesBySize()
        {
            return new byte[][]
            {
                ShortFrames.BasicControl_ID100,      // 8 bytes total, 4 bytes payload
                MediumFrames.DataRequest_ID100,      // 20 bytes total, 16 bytes payload
                LongFrames.LongData_Seq20_ID102      // 42 bytes total, 38 bytes payload
            };
        }

        /// <summary>
        /// Get frames with special characteristics for edge case testing
        /// </summary>
        public static byte[][] GetSpecialCaseFrames()
        {
            return new byte[][]
            {
                MediumFrames.DataWithStuffing_ID102,  // Contains byte stuffing (0x7D 0x5D)
                LongFrames.LongData_Seq22_ID102,      // Different sequence number
                LongFrames.LongData_Seq24_ID102       // Another sequence variant
            };
        }
    }
}
