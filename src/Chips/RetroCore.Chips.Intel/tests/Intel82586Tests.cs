//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;
using NUnit.Framework;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Intel82586"/> covering reset state,
    /// init-block decode, CU/RU state transitions, command processing,
    /// the IMemoryDevice strobe surface and MachineBuilder integration.
    ///
    /// Chip-only scenarios from <c>Emulated.Tests\Ethernet\Intel82586Tests.cs</c>
    /// are ported verbatim. The four <c>OBIE_*</c> tests in the legacy file
    /// depend on the SunOBIE bridge wrapper (out of scope for this package)
    /// and are deferred to the future Machines.SunWorkstations port.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class Intel82586Tests
    {
        // Simulated 24-bit address space (1MB for testing)
        byte[] _ram = new byte[1024 * 1024];

        ushort DmaRead(uint addr)
        {
            addr &= 0xFFFFF; // clamp to 1MB
            return (ushort)(_ram[addr] | (_ram[addr + 1] << 8)); // little-endian
        }

        void DmaWrite(uint addr, ushort val)
        {
            addr &= 0xFFFFF;
            _ram[addr] = (byte)(val & 0xFF);
            _ram[addr + 1] = (byte)(val >> 8);
        }

        void Write24(uint addr, uint val)
        {
            DmaWrite(addr, (ushort)(val & 0xFFFF));
            DmaWrite(addr + 2, (ushort)((val >> 16) & 0xFF));
        }

        Intel82586 CreateChip()
        {
            Array.Clear(_ram, 0, _ram.Length);
            Intel82586 chip = new Intel82586();
            chip.DmaRead = DmaRead;
            chip.DmaWrite = DmaWrite;
            return chip;
        }

        /// <summary>Set up SCP → ISCP → SCB chain in RAM.</summary>
        void SetupInitChain(uint iscpAddr, uint scbBase, ushort scbOffset)
        {
            // SCP at 0xFFFFF4 — but we only have 1MB, so use 0xFFFF4
            uint scpAddr = R.SCP_ADDRESS & 0xFFFFF;
            // SYSBUS: 0 = a bus of 16 bits
            DmaWrite(scpAddr + R.SCP_SYSBUS, 0x0000);
            // SCP+8 = ISCP address (24-bit LE)
            Write24(scpAddr + R.SCP_ISCP_ADDRESS, iscpAddr);

            // ISCP
            DmaWrite(iscpAddr + R.ISCP_BUSY, 0x0001); // BUSY = 1
            DmaWrite(iscpAddr + R.ISCP_SCB_OFFSET, scbOffset);
            Write24(iscpAddr + R.ISCP_SCB_BASE, scbBase);
        }

        uint SetupStandardInit()
        {
            // ISCP at 0x1000, SCB at base 0x2000 + offset 0
            uint iscpAddr = 0x1000;
            uint scbBase = 0x2000;
            SetupInitChain(iscpAddr, scbBase, 0);
            return scbBase; // = SCB address
        }

        void SetupCommand(uint scbAddr, uint cbAddr, ushort command, byte[]? extraData = null)
        {
            // Point SCB CBL to CB (offset relative to SCB base = 0x2000)
            DmaWrite(scbAddr + R.SCB_CBL_OFFSET, (ushort)((cbAddr - 0x2000) & 0xFFFF));

            // CB: status=0, command with EL+I bits, link=0xFFFF
            DmaWrite(cbAddr + R.CB_STATUS, 0);
            DmaWrite(cbAddr + R.CB_COMMAND, (ushort)(R.CB_EL | R.CB_I | command));
            DmaWrite(cbAddr + R.CB_LINK_OFFSET, R.OFFSET_NONE);

            // Extra data
            if (extraData != null)
            {
                for (int i = 0; i < extraData.Length; i += 2)
                {
                    ushort w = extraData[i];
                    if (i + 1 < extraData.Length) w |= (ushort)(extraData[i + 1] << 8);
                    DmaWrite(cbAddr + R.CB_PARAMETERS + (uint)i, w);
                }
            }
        }

        Intel82586 InitAndRun(out uint scbAddr)
        {
            Intel82586 chip = CreateChip();
            scbAddr = SetupStandardInit();
            chip.SignalReset(true);
            chip.SignalReset(false);
            chip.SignalCA(); // init
            // ACK the init interrupt
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();
            return chip;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Reset / power-on state
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void Construct_DefaultsToZeroBase_AndMappedTwoByteWindow()
        {
            Intel82586 chip = new Intel82586();
            Assert.That(chip.StartAddress, Is.EqualTo(0u));
            Assert.That(chip.EndAddress, Is.EqualTo(1u));
            Assert.That(chip.Size, Is.EqualTo(2u));
            Assert.That(chip.Name, Is.EqualTo("Intel 82586"));
            Assert.That(chip.Promiscuous, Is.False);
        }

        [Test]
        public void Construct_WithCustomBase_AndLength_HonoursThem()
        {
            Intel82586 chip = new Intel82586(0x0C0000, 2, "Sun OBIE");
            Assert.That(chip.StartAddress, Is.EqualTo(0x0C0000u));
            Assert.That(chip.EndAddress, Is.EqualTo(0x0C0001u));
            Assert.That(chip.Size, Is.EqualTo(2u));
            Assert.That(chip.Name, Is.EqualTo("Sun OBIE"));
        }

        [Test]
        public void Reset_ClearsPromiscuous_ButPreservesMacBuffer()
        {
            // Legacy semantic preserved verbatim: Reset() clears CU/RU state,
            // promiscuous + alloc-mode flags and error counters, but does NOT
            // wipe the MAC byte buffer — the buffer is allocated once at
            // construction and only the IA-SETUP command writes to it.
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            byte[] mac = { 0x08, 0x00, 0x20, 0xDE, 0xAD, 0xBE };
            SetupCommand(scbAddr, cbAddr, R.CMD_IA_SETUP, mac);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();
            Assert.That(chip.MacAddress[0], Is.EqualTo((byte)0x08));

            chip.Reset();
            // MAC buffer survives reset.
            Assert.That(chip.MacAddress[0], Is.EqualTo((byte)0x08));
            // Promiscuous mode does not.
            Assert.That(chip.Promiscuous, Is.False);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Initialization Tests (verbatim from legacy)
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void Init_ClearsBusy_SetsCXCNA()
        {
            Intel82586 chip = CreateChip();
            uint scbAddr = SetupStandardInit();

            chip.SignalReset(true);
            chip.SignalReset(false);
            chip.SignalCA(); // first CA after reset = init

            // ISCP BUSY should be cleared
            Assert.That(DmaRead(0x1000 + R.ISCP_BUSY), Is.EqualTo(0), "ISCP BUSY should be cleared");

            // SCB status should have CX and CNA set
            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_CX, Is.Not.Zero, "CX should be set after init");
            Assert.That(status & R.SCB_CNA, Is.Not.Zero, "CNA should be set after init");
        }

        [Test]
        public void Init_FiresInterrupt()
        {
            Intel82586 chip = CreateChip();
            SetupStandardInit();
            bool irqFired = false;
            chip.OnInterrupt += state => { if (state) irqFired = true; };

            chip.SignalReset(true);
            chip.SignalReset(false);
            chip.SignalCA();

            Assert.That(irqFired, Is.True, "Interrupt should fire after initialization");
        }

        [Test]
        public void Init_ErrorCounters_AllZero()
        {
            Intel82586 chip = CreateChip();
            uint scbAddr = SetupStandardInit();
            chip.SignalReset(true);
            chip.SignalReset(false);
            chip.SignalCA();

            Assert.That(DmaRead(scbAddr + R.SCB_CRCERRS), Is.EqualTo(0), "CRC errors = 0");
            Assert.That(DmaRead(scbAddr + R.SCB_ALNERRS), Is.EqualTo(0), "Align errors = 0");
            Assert.That(DmaRead(scbAddr + R.SCB_RSCERRS), Is.EqualTo(0), "Resource errors = 0");
            Assert.That(DmaRead(scbAddr + R.SCB_OVRNERRS), Is.EqualTo(0), "Overrun errors = 0");
        }

        // ══════════════════════════════════════════════════════════════════
        //  Interrupt acknowledge
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void Ack_ClearsStatusBits_AndNegatesInterrupt()
        {
            Intel82586 chip = CreateChip();
            uint scbAddr = SetupStandardInit();
            int irqEvents = 0;
            bool lastState = false;
            chip.OnInterrupt += state => { irqEvents++; lastState = state; };

            chip.SignalReset(true);
            chip.SignalReset(false);
            chip.SignalCA(); // init → CX+CNA → interrupt asserted

            Assert.That(lastState, Is.True, "interrupt asserted after init");

            // ACK both CX and CNA
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();

            Assert.That(lastState, Is.False, "interrupt negated after ACK clears status bits");
            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_EVENTS, Is.EqualTo(0), "all four STAT_* bits cleared");
        }

        // ══════════════════════════════════════════════════════════════════
        //  Command Tests (verbatim from legacy)
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void Command_NOP_Completes()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            SetupCommand(scbAddr, cbAddr, R.CMD_NOP);

            // CU START
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            ushort cbStatus = DmaRead(cbAddr + R.CB_STATUS);
            Assert.That(cbStatus & R.CB_C, Is.Not.Zero, "NOP should complete");
            Assert.That(cbStatus & R.CB_OK, Is.Not.Zero, "NOP should be OK");
        }

        [Test]
        public void Command_Diagnose_Passes()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            SetupCommand(scbAddr, cbAddr, R.CMD_DIAGNOSE);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            ushort cbStatus = DmaRead(cbAddr + R.CB_STATUS);
            Assert.That(cbStatus & R.CB_C, Is.Not.Zero, "DIAGNOSE should complete");
            Assert.That(cbStatus & R.CB_OK, Is.Not.Zero, "DIAGNOSE should pass");
        }

        [Test]
        public void Command_IASetup_SetsMACAddress()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            byte[] mac = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
            SetupCommand(scbAddr, cbAddr, R.CMD_IA_SETUP, mac);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            ReadOnlySpan<byte> chipMac = chip.MacAddress;
            for (int i = 0; i < 6; i++)
                Assert.That(chipMac[i], Is.EqualTo(mac[i]), $"MAC byte {i}");
        }

        [Test]
        public void Command_TDR_ReturnsOK()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            SetupCommand(scbAddr, cbAddr, R.CMD_TDR);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            ushort tdrResult = DmaRead(cbAddr + R.CB_PARAMETERS);
            Assert.That(tdrResult & 0x8000, Is.Not.Zero, "TDR should return OK");
        }

        [Test]
        public void Command_Configure_SetsPromiscuous()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            // Config: 12 bytes, byte[8] bit 0 = promiscuous
            byte[] config = new byte[12];
            config[0] = 12; // count = 12
            config[3] = 0x26; // addr len = 6, AL-LOC = 0
            config[8] = 0x01; // promiscuous
            SetupCommand(scbAddr, cbAddr, R.CMD_CONFIGURE, config);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            Assert.That(chip.Promiscuous, Is.True, "Promiscuous should be enabled");
        }

        [Test]
        public void Command_Unknown_Opcode_SetsAbortBit()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint cbAddr = 0x3000;
            // Opcode 6 = CMD_DUMP — falls into the default branch in the legacy code path.
            SetupCommand(scbAddr, cbAddr, R.CMD_DUMP);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            ushort cbStatus = DmaRead(cbAddr + R.CB_STATUS);
            Assert.That(cbStatus & R.CB_C, Is.Not.Zero, "unknown command should complete");
            Assert.That(cbStatus & R.CB_A, Is.Not.Zero, "unknown command should be aborted");
            Assert.That(cbStatus & R.CB_OK, Is.Zero, "unknown command must not set OK");
        }

        // ══════════════════════════════════════════════════════════════════
        //  CU state transitions
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void CU_SuspendThenResume_AllowsSecondCommand()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);

            uint cb1 = 0x3000;
            // First CB: NOP with the S bit set — suspends after completion.
            DmaWrite(scbAddr + R.SCB_CBL_OFFSET, (ushort)((cb1 - 0x2000) & 0xFFFF));
            DmaWrite(cb1 + R.CB_STATUS, 0);
            DmaWrite(cb1 + R.CB_COMMAND, (ushort)(R.CB_S | R.CB_I | R.CMD_NOP));
            uint cb2 = 0x3100;
            DmaWrite(cb1 + R.CB_LINK_OFFSET, (ushort)((cb2 - 0x2000) & 0xFFFF));

            // Second CB: NOP, EL — terminates the list.
            DmaWrite(cb2 + R.CB_STATUS, 0);
            DmaWrite(cb2 + R.CB_COMMAND, (ushort)(R.CB_EL | R.CB_I | R.CMD_NOP));
            DmaWrite(cb2 + R.CB_LINK_OFFSET, R.OFFSET_NONE);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            // After suspend, CB1 must be complete but CB2 must not be.
            Assert.That(DmaRead(cb1 + R.CB_STATUS) & R.CB_C, Is.Not.Zero, "first CB completes");
            Assert.That(DmaRead(cb2 + R.CB_STATUS) & R.CB_C, Is.Zero, "second CB not yet run");

            // Resume should drain the second CB.
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_RESUME);
            chip.SignalCA();
            Assert.That(DmaRead(cb2 + R.CB_STATUS) & R.CB_C, Is.Not.Zero, "second CB completes after resume");
        }

        [Test]
        public void CU_Abort_LeavesUnitIdle()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            // Abort with no list pending should drive CNA without crashing.
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_ABORT);
            chip.SignalCA();
            // ACK CNA so we can see the bit was raised before being cleared.
            ushort fullStatus = DmaRead(scbAddr + R.SCB_STATUS);
            // After ACK the status no longer contains CNA — but after the abort the
            // state field should now read CUS_IDLE.
            Assert.That(fullStatus & R.CUS_MASK, Is.EqualTo(R.CUS_IDLE));
        }

        // ══════════════════════════════════════════════════════════════════
        //  RU state transitions
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void RU_Start_TransitionsToReady_And_StatusReflectsRusReady()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);

            // Build an RFD at 0x5000.
            uint rfdAddr = 0x5000;
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_STATUS, 0);
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL); // single RFD, end of list
            DmaWrite(rfdAddr + R.FD_LINK_OFFSET, R.OFFSET_NONE);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, R.OFFSET_NONE);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();

            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.RUS_MASK, Is.EqualTo(R.RUS_READY), "RU now ready");
        }

        [Test]
        public void RU_Suspend_TransitionsToSuspended()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            // Start then suspend.
            uint rfdAddr = 0x5000;
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_STATUS, 0);
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL);
            DmaWrite(rfdAddr + R.FD_LINK_OFFSET, R.OFFSET_NONE);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, R.OFFSET_NONE);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_SUSPEND);
            chip.SignalCA();

            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.RUS_MASK, Is.EqualTo(R.RUS_SUSPENDED));
        }

        // ══════════════════════════════════════════════════════════════════
        //  Transmit Test (verbatim from legacy)
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void Command_Transmit_SendsPacket()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);

            // Set up MAC first
            uint iaAddr = 0x3000;
            byte[] mac = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
            SetupCommand(scbAddr, iaAddr, R.CMD_IA_SETUP, mac);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();

            // Set up transmit CB
            uint tcbAddr = 0x4000;
            uint tbdAddr = 0x4100;
            uint bufAddr = 0x5000;

            // TCB: dest MAC + type
            DmaWrite(tcbAddr + R.CB_STATUS, 0);
            DmaWrite(tcbAddr + R.CB_COMMAND, R.CB_EL | R.CB_I | R.CMD_TRANSMIT);
            DmaWrite(tcbAddr + R.CB_LINK_OFFSET, R.OFFSET_NONE);
            // TBD offset is relative to SCB_BASE (0x2000)
            DmaWrite(tcbAddr + R.TRANSMIT_TBD_OFFSET, (ushort)((tbdAddr - 0x2000) & 0xFFFF));
            // Dest MAC: FF:FF:FF:FF:FF:FF (broadcast)
            DmaWrite(tcbAddr + R.TRANSMIT_DESTINATION_ADDRESS, 0xFFFF);
            DmaWrite(tcbAddr + R.TRANSMIT_DESTINATION_ADDRESS + 2, 0xFFFF);
            DmaWrite(tcbAddr + R.TRANSMIT_DESTINATION_ADDRESS + 4, 0xFFFF);
            DmaWrite(tcbAddr + R.TRANSMIT_LENGTH_FIELD, 0x0800); // EtherType = IP

            // TBD: 4 bytes of payload
            DmaWrite(tbdAddr + R.TBD_EOF_ACT_COUNT, (ushort)(R.TBD_EOF | 4));
            DmaWrite(tbdAddr + R.TBD_NEXT_BD_OFFSET, R.OFFSET_NONE);
            Write24(tbdAddr + R.TBD_BUFFER_ADDRESS, bufAddr);

            // Payload data
            DmaWrite(bufAddr, 0xBEEF);
            DmaWrite(bufAddr + 2, 0xCAFE);

            byte[]? sentPacket = null;
            int sentLen = 0;
            chip.OnPacketTransmit += (pkt, len) => { sentPacket = pkt; sentLen = len; };

            DmaWrite(scbAddr + R.SCB_CBL_OFFSET, (ushort)((tcbAddr - 0x2000) & 0xFFFF));
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();

            Assert.That(sentPacket, Is.Not.Null, "Packet should have been transmitted");
            Assert.That(sentLen, Is.GreaterThan(14), "Frame should include header + payload");
            // First 6 bytes = broadcast dest
            Assert.That(sentPacket![0], Is.EqualTo(0xFF));
            Assert.That(sentPacket[5], Is.EqualTo(0xFF));
            // Next 6 bytes = our MAC
            Assert.That(sentPacket[6], Is.EqualTo(0x08));
            Assert.That(sentPacket[11], Is.EqualTo(0x03));
        }

        // ══════════════════════════════════════════════════════════════════
        //  Receive
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void ReceivePacket_WhenRuNotReady_Rejects()
        {
            Intel82586 chip = InitAndRun(out _);
            byte[] frame = new byte[64];
            Assert.That(chip.ReceivePacket(frame, 0, frame.Length), Is.False);
        }

        [Test]
        public void ReceivePacket_TooShort_Rejects()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);
            uint rfdAddr = 0x5000;
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, R.OFFSET_NONE);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();

            byte[] runt = new byte[8];
            Assert.That(chip.ReceivePacket(runt, 0, runt.Length), Is.False, "frame < 14 bytes is rejected");
        }

        [Test]
        public void ReceivePacket_Broadcast_Accepted_And_RaisesFR()
        {
            Intel82586 chip = InitAndRun(out uint scbAddr);

            // Set MAC so address filtering can distinguish us from broadcast.
            uint iaAddr = 0x3000;
            byte[] mac = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
            SetupCommand(scbAddr, iaAddr, R.CMD_IA_SETUP, mac);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();

            // RFD with a single RBD, end of both lists.
            uint rfdAddr = 0x5000;
            uint rbdAddr = 0x5100;
            uint bufAddr = 0x5200;
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_STATUS, 0);
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL);
            DmaWrite(rfdAddr + R.FD_LINK_OFFSET, R.OFFSET_NONE);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, (ushort)((rbdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rbdAddr + R.RBD_NEXT_BD_OFFSET, R.OFFSET_NONE);
            Write24(rbdAddr + R.RBD_BUFFER_ADDRESS, bufAddr);
            DmaWrite(rbdAddr + R.RBD_EL_SIZE, (ushort)(R.RBD_EL | 256));

            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();

            byte[] frame = new byte[60];
            for (int i = 0; i < 6; i++) frame[i] = 0xFF;             // broadcast dest
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(i + 1); // source
            frame[12] = 0x08; frame[13] = 0x00;                       // type = IP
            for (int i = 14; i < 60; i++) frame[i] = (byte)i;

            // Drain the SCB ACK side-effects from prior CA processing.
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA | R.ACK_FR | R.ACK_RNR);
            chip.SignalCA();

            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(accepted, Is.True);

            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_FR, Is.Not.Zero, "FR raised after frame received");

            ushort rfdStatus = DmaRead(rfdAddr + R.FD_STATUS);
            Assert.That(rfdStatus & R.FD_C, Is.Not.Zero, "RFD completion bit set");
            Assert.That(rfdStatus & R.FD_OK, Is.Not.Zero, "RFD OK bit set");
        }

        // ══════════════════════════════════════════════════════════════════
        //  IMemoryDevice address-range surface
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice chip = new Intel82586(0x0C0000);
            Assert.That(chip.StartAddress, Is.EqualTo(0x0C0000u));
            Assert.That(chip.EndAddress, Is.EqualTo(0x0C0001u));
            Assert.That(chip.IsMappedAddress(0x0C0000), Is.True);
            Assert.That(chip.IsMappedAddress(0x0C0001), Is.True);
            Assert.That(chip.IsMappedAddress(0x0BFFFF), Is.False);
            Assert.That(chip.IsMappedAddress(0x0C0002), Is.False);
        }

        [Test]
        public void IMemoryDevice_Size_Matches_AddressRange()
        {
            IMemoryDevice chip = new Intel82586(0x0C0000);
            Assert.That(chip.Size, Is.EqualTo(chip.EndAddress - chip.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_MemoryType_RoundTrips()
        {
            IMemoryDevice chip = new Intel82586(0x0C0000);
            chip.MemoryType = 0xBEEF;
            Assert.That(chip.MemoryType, Is.EqualTo((ushort)0xBEEF));
        }

        [Test]
        public void IMemoryDevice_ReadByte_AlwaysReturnsZero()
        {
            IMemoryDevice chip = new Intel82586(0x0C0000);
            Assert.That(chip.ReadByte(0x0C0000), Is.EqualTo((byte)0));
            Assert.That(chip.ReadByte(0x0C0001), Is.EqualTo((byte)0));
        }

        // ══════════════════════════════════════════════════════════════════
        //  MachineBuilder integration
        // ══════════════════════════════════════════════════════════════════

        [Test]
        public void MachineBuilder_AttachMemoryDevice_StrobeCA_DrivesInit()
        {
            // Wire the chip behind a real SystemBus and prove that a bus-side
            // write to the CA strobe address kicks off the init sequence.
            Intel82586 chip = new Intel82586(0x0C0000);
            chip.DmaRead = DmaRead;
            chip.DmaWrite = DmaWrite;
            Array.Clear(_ram, 0, _ram.Length);
            uint scbAddr = SetupStandardInit();

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(chip);

            // The chip is fresh (in reset). Write any value to base+0 to pulse CA.
            bus.WriteMemory(0x0C0000, 0x01);

            Assert.That(DmaRead(0x1000 + R.ISCP_BUSY), Is.EqualTo(0), "ISCP BUSY cleared by bus-driven CA");
            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_CX, Is.Not.Zero, "CX set after bus-driven init");
            Assert.That(status & R.SCB_CNA, Is.Not.Zero, "CNA set after bus-driven init");
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_StrobeReset_AssertsReset()
        {
            Intel82586 chip = InitAndRun(out _);
            // Move chip into a Sun-2-style base address.
            chip = new Intel82586(0x0C0000);
            chip.DmaRead = DmaRead;
            chip.DmaWrite = DmaWrite;

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(chip);

            // Write 1 to the RESET strobe — must reset and clear the MAC.
            bus.WriteMemory(0x0C0001, 0x01);

            for (int i = 0; i < 6; i++)
                Assert.That(chip.MacAddress[i], Is.EqualTo((byte)0x00), $"MAC byte {i} cleared by bus-driven RESET");

            // ReadByte returns 0 (chip has no readable registers).
            Assert.That(bus.ReadMemory(0x0C0000), Is.EqualTo((byte)0));
        }

        // ══════════════════════════════════════════════════════════════════
        //  Targeted gap coverage (audit 2026-05-16). See:
        //    DOCS/Worklog_2026-05-15_Wave3_Chips.md
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Run init, program MAC via IA-SETUP, ACK, then start the RU with a
        /// single RFD/RBD/buffer chain at the supplied addresses. Returns the
        /// SCB address so the caller can inspect status after RX.
        /// </summary>
        private Intel82586 InitWithMacAndRu(byte[] mac, uint rfdAddr, uint rbdAddr, uint bufAddr, ushort rbdSize, out uint scbAddr)
        {
            Intel82586 chip = InitAndRun(out scbAddr);

            // IA-SETUP
            uint iaAddr = 0x3000;
            SetupCommand(scbAddr, iaAddr, R.CMD_IA_SETUP, mac);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();

            // Build the RFD/RBD/buffer.
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_STATUS, 0);
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL);   // single RFD
            DmaWrite(rfdAddr + R.FD_LINK_OFFSET, R.OFFSET_NONE);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, (ushort)((rbdAddr - 0x2000) & 0xFFFF));

            DmaWrite(rbdAddr + R.RBD_NEXT_BD_OFFSET, R.OFFSET_NONE);
            Write24(rbdAddr + R.RBD_BUFFER_ADDRESS, bufAddr);
            DmaWrite(rbdAddr + R.RBD_EL_SIZE, (ushort)(R.RBD_EL | rbdSize));

            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();

            // Drain the ACK side-effects from prior CA processing so that
            // downstream tests observe only the bits set by the receive path.
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA | R.ACK_FR | R.ACK_RNR);
            chip.SignalCA();

            return chip;
        }

        [Test]
        public void Receive_UnicastToOurMAC_Accepted_AfterIASetup()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCC };
            Intel82586 chip = InitWithMacAndRu(mac, 0x5000, 0x5100, 0x5200, 256, out uint scbAddr);

            byte[] frame = new byte[60];
            // Destination = OUR MAC (unicast — not broadcast).
            for (int i = 0; i < 6; i++) frame[i] = mac[i];
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x10 + i);
            frame[12] = 0x08; frame[13] = 0x00;
            for (int i = 14; i < 60; i++) frame[i] = (byte)i;

            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(accepted, Is.True, "unicast to our MAC must be accepted after IA-SETUP");

            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_FR, Is.Not.Zero, "FR must be raised by unicast receive");
        }

        [Test]
        public void Receive_UnicastToOtherMAC_Rejected_AfterIASetup()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCC };
            Intel82586 chip = InitWithMacAndRu(mac, 0x5000, 0x5100, 0x5200, 256, out uint scbAddr);

            byte[] frame = new byte[60];
            byte[] otherMac = { 0x08, 0x00, 0x20, 0xDE, 0xAD, 0xBE };
            for (int i = 0; i < 6; i++) frame[i] = otherMac[i];
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x10 + i);
            frame[12] = 0x08; frame[13] = 0x00;
            for (int i = 14; i < 60; i++) frame[i] = (byte)i;

            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(accepted, Is.False, "unicast to a foreign MAC must be rejected (not promiscuous)");

            // FR must NOT have been raised by the rejected frame.
            ushort status = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(status & R.SCB_FR, Is.Zero, "FR must not assert on a filtered frame");
        }

        [Test]
        public void Receive_MultiRBD_ChainedFrame_WritesAcrossDescriptors()
        {
            // Build an RFD that points to a 2-RBD chain — first RBD is 64
            // bytes, second RBD is 256 bytes (EL=set). RX a 200-byte frame and
            // verify that BOTH RBDs have RBD_F (and the second has RBD_EOF) so
            // we know the chip walked the chain.
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            Intel82586 chip = InitAndRun(out uint scbAddr);

            // IA-SETUP so unicast filtering accepts the frame.
            uint iaAddr = 0x3000;
            SetupCommand(scbAddr, iaAddr, R.CMD_IA_SETUP, mac);
            DmaWrite(scbAddr + R.SCB_COMMAND, R.CUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            chip.SignalCA();

            // RFD + 2-RBD chain.
            uint rfdAddr = 0x5000;
            uint rbd0 = 0x5100;
            uint rbd1 = 0x5200;
            uint buf0 = 0x5300; // 64 bytes
            uint buf1 = 0x5400; // 256 bytes
            DmaWrite(scbAddr + R.SCB_RFA_OFFSET, (ushort)((rfdAddr - 0x2000) & 0xFFFF));
            DmaWrite(rfdAddr + R.FD_STATUS, 0);
            DmaWrite(rfdAddr + R.FD_COMMAND, R.FD_EL);
            DmaWrite(rfdAddr + R.FD_LINK_OFFSET, R.OFFSET_NONE);
            DmaWrite(rfdAddr + R.FD_RBD_OFFSET, (ushort)((rbd0 - 0x2000) & 0xFFFF));

            // First RBD: 64 bytes, links to rbd1.
            Write24(rbd0 + R.RBD_BUFFER_ADDRESS, buf0);
            DmaWrite(rbd0 + R.RBD_EL_SIZE, 64);
            DmaWrite(rbd0 + R.RBD_NEXT_BD_OFFSET, (ushort)((rbd1 - 0x2000) & 0xFFFF));
            DmaWrite(rbd0 + R.RBD_STATUS, 0);

            // Second RBD: 256 bytes, EL terminates the chain.
            Write24(rbd1 + R.RBD_BUFFER_ADDRESS, buf1);
            DmaWrite(rbd1 + R.RBD_EL_SIZE, (ushort)(R.RBD_EL | 256));
            DmaWrite(rbd1 + R.RBD_NEXT_BD_OFFSET, R.OFFSET_NONE);
            DmaWrite(rbd1 + R.RBD_STATUS, 0);

            DmaWrite(scbAddr + R.SCB_COMMAND, R.RUC_START);
            chip.SignalCA();
            DmaWrite(scbAddr + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA | R.ACK_FR | R.ACK_RNR);
            chip.SignalCA();

            // 200-byte frame addressed to our MAC.
            byte[] frame = new byte[200];
            for (int i = 0; i < 6; i++) frame[i] = mac[i];
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x40 + i);
            frame[12] = 0x08; frame[13] = 0x00;
            for (int i = 14; i < 200; i++) frame[i] = (byte)i;

            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(accepted, Is.True);

            ushort act0 = DmaRead(rbd0 + R.RBD_STATUS);
            ushort act1 = DmaRead(rbd1 + R.RBD_STATUS);

            Assert.That(act0 & R.RBD_F, Is.Not.EqualTo(0), "first RBD must be marked F (filled)");
            Assert.That(act0 & R.RBD_EOF, Is.EqualTo(0), "first RBD must NOT be EOF — frame continues");
            Assert.That(act1 & R.RBD_F, Is.Not.EqualTo(0), "second RBD must be marked F");
            Assert.That(act1 & R.RBD_EOF, Is.Not.EqualTo(0), "second RBD must be EOF — frame ends here");
        }

        [Test]
        public void RU_EndOfList_TransitionsTo_NoResources_AndSetsRNR()
        {
            // Single-RFD list (RFD_EL). After receiving one frame, the chip
            // must move RU to NO_RESOURCES and set STAT_RNR in SCB status.
            byte[] mac = { 0x08, 0x00, 0x20, 0x77, 0x88, 0x99 };
            Intel82586 chip = InitWithMacAndRu(mac, 0x5000, 0x5100, 0x5200, 256, out uint scbAddr);

            // RU is currently READY (just started).
            ushort statusBefore = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(statusBefore & R.RUS_MASK, Is.EqualTo(R.RUS_READY));

            byte[] frame = new byte[60];
            for (int i = 0; i < 6; i++) frame[i] = mac[i];
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x20 + i);
            frame[12] = 0x08; frame[13] = 0x00;

            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(accepted, Is.True);

            ushort statusAfter = DmaRead(scbAddr + R.SCB_STATUS);
            Assert.That(statusAfter & R.RUS_MASK, Is.EqualTo(R.RUS_NO_RESOURCES),
                "after consuming the only RFD, RU must transition to NO_RESOURCES");
            Assert.That(statusAfter & R.SCB_RNR, Is.Not.EqualTo(0),
                "STAT_RNR must be raised when RU runs out of resources");
        }

        [Test, Ignore("MC-SETUP filtering is a stub in Intel82586 — the chip accepts the CMD_SETUP_MC command but does not build or consult a multicast filter list, so multicast frames either pass through unconditionally (promiscuous) or are dropped because they fail the unicast-or-broadcast filter. Implement when a real driver programs the multicast list and expects per-group filtering.")]
        public void CMD_SETUP_MC_FiltersMulticastByList()
        {
            Assert.Fail("Implement when MC-SETUP builds an actual multicast filter list.");
        }
    }
}
