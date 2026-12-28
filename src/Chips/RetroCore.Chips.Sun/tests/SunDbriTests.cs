//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The DBRI slave side against its data sheet (transcribed by Brent Baccala, dbrispec.pdf):
    /// pages 17 to 21 for the registers, page 53 for the ID code and the SBus errors.
    /// </summary>
    [TestFixture]
    public sealed class SunDbriTests
    {
        // The SPARCstation LX places: registers at slot 2 + 0x10000, ID code at slot 2 + 0x1000.
        private const uint RegBase = 0x5001_0000u;
        private const uint IdBase = 0x5000_1000u;

        // Page 53: 48 bytes of FCode at locations 0 to 47; its header holds the checksum
        // (bytes 2-3) and the length (bytes 4-7), and the checksum is the sum of the bytes after
        // the 8-byte header.
        [Test]
        public void IdCode_HoldsTheDataSheetFCode_AndItsHeaderChecksumMatches()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            IMemoryDevice id = dbri.IdCode;

            byte[] read = new byte[48];
            for (int i = 0; i < read.Length; i++)
            {
                read[i] = id.ReadByte(IdBase + (uint)i);
            }

            Assert.That(read[0], Is.EqualTo(0xFD), "FCode start byte");
            int checksum = (read[2] << 8) | read[3];
            int length = (read[4] << 24) | (read[5] << 16) | (read[6] << 8) | read[7];
            int sum = 0;
            for (int i = 8; i < length; i++)
            {
                sum += read[i];
            }
            Assert.That(length, Is.EqualTo(48));
            Assert.That(sum & 0xFFFF, Is.EqualTo(checksum));
            Assert.That(checksum, Is.EqualTo(0x09EA));
            Assert.That(System.Text.Encoding.ASCII.GetString(read, 10, 10), Is.EqualTo("SUNW,DBRIe"));
        }

        // Page 53: "error acknowledge to any attempts to access the empty locations" and "Any
        // attempts to write to the registers which contain FCode also receives error acknowledge".
        [Test]
        public void IdCode_EmptyLocationsAndWrites_AreErrorAcknowledges()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            IMemoryDevice id = dbri.IdCode;

            Assert.Throws<NotSupportedException>(() => id.ReadByte(IdBase + 48));
            Assert.Throws<NotSupportedException>(() => id.ReadByte(IdBase + 63));
            Assert.Throws<NotSupportedException>(() => id.WriteByte(IdBase, 0));
        }

        // Page 18: F and G are set by a reset, S and E are cleared; page 19: R clears when the ID
        // code is available, and slave access waits until then, so a read after reset finds R clear.
        [Test]
        public void AfterReset_Reg0IsFAndG_TheOtherRegistersAreZero()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            Assert.That(ReadWord(dbri, RegBase + 0x00), Is.EqualTo(SunDbri.Reg0F | SunDbri.Reg0G));
            Assert.That(ReadWord(dbri, RegBase + 0x04), Is.EqualTo(0u));
            Assert.That(ReadWord(dbri, RegBase + 0x0C), Is.EqualTo(0u));
        }

        // Page 19: R written as 1 clears REG0 (except R and F), REG1, REG2 and REG3. The LX
        // PROM writes exactly 0x00000001 to slot 2 + 0x10000 after the SBus probe (measured).
        [Test]
        public void SoftReset_ClearsTheHostBits_AndBringsBackFAndG()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            WriteWord(dbri, RegBase + 0x00, SunDbri.Reg0X | SunDbri.Reg0T | SunDbri.Reg0C);
            WriteWord(dbri, RegBase + 0x04, SunDbri.Reg1BO);
            WriteWord(dbri, RegBase + 0x08, 0xF5u);
            Assume.That(ReadWord(dbri, RegBase + 0x00), Is.EqualTo(SunDbri.Reg0X | SunDbri.Reg0T | SunDbri.Reg0C));

            WriteWord(dbri, RegBase + 0x00, SunDbri.Reg0R);

            Assert.That(ReadWord(dbri, RegBase + 0x00), Is.EqualTo(SunDbri.Reg0F | SunDbri.Reg0G));
            Assert.That(dbri.Reg1, Is.EqualTo(0u));
            Assert.That(dbri.Reg2, Is.EqualTo(0u));
        }

        // Page 19: BO is the one REG1 bit the host writes; the five interrupt bits are read only.
        [Test]
        public void Reg1_KeepsBo_AndIgnoresWritesToTheInterruptBits()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            WriteWord(dbri, RegBase + 0x04, SunDbri.Reg1BO | SunDbri.Reg1InterruptBits);

            Assert.That(ReadWord(dbri, RegBase + 0x04), Is.EqualTo(SunDbri.Reg1BO));
        }

        // Page 20: with an enable set, the PIO pin is driven by its PIO bit, and a read takes
        // the bit from the pin.
        [Test]
        public void Reg2_AllPinsDriven_ReadsBackWhatWasWritten()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            WriteWord(dbri, RegBase + 0x08, 0xFAu);

            Assert.That(ReadWord(dbri, RegBase + 0x08), Is.EqualTo(0xFAu));
        }

        // Page 20: an undriven pin reads what is on it, which is the board's. ASSUMPTION (BUGS.md,
        // chosen by Ronny on 2026-10-30): the LX board holds PIO2 high (onboard codec) and the
        // other pins low. The read is counted so a run can tell it used the assumed level.
        [Test]
        public void Reg2_UndrivenPins_ReadTheAssumedBoardLevel_AndAreCounted()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            WriteWord(dbri, RegBase + 0x08, 0x00u);

            Assert.That(ReadWord(dbri, RegBase + 0x08), Is.EqualTo(SunDbri.BoardPioPins));
            Assert.That(SunDbri.BoardPioPins, Is.EqualTo(0x4u), "PIO2 only: onboard codec present, no speakerbox");
            Assert.That(dbri.UndrivenPioReads, Is.EqualTo(1L));
        }

        // A driven pin keeps what was written; only the pins with their enable clear take the board level.
        [Test]
        public void Reg2_MixedPins_DrivenBitsReadBack_UndrivenBitsReadTheBoardLevel()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            // Enables for PIO3 and PIO1, driven high: PIO3 = 1, PIO1 = 1; PIO2 and PIO0 are undriven.
            WriteWord(dbri, RegBase + 0x08, 0xA0u | 0x08u | 0x02u);

            Assert.That(ReadWord(dbri, RegBase + 0x08), Is.EqualTo(0xA0u | 0x08u | 0x02u | SunDbri.BoardPioPins));
        }

        // A debugger peek must not count as a driver read of the assumed level.
        [Test]
        public void Reg2_PeekOfAnUndrivenPin_IsNotCounted()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            dbri.PeekByte(RegBase + 0x0B);

            Assert.That(dbri.UndrivenPioReads, Is.EqualTo(0L));
        }

        // Page 53: a write that is not a whole word is an error acknowledge.
        [Test]
        public void AByteOrHalfWordWrite_IsAnErrorAcknowledge()
        {
            SunDbri lone = new SunDbri(RegBase, IdBase);
            Assert.Throws<NotSupportedException>(() => lone.WriteByte(RegBase + 0x03, 0x01));

            SunDbri half = new SunDbri(RegBase, IdBase);
            half.WriteByte(RegBase + 0x00, 0x00);
            half.WriteByte(RegBase + 0x01, 0x00);
            Assert.Throws<NotSupportedException>(() => half.WriteByte(RegBase + 0x04, 0x00));
        }

        // Page 21: REG9 "is initialized by the IIQ command"; a host write is not described, so it
        // fails loudly.
        [Test]
        public void Reg9_AHostWrite_FailsLoudly()
        {
            Assert.Throws<NotSupportedException>(() => WriteWord(new SunDbri(RegBase, IdBase), RegBase + 0x24, 0x1000u));
        }

        // Page 20: "When REG8 is written, the P bit in REG0 is set and the list of commands pointed
        // to by REG8 is executed". WAIT clears P (page 23), and REG8 "can be read to see which
        // command is being executed", so it still names the WAIT.
        [Test]
        public void Reg8Write_RunsTheList_UntilWait_AndReg8NamesTheWait()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Rex(false, 0x11), Rex(false, 0x22), Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Reg0 & SunDbri.Reg0P, Is.EqualTo(0u), "P cleared by WAIT");
            Assert.That(ReadWord(rig.Dbri, RegBase + 0x20), Is.EqualTo(Cmd + 8));
            Assert.That(rig.Dbri.InterruptPending, Is.False);
        }

        // Page 22: "Execution can be restarted by overwriting the WAIT command with an active
        // command and setting the program active bit in REG0."
        [Test]
        public void Reg0P_RestartsTheListAtReg8()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);
            Assert.That(rig.Dbri.Reg8, Is.EqualTo(Cmd + 8));

            rig.Put(Cmd + 8, Rex(true, 0x77), Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x00, SunDbri.Reg0P);

            Assert.That(rig.Word(Q + 4), Is.EqualTo(Interrupt(38, 6, (4u << 16) | 0x77u)));
            Assert.That(rig.Dbri.Reg8, Is.EqualTo(Cmd + 12));
        }

        // Page 24: IIQ sets the interrupt queue pointer; page 22: I makes a CMDI with the opcode
        // in bits 19 to 16 and the command's bits 15 to 0 (page 40). Table 30: I bits 10, channel
        // 38, code 6.
        [Test]
        public void Iiq_ThenRexWithI_WritesACmdiWord_AndSetsIr_AndIntr()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Rex(true, 0x1234), Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Reg9, Is.EqualTo(Q));
            Assert.That(rig.Word(Q + 4), Is.EqualTo(0x8000_0000u | (38u << 24) | (6u << 20) | (4u << 16) | 0x1234u));
            Assert.That(rig.Dbri.InterruptPending, Is.True);
            Assert.That(rig.Line, Is.True, "INTR* driven");
        }

        // Page 19: reading REG1 clears the interrupt bits and releases INTR*.
        [Test]
        public void ReadingReg1_ClearsIr_AndReleasesIntr()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Rex(true, 1), Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            uint reg1 = ReadWord(rig.Dbri, RegBase + 0x04);

            Assert.That(reg1 & SunDbri.Reg1IR, Is.EqualTo(1u));
            Assert.That(rig.Dbri.InterruptPending, Is.False);
            Assert.That(rig.Line, Is.False);
        }

        // Page 23: WAIT with I reports its value in bits 15 to 0 of the interrupt field.
        [Test]
        public void WaitWithI_ReportsItsValue()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Wait(true, 0xBEEF));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Word(Q + 4), Is.EqualTo(Interrupt(38, 6, 0xBEEFu)));
        }

        // Page 23: "When the I bit is cleared, this command (REX) can be used as a NOP."
        [Test]
        public void RexWithoutI_IsANop()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Rex(false, 0x55), Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Word(Q + 4), Is.EqualTo(0u));
            Assert.That(rig.Dbri.InterruptPending, Is.False);
        }

        // Page 24: IIQ with a NULL pointer disables interrupts.
        [Test]
        public void IiqWithNull_DisablesInterrupts()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Iiq(false), 0u, Rex(true, 9), Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Reg9, Is.EqualTo(0u));
            Assert.That(rig.Word(Q + 4), Is.EqualTo(0u));
            Assert.That(rig.Dbri.InterruptPending, Is.False);
        }

        // Page 23: JMP reads the pointer to the new command and goes on there.
        [Test]
        public void Jmp_GoesOnAtTheNewPointer()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Jmp(), Cmd2, Wait(false, 1));
            rig.Put(Cmd2, Rex(false, 0), Wait(false, 2));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Reg8, Is.EqualTo(Cmd2 + 4), "stopped at the WAIT after the jump");
        }

        // Page 23: PAUSE serves the long pipes and then resumes the queue; none is modelled, so
        // it goes straight on to the next command.
        [Test]
        public void Pause_GoesOnToTheNextCommand()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Pause(), Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Reg8, Is.EqualTo(Cmd + 4));
            Assert.That(rig.Dbri.Reg0 & SunDbri.Reg0P, Is.EqualTo(0u));
        }

        // Page 39: a segment is 64 words, word 0 points at the next segment, words 1 to 63 take
        // interrupts. When it is full the chip reads that pointer and goes on at word 1 there.
        [Test]
        public void AFullInterruptSegment_ContinuesInTheNextSegment()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, Q2);
            rig.Put(Q2, 0);
            uint[] list = new uint[3 + 64 + 1];
            list[0] = Iiq(false);
            list[1] = Q;
            int n = 2;
            for (int i = 0; i < 64; i++)
            {
                list[n++] = Rex(true, (uint)i);
            }
            list[n] = Wait(false, 0);
            rig.Put(Cmd, list);

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Word(Q + (63 * 4)), Is.EqualTo(Interrupt(38, 6, (4u << 16) | 62u)), "word 63");
            Assert.That(rig.Word(Q2 + 4), Is.EqualTo(Interrupt(38, 6, (4u << 16) | 63u)), "word 1 of the next segment");
            Assert.That(rig.Dbri.Reg9, Is.EqualTo(Q2));
        }

        // Page 22: the commands this model does not run fail loudly, naming the opcode.
        [Test]
        public void ACommandNotModelled_FailsLoudly()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, 0xD000_0000u, 0u, Wait(false, 0));

            NotSupportedException ex = Assert.Throws<NotSupportedException>(() => WriteWord(rig.Dbri, RegBase + 0x20, Cmd));

            Assert.That(ex!.Message, Does.Contain("opcode 0xD"));
        }

        // Page 27, Table 20: DTS carries VI, VO, insert/delete, the previous pipes and the pipe,
        // then an input and an output time-slot descriptor. This is the command the SunOS attach
        // sends for the CHI anchor: pipe 16, VI and VO, insert, previous pipes 16, mode 7 (page 29).
        [Test]
        public void Dts_StoresTheInputAndOutputDescriptors()
        {
            QueueRig rig = new QueueRig();
            uint anchor = 7u << 10;
            rig.Put(Cmd, 0x7003_C210u, anchor, anchor, Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.TryGetTimeSlot(16, true, out uint tsdIn), Is.True);
            Assert.That(tsdIn, Is.EqualTo(anchor));
            Assert.That(rig.Dbri.TryGetTimeSlot(16, false, out uint tsdOut), Is.True);
            Assert.That(tsdOut, Is.EqualTo(anchor));
            Assert.That(rig.Dbri.TryGetTimeSlot(17, true, out _), Is.False);
        }

        // Page 27: insert/delete 0 removes the time slot, and only the side named by VI or VO.
        [Test]
        public void Dts_Delete_RemovesOnlyTheNamedSide()
        {
            QueueRig rig = new QueueRig();
            // Pipe 17: VI and VO, insert; then delete with VI only.
            rig.Put(Cmd, 0x7003_8011u, 0x0800_0000u, 0x0800_0000u, 0x7002_0011u, 0u, 0u, Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.TryGetTimeSlot(17, true, out _), Is.False, "input deleted");
            Assert.That(rig.Dbri.TryGetTimeSlot(17, false, out uint tsdOut), Is.True, "output kept");
            Assert.That(tsdOut, Is.EqualTo(0x0800_0000u));
        }

        // Page 27: a DTS with neither VI nor VO describes nothing.
        [Test]
        public void Dts_WithNeitherVINorVO_FailsLoudly()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, 0x7000_8011u, 0u, 0u, Wait(false, 0));

            Assert.Throws<NotSupportedException>(() => WriteWord(rig.Dbri, RegBase + 0x20, Cmd));
        }

        // Page 30: SSP sets the fixed data of a short pipe; bit 4 clear names a long pipe and the
        // command is ignored.
        [Test]
        public void Ssp_SetsShortPipeData_AndIgnoresALongPipe()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, 0x8000_0011u, 0x1234_5678u, 0x8000_0003u, 0xFFFF_FFFFu, Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.GetShortPipeData(17), Is.EqualTo(0x1234_5678u));
            Assert.That(rig.Dbri.GetShortPipeData(19), Is.EqualTo(0u));
        }

        // Pages 24 to 26: SDP of a short pipe is stored with its descriptor pointer; a long pipe
        // needs the DMA lists, which are not modelled.
        [Test]
        public void Sdp_StoresAShortPipe_AndALongPipeFailsLoudly()
        {
            QueueRig rig = new QueueRig();
            // MODE 6 (fixed data), D 0, pipe 17.
            rig.Put(Cmd, 0x5000_C011u, 0x0000_0000u, Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);
            Assert.That(rig.Dbri.GetShortPipeSetup(17, out uint pointer), Is.EqualTo(0x5000_C011u));
            Assert.That(pointer, Is.EqualTo(0u));

            QueueRig longRig = new QueueRig();
            longRig.Put(Cmd, 0x5000_0002u, 0u, Wait(false, 0));
            Assert.Throws<NotSupportedException>(() => WriteWord(longRig.Dbri, RegBase + 0x20, Cmd));
        }

        // Tables 25 to 29: CHI, NT, TE, CDEC and CDM keep the bits the command carries.
        [Test]
        public void ChiNtTeCdecCdm_StoreTheirControlBits()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, 0x9000_0000u | 0x0003_5678u, 0xA000_0000u | 0x0002_0203u, 0xB000_0000u | 0x0000_C200u,
                0xC000_0000u | 0x0100_0000u | 0x0000_1005u, 0xE000_0000u | 0x0000_0102u, Wait(false, 0));

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.Dbri.Chi, Is.EqualTo(0x0003_5678u));
            Assert.That(rig.Dbri.Nt, Is.EqualTo(0x0002_0203u));
            Assert.That(rig.Dbri.Te, Is.EqualTo(0x0000_C200u));
            Assert.That(rig.Dbri.Cdec, Is.EqualTo(0x0100_1005u));
            Assert.That(rig.Dbri.Cdm, Is.EqualTo(0x102u));
        }

        // Page 27: CDP is valid for the pipes 0 to 15 only.
        [Test]
        public void Cdp_OnAShortPipe_FailsLoudly()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, 0x6000_0011u, Wait(false, 0));

            Assert.Throws<NotSupportedException>(() => WriteWord(rig.Dbri, RegBase + 0x20, Cmd));
        }

        // A list that never reaches a WAIT would run on in the chip; here it throws.
        [Test]
        public void ACommandLoopWithoutWait_FailsLoudly()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Jmp(), Cmd);

            Assert.Throws<NotSupportedException>(() => WriteWord(rig.Dbri, RegBase + 0x20, Cmd));
        }

        // Page 57: a command that cannot be read is an SBus error; MRR and D are set.
        [Test]
        public void ACommandReadThatGetsNoAnswer_SetsMrr()
        {
            QueueRig rig = new QueueRig();

            WriteWord(rig.Dbri, RegBase + 0x20, 0x1234_0000u);

            Assert.That(ReadWord(rig.Dbri, RegBase + 0x04), Is.EqualTo(1u << 4));
        }

        // Page 19: a reset clears the command queue run state and releases INTR*.
        [Test]
        public void ASoftReset_ReleasesIntr_AndClearsTheQueuePointers()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0, 0);
            rig.Put(Cmd, Iiq(false), Q, Rex(true, 1), Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);
            Assert.That(rig.Line, Is.True);

            WriteWord(rig.Dbri, RegBase + 0x00, SunDbri.Reg0R);

            Assert.That(rig.Line, Is.False);
            Assert.That(rig.Dbri.Reg9, Is.EqualTo(0u));
        }

        // The CHI set-up the SunOS 4.1.4 audio driver gives the LX DBRI (measured 2026-11-01 with
        // the dbriTrace run setting): anchor pipe 16, pipe 20 sending fixed data in 32 bits at
        // transmit cycle 256, pipe 21 receiving fixed data in 16 bits at receive cycle 0, CDM with
        // XCE, XEN and REN, and CHI master at CHICM 6 (2.048 MHz, 256 bit times) with BPF 0.
        private static QueueRig ChiRig(uint sendData, uint chiCommand)
        {
            QueueRig rig = new QueueRig();
            rig.Put(Q, 0u);
            rig.Put(Cmd,
                Iiq(false), Q,
                0x7003_C210u, 0x0000_1C10u, 0x0000_1C10u,
                0x5008_D494u, 0u,
                0x5008_C495u, 0u,
                0x8000_0014u, sendData,
                0x7001_8214u, 0u, 0x2040_0010u,
                0x7002_C015u, 0x1000_0010u, 0u,
                0xE000_0007u,
                chiCommand,
                Wait(false, 0));
            WriteWord(rig.Dbri, RegBase + 0x00, SunDbri.Reg0C | SunDbri.Reg0G);
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);
            return rig;
        }

        // Page 10, 11 and 26: transmit cycle n is the first bit time of the frame, and a short pipe
        // sends its low-order bit first.
        [Test]
        public void ChiFrame_SendsAFixedPipe_LowOrderBitFirst_FromTransmitCycleN()
        {
            QueueRig rig = ChiRig(0x0068_8010u, 0x9006_0000u);
            ChiProbe probe = new ChiProbe();
            rig.Dbri.ChiDevice = probe;

            rig.Dbri.Tick();

            Assert.That(probe.Bits, Is.EqualTo(256));
            for (int k = 0; k < 32; k++)
            {
                Assert.That(probe.Sent[k], Is.EqualTo((byte)((0x0068_8010u >> k) & 1u)), $"bit time {k}");
            }
            Assert.That(probe.Sent[32], Is.EqualTo(ISunChiDevice.Undriven), "after the time slot nobody drives CHIDX");
        }

        // Page 42: the first bit received is the low-order bit, and SDP bits 19 and 18 = 2 report
        // a change only.
        [Test]
        public void ChiFrame_TakesInAFixedPipe_AndReportsFxdtOnlyOnAChange()
        {
            QueueRig rig = ChiRig(0u, 0x9006_0000u);
            ChiProbe probe = new ChiProbe { Answer = 0x0225u, AnswerBits = 16 };
            rig.Dbri.ChiDevice = probe;

            rig.Dbri.Tick();
            rig.Dbri.Tick();

            Assert.That(rig.Word(Q + 4), Is.EqualTo(Interrupt(21, SunDbri.CodeFxdt, 0x0225u)));
            Assert.That(rig.Word(Q + 8), Is.EqualTo(0u), "the same value again is not a change");

            probe.Answer = 0x0221u;
            rig.Dbri.Tick();
            Assert.That(rig.Word(Q + 8), Is.EqualTo(Interrupt(21, SunDbri.CodeFxdt, 0x0221u)));
        }

        // A receive time slot nobody drives reads 1 (the ASSUMPTION in SunDbri.Tick), counted.
        [Test]
        public void ChiFrame_AnUndrivenReceiveSlot_ReadsOnes_AndIsCounted()
        {
            QueueRig rig = ChiRig(0u, 0x9006_0000u);

            rig.Dbri.Tick();

            Assert.That(rig.Word(Q + 4), Is.EqualTo(Interrupt(21, SunDbri.CodeFxdt, 0xFFFFu)));
            Assert.That(rig.Dbri.UndrivenChiBitReads, Is.EqualTo(16));
        }

        // Page 42: CHI bit 15 forces an immediate CHIL report; bits 0 and 1 are receiver and
        // transmitter active.
        [Test]
        public void ChiCommand_WithBit15_ReportsTheChiStatus()
        {
            QueueRig rig = ChiRig(0u, 0x9006_C800u);

            Assert.That(rig.Word(Q + 4), Is.EqualTo(Interrupt(SunDbri.ChannelChi, SunDbri.CodeChil, 3u)));
        }

        // Page 17 and 20: REG3 is an 8-bit test register. Only its 8 bits count; a test mode in
        // them is not modelled.
        [Test]
        public void Reg3_TakesOnlyItsEightBits_AndATestModeFailsLoudly()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            // What the SunOS 4.1.4 audio driver writes after taking a CHIL interrupt word.
            WriteWord(dbri, RegBase + 0x0C, 0x24B0_0000u);
            Assert.That(ReadWord(dbri, RegBase + 0x0C), Is.EqualTo(0u));

            Assert.Throws<NotSupportedException>(() => WriteWord(dbri, RegBase + 0x0C, 0x0000_0001u));
        }

        // Without C in REG0 the CHI is not activated (page 18): no frame runs.
        [Test]
        public void ChiFrame_WithoutCInReg0_DoesNothing()
        {
            QueueRig rig = ChiRig(0u, 0x9006_0000u);
            WriteWord(rig.Dbri, RegBase + 0x00, SunDbri.Reg0G);

            rig.Dbri.Tick();

            Assert.That(rig.Dbri.ChiFrames, Is.EqualTo(0));
            Assert.That(rig.Word(Q + 4), Is.EqualTo(0u));
        }

        // Slave mode: CHICK and CHIFS come from the CHI device (Table 25, page 31). No clock, no
        // frame; a device clock at 8 kHz runs frames of its length; another rate is not modelled.
        [Test]
        public void ChiFrame_InSlaveMode_RunsOnTheDevicesClock()
        {
            QueueRig rig = ChiRig(0x0068_8010u, 0x9001_0000u);
            ChiProbe probe = new ChiProbe();
            rig.Dbri.ChiDevice = probe;

            rig.Dbri.Tick();
            Assert.That(rig.Dbri.ChiFrames, Is.EqualTo(0), "no clock from the device, no frame");

            probe.ClockBits = 256;
            probe.ClockHz = 8000.0;
            rig.Dbri.Tick();
            Assert.That(rig.Dbri.ChiFrames, Is.EqualTo(1));
            Assert.That(probe.Bits, Is.EqualTo(256));
            Assert.That(probe.Sent[4], Is.EqualTo(1));

            // Transmit cycle 256 does not exist in a 128-cycle frame.
            probe.ClockBits = 128;
            Assert.Throws<NotSupportedException>(() => rig.Dbri.Tick());

            probe.ClockBits = 256;
            probe.ClockHz = 48000.0;
            Assert.Throws<NotSupportedException>(() => rig.Dbri.Tick());
        }

        // A CHI device that records what the DBRI sent and answers with a fixed value in the
        // first bit times, low-order bit first.
        private sealed class ChiProbe : ISunChiDevice
        {
            public byte[] Sent { get; } = new byte[512];

            public int Bits { get; private set; }

            public uint Answer { get; set; }

            public int AnswerBits { get; set; }

            public int ClockBits { get; set; }

            public double ClockHz { get; set; }

            public bool TryGetClock(out int bitsPerFrame, out double frameRateHz)
            {
                bitsPerFrame = ClockBits;
                frameRateHz = ClockHz;
                return ClockBits != 0;
            }

            public void ExchangeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr)
            {
                Bits = bitsPerFrame;
                chidx.CopyTo(Sent);
                for (int k = 0; k < AnswerBits; k++)
                {
                    chidr[k] = (byte)((Answer >> k) & 1u);
                }
            }
        }

        private const uint Cmd = 0xFF02_1000u;
        private const uint Cmd2 = 0xFF02_2000u;
        private const uint Q = 0xFF02_3000u;
        private const uint Q2 = 0xFF02_4000u;

        private static uint Wait(bool i, uint value) => (i ? 1u << 27 : 0u) | (value & 0xFFFFu);

        private static uint Pause() => 0x1000_0000u;

        private static uint Jmp() => 0x2000_0000u;

        private static uint Iiq(bool i) => 0x3000_0000u | (i ? 1u << 27 : 0u);

        private static uint Rex(bool i, uint value) => 0x4000_0000u | (i ? 1u << 27 : 0u) | (value & 0xFFFFu);

        // Table 30: 10 in bits 31 and 30, channel 29 to 24, code 23 to 20, field 19 to 0.
        private static uint Interrupt(uint channel, uint code, uint field)
            => 0x8000_0000u | (channel << 24) | (code << 20) | field;

        // A DBRI wired to a word memory, remembering INTR*.
        private sealed class QueueRig
        {
            private readonly System.Collections.Generic.Dictionary<uint, uint> _memory = new System.Collections.Generic.Dictionary<uint, uint>();

            public QueueRig()
            {
                Dbri = new SunDbri(RegBase, IdBase);
                Dbri.DvmaReadWord = ReadMemory;
                Dbri.DvmaWriteWord = WriteMemory;
                Dbri.OnInterrupt += asserted => Line = asserted;
            }

            public SunDbri Dbri { get; }

            public bool Line { get; private set; }

            public void Put(uint address, params uint[] words)
            {
                for (int i = 0; i < words.Length; i++)
                {
                    _memory[address + ((uint)i * 4)] = words[i];
                }
            }

            public uint Word(uint address) => _memory.TryGetValue(address, out uint v) ? v : 0u;

            // An address where no memory answers; 0 for none.
            public uint MissingAddress { get; set; }

            public int MissingReads { get; private set; }

            public int MissingWrites { get; private set; }

            private bool ReadMemory(uint address, out uint value)
            {
                if (address == MissingAddress)
                {
                    MissingReads++;
                    value = 0;
                    return false;
                }
                return _memory.TryGetValue(address, out value);
            }

            private bool WriteMemory(uint address, uint value)
            {
                if (address == MissingAddress)
                {
                    MissingWrites++;
                    return false;
                }
                _memory[address] = value;
                return true;
            }
        }

        // Page 57: an error acknowledge on a single word is retried once; if it comes again MRR is set,
        // an interrupt comes, and D (REG0 bit 2) turns the master mode off until the host clears it.
        [TestCase(Cmd, 0)]
        [TestCase(Cmd + 4, 1)]
        public void ACommandNothingAnswers_SetsMrrAndD_AndTheHostStartsItAgain(uint missing, int commandsRun)
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Rex(false, 0), Wait(false, 0));
            rig.MissingAddress = missing;
            int run = 0;
            rig.Dbri.OnCommand += (pointer, command, operand1, operand2) => run++;

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.MissingReads, Is.EqualTo(2), "once, and one retry");
            Assert.That(run, Is.EqualTo(commandsRun));
            Assert.That(rig.Line, Is.True, "INTR*");
            uint reg0 = ReadWord(rig.Dbri, RegBase);
            Assert.That(reg0 & ((1u << 2) | (1u << 15)), Is.EqualTo((1u << 2) | (1u << 15)), "D and P");
            Assert.That(ReadWord(rig.Dbri, RegBase + 0x04), Is.EqualTo(1u << 4), "REG1: MRR");
            Assert.That(rig.Line, Is.False);

            rig.MissingAddress = 0;
            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);
            Assert.That(run, Is.EqualTo(commandsRun), "with D set the DBRI does nothing");
            WriteWord(rig.Dbri, RegBase, reg0 & ~(1u << 2));
            Assert.That(run, Is.EqualTo(commandsRun + 2));
        }

        // The same for the interrupt word the DBRI writes.
        [Test]
        public void AnInterruptQueueNothingAnswers_SetsMrrAndD()
        {
            QueueRig rig = new QueueRig();
            rig.Put(Cmd, Iiq(false), Q, Rex(true, 0x55), Wait(false, 0));
            rig.MissingAddress = Q + 4;

            WriteWord(rig.Dbri, RegBase + 0x20, Cmd);

            Assert.That(rig.MissingWrites, Is.EqualTo(2));
            Assert.That(ReadWord(rig.Dbri, RegBase) & (1u << 2), Is.Not.EqualTo(0u), "D");
            Assert.That(ReadWord(rig.Dbri, RegBase + 0x04), Is.EqualTo(1u << 4), "MRR and not IR: no word is in the queue");
        }

        // Page 53: an access to an empty location is an error acknowledge. Chip address 0x50
        // (offset 0x10 here) holds no register.
        [Test]
        public void AnEmptyRegisterLocation_IsAnErrorAcknowledge()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            Assert.Throws<NotSupportedException>(() => ReadWord(dbri, RegBase + 0x10));
            Assert.Throws<NotSupportedException>(() => WriteWord(dbri, RegBase + 0x10, 0u));
        }

        // Page 17: reserved bits "should be programmed to 0".
        [Test]
        public void ReservedBitsInReg0_FailLoudly()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);

            Assert.Throws<NotSupportedException>(() => WriteWord(dbri, RegBase + 0x00, 1u << 8));
        }

        // Page 19: R "clears REG0 (except the R bit and F bit), REG1, REG2, and REG3"; page 18: G and F
        // are set by a software reset. So whatever is written with R, the reserved bits too, is gone.
        // The SPARCstation 20 PROM resets the chip with this value.
        [Test]
        public void AllOnesInReg0_IsASoftReset()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            WriteWord(dbri, RegBase + 0x00, 1u << 4);
            WriteWord(dbri, RegBase + 0x08, 0xF0u);

            WriteWord(dbri, RegBase + 0x00, 0xFFFF_FFFFu);

            Assert.That(ReadWord(dbri, RegBase + 0x00), Is.EqualTo((1u << 14) | (1u << 3)));
            Assert.That(ReadWord(dbri, RegBase + 0x08) & 0xF0u, Is.EqualTo(0u));
        }

        private static uint ReadWord(IMemoryDevice device, uint address)
        {
            uint value = 0;
            for (int i = 0; i < 4; i++)
            {
                value = (value << 8) | device.ReadByte(address + (uint)i);
            }
            return value;
        }

        private static void WriteWord(IMemoryDevice device, uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                device.WriteByte(address + (uint)i, (byte)(value >> ((3 - i) * 8)));
            }
        }

        /// <summary>
        /// A look at an empty location of the identification PROM shows 0xFF; only the program's read
        /// gets the error acknowledge. A debugger's memory window over it must open.
        /// </summary>
        [Test]
        public void IdCode_ALookAtAnEmptyLocation_ShowsOpenBus()
        {
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            IMemoryDevice id = dbri.IdCode;
            Assert.That(id.PeekByte(id.EndAddress), Is.EqualTo(0xFF));
            Assert.That(id.PeekByte(id.StartAddress), Is.EqualTo(id.ReadByte(id.StartAddress)));
        }
    }
}
