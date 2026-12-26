//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Devices.S370.CommLines;
using static RetroCore.Devices.S370.Tcu2703.Tests.Tcu2703TestRig;

namespace RetroCore.Devices.S370.Tcu2703.Tests
{
    /// <summary>
    /// The binary synchronous line of the 2703 (GA27-2703-2 pages 47-64) against the real channel
    /// subsystem, with a test station at the far end that records the bits the 2703 sends and
    /// sends characters bit 7 first. EBCDIC data-link characters: BscCharacters (GA27-3004-2).
    /// </summary>
    [TestFixture]
    public class Tcu2703BscTests
    {
        private const byte CC = 0x40;
        private const byte Syn = BscCharacters.Syn;
        private const byte Pad = BscCharacters.Pad;
        private const byte Stx = BscCharacters.Stx;
        private const byte Etx = BscCharacters.Etx;
        private const byte Dle = BscCharacters.Dle;

        /// <summary>Page 56: Set Mode takes one byte (bit 1, Error Index mode); Enable on a leased line ends at once (page 56.1).</summary>
        [Test]
        public void SetMode_And_Enable_Leased()
        {
            (Tcu2703TestRig rig, _) = Make();
            rig.Data(0x500, 0x40);
            Assert.That(rig.Start(Tcu2703Commands.SetMode, 0x500, Sli, 1), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Tcu.Line(0).ErrorIndexMode, Is.True);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.True);
            Assert.That(rig.Tcu.Line(0).Line.RequestToSend, Is.False, "receive mode: request to send off");
        }

