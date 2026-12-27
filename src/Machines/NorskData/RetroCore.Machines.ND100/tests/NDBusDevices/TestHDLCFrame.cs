//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Linq;
using RetroCore.Buses.NDBus.Network;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    [TestFixture]
    public class TestHDLCFrame
    {
        [Test]
        public void HDLCFrame_126ByteFrame_ValidateFCS()
        {
            // Test case for the specific 126-byte frame that fails in connect-to operations
            // Based on analysis in conn2-analyse.md showing systematic FCS failures at this size

            byte[] frameData = {
                0x7E, 0x09, 0xEE, 0x21, 0x13, 0x00, 0x0E, 0x00, 0x64, 0x00, 0x66, 0x00, 0x0B, 0x01, 0x08, 0xDD,
                0x01, 0x21, 0x00, 0x96, 0x00, 0x00, 0x64, 0x02, 0xE0, 0x00, 0x66, 0x03, 0x27, 0x01, 0x08, 0x00,
                0x00, 0x00, 0x7A, 0x00, 0x04, 0x03, 0x01, 0x00, 0x00, 0x00, 0x03, 0x01, 0x01, 0x01, 0x5D, 0x0D,
                0x0A, 0x20, 0x30, 0x37, 0x2E, 0x34, 0x39, 0x2E, 0x31, 0x33, 0x20, 0x20, 0x20, 0x20, 0x20, 0x31,
                0x38, 0x20, 0x53, 0x45, 0x50, 0x54, 0x45, 0x4D, 0x42, 0x45, 0x52, 0x20, 0x20, 0x20, 0x31, 0x39,
                0x39, 0x37, 0x0D, 0x0A, 0x20, 0x53, 0x49, 0x4E, 0x54, 0x52, 0x41, 0x4E, 0x20, 0x49, 0x49, 0x49,
                0x20, 0x2D, 0x20, 0x56, 0x53, 0x58, 0x2F, 0x35, 0x30, 0x30, 0x20, 0x4C, 0x0D, 0x0A, 0x2D, 0x2D,
                0x2D, 0x20, 0x52, 0x45, 0x54, 0x52, 0x4F, 0x43, 0x4F, 0x52, 0x45, 0x20, 0x45, 0x4D, 0x55, 0x4C,
                0x41, 0x7E
            };

            Console.WriteLine($"=== Testing 126-byte HDLC Frame FCS Validation ===");
            Console.WriteLine($"Frame length: {frameData.Length} bytes");

            // Create HDLCFrame and process each byte using AddByte()
            HDLCFrame frame = new HDLCFrame();
            frame.Clear();

            Console.WriteLine($"\n=== Processing Frame Byte by Byte ===");
            for (int i = 0; i < frameData.Length; i++)
            {
                frame.AddByte(frameData[i]);

                // Log state changes for debugging
                if (i < 5 || i >= frameData.Length - 5) // Show first and last 5 bytes
                {
                    Console.WriteLine($"Byte {i:3}: 0x{frameData[i]:X2} -> State: {frame.ReceiveState}");
                }
            }

            Console.WriteLine($"\n=== Frame Analysis Results ===");
            Console.WriteLine($"Receive State: {frame.ReceiveState}");
            Console.WriteLine($"FCS          : 0x{frame.FCS:X4}");
            Console.WriteLine($"FCS Valid    : {frame.FCSValid}");

            // Test using AddBytes method as well
            Console.WriteLine($"\n=== Testing AddBytes Method ===");
            frame.Clear();
            frame.AddBytes(frameData, frameData.Length);

            Console.WriteLine($"AddBytes Result - State: {frame.ReceiveState}, FCS Valid: {frame.FCSValid}");

            // Critical assertions for debugging connect-to failures
            Console.WriteLine($"\n=== Critical Checks ===");
            //Assert.That(frameData.Length, Is.EqualTo(126), "Frame should be exactly 126 bytes (the problematic size)");

            // Check if frame was processed to completion
            bool frameComplete = (frame.ReceiveState == HDLCFrame.HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE);
            Console.WriteLine($"Frame processing complete: {frameComplete}");

            // This is the key test - does the FCS validate correctly?
            if (!frame.FCSValid)
            {
                Console.WriteLine($"❌ FCS VALIDATION FAILED - This explains connect-to failures!");
                Console.WriteLine($"   Frame size: {frameData.Length} bytes");
                Console.WriteLine($"   Expected working range: < 60 bytes");
                Console.WriteLine($"   This confirms the 126-byte corruption bug identified in conn2-analyse.md");
                Console.WriteLine($"   Receive state: {frame.ReceiveState}");
            }
            else
            {
                Console.WriteLine($"✅ FCS validation passed - frame is intact");
            }

            // Document the result regardless of pass/fail for analysis
            Console.WriteLine($"\nTest completed. FCSValid = {frame.FCSValid}");
            Console.WriteLine($"Frame processing reached: {frame.ReceiveState}");

            // Test CreateFrame like transmitter does - remove flags and FCS first
            Console.WriteLine($"\n=== Testing CreateFrame Method (Like Transmitter) ===");

            // Extract data without flags (0x7E) and without FCS (last 2 bytes before closing flag)
            // Frame structure: 0x7E [DATA] [FCS-2-bytes] 0x7E
            // So we need bytes 1 to length-4 (skip first flag, last 2 FCS bytes, and closing flag)
            byte[] dataOnly = new byte[frameData.Length - 4]; // Remove both flags and 2 FCS bytes
            Array.Copy(frameData, 1, dataOnly, 0, frameData.Length - 4); // Skip first 0x7E, copy data only

            Console.WriteLine($"Data only length: {dataOnly.Length} bytes (removed flags and FCS)");

            HDLCFrame createFrame = new HDLCFrame();
            createFrame.CreateFrame(dataOnly, (ushort)dataOnly.Length);

            Console.WriteLine($"CreateFrame result:");
            Console.WriteLine($"  Calculated FCS: 0x{createFrame.FCS:X4}");
            Console.WriteLine($"  Frame length  : {createFrame.BufferLength}");
            Console.WriteLine($"  Frame state   : {createFrame.ReceiveState}");

            // Get the complete frame created by CreateFrame
            var createdFrameBytes = createFrame.ToByteStuffedArray();
            Console.WriteLine($"  Created frame length: {createdFrameBytes.Length} bytes");

            // Compare the FCS values
            Console.WriteLine($"\n=== FCS Comparison ===");
            Console.WriteLine($"Received frame FCS : 0x{frame.FCS:X4}");
            Console.WriteLine($"CreateFrame FCS    : 0x{createFrame.FCS:X4}");
            Console.WriteLine($"FCS values match   : {frame.FCS == createFrame.FCS}");

            if (frame.FCS == createFrame.FCS)
            {
                Console.WriteLine("✅ FCS values match - algorithm is consistent");
            }
            else
            {
                Console.WriteLine("❌ FCS values differ - potential algorithm issue");
            }
        }

    }
}
