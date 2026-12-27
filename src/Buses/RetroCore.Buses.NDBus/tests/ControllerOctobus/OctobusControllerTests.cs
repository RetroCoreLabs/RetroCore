//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Unit tests for the Octobus controller (NDBusOctobus).
    ///
    /// These tests mirror the TPE (Test Program Environment) Octobus tests:
    /// - Test 1: Check Ident (interface detection)
    /// - Test 2: Check data transmission
    /// - Test 3: Check receive FIFO length (16 words)
    /// - Test 4: Check Octobus configuration (station discovery)
    /// - Test 5: [TBD]
    /// - Test 6: [TBD]
    ///
    /// Register map (100400-100407 for interface 0):
    /// +0 (100400) = InputReadData      - Read received data
    /// +1 (100401) = InputWriteData     - Write data to input
    /// +2 (100402) = InputReadStatus    - Read input status
    /// +3 (100403) = InputWriteControl  - Write input control (DCONT)
    /// +4 (100404) = OutputReadData     - Read output data
    /// +5 (100405) = OutputWriteCommand - Write command/data for transmission
    /// +6 (100406) = OutputReadStatus   - Read output status
    /// +7 (100407) = OutputWriteControl - Write output control (DCONT)
    /// </summary>
    [TestFixture]
    public class OctobusControllerTests
    {
        #region Constants

        // Register offsets
        private const int InputReadData = 0;
        private const int InputWriteData = 1;
        private const int InputReadStatus = 2;
        private const int InputWriteControl = 3;
        private const int OutputReadData = 4;
        private const int OutputWriteCommand = 5;
        private const int OutputReadStatus = 6;
        private const int OutputWriteControl = 7;

        // Control bits
        private const ushort ControlBit_InterruptEnable = 0x0001;  // Bit 0
        private const ushort ControlBit_TransmitEnable = 0x0004;   // Bit 2
        private const ushort ControlBit_MasterClear = 0x0010;      // Bit 4
        private const ushort ControlBit_Reset = 0x0040;            // Bit 6

        // Status bits (Input/Receive)
        private const ushort InputStatus_InterruptEnable = 0x0001;  // Bit 0
        private const ushort InputStatus_FifoNotFull = 0x0004;      // Bit 2 (SET = has space)
        private const ushort InputStatus_ReadyForTransfer = 0x0008; // Bit 3

        // Status bits (Output/Transmit)
        private const ushort OutputStatus_InterruptEnable = 0x0001; // Bit 0
        private const ushort OutputStatus_ReadyForTransfer = 0x0008; // Bit 3
        private const ushort OutputStatus_Busy = 0x0080;             // Bit 7

        // Expected ident codes for interface 0.
        // BYTE-VERIFIED (L-VSX-500 carve): ITB13+37B -> IOCT0, ITB13+40B -> OOCT0,
        // Idents LIVE-VERIFIED (2026-07-15) by TWO ND diagnostics: TPE OCTOBUS
        // B00 LIST-OCTOBUS-DEVICES and CONFIGURATION D05 ("Expected identcodes:
        // 40B and 41B") - input/receive = 40 octal, output/transmit = 41 octal,
        // on level 13. The earlier ITB13-derived "37,40" made both diagnostics
        // report ident errors; the ident formula's "60,61" stays refuted.
        // See NDBusOctobus constructor comment.
        private const ushort ExpectedInputIdent = 0x20;   // 40 octal
        private const ushort ExpectedOutputIdent = 0x21;  // 41 octal

        #endregion

        #region Test Infrastructure

        private NDBusOctobus _octobus = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // Quiet by default
            Logger.SetDestination(Logger.LogDestination.Console);

            // Create Octobus interface 0 (thumbwheel 0)
            _octobus = new NDBusOctobus(thumbwheel: 0);
        }

        [TearDown]
        public void TearDown()
        {
            // Cleanup if needed
        }

        /// <summary>
        /// Helper: Write to a register and return immediately
        /// </summary>
        private void WriteRegister(int offset, ushort value)
        {
            _octobus.Write(offset, value);
        }

        /// <summary>
        /// Helper: Read from a register
        /// </summary>
        private ushort ReadRegister(int offset)
        {
            return _octobus.Read(offset);
        }

        /// <summary>
        /// Helper: Clear the interface (like TPE does between tests)
        /// </summary>
        private void ClearInterface()
        {
            // Write 0 to input control to disable interrupts
            WriteRegister(InputWriteControl, 0);

            // Reset output controller
            WriteRegister(OutputWriteControl, ControlBit_TransmitEnable);
            WriteRegister(OutputWriteControl, ControlBit_MasterClear | ControlBit_Reset);
        }

        #endregion

        #region Test 1: Check Ident (Interface Detection)

        /// <summary>
        /// Test 1: Verify the Octobus interface can be detected via IDENT.
        ///
        /// From TPE trace analysis:
        /// 1. Enable input interrupt (write 1 to +3)
        /// 2. Write command to trigger interrupt
        /// 3. IDENT should return 37 octal (input controller) then 40 octal (output controller)
        /// </summary>
        [Test]
        public void Test1_CheckIdent_InputControllerReturnsCorrectIdent()
        {
            // Arrange: Enable input interrupt
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Act: Write a command that triggers loopback (generates input data)
            WriteRegister(OutputWriteControl, ControlBit_TransmitEnable);
            WriteRegister(OutputWriteControl, ControlBit_MasterClear | ControlBit_Reset);

            // Verify output is ready
            ushort outputStatus = ReadRegister(OutputReadStatus);
            Assert.That((outputStatus & OutputStatus_ReadyForTransfer) != 0,
                "Output should be ready for transfer after reset");

            // Write data that triggers loopback. Destination 0 is the SELF-TEST
            // loop (TPE tests 1/2 transmit patterns to dest 0) - the frame
            // echoes to the input FIFO, and a word ARRIVING is the input event
            // that latches the interrupt request FF. (Unregistered non-zero
            // stations now time out with no echo; station 10 is registered and
            // would swallow a multibyte frame without a response.)
            WriteRegister(OutputWriteCommand, 0x8030); // Control message, dest 0 loop

            // Now IDENT should work - the input controller has data (event latched)
            ushort ident = _octobus.IDENT(13); // Interrupt level 13

            // Assert: First IDENT should return input controller ident (37 octal)
            Assert.That(ident, Is.EqualTo(ExpectedInputIdent),
                $"Expected input controller ident {ExpectedInputIdent} (37 octal), got {ident}");
        }

        [Test]
        public void Test1_CheckIdent_OutputControllerReturnsCorrectIdent()
        {
            // Arrange: Enable output interrupt
            WriteRegister(OutputWriteControl, ControlBit_InterruptEnable);

            // EVENT-triggered interrupts (TPE OCTOBUS B00 verified): idle
            // ReadyForTransfer is a STATE, not an event - enabling the interrupt
            // with RFT already set must NOT fire. Without a completed transfer
            // there is nothing to acknowledge.
            Assert.That(_octobus.IDENT(13), Is.EqualTo(0),
                "Enable with idle RFT must not interrupt (no event latched)");

            // Act: complete a transfer - THAT is the output event.
            // (Input interrupt is not enabled, so input FF cannot win priority.)
            WriteRegister(OutputWriteCommand, 0x0500); // Data frame to station 5

            ushort ident = _octobus.IDENT(13);

            // Assert: Should return output controller ident (40 octal)
            Assert.That(ident, Is.EqualTo(ExpectedOutputIdent),
                $"Expected output controller ident {ExpectedOutputIdent} (40 octal), got {ident}");
        }

        [Test]
        public void Test1_InterfacePresent_StatusReadSucceeds()
        {
            // The TPE checks interface presence by reading status register
            // If interface is present, IOX succeeds (no error)

            // Act: Read input status
            ushort inputStatus = ReadRegister(InputReadStatus);

            // Assert: FifoNotFull should be set (FIFO is empty, has space)
            Assert.That((inputStatus & InputStatus_FifoNotFull) != 0,
                "FifoNotFull bit should be SET after initialization (FIFO has space)");
        }

        #endregion

        #region Test 2: Check Data Transmission

        /// <summary>
        /// Test 2: Verify data can be transmitted and received via loopback.
        ///
        /// In loopback mode, data written to output should appear at input.
        /// </summary>
        [Test]
        public void Test2_Loopback_DataEchoedToInput()
        {
            // Arrange: Clear and enable interface
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Wait for output ready
            ushort status = ReadRegister(OutputReadStatus);
            Assert.That((status & OutputStatus_ReadyForTransfer) != 0,
                "Output should be ready for transfer");

            // Act: Write test data
            ushort testData = 0x1234;
            WriteRegister(OutputWriteCommand, testData);

            // Read back from input
            ushort receivedData = ReadRegister(InputReadData);

            // Assert: Data should match (in loopback mode)
            Assert.That(receivedData, Is.EqualTo(testData),
                $"Loopback: Expected {testData:X4}, got {receivedData:X4}");
        }

        [Test]
        public void Test2_Transmission_SetsReadyForTransfer()
        {
            // Arrange
            ClearInterface();

            // Act: Write command
            WriteRegister(OutputWriteCommand, 0x0500);

            // Assert: After transmission, ReadyForTransfer should be set
            ushort status = ReadRegister(OutputReadStatus);
            Assert.That((status & OutputStatus_ReadyForTransfer) != 0,
                "ReadyForTransfer should be SET after command completes");
        }

        #endregion

        #region Test 3: Check Receive FIFO Length

        /// <summary>
        /// Test 3: Verify receive FIFO can hold 16 words.
        ///
        /// From trace analysis:
        /// 1. Reset interface
        /// 2. Write words until FifoNotFull clears
        /// 3. Count should be 16
        /// </summary>
        [Test]
        public void Test3_ReceiveFifo_Holds16Words()
        {
            // Arrange: Clear interface first (IMPORTANT: this is what test 1 does)
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            int wordCount = 0;

            // Act: Write words until FIFO is full
            for (int i = 0; i < 20; i++) // Try more than 16 to verify limit
            {
                // Check if FIFO has space
                ushort status = ReadRegister(InputReadStatus);
                if ((status & InputStatus_FifoNotFull) == 0)
                {
                    // FIFO is full, stop
                    break;
                }

                // Write a word via loopback
                WriteRegister(OutputWriteCommand, (ushort)i); // dest 0 self-test loop, like real TPE test 3 (fills with values 0..17B)
                wordCount++;
            }

            // Assert: Should have written exactly 16 words
            Assert.That(wordCount, Is.EqualTo(16),
                $"FIFO should hold exactly 16 words, got {wordCount}");
        }

        [Test]
        public void Test3_ReceiveFifo_FifoNotFullClearsWhenFull()
        {
            // Arrange
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Act: Fill the FIFO
            for (int i = 0; i < 16; i++)
            {
                WriteRegister(OutputWriteCommand, (ushort)i); // dest 0 self-test loop, like real TPE test 3 (fills with values 0..17B)
            }

            // Assert: FifoNotFull should now be CLEAR (FIFO is full)
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_FifoNotFull) == 0,
                "FifoNotFull bit should be CLEAR when FIFO is full");
        }

        [Test]
        public void Test3_ReceiveFifo_ReadReleasesSpace()
        {
            // Arrange: Fill the FIFO
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            for (int i = 0; i < 16; i++)
            {
                WriteRegister(OutputWriteCommand, (ushort)i); // dest 0 self-test loop, like real TPE test 3 (fills with values 0..17B)
            }

            // Verify FIFO is full
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_FifoNotFull) == 0, "FIFO should be full");

            // Act: Read one word from FIFO
            ushort data = ReadRegister(InputReadData);

            // Assert: FifoNotFull should now be SET (FIFO has space again)
            status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_FifoNotFull) != 0,
                "FifoNotFull bit should be SET after reading from full FIFO");
        }

        #endregion

        #region Test 4: Check Octobus Configuration (Station Discovery)

        /// <summary>
        /// Test 4: Verify station discovery works.
        ///
        /// The test sends "Identify yourself" to stations and expects responses.
        /// Station 10 (SCSI controller) should respond with its identity.
        /// </summary>
        [Test]
        public void Test4_StationDiscovery_Station10Responds()
        {
            // Arrange: Clear interface
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Station 10 should be registered by default
            Assert.That(_octobus.HasStation(10), Is.True,
                "Station 10 (SCSI) should be registered by default");

            // Read status BEFORE sending command
            ushort statusBefore = ReadRegister(InputReadStatus);

            // Act: Send "Identify yourself" to station 10
            // Proper 16-bit Octobus frame format:
            // Bit 15 = C (Control) = 1
            // Bit 14 = B (Broadcast) = 0
            // Bits 13-8 = Destination station = 10 (0x0A)
            // Bits 7-0 = Data = 0
            // Frame = 0x8000 | (10 << 8) = 0x8A00
            ushort identifyCommand = (ushort)(0x8000 | (10 << 8)); // C=1, dest=10

            WriteRegister(OutputWriteCommand, identifyCommand);

            // Read status AFTER sending command (before reading data)
            ushort statusAfterWrite = ReadRegister(InputReadStatus);

            // Read response
            ushort response = ReadRegister(InputReadData);

            // Read status. NOTE (carve 2026-07-18, CARVE-ANSWER-OCTOBUS-STATION-
            // NUMBER §Q1/Q3, ram:d704): the receive-status (+2) station field is the
            // card's OWN station number (static thumbwheel readback), NOT the source
            // of a received frame. The SOURCE of a station's reply is carried in the
            // data word (+0). So here +2 reads our own station (1), and station 10's
            // identity is in the Ident-response DATA byte.
            ushort status = ReadRegister(InputReadStatus);
            int ownStation = (status >> 8) & 0x3F;

            Assert.That(ownStation, Is.EqualTo(NDBusOctobus.ND100StationNumber),
                $"+2 station field = OWN station (thumbwheel), got {ownStation}. " +
                $"Command=0x{identifyCommand:X4}, StatusBefore=0x{statusBefore:X4}, " +
                $"StatusAfterWrite=0x{statusAfterWrite:X4}, Response=0x{response:X4}, " +
                $"StatusAfterRead=0x{status:X4}");

            // Station 10 answered the Ident with its own identity in the data byte.
            Assert.That(response & 0xFF, Is.EqualTo(10),
                $"Ident response data byte = responder station 10, got 0x{response:X4}");
        }

        [Test]
        public void Test4_StationDiscovery_UnregisteredStationNoResponse()
        {
            // Arrange: Clear interface, disable loopback for this test
            ClearInterface();
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Verify station 99 is NOT registered
            Assert.That(_octobus.HasStation(99), Is.False,
                "Station 99 should not be registered");

            // TODO: This test needs modification - currently loopback mode
            // will still echo data even for unregistered stations.
            // Need to implement proper timeout behavior.
        }

        [Test]
        public void Test4_RegisterStation_CanAddNewStation()
        {
            // Arrange: Create a new station
            var station = new OctobusSimpleStation(11, OctobusStationType.SCSI);

            // Act: Register it
            _octobus.RegisterStation(station);

            // Assert
            Assert.That(_octobus.HasStation(11), Is.True,
                "Station 11 should be registered");
        }

        [Test]
        public void Test4_StationHandleFrame_ReturnsIdentResponse()
        {
            // Directly test that OctobusSimpleStation.HandleFrame works
            var station = new OctobusSimpleStation(10, OctobusStationType.SCSI);

            // Build an Ident frame: C=1 (bit 15), station=10 (bits 13-8), E=0, K=0, M=0, S=0
            // C_Control = 0x8000, station 10 in bits 13-8 = 0x0A00
            ushort identFrame = 0x8000 | (10 << 8); // = 0x8A00

            ushort[]? responses = station.HandleFrame(identFrame, 0);

            Assert.That(responses, Is.Not.Null, "Station should respond to Ident message");
            Assert.That(responses!.Length, Is.GreaterThan(0), "Station should return at least one response");

            // Response is a full Octobus frame: C=1 (0x8000), source=10 (0x0A00), data=10 (0x0A)
            // Full frame = 0x8A0A
            ushort expectedFrame = (ushort)(0x8000 | (10 << 8) | 10);  // 0x8A0A
            Assert.That(responses[0], Is.EqualTo(expectedFrame),
                $"Station should return frame 0x{expectedFrame:X4}, got 0x{responses[0]:X4}");

            // The data portion (bits 7-0) should be the station number
            int dataField = responses[0] & 0xFF;
            Assert.That(dataField, Is.EqualTo(10),
                $"Frame data field should be 10, got {dataField}");

            // The source station (bits 13-8) should be the station number
            int sourceStation = (responses[0] >> 8) & 0x3F;
            Assert.That(sourceStation, Is.EqualTo(10),
                $"Frame source station should be 10, got {sourceStation}");
        }

        [Test]
        public void Test4_StationRegistryLookup_FindsStation10()
        {
            // Verify that the station registry lookup works correctly
            // This tests the exact same lookup that ProcessTransmitData does

            // Station 10 should be registered by default
            Assert.That(_octobus.HasStation(10), Is.True,
                "Station 10 should be registered by default");

            // Get the station directly
            var station = _octobus.GetStation(10);
            Assert.That(station, Is.Not.Null,
                "GetStation(10) should return a station");
            Assert.That(station!.StationNumber, Is.EqualTo(10),
                $"Station should have number 10, got {station.StationNumber}");

            // Build the same frame that ProcessTransmitData would build
            // From command 0x8A00: C=1 (bit 15), destination=10 (bits 13-8), dataByte=0
            // txFrame = 0x8000 (C) | (10 << 8) | 0 = 0x8A00
            ushort txFrame = 0x8000 | (10 << 8);

            ushort[]? responses = station.HandleFrame(txFrame, 0);

            Assert.That(responses, Is.Not.Null,
                "Station should respond to the frame");
            Assert.That(responses!.Length, Is.GreaterThan(0),
                "Station should return at least one response");

            // Response data portion should be 10
            int dataField = responses[0] & 0xFF;
            Assert.That(dataField, Is.EqualTo(10),
                $"Response data field should be 10, got {dataField}");
        }

        [Test]
        public void Test4_StationRegistryAfterClearInterface_StillHasStation10()
        {
            // Verify that ClearInterface doesn't remove stations
            int stationsBefore = 0;
            foreach (var _ in _octobus.GetRegisteredStations()) stationsBefore++;

            Assert.That(_octobus.HasStation(10), Is.True,
                "Station 10 should be registered before ClearInterface");

            ClearInterface();

            int stationsAfter = 0;
            foreach (var _ in _octobus.GetRegisteredStations()) stationsAfter++;

            Assert.That(stationsAfter, Is.EqualTo(stationsBefore),
                $"Station count changed from {stationsBefore} to {stationsAfter} after ClearInterface");
            Assert.That(_octobus.HasStation(10), Is.True,
                "Station 10 should still be registered after ClearInterface");

            // Also verify we can still get the station
            var station = _octobus.GetStation(10);
            Assert.That(station, Is.Not.Null,
                "GetStation(10) should still work after ClearInterface");
        }

        [Test]
        public void Test4_CommandParsing_CorrectlyExtractsDestination()
        {
            // Test that command parsing works correctly using proper 16-bit Octobus frame format
            // Frame: C=1 (bit 15), B=0 (bit 14), station=10 (bits 13-8), data=0x42 (bits 7-0)
            // 0x8000 | (10 << 8) | 0x42 = 0x8A42
            ushort command = 0x8A42;

            var (destination, controlFlag, broadcastFlag, dataByte) = _octobus.ParseCommand(command);

            Assert.That(destination, Is.EqualTo(10),
                $"Destination should be 10, got {destination}");
            Assert.That(controlFlag, Is.True,
                "Control flag should be true (bit 15 set)");
            Assert.That(broadcastFlag, Is.False,
                "Broadcast flag should be false (bit 14 not set)");
            Assert.That(dataByte, Is.EqualTo(0x42),
                $"Data byte should be 0x42, got 0x{dataByte:X2}");

            // Verify loopback is enabled (should be true by default)
            Assert.That(_octobus.IsLoopbackEnabled, Is.True,
                "Loopback should be enabled by default");
        }

        #endregion

        #region Test 5 and 6: Placeholder

        // TODO: Analyze TPE test 5 and 6 patterns and implement

        [Test]
        [Ignore("Test 5 pattern not yet analyzed")]
        public void Test5_Placeholder()
        {
            Assert.Fail("Not implemented - need to analyze TPE test 5 behavior");
        }

        [Test]
        [Ignore("Test 6 pattern not yet analyzed")]
        public void Test6_Placeholder()
        {
            Assert.Fail("Not implemented - need to analyze TPE test 6 behavior");
        }

        #endregion

        #region Additional Unit Tests

        [Test]
        public void Reset_ClearsFifoAndStatus()
        {
            // Arrange: Put some data in FIFO
            WriteRegister(OutputWriteCommand, 0x1234);
            WriteRegister(OutputWriteCommand, 0x5678);

            // Act: Reset
            _octobus.Reset();

            // Assert: FIFO should be empty, FifoNotFull should be SET
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_FifoNotFull) != 0,
                "FifoNotFull should be SET after reset");
            Assert.That((status & InputStatus_ReadyForTransfer) == 0,
                "ReadyForTransfer should be CLEAR after reset (no data)");
        }

        [Test]
        public void MasterClear_ResetsController()
        {
            // Arrange: Enable interrupts and add data
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);
            WriteRegister(OutputWriteCommand, 0x1234);

            // Act: Master clear input controller
            WriteRegister(InputWriteControl, ControlBit_MasterClear);

            // Assert: Input status should be reset
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_FifoNotFull) != 0,
                "FifoNotFull should be SET after MasterClear");
        }

        [Test]
        public void InterruptEnable_SetsStatusBit()
        {
            // Act: Enable input interrupt
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Assert: Status should show interrupt enabled
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_InterruptEnable) != 0,
                "InterruptEnable bit should be SET in status");
        }

        [Test]
        public void InterruptDisable_ClearsStatusBit()
        {
            // Arrange: Enable interrupt first
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);

            // Act: Disable interrupt
            WriteRegister(InputWriteControl, 0);

            // Assert: Status should show interrupt disabled
            ushort status = ReadRegister(InputReadStatus);
            Assert.That((status & InputStatus_InterruptEnable) == 0,
                "InterruptEnable bit should be CLEAR in status");
        }

        [Test]
        public void OutputInterruptEnable_SetsStatusBit()
        {
            // Act: Enable output interrupt via +7 (OutputWriteControl)
            WriteRegister(OutputWriteControl, ControlBit_InterruptEnable);

            // Assert: Output status should show interrupt enabled
            ushort status = ReadRegister(OutputReadStatus);
            Assert.That((status & OutputStatus_InterruptEnable) != 0,
                "InterruptEnable bit should be SET in output status");
        }

        [Test]
        public void OutputInterruptEnable_TransferCompleteFiresOutputIdent()
        {
            // EVENT-triggered interrupts (TPE OCTOBUS B00 verified, live run
            // 2026-07-15): the old level-triggered model fired here on enable
            // alone (RFT idle-set), and that spurious IDENT consumed the enable
            // bit so the REAL transfer-complete interrupt never came - TPE
            // tests 1/2/4 failed with "No Octobus interrupt detected".

            // Arrange: Enable output interrupt
            WriteRegister(OutputWriteControl, ControlBit_InterruptEnable);

            // Output has ReadyForTransfer set by default - that is a STATE
            ushort status = ReadRegister(OutputReadStatus);
            Assert.That((status & OutputStatus_ReadyForTransfer) != 0,
                "Output should have ReadyForTransfer set");

            // No event yet - enabling alone must NOT interrupt
            Assert.That(_octobus.IDENT(13), Is.EqualTo(0),
                "Enable with idle RFT must not interrupt (no event latched)");

            // Act: complete a transfer - the output event
            WriteRegister(OutputWriteCommand, 0x0500); // Data frame to station 5

            ushort ident = _octobus.IDENT(13);

            // Assert: Should return output controller ident (40 octal)
            Assert.That(ident, Is.EqualTo(ExpectedOutputIdent),
                $"Expected output controller ident {ExpectedOutputIdent} (40 octal), got {ident}");
        }

        [Test]
        public void BothInterruptsEnabled_IdentReturnsBothCodes()
        {
            // Arrange: Enable both input and output interrupts
            WriteRegister(InputWriteControl, ControlBit_InterruptEnable);
            WriteRegister(OutputWriteControl, ControlBit_InterruptEnable);

            // Trigger input data via loopback so input has data ready
            WriteRegister(OutputWriteCommand, 0x8A00); // Send to station 10

            // Act: First IDENT should return input controller (40), second should return output (41)
            ushort ident1 = _octobus.IDENT(13);
            ushort ident2 = _octobus.IDENT(13);

            // Assert: Should get both ident codes
            Assert.That(ident1, Is.EqualTo(ExpectedInputIdent),
                $"First IDENT should return input ident {ExpectedInputIdent} (40 octal), got {ident1}");
            Assert.That(ident2, Is.EqualTo(ExpectedOutputIdent),
                $"Second IDENT should return output ident {ExpectedOutputIdent} (41 octal), got {ident2}");
        }

        #endregion
    }
}