        /// <summary>Page 56.1: on a switched line Enable ends when the data set is operational (a call came in).</summary>
        [Test]
        public void Enable_Switched_WaitsForTheCall()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make(switched: true, connected: false);
            SetMode(rig, 0);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            Assert.That(rig.Quiet(500_000_000), Is.True);
            station.Connected = true;
            Assert.That(Unit(rig.Interruption(10_000_000)), Is.EqualTo(CE | DE));
        }

        /// <summary>Page 63: Halt I/O on Enable before the call is answered: Unit Exception.</summary>
        [Test]
        public void Enable_Halted_BeforeTheCall_UnitException()
        {
            (Tcu2703TestRig rig, _) = Make(switched: true, connected: false);
            SetMode(rig, 0);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            rig.Run(10_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UE));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.False);
        }

        /// <summary>
        /// Pages 56-57: Enable needs Set Mode first, and Disable undoes it; what happens otherwise is
        /// not given, so the Enable is refused at initial selection with Command Reject (page 31) on
        /// this line, the problem is named, and Set Mode then Enable work as usual.
        /// </summary>
        [Test]
        [Timeout(10_000)]
        public void Disable_Then_Enable_WithoutSetMode_CommandReject()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Disable), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.False);
            Assert.That(rig.Tcu.LastProblem, Is.Empty);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("Set Mode"));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.False);
            Ready(rig);
            Assert.That(rig.Tcu.Line(0).Enabled, Is.True);
        }

        /// <summary>Pages 56-57: Dial (no Autocall), Address Prepare and Search (no Station-Selection), Break and Inhibit: Command Reject.</summary>
        [Test]
        public void Commands_Of_Features_Not_Installed_Are_Rejected()
        {
            (Tcu2703TestRig rig, _) = Make();
            byte[] codes = { Tcu2703Commands.Dial, Tcu2703Commands.AddressPrepare, Tcu2703Commands.Search, Tcu2703Commands.Break, Tcu2703Commands.Inhibit, 0x07 };
            for (int i = 0; i < codes.Length; i++)
            {
                Assert.That(rig.Start(codes[i]), Is.EqualTo(1), codes[i].ToString("X2"));
                Assert.That(rig.CswUnit, Is.EqualTo(UC), codes[i].ToString("X2"));
                Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject), codes[i].ToString("X2"));
            }

            Assert.That(rig.Tcu.LastProblem, Is.Empty, "a reject the manual gives is no problem of the model");
        }

        /// <summary>
        /// Pages 48, 58: a Write sends a character of marks, a pad and two SYN characters, then the
        /// data; STX starts the block check without itself; ETX goes into it, then the two check
        /// characters and a pad, then receive mode and Channel End and Device End.
        /// </summary>
        [Test]
        public void Write_TextBlock_SendsSyncCheckAndPad()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, Stx, 0xC1, 0xC2, 0xC3, Etx, 0xEE, 0xEE);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 7), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            byte[] check = Check(0xC1, 0xC2, 0xC3, Etx);
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, Stx, 0xC1, 0xC2, 0xC3, Etx, check[0], check[1], Pad }));
            Assert.That(station.RequestToSend, Is.False, "receive mode after the pad");
        }

        /// <summary>Page 58: a Write in control mode (ENQ) ends when its count is used up, after a pad.</summary>
        [Test]
        public void Write_Control_EndsOnCount_WithPad()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, BscCharacters.Enq);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 1), Is.EqualTo(0));
            ulong csw = rig.Interruption();
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Residual(csw), Is.EqualTo(0));
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, BscCharacters.Enq, Pad }));
        }

        /// <summary>Page 48: ITB sends the check and two SYN characters and goes on; the next block's check starts after it.</summary>
        [Test]
        public void Write_Itb_CheckThenTwoSyn_AndGoesOn()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, Stx, 0xC1, BscCharacters.Itb, 0xC2, Etx);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 5), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            byte[] c1 = Check(0xC1, BscCharacters.Itb);
            byte[] c2 = Check(0xC2, Etx);
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, Stx, 0xC1, BscCharacters.Itb, c1[0], c1[1], Syn, Syn, 0xC2, Etx, c2[0], c2[1], Pad }));
        }

        /// <summary>Page 48: in text mode two SYN characters go in every second, outside the check.</summary>
        [Test]
        public void Write_LongText_SynEverySecond()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            byte[] data = new byte[402];
            data[0] = Stx;
            for (int i = 1; i <= 400; i++) data[i] = 0xC1;
            data[401] = Etx;
            rig.Data(0x400, data);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, (ushort)data.Length), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            byte[] heard = station.TakeHeard();

            // At 2400 bits a second 300 characters take a second: one pair of SYN in 400.
            int at = -1;
            for (int i = 5; i < heard.Length - 1; i++)
            {
                if (heard[i] == Syn && heard[i + 1] == Syn)
                {
                    Assert.That(at, Is.EqualTo(-1), "only one pair");
                    at = i;
                }
            }

            Assert.That(at, Is.InRange(290, 310));
            byte[] check = Check(data.AsSpan(1).ToArray());
            Assert.That(heard.Length, Is.EqualTo(4 + 402 + 2 + 2 + 1));
            Assert.That(heard[^3], Is.EqualTo(check[0]));
            Assert.That(heard[^2], Is.EqualTo(check[1]));
        }

        /// <summary>
        /// Pages 49, 59, Figure 15: a transparent block takes two Writes; DLE STX starts it, a DLE
        /// from storage goes out doubled under the first Write, the second Write's DLE ETX ends it.
        /// Neither the added DLE nor the DLE of DLE ETX is in the check.
        /// </summary>
        [Test]
        public void Write_Transparent_TwoWrites()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, Dle, Stx, 0xC1, Dle, Etx);
            rig.Data(0x480, Dle, Etx);
            rig.Ccw(0x100, Tcu2703Commands.Write, 0x400, CC | Sli, 5);
            rig.Ccw(0x108, Tcu2703Commands.Write, 0x480, Sli, 2);
            Assert.That(StartAt(rig, 0x100), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            byte[] check = Check(0xC1, Dle, Etx, Etx);
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, Dle, Stx, 0xC1, Dle, Dle, Etx, Dle, Etx, check[0], check[1], Pad }));
        }

        /// <summary>
        /// Page 59: the second Write must come within three seconds; the first has ended, so the
        /// manual leaves nothing to carry the timeout. The line stops sending, the problem is named,
        /// and the line takes commands again.
        /// </summary>
        [Test]
        [Timeout(20_000)]
        public void Write_Transparent_NoSecondWrite_StopsSendingAfterThreeSeconds()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            rig.Data(0x400, Dle, Stx, 0xC1);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 3), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            long ended = rig.Now;
            rig.Run(2_900_000_000);
            Assert.That(rig.Tcu.LastProblem, Is.Empty);
            byte[] fill = station.TakeHeard();
            Assert.That(fill.AsSpan(0, 7).ToArray(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, Dle, Stx, 0xC1 }));
            Assert.That(fill.Length, Is.GreaterThan(800), "the line keeps sending");
            for (int i = 7; i < fill.Length; i++) Assert.That(fill[i], Is.EqualTo((i & 1) != 0 ? Dle : Syn), "DLE SYN time-fill at " + i);
            rig.Run(200_000_000);
            Assert.That(rig.Tcu.LastProblem, Does.Contain("sync between Writes"));
            Assert.That(rig.Now - ended, Is.GreaterThanOrEqualTo(3_000_000_000));
            Assert.That(station.RequestToSend, Is.False, "the line stopped sending");
            station.TakeHeard();
            rig.Run(100_000_000);
            Assert.That(station.TakeHeard(), Is.Empty);
            Assert.That(rig.Sense(), Is.EqualTo(0), "the line answers commands");
        }

        /// <summary>Page 64: Halt I/O on a Write: the characters it holds go out and the command ends; no pad is named and none is sent.</summary>
        [Test]
        public void Write_Halted_EndsEarly()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            byte[] data = new byte[200];
            for (int i = 0; i < data.Length; i++) data[i] = 0xC1;
            rig.Data(0x400, data);
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 200), Is.EqualTo(0));
            rig.Run(50_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption(100_000_000)), Is.EqualTo(CE | DE));
            byte[] heard = station.TakeHeard();
            Assert.That(heard.Length, Is.InRange(14, 30));
            Assert.That(heard[^1], Is.EqualTo(0xC1));
            Assert.That(station.RequestToSend, Is.False);
        }

        /// <summary>
        /// Page 57: a command on a line that is not enabled - the manual gives no status. Met at the
        /// command's start: it ends with Channel End, Device End and Unit Check, sense Equipment Check
        /// (page 31), and the line takes commands again.
        /// </summary>
        [Test]
        [Timeout(10_000)]
        public void Write_NotEnabled_EquipmentCheckAtStart()
        {
            (Tcu2703TestRig rig, _) = Make();
            SetMode(rig, 0);
            int cc = rig.Start(Tcu2703Commands.Write, 0x400, Sli, 1);
            byte unit = cc == 1 ? rig.CswUnit : Unit(rig.Interruption());
            Assert.That(unit, Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("not enabled"));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.EquipmentCheck));
            Assert.That(rig.Tcu.Line(0).Command, Is.EqualTo("-"));
        }

        /// <summary>
        /// Pages 48-49, 58: the Read hunts for two SYN (here off a byte boundary), deletes SYN and
        /// the check, stores STX, the text and ETX, compares the check and ends with Channel End
        /// and Device End.
        /// </summary>
        [Test]
        public void Read_TextBlock_GoodCheck()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] check = Check(0xC1, 0xC2, Etx);
            station.SendBits(true, false, true);
            station.Send(Syn, Syn, Stx, 0xC1, Syn, 0xC2, Etx, check[0], check[1], Pad);
            ulong csw = rig.Interruption(1_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Residual(csw), Is.EqualTo(96));
            Assert.That(rig.Memory.AsSpan(0x600, 4).ToArray(), Is.EqualTo(new byte[] { Stx, 0xC1, 0xC2, Etx }));
            Assert.That(rig.Tcu.Line(0).CharacterPhase, Is.False, "hunting again after the block");
        }

        /// <summary>Page 58: a check that does not match: Unit Check, Data Check.</summary>
        [Test]
        public void Read_BadCheck_DataCheck()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] check = Check(0xC1, Etx);
            station.Send(Syn, Syn, Stx, 0xC1, Etx, check[0], (byte)(check[1] ^ 1), Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.DataCheck));
        }

        /// <summary>Pages 49.1-50, 56: in Error Index mode an Error Index byte follows ITB and ETX in storage, bit 4 for a data check in its block; the Read goes on after ITB.</summary>
        [Test]
        public void Read_ErrorIndexMode_ByteAfterEachBlock()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig, 0x40);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] c1 = Check(0xC1, BscCharacters.Itb);
            byte[] c2 = Check(0xC2, Etx);
            station.Send(Syn, Syn, Stx, 0xC1, BscCharacters.Itb, c1[0], (byte)(c1[1] ^ 0x80), Syn, Syn, 0xC2, Etx, c2[0], c2[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Memory.AsSpan(0x600, 7).ToArray(), Is.EqualTo(new byte[] { Stx, 0xC1, BscCharacters.Itb, 0x08, 0xC2, Etx, 0x00 }));
        }

        /// <summary>Pages 49.1, 58: EOT with its pad ends the Read with Unit Exception.</summary>
        [Test]
        public void Read_Eot_UnitException()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, BscCharacters.Eot, Pad);
            ulong csw = rig.Interruption(1_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE | UE));
            Assert.That(Residual(csw), Is.EqualTo(99));
            Assert.That(rig.Memory[0x600], Is.EqualTo(BscCharacters.Eot));
        }

        /// <summary>Page 49.1: outside text mode a DLE-stick reply (ACK 0) with a valid pad ends the Read like NAK.</summary>
        [Test]
        public void Read_Ack0_Ends()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, Dle, BscCharacters.Ack0Second, Pad);
            ulong csw = rig.Interruption(1_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Residual(csw), Is.EqualTo(98));
            Assert.That(rig.Memory.AsSpan(0x600, 2).ToArray(), Is.EqualTo(new byte[] { Dle, BscCharacters.Ack0Second }));
        }

        /// <summary>Page 49 note: a turnaround character with an invalid pad: the pad goes to storage as data and the Read goes on (pad check on the first four bits only).</summary>
        [Test]
        public void Read_InvalidPad_IsData()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, BscCharacters.Nak, 0xF0, BscCharacters.Enq, 0x0F);
            ulong csw = rig.Interruption(1_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 3).ToArray(), Is.EqualTo(new byte[] { BscCharacters.Nak, 0xF0, BscCharacters.Enq }));
        }

        /// <summary>Pages 49-49.1, 59, Figure 15: transparent receive - DLE DLE gives one DLE, DLE SYN is deleted, DLE ETX ends; the first DLEs are not in the check.</summary>
        [Test]
        public void Read_Transparent()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] check = Check(0xC1, Dle, Syn, 0xC2, Etx);
            station.Send(Syn, Syn, Dle, Stx, 0xC1, Dle, Dle, Dle, Syn, Syn, 0xC2, Dle, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 7).ToArray(), Is.EqualTo(new byte[] { Dle, Stx, 0xC1, Dle, Syn, 0xC2, Etx }));
        }

        /// <summary>Page 49.1: in transparent mode DLE followed by another character sets Data Check and receiving goes on.</summary>
        [Test]
        public void Read_Transparent_DleOther_DataCheck()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] check = Check(0xC1, 0xC2, Etx);
            station.Send(Syn, Syn, Dle, Stx, 0xC1, Dle, 0xC2, Dle, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Memory.AsSpan(0x600, 5).ToArray(), Is.EqualTo(new byte[] { Dle, Stx, 0xC1, 0xC2, Etx }));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.DataCheck));
        }

        /// <summary>Pages 49.1 and 59 disagree on DLE EOT in transparent mode: the Read ends with Unit Check, Equipment Check (page 31).</summary>
        [Test]
        [Timeout(10_000)]
        public void Read_Transparent_DleEot_EquipmentCheck()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, Dle, Stx, 0xC1, Dle, BscCharacters.Eot, Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("DLE EOT"));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.EquipmentCheck));
        }

        /// <summary>
        /// ETX outside text mode: no block check was started, the manual does not say what follows.
        /// The Read ends with Unit Check, Equipment Check (page 31), the line goes on: a later Read
        /// takes a good block.
        /// </summary>
        [Test]
        [Timeout(10_000)]
        public void Read_EtxOutsideText_EquipmentCheck_LineGoesOn()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, 0xC1, Etx, 0, 0, Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("outside text mode"));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.EquipmentCheck));
            Assert.That(RunUntil(rig, () => !station.Carrier), Is.True);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            byte[] check = Check(0xC2, Etx);
            station.Send(Syn, Syn, Stx, 0xC2, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 3).ToArray(), Is.EqualTo(new byte[] { Stx, 0xC2, Etx }));
        }

        /// <summary>Page 58: three seconds from the Read's acceptance with no SOH, STX or ending character: Unit Check, Timeout.</summary>
        [Test]
        public void Read_Timeout_ThreeSeconds()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            long start = rig.Now;
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption(4_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Now - start, Is.InRange(3_000_000_000, 3_002_000_000));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.Timeout));
        }

        /// <summary>Page 58: the count used up ends the Read with Unit Check and Lost Data (sense bit 6).</summary>
        [Test]
        public void Read_CountUsedUp_LostData()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 2), Is.EqualTo(0));
            station.Send(Syn, Syn, Stx, 0xC1, 0xC2, 0xC3, 0xC4, Etx, 0, 0, Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Memory.AsSpan(0x600, 2).ToArray(), Is.EqualTo(new byte[] { Stx, 0xC1 }));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.LostData));
        }

        /// <summary>Page 64: Halt I/O on a Read: Unit Check and Lost Data, the command ends at once.</summary>
        [Test]
        public void Read_Halted_LostData()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            rig.Run(10_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption(10_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.LostData));
        }

        /// <summary>Page 58: the common-carrier equipment going off during a Read: Unit Check, Intervention Required.</summary>
        [Test]
        public void Read_CallLost_InterventionRequired()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make(switched: true);
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            rig.Run(10_000_000);
            station.Connected = false;
            Assert.That(Unit(rig.Interruption(100_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.InterventionRequired));
        }

        /// <summary>Page 58: the call going off in the middle of a block (the line in character phase): Unit Check, Intervention Required.</summary>
        [Test]
        public void Read_CallLostInPhase_InterventionRequired()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make(switched: true);
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x600, Sli, 100), Is.EqualTo(0));
            station.Send(Syn, Syn, Stx, 0xC1);
            Assert.That(RunUntil(rig, () => !station.Carrier), Is.True);
            Assert.That(rig.Tcu.Line(0).CharacterPhase, Is.True);
            station.Connected = false;
            Assert.That(Unit(rig.Interruption(100_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.InterventionRequired));
        }

        /// <summary>Page 57: Prepare ends at the sync pattern; the command-chained Read takes the block that follows.</summary>
        [Test]
        public void Prepare_EndsOnSync_ChainedReadTakesTheBlock()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            rig.Ccw(0x100, Tcu2703Commands.Prepare, 0x600, CC | Sli, 1);
            rig.Ccw(0x108, Tcu2703Commands.Read, 0x600, Sli, 100);
            Assert.That(StartAt(rig, 0x100), Is.EqualTo(0));
            Assert.That(rig.Quiet(200_000_000), Is.True, "no end without sync");
            byte[] check = Check(0xC1, Etx);
            station.Send(Syn, Syn, Syn, Stx, 0xC1, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 3).ToArray(), Is.EqualTo(new byte[] { Stx, 0xC1, Etx }));
        }

        /// <summary>Page 63: Halt I/O on a Prepare before character phase: Unit Exception.</summary>
        [Test]
        public void Prepare_Halted_UnitException()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            Assert.That(rig.Start(Tcu2703Commands.Prepare), Is.EqualTo(0));
            rig.Run(10_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption(10_000_000)), Is.EqualTo(CE | DE | UE));
        }

        /// <summary>
        /// Pages 61-62: Poll sends the list up to ENQ, keeps the index character, and on a reply
        /// that is not EOT ends with Status Modifier; the chained Read (the channel skips one CCW
        /// on Status Modifier) stores the index first, then the reply.
        /// </summary>
        [Test]
        public void Poll_PositiveReply_IndexThenData()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, 0xC1, 0xC1, BscCharacters.Enq, 0x01);
            PollChain(rig, 4);
            Assert.That(RunUntil(rig, () => station.RequestToSendCount == 1 && !station.RequestToSend), Is.True);
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { Pad, Pad, Syn, Syn, 0xC1, 0xC1, BscCharacters.Enq, Pad }));
            byte[] check = Check(0xC2, Etx);
            station.Send(Syn, Syn, Stx, 0xC2, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 4).ToArray(), Is.EqualTo(new byte[] { 0x01, Stx, 0xC2, Etx }));
        }

        /// <summary>Pages 61-62: an EOT reply: the SF sends the next entry of the list at once; its positive reply then gives that entry's index.</summary>
        [Test]
        public void Poll_NegativeReply_NextEntry()
        {
            (Tcu2703TestRig rig, BscTestStation station) = Make();
            Ready(rig);
            station.TakeHeard();
            rig.Data(0x400, 0xC1, 0xC1, BscCharacters.Enq, 0x01, 0xC2, 0xC2, BscCharacters.Enq, 0x02);
            PollChain(rig, 8);
            Assert.That(RunUntil(rig, () => station.RequestToSendCount == 1 && !station.RequestToSend), Is.True);
            station.TakeHeard();
            station.Send(Syn, Syn, BscCharacters.Eot, Pad);
            Assert.That(RunUntil(rig, () => station.RequestToSendCount == 2 && !station.RequestToSend), Is.True);
            Assert.That(station.TakeHeard(), Is.EqualTo(new byte[] { 0xC2, 0xC2, BscCharacters.Enq, Pad }));
            byte[] check = Check(0xC3, Etx);
            station.Send(Syn, Syn, Stx, 0xC3, Etx, check[0], check[1], Pad);
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory.AsSpan(0x600, 4).ToArray(), Is.EqualTo(new byte[] { 0x02, Stx, 0xC3, Etx }));
        }

        /// <summary>Pages 61-62: no reply in three seconds: Poll ends with Status Modifier and sets Timeout; the chained Read ends with Unit Check and Timeout.</summary>
        [Test]
        public void Poll_NoReply_TimeoutCarriedToTheRead()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            rig.Data(0x400, 0xC1, 0xC1, BscCharacters.Enq, 0x01);
            PollChain(rig, 4);
            Assert.That(Unit(rig.Interruption(4_000_000_000)), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Memory[0x600], Is.EqualTo(0x01));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.Timeout));
        }

        /// <summary>Page 64: Halt I/O on a Poll ends it at once with Channel End and Device End.</summary>
        [Test]
        public void Poll_Halted_Ends()
        {
            (Tcu2703TestRig rig, _) = Make();
            Ready(rig);
            rig.Data(0x400, 0xC1, 0xC1, BscCharacters.Enq, 0x01);
            Assert.That(rig.Start(Tcu2703Commands.Poll, 0x400, Sli, 4), Is.EqualTo(0));
            rig.Run(100_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption(10_000_000)), Is.EqualTo(CE | DE));
        }

        private static (Tcu2703TestRig Rig, BscTestStation Station) Make(bool switched = false, bool connected = true)
        {
            BscTestStation station = new BscTestStation { Connected = connected };
            Tcu2703TestRig rig = new Tcu2703TestRig(new Tcu2703Group { Kind = Tcu2703LineKind.BinarySynchronous, Lines = 1, Switched = switched }, new ILineStation?[] { station });
            return (rig, station);
        }

        private static void SetMode(Tcu2703TestRig rig, byte mode)
        {
            rig.Data(0x500, mode);
            Assert.That(rig.Start(Tcu2703Commands.SetMode, 0x500, Sli, 1), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
        }

        private static void Ready(Tcu2703TestRig rig, byte mode = 0)
        {
            SetMode(rig, mode);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
        }

        /// <summary>Poll, a No-Op for the ending without Status Modifier, the Read the Status Modifier skips to.</summary>
        private static void PollChain(Tcu2703TestRig rig, ushort count)
        {
            rig.Ccw(0x100, Tcu2703Commands.Poll, 0x400, CC | Sli, count);
            rig.Ccw(0x108, Tcu2703Commands.NoOp, 0, CC | Sli, 1);
            rig.Ccw(0x110, Tcu2703Commands.Read, 0x600, Sli, 100);
            Assert.That(StartAt(rig, 0x100), Is.EqualTo(0));
        }

        private static int StartAt(Tcu2703TestRig rig, uint ccw)
        {
            rig.Data(72, (byte)(ccw >> 24), (byte)(ccw >> 16), (byte)(ccw >> 8), (byte)ccw);
            return rig.Channels.StartIo(Address, false);
        }

        private static bool RunUntil(Tcu2703TestRig rig, Func<bool> done, long within = 2_000_000_000)
        {
            long end = rig.Now + within;
            while (rig.Now < end)
            {
                if (done()) return true;
                rig.Tick();
            }

            return done();
        }

        /// <summary>The two block-check characters of these characters (CRC-16, BscBlockCheck).</summary>
        private static byte[] Check(params byte[] characters)
        {
            BscBlockCheck check = default;
            for (int i = 0; i < characters.Length; i++) check.AddCharacter(characters[i]);
            return new[] { check.FirstCheckCharacter, check.SecondCheckCharacter };
        }

        /// <summary>A 2703 line has no SDLC: an HDLC frame far end is refused, with what to use instead.</summary>
        [Test]
        public void A_binary_synchronous_line_refuses_an_hdlc_frame_far_end()
        {
            using HdlcFrameStation station = new HdlcFrameStation(new CommLineSettings());
            ArgumentException? error = Assert.Throws<ArgumentException>(() => new Ibm2703(
                new Tcu2703Group { Kind = Tcu2703LineKind.BinarySynchronous, Lines = 1 },
                new ILineStation?[] { station }));
            Assert.That(error!.Message, Does.Contain("binary synchronous characters with SYN, not SDLC frames").And.Contain("TCP line end"));
        }
    }
}
