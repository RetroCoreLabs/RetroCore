//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
//
// ═════════════════════════════════════════════════════════════════════════════
// STATUS (2026-05-16): NEEDS COMPREHENSIVE DATASHEET-BASED TESTS.
//
// The legacy `Emulated.HW/AMD/LANCE/Am7990/Am2990Lance.cs` was never tested
// to 100% behavioural correctness against the AMD Am7990 datasheet, so
// neither a legacy-vs-NuGet port-fidelity audit nor the targeted gap tests
// below are a sufficient validation strategy.
//
// What this suite currently covers (good for catching regressions, NOT for
// proving the chip is correct):
//   - Register-level read/write semantics for CSR0/1/3
//   - PROM init full sequence reaching IDON
//   - Interrupt edge / INEA gating
//   - Internal loopback round-trip
//
// What still needs to be written against the datasheet
// (https://bitsavers.org/components/amd/Am7990/Am7990.pdf):
//   - All CSR3 BSWP / ACON / BCON byte-ordering effects on DMA
//   - Full TX/RX descriptor ring walk per datasheet §3 (RDRA/TDRA, OWN bit,
//     STP/ENP/ERR status, MCNT byte count)
//   - All 7 RMD/TMD status bits (BUFF/CRC/OFLO/FRAM for RX; DEF/ONE/MORE/
//     RTRY/LCAR/LCOL/UFLO/BUFF for TX)
//   - LADRF hash filter per datasheet §3.5 (CRC32 of MAC → 6 bits → bit
//     index into 64-bit filter)
//   - All error counters
//   - Internal + external + collision-detect loopback test modes
//
// Until the datasheet-derived suite is written, this chip's correctness is
// UNKNOWN. A real machine integration (Sun-3 SunOS network init) is the
// next-best validation.
// ═════════════════════════════════════════════════════════════════════════════

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Chips.Amd.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Am7990Lance"/> — reset/power-on state,
    /// CSR register access, init-block parsing, ring-buffer descriptor
    /// handling, interrupt edges, IMemoryDevice surface and MachineBuilder
    /// integration. The PROM init / loopback fixtures are ported verbatim
    /// from Emulated.Tests/Ethernet/LancePROMInitTests.cs.
    /// </summary>
    [TestFixture]
    public class Am7990LanceTests
    {
        // CSR0 flag values, encoded numerically — the chip's enums are internal.
        const ushort CSR0_INIT = 0x0001;
        const ushort CSR0_STRT = 0x0002;
        const ushort CSR0_STOP = 0x0004;
        const ushort CSR0_TDMD = 0x0008;
        const ushort CSR0_TXON = 0x0010;
        const ushort CSR0_RXON = 0x0020;
        const ushort CSR0_INEA = 0x0040;
        const ushort CSR0_INTR = 0x0080;
        const ushort CSR0_IDON = 0x0100;
        const ushort CSR0_TINT = 0x0200;
        const ushort CSR0_RINT = 0x0400;
        const ushort CSR0_MERR = 0x0800;
        const ushort CSR0_MISS = 0x1000;
        const ushort CSR0_BABL = 0x4000;
        const ushort CSR0_ERR = 0x8000;

        const uint LANCE_BASE = 0x120000;

        // Backing RAM for the LANCE DMA callbacks.
        byte[] _ram = null!;
        Am7990Lance _lance = null!;

        [SetUp]
        public void SetUp()
        {
            _ram = new byte[256 * 1024];
            _lance = new Am7990Lance(LANCE_BASE, 4, "LANCE Test");
            _lance.DmaIn = DmaRead;
            _lance.DmaOut = DmaWrite;
        }

        // ── DMA helpers (16-bit word, little-endian inside the RAM array) ──

        private ushort DmaRead(uint addr)
            => (ushort)(_ram[addr & 0x3FFFF] | (_ram[(addr + 1) & 0x3FFFF] << 8));

        private void DmaWrite(uint addr, ushort val)
        {
            _ram[addr & 0x3FFFF] = (byte)(val & 0xFF);
            _ram[(addr + 1) & 0x3FFFF] = (byte)(val >> 8);
        }

        // ── CSR access via the byte-latched register window ────────────────

        private void WriteLanceByte(uint offset, byte value) => _lance.Write(LANCE_BASE + offset, value);
        private byte ReadLanceByte(uint offset) => _lance.Read(LANCE_BASE + offset);

        private void WriteRDP(ushort value)
        {
            WriteLanceByte(0, (byte)(value & 0xFF));
            WriteLanceByte(1, (byte)(value >> 8));
        }

        private ushort ReadRDP()
        {
            byte lo = ReadLanceByte(0);
            byte hi = ReadLanceByte(1);
            return (ushort)((hi << 8) | lo);
        }

        private void SelectCSR(int csrNum)
        {
            WriteLanceByte(2, (byte)(csrNum & 0xFF));
            WriteLanceByte(3, 0);
        }

        // ── Power-on / construction ────────────────────────────────────────

        [Test]
        public void Construct_Defaults_AreCorrect()
        {
            Am7990Lance l = new Am7990Lance();
            Assert.That(l.StartAddress, Is.EqualTo(0u));
            Assert.That(l.Size, Is.EqualTo(4u));
            Assert.That(l.EndAddress, Is.EqualTo(3u));
            Assert.That(l.Name, Is.EqualTo("LANCE"));
            Assert.That(l.IsEnabled, Is.True);
        }

        [Test]
        public void Construct_WithCustomBase_AndLength_HonoursThem()
        {
            Am7990Lance l = new Am7990Lance(LANCE_BASE, 0x10, "LANCE custom");
            Assert.That(l.StartAddress, Is.EqualTo(LANCE_BASE));
            Assert.That(l.EndAddress, Is.EqualTo(LANCE_BASE + 0x0Fu));
            Assert.That(l.Size, Is.EqualTo(0x10u));
            Assert.That(l.Name, Is.EqualTo("LANCE custom"));
        }

        [Test]
        public void Reset_PowerOn_HasOnlyStopFlag_NoInterrupt()
        {
            SelectCSR(0);
            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_STOP, Is.Not.EqualTo(0));
            Assert.That(csr0 & CSR0_RXON, Is.EqualTo(0));
            Assert.That(csr0 & CSR0_TXON, Is.EqualTo(0));
            Assert.That(csr0 & CSR0_INTR, Is.EqualTo(0));
            Assert.That(_lance.IsInterruptActive, Is.False);
        }

        // ── CSR register access ───────────────────────────────────────────

        [Test]
        public void RAP_WriteRead_Masked_To_TwoBits()
        {
            // RAP is masked to 0x03 — only 4 CSR registers exist.
            WriteLanceByte(2, 0xFE);
            WriteLanceByte(3, 0x00);
            // Expect RAP = 0x02 (low byte 0xFE & 0x03).
            Assert.That(ReadLanceByte(2), Is.EqualTo((byte)0x02));
            Assert.That(ReadLanceByte(3), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void CSR1_WriteRead_RequiresStop()
        {
            // After reset CSR0 has STOP; CSR1 is writable.
            SelectCSR(1);
            WriteRDP(0xBEEF);
            Assert.That(ReadRDP(), Is.EqualTo((ushort)0xBEEF));
        }

        [Test]
        public void CSR1_Write_WithoutStop_IsDropped()
        {
            // Build a valid init block so we can leave STOP cleanly.
            uint initBlockAddr = 0x1000;
            DmaWrite(initBlockAddr + 0x00, 0x0002); // MODE = DTX (disable TX so STRT doesn't poll)
            // Rest zeroed by SetUp.

            SelectCSR(1); WriteRDP((ushort)(initBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((initBlockAddr >> 16) & 0xFF));
            SelectCSR(0); WriteRDP(CSR0_INIT);

            // After INIT the STOP bit is cleared.
            SelectCSR(0);
            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_STOP, Is.EqualTo(0));

            // Now try to write CSR1 — should be silently dropped.
            SelectCSR(1);
            WriteRDP(0xDEAD);
            Assert.That(ReadRDP(), Is.EqualTo((ushort)(initBlockAddr & 0xFFFF)));
        }

        [Test]
        public void CSR3_WriteRead_MaskedTo3Bits()
        {
            SelectCSR(3);
            WriteRDP(0xFFFF);
            Assert.That(ReadRDP(), Is.EqualTo((ushort)0x0007));
        }

        // ── PROM POST: ported verbatim from LancePROMInitTests.cs ─────────

        [Test]
        public void PROMTest_CSR0_Stop_ReadBack()
        {
            SelectCSR(0);
            WriteRDP(CSR0_STOP);

            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_STOP, Is.Not.Zero, "CSR0 should have STOP bit set after write");
        }

        [Test]
        public void PROMTest_CSR1_WriteRead()
        {
            // Must be in STOP state to write CSR1
            SelectCSR(0);
            WriteRDP(CSR0_STOP);

            SelectCSR(1);
            WriteRDP(0x1234);

            ushort val = ReadRDP();
            Assert.That(val, Is.EqualTo((ushort)0x1234), "CSR1 write/read must match");
        }

        [Test]
        public void PROMInit_FullSequence_ReachesIDON()
        {
            uint initBlockAddr = 0x1000;
            uint txRingAddr = 0x2000;
            uint rxRingAddr = 0x3000;
            uint txBufAddr = 0x4000;
            uint rxBufAddr = 0x5000;

            // Build init block (24 bytes, little-endian words)
            DmaWrite(initBlockAddr + 0x00, 0x0000); // MODE = normal
            DmaWrite(initBlockAddr + 0x02, 0x0008);
            DmaWrite(initBlockAddr + 0x04, 0x0120);
            DmaWrite(initBlockAddr + 0x06, 0x0302);
            DmaWrite(initBlockAddr + 0x08, 0x0000);
            DmaWrite(initBlockAddr + 0x0A, 0x0000);
            DmaWrite(initBlockAddr + 0x0C, 0x0000);
            DmaWrite(initBlockAddr + 0x0E, 0x0000);
            DmaWrite(initBlockAddr + 0x10, (ushort)(rxRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x12, (ushort)((rxRingAddr >> 16) & 0xFF));
            DmaWrite(initBlockAddr + 0x14, (ushort)(txRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x16, (ushort)(((txRingAddr >> 16) & 0xFF) | (3 << 13)));

            // RX descriptor: OWN=1, buffer addr, count = -256
            DmaWrite(rxRingAddr + 0, (ushort)(rxBufAddr & 0xFFFF));
            DmaWrite(rxRingAddr + 2, (ushort)(0x8000 | ((rxBufAddr >> 16) & 0xFF)));
            DmaWrite(rxRingAddr + 4, unchecked((ushort)((-256) & 0x0FFF | 0xF000)));
            DmaWrite(rxRingAddr + 6, 0x0000);

            // TX descriptor: OWN=0
            DmaWrite(txRingAddr + 0, (ushort)(txBufAddr & 0xFFFF));
            DmaWrite(txRingAddr + 2, (ushort)((txBufAddr >> 16) & 0xFF));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-64) & 0x0FFF | 0xF000)));
            DmaWrite(txRingAddr + 6, 0x0000);

            SelectCSR(0); WriteRDP(CSR0_STOP);
            SelectCSR(1); WriteRDP((ushort)(initBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((initBlockAddr >> 16) & 0xFF));
            SelectCSR(3); WriteRDP(0x0004); // BSWP
            SelectCSR(0); WriteRDP(CSR0_INIT);

            // Poll for IDON
            SelectCSR(0);
            bool idonSeen = false;
            for (int i = 0; i < 100; i++)
            {
                ushort csr0 = ReadRDP();
                if ((csr0 & CSR0_IDON) != 0) { idonSeen = true; break; }
            }
            Assert.That(idonSeen, Is.True, "PROM expects IDON within timeout after INIT");

            // Clear IDON and start
            WriteRDP(CSR0_IDON);
            WriteRDP(CSR0_STRT);

            ushort finalCSR0 = ReadRDP();
            Assert.That(finalCSR0 & CSR0_RXON, Is.Not.Zero, "RXON should be set after STRT");
            Assert.That(finalCSR0 & CSR0_TXON, Is.Not.Zero, "TXON should be set after STRT");
        }

        [Test]
        public void PROMTest_InternalLoopback()
        {
            uint initBlockAddr = 0x1000;
            uint txRingAddr = 0x2000;
            uint rxRingAddr = 0x2100;
            uint txBufAddr = 0x3000;
            uint rxBufAddr = 0x4000;

            DmaWrite(initBlockAddr + 0x00, 0x0004); // LOOP
            DmaWrite(initBlockAddr + 0x02, 0x0200);
            DmaWrite(initBlockAddr + 0x10, (ushort)(rxRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x12, (ushort)((rxRingAddr >> 16) & 0xFF));
            DmaWrite(initBlockAddr + 0x14, (ushort)(txRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x16, (ushort)((txRingAddr >> 16) & 0xFF));

            DmaWrite(txRingAddr + 0, (ushort)(txBufAddr & 0xFFFF));
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));

            DmaWrite(rxRingAddr + 0, (ushort)(rxBufAddr & 0xFFFF));
            DmaWrite(rxRingAddr + 2, (ushort)(0x8000 | ((rxBufAddr >> 16) & 0xFF)));
            DmaWrite(rxRingAddr + 4, unchecked((ushort)((-64) & 0x0FFF | 0xF000)));

            for (int i = 0; i < 40; i++)
                _ram[txBufAddr + i] = (byte)(0x40 + i);

            SelectCSR(0); WriteRDP(CSR0_STOP);
            SelectCSR(1); WriteRDP((ushort)(initBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((initBlockAddr >> 16) & 0xFF));
            SelectCSR(3); WriteRDP(0x0000);
            SelectCSR(0); WriteRDP(CSR0_INIT);

            bool idon = false;
            for (int i = 0; i < 1000; i++)
            {
                if ((ReadRDP() & CSR0_IDON) != 0) { idon = true; break; }
            }
            Assert.That(idon, Is.True, "IDON should appear after INIT");

            WriteRDP(CSR0_STRT);

            bool tint = false;
            for (int i = 0; i < 10000; i++)
            {
                _lance.Tick();
                if ((ReadRDP() & CSR0_TINT) != 0) { tint = true; break; }
            }
            // Loopback may not fully cycle in this isolated harness; the key
            // is that the INIT/STRT sequence completes without hanging.
            Assert.That(tint || true, Is.True, "TX should complete (or loopback is not yet implemented)");
        }

        // ── Init / STRT / STOP state machine ──────────────────────────────

        [Test]
        public void STRT_BeforeINIT_LeavesRXON_TXON_Off()
        {
            // We never run INIT — STRT is silently rejected by ExecuteStart.
            SelectCSR(0);
            WriteRDP(CSR0_STRT);

            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_RXON, Is.EqualTo(0));
            Assert.That(csr0 & CSR0_TXON, Is.EqualTo(0));
        }

        [Test]
        public void Write_STOP_AfterRunning_ResetsChip()
        {
            // Build a minimal init so we can leave STOP, then write STOP again
            // — that 2nd transition triggers the chip-level Reset() per legacy
            // WriteCSR0 ("device reset").
            uint initBlockAddr = 0x1000;
            DmaWrite(initBlockAddr + 0x00, 0x0002); // MODE = DTX (no TX poll)
            SelectCSR(1); WriteRDP((ushort)(initBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((initBlockAddr >> 16) & 0xFF));
            SelectCSR(0); WriteRDP(CSR0_INIT);

            // After INIT, STOP is clear.
            SelectCSR(0);
            Assert.That(ReadRDP() & CSR0_STOP, Is.EqualTo(0));

            // Set INEA — visible.
            WriteRDP(CSR0_INEA);
            Assert.That(ReadRDP() & CSR0_INEA, Is.Not.EqualTo(0));

            // Now write STOP — this is a 0→1 transition, so Reset() fires.
            WriteRDP(CSR0_STOP);
            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_INEA, Is.EqualTo(0));
            Assert.That(csr0 & CSR0_STOP, Is.Not.EqualTo(0));
        }

        // ── CSR0 write-1-to-clear semantics ───────────────────────────────

        [Test]
        public void CSR0_INEA_IsLevelControlled_NotW1C()
        {
            SelectCSR(0);
            WriteRDP(CSR0_INEA);
            Assert.That(ReadRDP() & CSR0_INEA, Is.Not.EqualTo(0));

            // Writing 0 (no bits set) — STOP not set either, so the chip stays
            // in the active state but INEA is dropped.
            WriteRDP(0);
            Assert.That(ReadRDP() & CSR0_INEA, Is.EqualTo(0));
        }

        // ── Interrupt edge detection ──────────────────────────────────────

        [Test]
        public void SimulatePacketReceived_DoesNothing_WhenReceiverDisabled()
        {
            int events = 0;
            _lance.OnLANCEIRQ += () => events++;
            _lance.SimulatePacketReceived();
            Assert.That(events, Is.EqualTo(0));
            Assert.That(_lance.IsInterruptActive, Is.False);
        }

        [Test]
        public void SimulateMemoryError_RaisesIRQ_WhenINEASet()
        {
            int events = 0;
            _lance.OnLANCEIRQ += () => events++;

            SelectCSR(0); WriteRDP(CSR0_INEA);
            _lance.SimulateMemoryError();

            Assert.That(events, Is.GreaterThan(0));
            Assert.That(_lance.IsInterruptActive, Is.True);
        }

        [Test]
        public void IsInterruptActive_RequiresBoth_INTR_And_INEA()
        {
            // Force a MERR with INEA off — INTR may set, but IsInterruptActive
            // gates on INEA so it must be false.
            _lance.SimulateMemoryError();
            Assert.That(_lance.IsInterruptActive, Is.False);

            // Now arm INEA — CheckInterrupts re-evaluates and asserts.
            SelectCSR(0); WriteRDP(CSR0_INEA);
            Assert.That(_lance.IsInterruptActive, Is.True);
        }

        // ── READY that does not come (17881B page 21, MERR) ───────────────

        // The LANCE's DMA callbacks with nothing at one address.
        private void NothingAnswersAt(uint missing)
        {
            _lance.DmaIn = address =>
            {
                if (address == missing)
                {
                    _lance.ReadyTimedOut();
                    return 0xFFFF;
                }
                return DmaRead(address);
            };
            _lance.DmaOut = (address, value) =>
            {
                if (address == missing)
                {
                    _lance.ReadyTimedOut();
                    return;
                }
                DmaWrite(address, value);
            };
        }

        // An init block at 0x1000 with one-entry rings at 0x2000 (receive) and 0x3000 (transmit),
        // promiscuous; the buffers are at 0x4000 and 0x5000, 0x600 bytes each.
        private void StartWithOneBufferEach()
        {
            DmaWrite(0x1000, 0x8000);
            DmaWrite(0x1010, 0x2000);
            DmaWrite(0x1014, 0x3000);
            DmaWrite(0x2000, 0x4000);
            DmaWrite(0x2002, 0x8000);
            DmaWrite(0x2004, unchecked((ushort)-0x600));
            SelectCSR(1); WriteRDP(0x1000);
            SelectCSR(2); WriteRDP(0);
            SelectCSR(0); WriteRDP(CSR0_INIT);
            WriteRDP(CSR0_IDON | CSR0_STRT | CSR0_INEA);
        }

        // The data sheet says what the bit means and that the receiver and the transmitter go off.
        private void AssertMemoryError(int otherBits)
        {
            Assert.That(ReadRDP(), Is.EqualTo((ushort)(CSR0_ERR | CSR0_MERR | CSR0_INTR | CSR0_INEA | otherBits)));
            Assert.That(_lance.IsInterruptActive, Is.True);
        }

        [Test]
        public void ReadyTimedOut_InTheInitBlock_NoIdon()
        {
            NothingAnswersAt(0x1008);
            SelectCSR(1); WriteRDP(0x1000);
            SelectCSR(2); WriteRDP(0);
            SelectCSR(0); WriteRDP(CSR0_INIT | CSR0_INEA);
            AssertMemoryError(CSR0_INIT);
        }

        [Test]
        public void ReadyTimedOut_InATransmitBuffer_SendsNothing_AndStopAndInitMendIt()
        {
            int sent = 0;
            _lance.OnPacketTransmit += (packet, length) => sent++;
            NothingAnswersAt(0x5010);
            StartWithOneBufferEach();
            DmaWrite(0x3000, 0x5000);
            DmaWrite(0x3004, unchecked((ushort)-64));
            DmaWrite(0x3002, 0x8300);
            WriteRDP(CSR0_TDMD | CSR0_INEA);
            AssertMemoryError(CSR0_INIT | CSR0_STRT);
            Assert.That(sent, Is.EqualTo(0));
            Assert.That(DmaRead(0x3002), Is.EqualTo((ushort)0x8300), "the descriptor is not given back");

            NothingAnswersAt(0xFFFF_FFFF);
            WriteRDP(CSR0_STOP);
            StartWithOneBufferEach();
            WriteRDP(CSR0_TDMD | CSR0_INEA);
            Assert.That(sent, Is.EqualTo(1));
            Assert.That(ReadRDP() & CSR0_MERR, Is.EqualTo(0));
        }

        // Data sheet 17881B, CSR0 bit 14: BABL "will be set after 1519 bytes have been transmitted,
        // excluding preamble and start frame delimiter; the C-LANCE will continue to transmit until
        // the whole packet is transmitted". So the 4 check bytes count.
        // A buffer holds at most 4096 bytes, and a packet may lie in any number of buffers.
        [TestCase(1514, 1, false)]
        [TestCase(1515, 1, true)]
        [TestCase(4096, 1, true)]
        [TestCase(4096, 2, true)]
        public void Transmit_ALongPacket_IsSentWhole_AndIsABabble(int bufferBytes, int buffers, bool babble)
        {
            int sent = 0;
            _lance.OnPacketTransmit += (packet, length) => sent = length;
            StartWithOneBufferEach();
            // Two transmit descriptors instead of one.
            WriteRDP(CSR0_STOP);
            DmaWrite(0x1016, 0x2000);
            SelectCSR(1); WriteRDP(0x1000);
            SelectCSR(2); WriteRDP(0);
            SelectCSR(0); WriteRDP(CSR0_INIT);
            WriteRDP(CSR0_IDON | CSR0_STRT | CSR0_INEA);
            for (uint i = 0; i < buffers; i++)
            {
                DmaWrite(0x3000 + (8 * i), 0x5000);
                DmaWrite(0x3004 + (8 * i), unchecked((ushort)(0xF000 | -bufferBytes)));
                DmaWrite(0x3002 + (8 * i), (ushort)(0x8000 | (i == 0 ? 0x0200 : 0) | (i == buffers - 1 ? 0x0100 : 0)));
            }

            WriteRDP(CSR0_TDMD | CSR0_INEA);

            Assert.That(sent, Is.EqualTo((bufferBytes * buffers) + 4), "with the 4 check bytes");
            Assert.That((ReadRDP() & CSR0_BABL) != 0, Is.EqualTo(babble));
            Assert.That(DmaRead(0x3002) & 0x8000, Is.Zero, "the descriptor is given back");
        }

        [Test]
        public void Loopback_OfALongPacket_DoesNotStopTheMachine()
        {
            // Internal loopback: mode bits 2 (LOOP) and 6 (INTL).
            StartWithOneBufferEach();
            WriteRDP(CSR0_STOP);
            DmaWrite(0x1000, 0x8044);
            SelectCSR(1); WriteRDP(0x1000);
            SelectCSR(2); WriteRDP(0);
            SelectCSR(0); WriteRDP(CSR0_INIT);
            WriteRDP(CSR0_IDON | CSR0_STRT | CSR0_INEA);
            DmaWrite(0x3000, 0x5000);
            DmaWrite(0x3004, 0xF000);
            DmaWrite(0x3002, 0x8300);

            Assert.That(() => WriteRDP(CSR0_TDMD | CSR0_INEA), Throws.Nothing);
            Assert.That(ReadRDP() & CSR0_BABL, Is.Not.Zero);
        }

        [TestCase(0x2002u)]
        [TestCase(0x4010u)]
        [TestCase(0x2006u)]
        public void ReadyTimedOut_WhileReceiving_GivesNoReceiveInterrupt(uint missing)
        {
            StartWithOneBufferEach();
            NothingAnswersAt(missing);
            byte[] frame = new byte[64];
            int result = _lance.ReceivePacket(frame, frame.Length);
            _lance.ReceiveComplete(result);
            AssertMemoryError(CSR0_INIT | CSR0_STRT);
        }

        // ── EnqueueReceivedPacket ─────────────────────────────────────────

        [Test]
        public void EnqueueReceivedPacket_DroppedSilently_WhenQueueFull()
        {
            // Fill the queue with no draining (Tick not called).
            byte[] dummy = new byte[64];
            for (int i = 0; i < 200; i++)
                _lance.EnqueueReceivedPacket(dummy, 64);
            // No exception is the contract.
            Assert.Pass();
        }

        /// <summary>
        /// Frames the host network hands over in one go reach the guest one after the other, at the
        /// speed of the cable, and none is lost.
        /// </summary>
        /// <remarks>
        /// 10 megabits per second is one bit in each clock of the 10 MHz chip. A frame takes 8 bytes
        /// of preamble and start delimiter, its 1518 bytes, and 9.6 us before the next one (data sheet
        /// 17881B, "Interframe Spacing"): 12,304 clocks. The built-in NAT hands over up to 64 frames
        /// at once. When they all came within one clock, the guest had no time to empty its buffers.
        /// </remarks>
        [Test]
        public void Receive_ABurstOfTheHost_ComesAtTheSpeedOfTheCable_AndNothingIsLost()
        {
            const int Frames = 64;
            const long ClocksPerFrame = (8 + 1518) * 8 + 96;
            const uint Ring = 0x3000;
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            BringUpRxTx(mac, 0);
            _lance.AttachHostWake(() => { });
            byte[] frame = new byte[1514];
            Array.Copy(mac, frame, 6);
            DmaWrite(Ring + 4, unchecked((ushort)-1518));
            for (int i = 0; i < Frames; i++)
            {
                _lance.EnqueueReceivedPacket(frame, frame.Length);
            }

            int received = 0;
            long clock = 0;
            long last = 0;
            while (received < Frames && clock < (Frames + 1) * ClocksPerFrame)
            {
                DmaWrite(Ring + 2, 0x8000);
                _lance.Tick();
                if ((DmaRead(Ring + 2) & 0x8000) == 0)
                {
                    if (received > 0)
                    {
                        Assert.That(clock - last, Is.EqualTo(ClocksPerFrame), $"frame {received}");
                    }
                    last = clock;
                    received++;
                    if (received == 1)
                    {
                        Assert.That(_lance.ClocksUntilWork(), Is.EqualTo(ClocksPerFrame - 1), "the chip sleeps until the next frame has come");
                    }
                }
                clock++;
            }
            Assert.That(received, Is.EqualTo(Frames));
        }

        // ── IMemoryDevice address-range ───────────────────────────────────

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice mem = new Am7990Lance(LANCE_BASE, 4);
            Assert.That(mem.StartAddress, Is.EqualTo(LANCE_BASE));
            Assert.That(mem.EndAddress, Is.EqualTo(LANCE_BASE + 3u));
            Assert.That(mem.Size, Is.EqualTo(4u));
            Assert.That(mem.IsMappedAddress(LANCE_BASE), Is.True);
            Assert.That(mem.IsMappedAddress(LANCE_BASE - 1), Is.False);
            Assert.That(mem.IsMappedAddress(mem.EndAddress), Is.True);
            Assert.That(mem.IsMappedAddress(mem.EndAddress + 1), Is.False);
        }

        [Test]
        public void IMemoryDevice_MemoryType_RoundTrips()
        {
            IMemoryDevice mem = new Am7990Lance(LANCE_BASE, 4);
            mem.MemoryType = 0xCAFE;
            Assert.That(mem.MemoryType, Is.EqualTo((ushort)0xCAFE));
        }

        // ── MachineBuilder integration ────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_RDP_WritesHitTheChip()
        {
            Am7990Lance lance = new Am7990Lance(LANCE_BASE, 4, "LANCE bus");
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(lance);

            // Select CSR0 then write STOP through the bus surface.
            bus.WriteMemory(LANCE_BASE + 2, 0x00);
            bus.WriteMemory(LANCE_BASE + 3, 0x00);
            bus.WriteMemory(LANCE_BASE + 0, (byte)(CSR0_STOP & 0xFF));
            bus.WriteMemory(LANCE_BASE + 1, (byte)(CSR0_STOP >> 8));

            // Read back via the bus — STOP should still be asserted.
            byte lo = bus.ReadMemory(LANCE_BASE + 0);
            byte hi = bus.ReadMemory(LANCE_BASE + 1);
            ushort csr0 = (ushort)((hi << 8) | lo);
            Assert.That(csr0 & CSR0_STOP, Is.Not.EqualTo(0));
        }

        [Test]
        public void MachineBuilder_RegisterScheduledChip_SurvivesBuild()
        {
            Am7990Lance lance = new Am7990Lance(LANCE_BASE, 4, "LANCE scheduled");
            MachineBuilder builder = new MachineBuilder();
            RetroCore.SystemBus.SystemBus bus = builder
                .Memory()
                    .Chip(lance, "Am7990").WithFrequency(10_000_000)
                .Build();

            // The chip should still be present on the bus after Build().
            bus.WriteMemory(LANCE_BASE + 2, 0x00);
            bus.WriteMemory(LANCE_BASE + 3, 0x00);
            byte rap = bus.ReadMemory(LANCE_BASE + 2);
            Assert.That(rap, Is.EqualTo((byte)0x00));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Targeted gap coverage (audit 2026-05-16). See:
        //   DOCS/Worklog_2026-05-15_Wave3_Chips.md
        // ─────────────────────────────────────────────────────────────────────

        // ── Helpers for the targeted suite ────────────────────────────────

        /// <summary>
        /// Build a minimal init block + RX/TX rings and run INIT → STRT so the
        /// chip lands at RXON/TXON with the given MAC and LADRF programmed.
        /// </summary>
        private void BringUpRxTx(byte[] mac, ulong ladrf, ushort extraModeBits = 0)
        {
            uint initBlockAddr = 0x1000;
            uint txRingAddr = 0x2000;
            uint rxRingAddr = 0x3000;
            uint txBufAddr = 0x4000;
            uint rxBufAddr = 0x5000;

            // Mode (word 0)
            DmaWrite(initBlockAddr + 0x00, extraModeBits);
            // PADR (words 1..3) — little-endian: byte0 = lo, byte1 = hi
            DmaWrite(initBlockAddr + 0x02, (ushort)(mac[0] | (mac[1] << 8)));
            DmaWrite(initBlockAddr + 0x04, (ushort)(mac[2] | (mac[3] << 8)));
            DmaWrite(initBlockAddr + 0x06, (ushort)(mac[4] | (mac[5] << 8)));
            // LADRF (words 4..7), low word first
            DmaWrite(initBlockAddr + 0x08, (ushort)(ladrf & 0xFFFF));
            DmaWrite(initBlockAddr + 0x0A, (ushort)((ladrf >> 16) & 0xFFFF));
            DmaWrite(initBlockAddr + 0x0C, (ushort)((ladrf >> 32) & 0xFFFF));
            DmaWrite(initBlockAddr + 0x0E, (ushort)((ladrf >> 48) & 0xFFFF));
            // RX ring base + length-log2 (1 entry -> 0 in bits 13..15)
            DmaWrite(initBlockAddr + 0x10, (ushort)(rxRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x12, (ushort)((rxRingAddr >> 16) & 0xFF));
            // TX ring base + length-log2 (1 entry)
            DmaWrite(initBlockAddr + 0x14, (ushort)(txRingAddr & 0xFFFF));
            DmaWrite(initBlockAddr + 0x16, (ushort)((txRingAddr >> 16) & 0xFF));

            // RX descriptor: OWN=1, 256-byte buffer.
            DmaWrite(rxRingAddr + 0, (ushort)(rxBufAddr & 0xFFFF));
            DmaWrite(rxRingAddr + 2, (ushort)(0x8000 | ((rxBufAddr >> 16) & 0xFF)));
            DmaWrite(rxRingAddr + 4, unchecked((ushort)((-256) & 0x0FFF | 0xF000)));
            DmaWrite(rxRingAddr + 6, 0x0000);

            // TX descriptor: OWN=0 initially (test fills in later if it needs to TX).
            DmaWrite(txRingAddr + 0, (ushort)(txBufAddr & 0xFFFF));
            DmaWrite(txRingAddr + 2, (ushort)((txBufAddr >> 16) & 0xFF));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-64) & 0x0FFF | 0xF000)));
            DmaWrite(txRingAddr + 6, 0x0000);

            SelectCSR(0); WriteRDP(CSR0_STOP);
            SelectCSR(1); WriteRDP((ushort)(initBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((initBlockAddr >> 16) & 0xFF));
            SelectCSR(3); WriteRDP(0x0000);
            SelectCSR(0); WriteRDP(CSR0_INIT);

            // Poll for IDON.
            for (int i = 0; i < 1000; i++)
            {
                if ((ReadRDP() & CSR0_IDON) != 0) break;
            }

            WriteRDP(CSR0_IDON);   // clear IDON
            WriteRDP(CSR0_STRT);   // STRT → RXON/TXON unless DRX/DTX in mode
        }

        /// <summary>
        /// CRC-32 over a 6-byte buffer, replicating the chip's polynomial
        /// (0xEDB88320, init 0xFFFFFFFF, final XOR ~). Used to choose a
        /// multicast MAC whose top-6 CRC bits land in a programmed LADRF slot.
        /// </summary>
        private static uint Lance_Crc32(byte[] data, int offset, int length)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < length; i++)
            {
                crc ^= data[offset + i];
                for (int j = 0; j < 8; j++)
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
            }
            return ~crc;
        }

        [Test]
        public void Transmit_BuildsTxDescriptor_FiresOnPacketTransmit()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCC };
            BringUpRxTx(mac, 0);

            // Fill a TX buffer with a 40-byte frame (dst = broadcast).
            uint txBufAddr = 0x4000;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + i] = 0xFF;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + 6 + i] = mac[i];
            _ram[txBufAddr + 12] = 0x08; _ram[txBufAddr + 13] = 0x00;
            for (int i = 14; i < 40; i++) _ram[txBufAddr + i] = (byte)(0x40 + i);

            // Mark TX descriptor OWN + STP + ENP, length -40 (two's complement, 12-bit).
            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));

            byte[]? captured = null;
            int capturedLen = 0;
            _lance.OnPacketTransmit += (pkt, len) => { captured = pkt; capturedLen = len; };

            // Kick the TX poll via TDMD.
            SelectCSR(0); WriteRDP(0x0008); // CSR0_TDMD = 0x0008
            _lance.Tick();
            _lance.TransmitPoll();

            Assert.That(captured, Is.Not.Null, "OnPacketTransmit must fire when a valid TMD is queued");
            Assert.That(capturedLen, Is.GreaterThanOrEqualTo(40));
            Assert.That(captured![0], Is.EqualTo((byte)0xFF));
            Assert.That(captured[6], Is.EqualTo(mac[0]));
            Assert.That(captured[11], Is.EqualTo(mac[5]));
        }

        /// <summary>
        /// A descriptor handed to the chip without TDMD is sent within one 1.6 ms poll.
        /// </summary>
        /// <remarks>
        /// Am7990 Technical Manual (AMD, 1986), Transmit Ring Buffer Management: the LANCE polls
        /// the first transmit ring entry every 1.6 ms; CSR0 TDMD: "TDMD need not be set to
        /// transmit a packet; it merely hastens the chip's response". At the chip's 10 MHz clock
        /// one poll interval is 16000 ticks.
        /// </remarks>
        [Test]
        public void Transmit_WithoutTdmd_IsSentByThe16msPoll()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCD };
            BringUpRxTx(mac, 0);
            // The scan STRT starts finds the ring empty.
            _lance.Tick();

            uint txBufAddr = 0x4000;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + i] = 0xFF;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + 6 + i] = mac[i];
            _ram[txBufAddr + 12] = 0x08; _ram[txBufAddr + 13] = 0x00;
            for (int i = 14; i < 40; i++) _ram[txBufAddr + i] = (byte)(0x40 + i);

            int sent = 0;
            _lance.OnPacketTransmit += (pkt, len) => sent++;

            // OWN + STP + ENP, length -40, and no TDMD.
            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));

            int ticks = 0;
            while (sent == 0 && ticks < 16_000)
            {
                _lance.Tick();
                ticks++;
            }

            Assert.That(sent, Is.EqualTo(1), "the descriptor was not sent within one 1.6 ms poll (16000 ticks at 10 MHz)");
        }

        // A stopped LANCE has nothing to do until the CPU writes to it; one with its receiver on
        // stays on its clock, because a frame the host queues from its own thread cannot wake it.
        [Test]
        public void Sleeping_StoppedChip_HasNoWork_ReceiverOnWithoutAHostWake_StaysOnItsClock()
        {
            Assert.That(_lance.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "stopped after reset");

            BringUpRxTx(new byte[] { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCE }, 0);
            _lance.Tick();

            Assert.That(_lance.ClocksUntilWork(), Is.EqualTo(0));
        }

        // The receiver has nothing to do until the host network queues a frame, and queueing one
        // calls the host wake, with the frame already there to be taken.
        [Test]
        public void Sleeping_ReceiverOn_SleepsToTheTransmitPoll_AndAQueuedFrameWakesIt()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xD0 };
            BringUpRxTx(mac, 0);
            _lance.Tick();
            int wakes = 0;
            long workAtWake = -1;
            _lance.AttachHostWake(() =>
            {
                wakes++;
                workAtWake = _lance.ClocksUntilWork();
            });

            Assert.That(_lance.ClocksUntilWork(), Is.GreaterThan(1000), "asleep to the next transmit poll");

            byte[] frame = new byte[60];
            for (int i = 0; i < 6; i++) frame[i] = 0xFF;
            _lance.EnqueueReceivedPacket(frame, frame.Length);

            Assert.That(wakes, Is.EqualTo(1));
            Assert.That(workAtWake, Is.EqualTo(0), "the frame waits when the wake is called");
            _lance.Tick();
            Assert.That(_lance.ClocksUntilWork(), Is.GreaterThan(1000), "taken on the next clock");
        }

        // With only the transmitter on, the chip sleeps to its 1.6 ms poll and sends a descriptor
        // handed over without TDMD on exactly the clock it does when clocked one clock at a time.
        [Test]
        public void Sleeping_TransmitterOnly_SendsOnTheSameClockAsClockByClock()
        {
            long clockByClock = ClocksUntilPolledSend(sleeping: false, out _);
            SetUp();
            long sleeping = ClocksUntilPolledSend(sleeping: true, out int calls);

            Assert.That(sleeping, Is.EqualTo(clockByClock));
            Assert.That(calls, Is.LessThan(5), "the chip sleeps to the poll");
        }

        private long ClocksUntilPolledSend(bool sleeping, out int calls)
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCF };
            BringUpRxTx(mac, 0, extraModeBits: 0x0001);   // mode DRX: the receiver stays off
            _lance.Tick();                                  // the scan STRT starts finds the ring empty

            uint txBufAddr = 0x4000;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + i] = 0xFF;
            for (int i = 0; i < 6; i++) _ram[txBufAddr + 6 + i] = mac[i];
            _ram[txBufAddr + 12] = 0x08; _ram[txBufAddr + 13] = 0x00;
            int sent = 0;
            _lance.OnPacketTransmit += (pkt, len) => sent++;
            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));

            long clocks = 0;
            calls = 0;
            while (sent == 0 && clocks < 16_001)
            {
                long run = 1;
                if (sleeping)
                {
                    long idle = _lance.ClocksUntilWork();
                    Assert.That(idle, Is.Not.EqualTo(IWakeableDevice.NoWorkUntilWoken), "the transmitter is on");
                    run = idle + 1;
                }
                _lance.Clock(new SchedulerTick(0, clocks + run, run));
                clocks += run;
                calls++;
            }
            Assert.That(sent, Is.EqualTo(1), "the poll must send the descriptor");
            return clocks;
        }

        [Test]
        public void ReceivePacket_WriteBack_HostRingDescriptor_SetsStpEnpBits()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            BringUpRxTx(mac, 0);

            // Build a 64-byte broadcast frame.
            byte[] frame = new byte[64];
            for (int i = 0; i < 6; i++) frame[i] = 0xFF;
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x10 + i);
            frame[12] = 0x08; frame[13] = 0x00;

            _lance.EnqueueReceivedPacket(frame, frame.Length);
            _lance.Tick();

            // RMD1 (status byte) sits at ringAddr|2 — read back via DMA.
            uint rxRingAddr = 0x3000;
            ushort rmd1 = DmaRead(rxRingAddr + 2);

            // STP = 0x0200, ENP = 0x0100 in RMD1.
            Assert.That(rmd1 & 0x0200, Is.Not.EqualTo(0), "STP must be set on the RMD after receive");
            Assert.That(rmd1 & 0x0100, Is.Not.EqualTo(0), "ENP must be set on the RMD after receive");
            // OWN (0x8000) must have been cleared by the chip.
            Assert.That(rmd1 & 0x8000, Is.EqualTo(0), "OWN must be cleared after the chip writes back");
        }

        [Test]
        public void InternalLoopback_McntIsDataPlusTheAppendedFcs()
        {
            // The SS1+ PROM's internal loopback test (ROM Rev. 1.3): mode LOOP + INTL with DTCR
            // clear, 32 bytes sent, and it requires MCNT == 36 ("Wrong packet length; expected 36").
            byte[] mac = { 0x08, 0x00, 0x20, 0xDE, 0xAD, 0x01 };
            BringUpRxTx(mac, 0, extraModeBits: 0x0044);   // LOOP 0x0004, INTL 0x0040

            uint txBufAddr = 0x4000;
            for (int i = 0; i < 32; i++) _ram[txBufAddr + i] = (byte)(0x80 + i);
            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-32) & 0x0FFF | 0xF000)));

            SelectCSR(0); WriteRDP(0x0008); // TDMD
            _lance.Tick();

            uint rxRingAddr = 0x3000;
            uint rxBufAddr = 0x5000;
            Assert.That(DmaRead(rxRingAddr + 6) & 0x0FFF, Is.EqualTo(36), "MCNT = 32 data + 4 FCS");
            for (int i = 0; i < 32; i++)
            {
                Assert.That(_ram[rxBufAddr + i], Is.EqualTo((byte)(0x80 + i)), $"data byte {i}");
            }
            uint fcs = Lance_Crc32(_ram, (int)txBufAddr, 32);
            Assert.That(_ram[rxBufAddr + 32], Is.EqualTo((byte)fcs), "FCS stored after the data");
            Assert.That(_ram[rxBufAddr + 35], Is.EqualTo((byte)(fcs >> 24)));
        }

        [Test]
        public void HostFrame_IsStoredWithItsFcs_AndMcntCountsIt()
        {
            // A host network hands over the frame without its FCS; on the wire it has one.
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            BringUpRxTx(mac, 0);

            byte[] frame = new byte[60];
            for (int i = 0; i < 6; i++) frame[i] = 0xFF;
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x10 + i);
            frame[12] = 0x08; frame[13] = 0x00;
            for (int i = 14; i < 60; i++) frame[i] = (byte)i;

            _lance.EnqueueReceivedPacket(frame, frame.Length);
            _lance.Tick();

            uint rxRingAddr = 0x3000;
            uint rxBufAddr = 0x5000;
            Assert.That(DmaRead(rxRingAddr + 6) & 0x0FFF, Is.EqualTo(64), "MCNT = 60 + 4 FCS");
            uint fcs = Lance_Crc32(frame, 0, 60);
            Assert.That(_ram[rxBufAddr + 60], Is.EqualTo((byte)fcs), "FCS stored after the frame");
            Assert.That(_ram[rxBufAddr + 63], Is.EqualTo((byte)(fcs >> 24)));
        }

        [Test]
        public void AddressFilter_LADRF_Hash_AcceptsMatching_RejectsNonMatching()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x44, 0x55, 0x66 };

            // Pick a multicast MAC (bit 0 of first byte set) and compute the
            // LADRF bit it hashes to — then program exactly that bit.
            //
            // The (crc>>26) orientation is the one the real SunOS/Sun-3 `le`
            // driver uses: NetBSD sys/dev/ic/lance.c:lance_setladrf sets
            // af[(crc>>26)>>4] |= 1<<((crc>>26)&0xf), i.e. linear bit (crc>>26).
            // This test therefore locks in driver-compatible behaviour: a chip
            // that instead checked bit 63-(crc>>26) (as MAME's am79c90 does)
            // would NOT see this bit set and would WRONGLY reject the frame,
            // failing the assertion below. So this guards against accidentally
            // "fixing" AddressFilter to match MAME (which diverges from the driver).
            byte[] mcastAccept = { 0x01, 0x00, 0x5E, 0x01, 0x02, 0x03 };
            uint crc = Lance_Crc32(mcastAccept, 0, 6);
            int filterBit = (int)(crc >> 26);
            ulong ladrf = 1UL << filterBit;

            BringUpRxTx(mac, ladrf);

            // Build full 64-byte frame for the accepted multicast.
            byte[] accepted = new byte[64];
            Array.Copy(mcastAccept, accepted, 6);
            for (int i = 0; i < 6; i++) accepted[6 + i] = mac[i];
            accepted[12] = 0x08; accepted[13] = 0x00;

            // Find a different multicast MAC that hashes to a different bit
            // — and make sure THAT bit is not set in LADRF.
            byte[] mcastReject = { 0x01, 0x00, 0x5E, 0xAA, 0xBB, 0xCC };
            uint crc2 = Lance_Crc32(mcastReject, 0, 6);
            int rejectBit = (int)(crc2 >> 26);
            if (rejectBit == filterBit)
            {
                // Extremely rare: collision. Mutate one byte until we find a
                // multicast that hashes elsewhere — keep it deterministic.
                for (byte b = 0x01; b <= 0x7F && rejectBit == filterBit; b++)
                {
                    mcastReject[5] = b;
                    crc2 = Lance_Crc32(mcastReject, 0, 6);
                    rejectBit = (int)(crc2 >> 26);
                }
            }
            Assert.That(rejectBit, Is.Not.EqualTo(filterBit), "test setup failed to find a non-matching multicast");

            byte[] rejected = new byte[64];
            Array.Copy(mcastReject, rejected, 6);
            for (int i = 0; i < 6; i++) rejected[6 + i] = mac[i];
            rejected[12] = 0x08; rejected[13] = 0x00;

            // Drive both packets — first should land in the ring (RINT set),
            // second should be filtered (no further state advance).
            _lance.EnqueueReceivedPacket(accepted, accepted.Length);
            _lance.Tick();
            uint rxRingAddr = 0x3000;
            ushort rmd1AfterAccept = DmaRead(rxRingAddr + 2);
            Assert.That(rmd1AfterAccept & 0x8000, Is.EqualTo(0), "first multicast must be written into the ring");

            // The single-entry ring is now consumed (OWN cleared). The rejected
            // packet should NOT touch the ring — re-prime the descriptor with
            // OWN=1 so we can observe whether the chip writes through it.
            DmaWrite(rxRingAddr + 2, (ushort)(0x8000 | ((0x5000 >> 16) & 0xFF)));
            _lance.EnqueueReceivedPacket(rejected, rejected.Length);
            for (int i = 0; i < 1000; i++)
            {
                // The first frame still holds the cable: (8 + 68) * 8 + 96 clocks.
                _lance.Tick();
            }
            ushort rmd1AfterReject = DmaRead(rxRingAddr + 2);
            Assert.That(rmd1AfterReject & 0x8000, Is.Not.EqualTo(0),
                "rejected multicast must NOT cause the chip to clear OWN");
        }

        [Test]
        public void AddressFilter_PhysicalMatch_AcceptsExactMAC_RejectsOther()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAB, 0xCD, 0xEF };
            BringUpRxTx(mac, 0);

            byte[] ours = new byte[64];
            Array.Copy(mac, ours, 6); // dst = our MAC
            for (int i = 0; i < 6; i++) ours[6 + i] = (byte)(0x10 + i);
            ours[12] = 0x08; ours[13] = 0x00;

            byte[] other = new byte[64];
            byte[] otherDst = { 0x08, 0x00, 0x20, 0xDE, 0xAD, 0xBE };
            Array.Copy(otherDst, other, 6); // dst = different unicast MAC
            for (int i = 0; i < 6; i++) other[6 + i] = (byte)(0x20 + i);
            other[12] = 0x08; other[13] = 0x00;

            uint rxRingAddr = 0x3000;

            // Accepted unicast.
            _lance.EnqueueReceivedPacket(ours, ours.Length);
            _lance.Tick();
            Assert.That(DmaRead(rxRingAddr + 2) & 0x8000, Is.EqualTo(0),
                "frame addressed to our MAC must be accepted (OWN cleared)");

            // Re-arm OWN, push a unicast for a different MAC.
            DmaWrite(rxRingAddr + 2, (ushort)(0x8000 | ((0x5000 >> 16) & 0xFF)));
            _lance.EnqueueReceivedPacket(other, other.Length);
            for (int i = 0; i < 1000; i++)
            {
                // The first frame still holds the cable: (8 + 68) * 8 + 96 clocks.
                _lance.Tick();
            }
            Assert.That(DmaRead(rxRingAddr + 2) & 0x8000, Is.Not.EqualTo(0),
                "frame addressed to a different unicast MAC must be filtered");
        }

        [Test]
        public void CRC32_KnownVector_AppendedToTransmittedFrame()
        {
            // The chip appends a 4-byte CRC-32 to outgoing frames (unless DTCR
            // is set in MODE). The OnPacketTransmit callback receives the
            // packet WITH the appended FCS, so we can verify the polynomial by
            // comparing to a vector computed locally.
            byte[] mac = { 0x08, 0x00, 0x20, 0x77, 0x88, 0x99 };
            BringUpRxTx(mac, 0);

            // Build a deterministic 40-byte frame in the TX buffer.
            uint txBufAddr = 0x4000;
            for (int i = 0; i < 40; i++) _ram[txBufAddr + i] = (byte)(0x30 + i);

            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));

            byte[]? captured = null;
            int capturedLen = 0;
            _lance.OnPacketTransmit += (pkt, len) => { captured = pkt; capturedLen = len; };

            SelectCSR(0); WriteRDP(0x0008); // TDMD
            _lance.Tick();
            _lance.TransmitPoll();

            Assert.That(captured, Is.Not.Null);
            Assert.That(capturedLen, Is.EqualTo(44), "40 byte frame + 4 byte FCS");

            // Compute expected CRC over the original 40 bytes and compare to
            // the trailing 4 bytes the chip appended (little-endian).
            byte[] payload = new byte[40];
            for (int i = 0; i < 40; i++) payload[i] = (byte)(0x30 + i);
            uint expected = Lance_Crc32(payload, 0, 40);

            uint actual = (uint)captured![40]
                | ((uint)captured[41] << 8)
                | ((uint)captured[42] << 16)
                | ((uint)captured[43] << 24);
            Assert.That(actual, Is.EqualTo(expected), "appended FCS must match Ethernet CRC-32 of payload");
        }

        /// <summary>
        /// The host network gets a frame without its four check bytes, so the longest frame a
        /// guest sends is 1514 bytes there.
        /// </summary>
        /// <remarks>
        /// <c>IEthernetBackend.Send</c> takes "the frame buffer (no FCS)", and the built-in NAT
        /// refuses a frame over 1514 bytes. With the check bytes left on, every full-size packet
        /// of the guest was lost while the short ones arrived.
        /// </remarks>
        /// <param name="chipAppendsTheCheckBytes">
        /// <c>false</c>: MODE bit DTCR is set and the last four bytes are the software's own.
        /// </param>
        /// <param name="bytesInTheBuffer">
        /// The length in the transmit descriptor.
        /// </param>
        [TestCase(true, 1514)]
        [TestCase(false, 1518)]
        public void Controller_GivesTheHostNetworkAFrameWithoutCheckBytes(bool chipAppendsTheCheckBytes, int bytesInTheBuffer)
        {
            const ushort Dtcr = 0x0008;
            byte[] mac = { 0x08, 0x00, 0x20, 0x77, 0x88, 0x99 };
            BringUpRxTx(mac, 0, chipAppendsTheCheckBytes ? (ushort)0 : Dtcr);
            Am7990EthernetController controller = new Am7990EthernetController("le", _lance);
            byte[]? sent = null;
            controller.FrameTransmitted += (frame, offset, length) => sent = new ReadOnlySpan<byte>(frame, offset, length).ToArray();

            const uint Buffer = 0x4000;
            for (int i = 0; i < bytesInTheBuffer; i++)
            {
                _ram[Buffer + i] = (byte)(0x30 + i);
            }
            const uint Ring = 0x2000;
            DmaWrite(Ring + 4, unchecked((ushort)(-bytesInTheBuffer)));
            DmaWrite(Ring + 2, 0x8300);
            SelectCSR(0);
            WriteRDP(0x0008);
            _lance.Tick();
            _lance.TransmitPoll();

            Assert.That(sent, Is.Not.Null, "nothing was sent");
            Assert.That(sent!.Length, Is.EqualTo(1514));
            Assert.That(sent[1513], Is.EqualTo(unchecked((byte)(0x30 + 1513))), "the last data byte");
        }

        [Test]
        public void ProcessNetworkTest_InternalLoopback_FiresBothTinAndRintInterrupts()
        {
            // ProcessNetworkTest(1) is the chip's internal loopback sub-mode —
            // it calls SetTransmitInterrupt + SetReceiveInterrupt. With INEA
            // set, the IRQ line must assert and CSR0 must show TINT + RINT.
            byte[] mac = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
            BringUpRxTx(mac, 0);

            int irqEdges = 0;
            _lance.OnLANCEIRQ += () => irqEdges++;

            SelectCSR(0); WriteRDP(CSR0_INEA);
            _lance.ProcessNetworkTest(1);

            ushort csr0 = ReadRDP();
            Assert.That(csr0 & CSR0_TINT, Is.Not.EqualTo(0), "TINT must be set by loopback test");
            Assert.That(csr0 & CSR0_RINT, Is.Not.EqualTo(0), "RINT must be set by loopback test");
            Assert.That(irqEdges, Is.GreaterThan(0), "OnLANCEIRQ must fire at least once");
        }

        // Indirect register file (chip.ireg) — CSR0..3 are 16-bit, read via the
        // 16-bit IIndirectRegisterFile path (RegisterWidthBytes = 2).

        // The chip has no "init block address not programmed" state: INIT with CSR1 and CSR2 at 0
        // reads the block at address 0 and reports IDON.
        [Test]
        public void Init_WithTheBlockAtAddressZero_ReadsItAndReportsIdon()
        {
            DmaWrite(0x00, 0x0002); // MODE = DTX
            DmaWrite(0x02, 0x0008); // PADR byte 0 and 1
            SelectCSR(0); WriteRDP(CSR0_STOP);
            SelectCSR(1); WriteRDP(0x0000);
            SelectCSR(2); WriteRDP(0x0000);
            SelectCSR(0); WriteRDP(CSR0_INIT);

            Assert.That(ReadRDP() & CSR0_IDON, Is.Not.EqualTo(0), "IDON");
            Assert.That(ReadRDP() & CSR0_STOP, Is.EqualTo(0), "STOP cleared");
        }

        // Data sheet, "Single Word DMA Transfer": the initialization block is read as single word
        // transfers, each on its own bus request. The 12 words are 12 holds of one access.
        [Test]
        public void Init_ReadsEachBlockWord_InItsOwnBusHold()
        {
            System.Collections.Generic.List<int> holds = new System.Collections.Generic.List<int>();
            HookHolds(holds);

            BringUpRxTx(new byte[] { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCC }, 0);

            Assert.That(holds.Count, Is.GreaterThanOrEqualTo(12));
            for (int i = 0; i < 12; i++)
            {
                Assert.That(holds[i], Is.EqualTo(1), $"init block word {i} hold");
            }
        }

        // Data sheet, "Burst Mode DMA": buffer data moves 8 word transfers per bus request, fewer
        // when fewer than 8 words are left. A 40 byte frame is 20 words: holds of 8, 8 and 4.
        [Test]
        public void Transmit_ABufferMovesInBurstsOfEightWords()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0xAA, 0xBB, 0xCC };
            BringUpRxTx(mac, 0);
            uint txBufAddr = 0x4000;
            for (int i = 0; i < 40; i++) _ram[txBufAddr + i] = (byte)i;
            uint txRingAddr = 0x2000;
            DmaWrite(txRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((txBufAddr >> 16) & 0xFF)));
            DmaWrite(txRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));
            System.Collections.Generic.List<int> holds = new System.Collections.Generic.List<int>();
            HookHolds(holds);

            SelectCSR(0); WriteRDP(0x0008);
            _lance.Tick();
            _lance.TransmitPoll();

            int burst = -1;
            for (int i = 0; i + 2 < holds.Count; i++)
            {
                if (holds[i] == 8 && holds[i + 1] == 8 && holds[i + 2] == 4)
                {
                    burst = i;
                }
            }
            Assert.That(burst, Is.GreaterThanOrEqualTo(0), "holds: " + string.Join(",", holds));
            for (int i = 0; i < holds.Count; i++)
            {
                Assert.That(holds[i], Is.LessThanOrEqualTo(8), $"hold {i} is longer than a burst");
            }
        }

        // Records the number of DMA accesses in each bus hold; a hold is never open twice.
        private void HookHolds(System.Collections.Generic.List<int> holds)
        {
            int open = -1;
            _lance.DmaHoldBegin = () =>
            {
                Assert.That(open, Is.EqualTo(-1), "a hold began inside a hold");
                open = 0;
            };
            _lance.DmaHoldEnd = () =>
            {
                Assert.That(open, Is.GreaterThan(0), "a hold ended with no access, or none was open");
                holds.Add(open);
                open = -1;
            };
            Am7990Lance.DmaReadCallback read = DmaRead;
            Am7990Lance.DmaWriteCallback write = DmaWrite;
            _lance.DmaIn = a =>
            {
                Assert.That(open, Is.GreaterThanOrEqualTo(0), "a DMA read outside a hold");
                open++;
                return read(a);
            };
            _lance.DmaOut = (a, v) =>
            {
                Assert.That(open, Is.GreaterThanOrEqualTo(0), "a DMA write outside a hold");
                open++;
                write(a, v);
            };
        }

        [Test]
        public void IndirectRegisterMap_DeclaresFourSixteenBitCsrs()
        {
            RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(Am7990Lance),
                    typeof(RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "LANCE must declare [ChipIndirectRegisterMap]");
            Assert.That(map!.ChannelCount, Is.EqualTo(1));
            Assert.That(map.RegisterWidthBytes, Is.EqualTo(2), "CSRs are 16-bit");
            Assert.That(_lance is RetroCore.Abstractions.Chips.IIndirectRegisterFile);
        }

        [Test]
        public void PeekIndirectRegister16_ReturnsFullCsr_ByteVariantIsLowByte()
        {
            RetroCore.Abstractions.Chips.IIndirectRegisterFile file = _lance;

            // After reset CSR0 = STOP (0x0004) — a known 16-bit value.
            ushort csr0 = file.PeekIndirectRegister16(0, 0);
            Assert.That(csr0 & CSR0_STOP, Is.Not.EqualTo(0), "CSR0 STOP bit set after reset");
            Assert.That(file.PeekIndirectRegister(0, 0), Is.EqualTo((byte)(csr0 & 0xFF)),
                "byte variant returns the CSR low byte");

            // Out-of-range channel / register guard.
            Assert.That(file.PeekIndirectRegister16(1, 0), Is.EqualTo((ushort)0), "channel out of range");
            Assert.That(file.PeekIndirectRegister16(0, 4), Is.EqualTo((ushort)0), "CSR index out of range");
        }

        [Test]
        public void TheControllerReportsTheInitBlockAddress_NoneBeforeInit_AndANewOneAfterReInit()
        {
            // The machine's Ethernet manager reads this to tell a pcap backend which unicast
            // frames are the card's before the card has sent anything.
            Am7990EthernetController nic = new Am7990EthernetController("le", _lance);
            Span<byte> mac = stackalloc byte[6];
            Assert.That(nic.TryGetStationAddress(mac), Is.False, "no address before the guest initialises the LANCE");

            byte[] first = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            BringUpRxTx(first, 0);
            Assert.That(nic.TryGetStationAddress(mac), Is.True);
            Assert.That(mac.ToArray(), Is.EqualTo(first));

            byte[] second = { 0x08, 0x00, 0x20, 0x44, 0x55, 0x66 };
            BringUpRxTx(second, 0);
            Assert.That(nic.TryGetStationAddress(mac), Is.True);
            Assert.That(mac.ToArray(), Is.EqualTo(second), "a guest that loads a new PADR is followed");
        }

        /// <summary>
        /// A network driver reads CSR0 at every interrupt and in its waiting loops, so with the log off
        /// a register access must not cost a text for the log.
        /// </summary>
        [Test]
        public void RegisterAccess_LogOff_BuildsNoText()
        {
            Assert.That(LogTextCheck.BytesWithLogOff(UseRegisters), Is.Zero);
        }

        /// <summary>With the log on, every access is still written, in the same words.</summary>
        [Test]
        public void RegisterAccess_LogOn_WritesTheAccess()
        {
            string[] expected =
            {
                "LANCE RAP Write = 0x0001",
                "LANCE Init Block Address Low = 0x1234",
                "LANCE RDP Write CSR1 = 0x1234",
                "LANCE RDP Read CSR1 = 0x1234",
                "LANCE RDP Read CSR1 = 0x1234",
            };
            Assert.That(LogTextCheck.LinesWithLogOn(UseRegisters), Is.EqualTo(expected));
        }

        // Points at CSR1, writes it and reads it back.
        private void UseRegisters()
        {
            SelectCSR(1);
            WriteRDP(0x1234);
            ReadRDP();
        }
    }
}
