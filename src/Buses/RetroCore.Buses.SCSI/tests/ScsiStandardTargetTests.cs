//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The base of a target against the standard: selection, the message system, the command, data,
    /// status, unit attention, and sense data.
    /// </summary>
    /// <remarks>
    /// S1 is ANSI X3.131-1986 and S2 is ANSI X3.131-1994. Each test names the section and the page
    /// that it holds.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiStandardTargetTests
    {
        private const byte Identify = 0x80;
        private const byte Good = (byte)SCSIStatus.Good;
        private const byte Check = (byte)SCSIStatus.CheckCondition;
        private const byte BusyStatus = (byte)SCSIStatus.Busy;

        private static readonly byte[] s_testUnitReady = { 0x00, 0, 0, 0, 0, 0 };
        private static readonly byte[] s_requestSense18 = { 0x03, 0, 0, 0, 18, 0 };
        private static readonly byte[] s_inquiry36 = { 0x12, 0, 0, 0, 36, 0 };

        private SCSIBus _bus = null!;
        private HandTarget _target = null!;
        private HandInitiator _initiator = null!;

        /// <summary>
        /// A bus with a target at ID 2 that has a medium, and an initiator at ID 7.
        /// </summary>
        /// <remarks>
        /// The target has no clock speed, so it waits no times; the tests of the times make their own. The
        /// unit attention of power-on is off; the tests of unit attention make their own target.
        /// </remarks>
        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _target = NewTarget(_bus, 2, false);
            _initiator = new HandInitiator(_bus);
        }

        // ── Selection ───────────────────────────────────────────────────────

        /// <summary>
        /// S1 5.1.3.3, p.33: the target is selected when SEL and its ID bit are true and BSY and I/O
        /// false for a bus settle delay, and it then drives BSY. With times of zero the second look
        /// is one bus clock later.
        /// </summary>
        [Test]
        public void Selected_TheTargetDrivesBusyOneClockLater()
        {
            bool answered = _initiator.BeginSelection(0x84, false);

            Assert.That(answered, Is.True);
            Assert.That(_initiator.ClocksWaited, Is.EqualTo(1));
            Assert.That(_target.State.InitiatorId, Is.EqualTo(7));
        }

        /// <summary>
        /// S1 5.1.3.3, p.33: its own ID bit must be true.
        /// </summary>
        [Test]
        public void AnotherIdBit_IsNotAnswered()
        {
            Assert.That(_initiator.BeginSelection(0x88, false), Is.False);
        }

        /// <summary>
        /// S1 5.1.3.3, p.33; S2 6.1.3, p.41: with more than two ID bits on the data lines the target
        /// does not answer.
        /// </summary>
        [Test]
        public void MoreThanTwoIdBits_AreNotAnswered()
        {
            Assert.That(_initiator.BeginSelection(0x86, false), Is.False);
        }

        /// <summary>
        /// S1 5.1.3, p.33 (note): I/O is false in a selection; with I/O true it is a reselection, which
        /// is not for a target.
        /// </summary>
        [Test]
        public void SelWithInputTrue_IsNotAnswered()
        {
            _initiator.Drive(SCSIControl.Input, SCSIControl.Input);

            Assert.That(_initiator.BeginSelection(0x84, false), Is.False);
        }

        /// <summary>
        /// S1 5.1.3.5, p.34: a device that answers a selection makes sure the selection still holds.
        /// </summary>
        [Test]
        public void SelectionThatIsGoneAtTheSecondLook_IsNotAnswered()
        {
            _initiator.Data(0x84);
            _initiator.Drive(SCSIControl.Select, SCSIControl.Select);
            _initiator.Drive(0, SCSIControl.Select);
            _bus.Run(4);

            Assert.That(_initiator.Busy, Is.False);
            Assert.That(_target.ClocksUntilStep(), Is.EqualTo(long.MaxValue), "the target waits for a selection again");
        }

        /// <summary>
        /// S1 5.1.3.4, p.33: an initiator alone on the bus may show only the target's ID bit; the
        /// target then cannot know who selected it.
        /// </summary>
        [Test]
        public void SingleInitiatorOption_IsAnsweredAndTheInitiatorIsNotKnown()
        {
            Assert.That(_initiator.SelectTarget(2, false, showOwnId: false), Is.True);
            Assert.That(_target.State.InitiatorId, Is.EqualTo(-1));

            _initiator.Command(s_testUnitReady);
            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S1 5.5.1, p.43-44: without ATN at selection there are no messages but COMMAND COMPLETE; the
        /// first phase is COMMAND. S2 6.1.3, p.41: the target waits for SEL to go false first.
        /// </summary>
        [Test]
        public void SelectedWithoutAttention_TheFirstPhaseIsCommand_AfterSelIsFalse()
        {
            Assert.That(_initiator.BeginSelection(0x84, false), Is.True);
            Assert.That(_initiator.Request, Is.False, "no REQ while SEL is true");

            _initiator.EndSelection();

            Assert.That(_initiator.AwaitRequest(), Is.True);
            Assert.That(_initiator.Phase, Is.EqualTo(SCSIControl.PhaseCommand));
        }

        /// <summary>
        /// S1 5.5.1, p.43-44: with ATN at selection the target goes to MESSAGE OUT, and the first
        /// message is IDENTIFY. S2 7.2.2, p.70: its unit number counts, not the one in the command.
        /// </summary>
        [Test]
        public void SelectedWithAttention_TakesIdentifyThenTheCommand()
        {
            _target.ChecksLogicalUnit = false;
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.GiveLastMessageByte(Identify | 0x03);
            _initiator.Command(0x00, 0xA0, 0, 0, 0, 0);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
            Assert.That(_target.Commands, Is.EqualTo(1));
            Assert.That(_target.UnitInCommand, Is.EqualTo(3), "the unit of IDENTIFY, not unit 5 of the command");
        }

        // ── Messages ────────────────────────────────────────────────────────

        /// <summary>
        /// S2 6.5, p.54: the first message after selection is IDENTIFY, ABORT or BUS DEVICE RESET;
        /// on any other the target goes to BUS FREE.
        /// </summary>
        [Test]
        public void FirstMessage_ThatIsNotOneOfTheThree_EndsInBusFree()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);

            Assert.That(_initiator.Lines, Is.Zero);
            Assert.That(_target.Commands, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.1, p.55: ABORT ends in BUS FREE with no status and no message.
        /// </summary>
        [Test]
        public void Abort_AsTheFirstMessage_EndsInBusFree()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.Abort);

            Assert.That(_initiator.Lines, Is.Zero);
            Assert.That(_target.Commands, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.1, p.55: ABORT in the middle of a data phase drops the rest of the command.
        /// </summary>
        [Test]
        public void Abort_InsideADataPhase_EndsInBusFree()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 8, 0);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x11));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.Abort);

            Assert.That(_initiator.Lines, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.3, p.56: BUS DEVICE RESET is a hard reset of the target, which goes to BUS FREE and
        /// then holds unit attention for every initiator.
        /// </summary>
        [Test]
        public void BusDeviceReset_ResetsTheTarget_AndUnitAttentionFollows()
        {
            _target.UnitAttention = true;
            Assert.That(_target.UnitAttentionWaits, Is.False, "none before the message");
            int resets = _target.Resets;

            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.BusDeviceReset);

            Assert.That(_initiator.Lines, Is.Zero);
            Assert.That(_target.Resets, Is.EqualTo(resets + 1));
            Assert.That(_target.BusResets, Is.EqualTo(1));
            Assert.That(_initiator.Run(2, s_testUnitReady), Is.EqualTo(Check));
        }

        /// <summary>
        /// S1 5.1.9.2, p.38: while ATN stays true the target asks for more message bytes.
        /// NO OPERATION does nothing.
        /// </summary>
        [Test]
        public void NoOperation_AfterIdentify_IsTakenAndTheCommandFollows()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);
            _initiator.Command(s_testUnitReady);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 6.6.21, p.62-63; S1 5.5.5, p.49-50: a target that has no synchronous transfer answers the
        /// request with MESSAGE REJECT, and the transfer stays asynchronous. S2 6.6.14, p.59: the
        /// reject goes out in MESSAGE IN before another message byte is asked for.
        /// </summary>
        [Test]
        public void SynchronousTransferRequest_IsAnsweredWithMessageReject()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x01);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x03);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x01);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x19);
            _initiator.GiveLastMessageByte(0x08);

            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.MessageReject));
            _initiator.Command(s_testUnitReady);
            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 6.6.23, p.64-65 (WIDE DATA TRANSFER REQUEST, code 03h, length 02h); S2 6.6.14, p.59.
        /// </summary>
        [Test]
        public void WideTransferRequest_IsAnsweredWithMessageReject()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x01);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x02);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x03);
            _initiator.GiveLastMessageByte(0x01);

            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.MessageReject));
            _initiator.Command(s_testUnitReady);
            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 6.5, Table 9, p.52: 20h to 2Fh begin a message of two bytes. The target takes both bytes
        /// before it rejects the message (S2 6.6.14, p.59), so the second byte is not read as a
        /// message of its own.
        /// </summary>
        [Test]
        public void TwoByteMessage_IsTakenWholeAndRejected()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x20);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.Abort);

            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.MessageReject), "the tag 06h is not an ABORT");
            _initiator.Command(s_testUnitReady);
            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 6.6.14, p.59: after MESSAGE REJECT, with ATN still true, the target goes back to
        /// MESSAGE OUT for the next message.
        /// </summary>
        [Test]
        public void AfterMessageReject_WithAttentionStillTrue_TheNextMessageIsTaken()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.Give(SCSIControl.PhaseMessageOut, 0x0A);
            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.MessageReject));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);
            _initiator.Command(s_testUnitReady);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 6.6.7, p.57: a reserved bit set in IDENTIFY; the target may end the command with
        /// CHECK CONDITION, ILLEGAL REQUEST. S2 Table 71, p.122: 3Dh 00h, invalid bits in IDENTIFY
        /// message.
        /// </summary>
        [Test]
        public void Identify_WithAReservedBit_EndsTheCommandWithCheckCondition()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.GiveLastMessageByte(Identify | 0x10);
            _initiator.Command(s_testUnitReady);

            Assert.That(_initiator.Finish(), Is.EqualTo(Check));
            Assert.That(_target.Commands, Is.Zero);
            AssertSense(0x05, 0x3D, 0x00);
        }

        /// <summary>
        /// S2 6.6.7, p.57; S1 5.5.1, p.44: a second IDENTIFY with another unit in the same connection;
        /// the target goes to BUS FREE.
        /// </summary>
        [Test]
        public void SecondIdentify_WithAnotherUnit_EndsInBusFree()
        {
            Assert.That(_initiator.SelectTarget(2, true), Is.True);
            _initiator.Give(SCSIControl.PhaseMessageOut, Identify);
            _initiator.GiveLastMessageByte(Identify | 0x01);

            Assert.That(_initiator.Lines, Is.Zero);
        }

        /// <summary>
        /// S2 6.2.1, p.47-48: the target answers ATN with MESSAGE OUT, and goes on afterwards from
        /// where it was. Here inside the COMMAND phase: the rest of the command bytes follow.
        /// </summary>
        [Test]
        public void Attention_InsideTheCommandPhase_TheCommandGoesOnAfterTheMessage()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Give(SCSIControl.PhaseCommand, 0x0A);
            _initiator.Give(SCSIControl.PhaseCommand, 0x00);
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            _initiator.Give(SCSIControl.PhaseCommand, 0x11);
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);
            _initiator.Give(SCSIControl.PhaseCommand, 0x22);
            _initiator.Give(SCSIControl.PhaseCommand, 0x02);
            _initiator.Give(SCSIControl.PhaseCommand, 0x00);
            _initiator.Give(SCSIControl.PhaseDataOut, 0xC1);
            _initiator.Give(SCSIControl.PhaseDataOut, 0xC2);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
            Assert.That(_target.Commands, Is.EqualTo(1));
            Assert.That(_target.LastCommand[2], Is.EqualTo(0x11));
            Assert.That(_target.LastCommand[3], Is.EqualTo(0x22));
            Assert.That(_target.Written[1], Is.EqualTo(0xC2));
        }

        /// <summary>
        /// S2 6.2.1, p.47-48: the same inside a DATA IN phase; no byte is lost and none comes twice.
        /// </summary>
        [Test]
        public void Attention_InsideDataIn_TheDataGoesOnAfterTheMessage()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 4, 0);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x11));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x12));
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x13));

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
            Assert.That(_target.Commands, Is.EqualTo(1));
        }

        /// <summary>
        /// S2 6.2.1, p.47-48: the same after the status byte; COMMAND COMPLETE still follows.
        /// </summary>
        [Test]
        public void Attention_AtTheStatusByte_CommandCompleteFollowsTheMessage()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(s_testUnitReady);
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseStatus), Is.EqualTo(Good));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.NoOperation);

            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.CommandComplete));
            Assert.That(_initiator.Lines, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.13, p.59: MESSAGE PARITY ERROR after a message byte from the target; the target
        /// sends the message again.
        /// </summary>
        [Test]
        public void MessageParityError_AfterAMessageIn_TheMessageComesAgain()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(s_testUnitReady);
            Assert.That(_initiator.Take(SCSIControl.PhaseStatus), Is.EqualTo(Good));
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.CommandComplete));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.MessageParityError);

            Assert.That(_initiator.Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.CommandComplete));
            Assert.That(_initiator.Lines, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.13, p.59: MESSAGE PARITY ERROR that does not follow a message from the target; the
        /// target lets go of BSY.
        /// </summary>
        [Test]
        public void MessageParityError_AtAnotherTime_EndsInBusFree()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 4, 0);
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.MessageParityError);

            Assert.That(_initiator.Lines, Is.Zero);
        }

        /// <summary>
        /// S2 6.6.10, p.59: INITIATOR DETECTED ERROR. This target has no retry and ends the command with
        /// CHECK CONDITION, ABORTED COMMAND, 48h 00h (S2 Table 71, p.122).
        /// </summary>
        /// <remarks>
        /// The ending is this program's choice; the standard names none.
        /// </remarks>
        [Test]
        public void InitiatorDetectedError_EndsTheCommandWithAbortedCommand()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 4, 0);
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            _initiator.GiveLastMessageByte((byte)SCSIMessages.InitiatorDetectedError);

            Assert.That(_initiator.Finish(), Is.EqualTo(Check));
            AssertSense(0x0B, 0x48, 0x00);
        }

        // ── Command ─────────────────────────────────────────────────────────

        /// <summary>
        /// S2 7.2.1, p.69: group 0 has six command bytes, groups 1 and 2 ten, group 5 twelve.
        /// </summary>
        /// <remarks>
        /// Groups 3 and 4 are reserved: the base knows no length for them, takes the first byte only and
        /// ends the command. Groups 6 and 7 are the vendor's: the base takes six bytes (both rules of this
        /// program; no document gives a length).
        /// </remarks>
        /// <param name="operationCode">
        /// The first byte of the command; its three highest bits are the group.
        /// </param>
        /// <param name="length">
        /// The number of command bytes the target has to ask for.
        /// </param>
        [TestCase((byte)0x00, 6)]
        [TestCase((byte)0x28, 10)]
        [TestCase((byte)0x55, 10)]
        [TestCase((byte)0xA8, 12)]
        [TestCase((byte)0x60, 1)]
        [TestCase((byte)0x80, 1)]
        [TestCase((byte)0xC0, 6)]
        [TestCase((byte)0xE0, 6)]
        public void Command_HasTheLengthOfItsGroup(byte operationCode, int length)
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            int given = 0;
            while (_initiator.AwaitRequest() && _initiator.Phase == SCSIControl.PhaseCommand)
            {
                _initiator.Give(SCSIControl.PhaseCommand, given == 0 ? operationCode : (byte)0);
                given++;
            }

            Assert.That(given, Is.EqualTo(length));
            _initiator.Finish();
        }

        /// <summary>
        /// S2 Table 71, p.122: 20h 00h is "invalid command operation code"; the sense key is
        /// ILLEGAL REQUEST.
        /// </summary>
        /// <param name="operationCode">
        /// The first byte of a command the base does not know.
        /// </param>
        [TestCase((byte)0x1F)]
        [TestCase((byte)0xC0)]
        public void UnknownCommand_EndsWithIllegalRequestInvalidOperationCode(byte operationCode)
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            while (_initiator.AwaitRequest() && _initiator.Phase == SCSIControl.PhaseCommand)
            {
                _initiator.Give(SCSIControl.PhaseCommand, operationCode);
                operationCode = 0;
            }

            Assert.That(_initiator.Finish(), Is.EqualTo(Check));
            AssertSense(0x05, 0x20, 0x00);
        }

        /// <summary>
        /// S2 7.2.7, p.71; S1 6.2.6, p.57: a target without linked commands ends a command whose link
        /// or flag bit is set with CHECK CONDITION, ILLEGAL REQUEST.
        /// </summary>
        /// <param name="control">
        /// The last byte of the command: bit 0 is the link bit, bit 1 the flag bit.
        /// </param>
        [TestCase((byte)0x01)]
        [TestCase((byte)0x02)]
        public void LinkOrFlagBit_EndsWithIllegalRequest(byte control)
        {
            Assert.That(_initiator.Run(2, 0x00, 0, 0, 0, 0, control), Is.EqualTo(Check));
            Assert.That(_target.Commands, Is.Zero);
            AssertSense(0x05, 0x24, 0x00);
        }

        /// <summary>
        /// The listener to commands hears the whole command before it is carried out (rule of this
        /// program; the trace and the boards use it).
        /// </summary>
        [Test]
        public void OnCommand_IsRaisedWithTheWholeCommandBeforeItIsCarriedOut()
        {
            int heard = 0;
            int commandsThen = -1;
            byte third = 0;
            _target.OnCommand += (cdb, size) =>
            {
                heard = size;
                third = cdb[2];
                commandsThen = _target.Commands;
            };

            _initiator.Run(2, 0x28, 0, 0x5A, 0, 0, 0, 0, 0, 0, 0);

            Assert.That(heard, Is.EqualTo(10));
            Assert.That(third, Is.EqualTo(0x5A));
            Assert.That(commandsThen, Is.Zero);
            Assert.That(_target.Commands, Is.EqualTo(1));
        }

        // ── Data, status, the end ───────────────────────────────────────────

        /// <summary>
        /// S1 5.1.5.1, p.36: each byte moves with one REQ/ACK handshake. S1 5.1.7, p.37: DATA IN is
        /// towards the initiator.
        /// </summary>
        [Test]
        public void DataIn_EveryByteComesOnceInOrder()
        {
            byte[] data = new byte[5];

            Assert.That(_initiator.RunIn(2, data, 0x08, 0, 0, 0, 5, 0), Is.EqualTo(Good));

            Assert.That(data, Is.EqualTo(new byte[] { 0x10, 0x11, 0x12, 0x13, 0x14 }));
        }

        /// <summary>
        /// S1 5.1.5.1, p.36; S1 5.1.7.2, p.37: DATA OUT is towards the target.
        /// </summary>
        [Test]
        public void DataOut_EveryByteReachesTheTarget()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x0A, 0, 0, 0, 3, 0);
            _initiator.Give(SCSIControl.PhaseDataOut, 0x71);
            _initiator.Give(SCSIControl.PhaseDataOut, 0x72);
            _initiator.Give(SCSIControl.PhaseDataOut, 0x73);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
            Assert.That(_target.WrittenCount, Is.EqualTo(3));
            Assert.That(_target.Written[0], Is.EqualTo(0x71));
            Assert.That(_target.Written[2], Is.EqualTo(0x73));
        }

        /// <summary>
        /// S1 4.6, p.27: data parity is odd. The target drives the parity line with every byte it
        /// sends.
        /// </summary>
        [Test]
        public void DataIn_TheTargetDrivesOddParity()
        {
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 2, 0);

            Assert.That(_initiator.AwaitRequest(), Is.True);
            Assert.That(_bus.DataRead(), Is.EqualTo(0x10));
            Assert.That(_bus.ParityRead(), Is.False, "10h has one bit set");
            Assert.That(_initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            Assert.That(_initiator.AwaitRequest(), Is.True);
            Assert.That(_bus.ParityRead(), Is.True, "11h has two bits set");
        }

        /// <summary>
        /// A device type can end a data phase before all its bytes have moved: the handshake of the
        /// present byte is finished and the status follows (rule of this program; a tape that meets a
        /// filemark uses it).
        /// </summary>
        [Test]
        public void DataPhase_EndedEarly_TheStatusFollowsTheByteThatIsMoving()
        {
            _target.StopReadAfter = 3;
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 8, 0);
            _initiator.Take(SCSIControl.PhaseDataIn);
            _initiator.Take(SCSIControl.PhaseDataIn);
            _initiator.Take(SCSIControl.PhaseDataIn);

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S1 5.2.2, p.39: on RST every device lets go of all lines but RST. S1 5.2.2.1, p.39: the hard
        /// reset clears what was going on.
        /// </summary>
        /// <remarks>
        /// S2 7.9, p.83: unit attention follows.
        /// </remarks>
        [Test]
        public void Reset_InsideACommand_TheTargetLetsGoAndIsReset()
        {
            _target.UnitAttention = true;
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x08, 0, 0, 0, 8, 0);
            Assert.That(_initiator.AwaitRequest(), Is.True);
            int resets = _target.Resets;

            _initiator.Drive(SCSIControl.Reset, SCSIControl.Reset);
            Assert.That((SCSIControl)_initiator.Lines, Is.EqualTo(SCSIControl.Reset));
            Assert.That(_bus.DataRead(), Is.Zero);
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            _initiator.Drive(0, SCSIControl.Attention);
            _initiator.Drive(0, SCSIControl.Reset);

            Assert.That(_target.Resets, Is.EqualTo(resets + 1), "one reset for one RST");
            Assert.That(_target.BusResets, Is.EqualTo(1));
            Assert.That(_target.UnitAttentionWaits, Is.True);
            Assert.That(_target.ClocksUntilStep(), Is.EqualTo(long.MaxValue), "the target waits for a selection again");
        }

        // ── Parity ──────────────────────────────────────────────────────────

        /// <summary>
        /// S1 5.1.3.3, p.33; S2 6.1.3, p.41: with parity in use the target does not answer a
        /// selection with bad parity. Two ID bits need the parity line true.
        /// </summary>
        /// <param name="parityLine">
        /// What the initiator puts on the parity line during the selection.
        /// </param>
        /// <param name="answered">
        /// True when the target has to answer with BSY.
        /// </param>
        [TestCase(false, false)]
        [TestCase(true, true)]
        public void Parity_ASelectionWithBadParityIsNotAnswered(bool parityLine, bool answered)
        {
            _target.ChecksParity = true;
            _bus.DataWriteWithParity(_initiator.BusSlot, 0x84, parityLine);
            _initiator.Drive(SCSIControl.Select, SCSIControl.Select);
            _bus.Run(4);

            Assert.That(_initiator.Busy, Is.EqualTo(answered));
        }

        /// <summary>
        /// A command byte with bad parity: the command is not carried out and ends with
        /// CHECK CONDITION, ABORTED COMMAND, SCSI parity error (47h 00h, S2 Table 71, p.123). The
        /// standard leaves the target the choice between a retry and this ending.
        /// </summary>
        [Test]
        public void Parity_ACommandByteWithBadParityEndsTheCommand()
        {
            _target.ChecksParity = true;
            SelectWithParity();
            for (int i = 0; i < 6; i++)
            {
                GiveWithParity(0x00, bad: i == 3);
            }

            Assert.That(_initiator.Finish(), Is.EqualTo(Check));
            Assert.That(_target.Commands, Is.Zero);
            _target.ChecksParity = false;
            AssertSense(0x0B, 0x47, 0x00);
        }

        /// <summary>
        /// A data byte with bad parity: the rest of the data is not taken and the command ends with
        /// CHECK CONDITION, ABORTED COMMAND, SCSI parity error (47h 00h, S2 Table 71, p.123).
        /// </summary>
        [Test]
        public void Parity_ADataByteWithBadParityEndsTheCommand()
        {
            _target.ChecksParity = true;
            SelectWithParity();
            GiveWithParity(0x0A, false);
            GiveWithParity(0x00, false);
            GiveWithParity(0x00, false);
            GiveWithParity(0x00, false);
            GiveWithParity(0x04, false);
            GiveWithParity(0x00, false);
            GiveWithParity(0x31, false);
            GiveWithParity(0x32, bad: true);

            Assert.That(_initiator.Finish(), Is.EqualTo(Check));
            Assert.That(_target.WrittenCount, Is.EqualTo(1), "the bad byte and the bytes after it are not taken");
            _target.ChecksParity = false;
            AssertSense(0x0B, 0x47, 0x00);
        }

        /// <summary>
        /// S2 6.1.9.2, p.46: a message byte with bad parity; the target asks for the messages again
        /// by raising REQ in MESSAGE OUT after ATN has gone false. The message with bad parity is
        /// not acted on.
        /// </summary>
        [Test]
        public void Parity_AMessageWithBadParityIsAskedForAgain()
        {
            _target.ChecksParity = true;
            _bus.DataWriteWithParity(_initiator.BusSlot, 0x84, true);
            _initiator.Drive(SCSIControl.Select | SCSIControl.Attention, SCSIControl.Select | SCSIControl.Attention);
            _bus.Run(4);
            _initiator.Data(0);
            _initiator.Drive(0, SCSIControl.Select);

            // ABORT with bad parity as the only message; ATN goes false before ACK does.
            Assert.That(_initiator.AwaitRequest(), Is.True);
            _bus.DataWriteWithParity(_initiator.BusSlot, 0x06, !SCSIBus.OddParity(0x06));
            _initiator.Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            _initiator.Drive(0, SCSIControl.Attention);
            _initiator.Drive(0, SCSIControl.Acknowledge);

            Assert.That(_initiator.Busy, Is.True, "the ABORT was not acted on");
            Assert.That(_initiator.AwaitRequest(), Is.True);
            Assert.That(_initiator.Phase, Is.EqualTo(SCSIControl.PhaseMessageOut), "the target asks again");

            // The initiator sends again, this time IDENTIFY with good parity.
            _initiator.Drive(SCSIControl.Attention, SCSIControl.Attention);
            _bus.DataWriteWithParity(_initiator.BusSlot, Identify, SCSIBus.OddParity(Identify));
            _initiator.Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            _initiator.Drive(0, SCSIControl.Attention);
            _initiator.Drive(0, SCSIControl.Acknowledge);

            Assert.That(_initiator.AwaitRequest(), Is.True);
            Assert.That(_initiator.Phase, Is.EqualTo(SCSIControl.PhaseCommand));
        }

        // ── Unit attention ──────────────────────────────────────────────────

        /// <summary>
        /// S2 7.9, p.83; S1 6.1.3, p.52-53: after power-on the first command that is not INQUIRY or REQUEST
        /// SENSE is not carried out and ends with CHECK CONDITION.
        /// </summary>
        /// <remarks>
        /// The sense key is UNIT ATTENTION, and 29h 00h is "power on, reset, or bus device reset occurred"
        /// (S2 Table 71, p.122). The command after it is carried out.
        /// </remarks>
        [Test]
        public void UnitAttention_StopsTheFirstCommandOnce()
        {
            HandTarget fresh = NewTarget(_bus, 4, true);

            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Check));
            Assert.That(fresh.Commands, Is.Zero);
            byte[] sense = new byte[18];
            Assert.That(_initiator.RunIn(4, sense, s_requestSense18), Is.EqualTo(Good));
            Assert.That(sense[0] & 0x7F, Is.EqualTo(0x70));
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x06));
            Assert.That(sense[12], Is.EqualTo(0x29));
            Assert.That(sense[13], Is.Zero);
            int commands = fresh.Commands;
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good));
            Assert.That(fresh.Commands, Is.EqualTo(commands + 1), "the next command is carried out");
        }

        /// <summary>
        /// S2 7.9, p.83: INQUIRY is carried out and does not clear the unit attention.
        /// </summary>
        [Test]
        public void UnitAttention_InquiryIsCarriedOutAndLeavesIt()
        {
            HandTarget fresh = NewTarget(_bus, 4, true);
            byte[] data = new byte[36];

            Assert.That(_initiator.RunIn(4, data, s_inquiry36), Is.EqualTo(Good));
            Assert.That(data[1], Is.EqualTo(0x80));
            Assert.That(fresh.UnitAttentionWaits, Is.True);
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Check));
        }

        /// <summary>
        /// S2 7.9, p.83: a REQUEST SENSE that comes first may report the unit attention and clear it.
        /// </summary>
        [Test]
        public void UnitAttention_RequestSenseFirstReportsAndClearsIt()
        {
            NewTarget(_bus, 4, true);
            byte[] sense = new byte[18];

            Assert.That(_initiator.RunIn(4, sense, s_requestSense18), Is.EqualTo(Good));
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x06));
            Assert.That(sense[12], Is.EqualTo(0x29));
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 7.9, p.83: the unit attention is held for each initiator by itself.
        /// </summary>
        [Test]
        public void UnitAttention_IsHeldForEachInitiator()
        {
            NewTarget(_bus, 4, true);
            HandInitiator other = new(_bus, 6);
            byte[] sense = new byte[18];

            Assert.That(_initiator.RunIn(4, sense, s_requestSense18), Is.EqualTo(Good));
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good), "initiator 7 has been told");
            Assert.That(other.Run(4, s_testUnitReady), Is.EqualTo(Check), "initiator 6 has not");
        }

        /// <summary>
        /// S2 7.9, p.83: a change of medium also makes a unit attention condition. A device type says
        /// so by storing UNIT ATTENTION sense data while no initiator is connected; 28h 00h is "not
        /// ready to ready transition, medium may have changed" (S2 Table 71, p.123).
        /// </summary>
        [Test]
        public void UnitAttention_StoredByTheDeviceTypeWhileIdle_StopsTheNextCommandWithItsCode()
        {
            HandTarget drive = NewTarget(_bus, 4, true);
            byte[] sense = new byte[18];
            Assert.That(_initiator.RunIn(4, sense, s_requestSense18), Is.EqualTo(Good), "the unit attention of power-on is fetched");
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good));

            drive.StoreSenseWithoutInformation(SenseKey.UnitAttention, SCSIAdditionalSenseCodes.NotReadyToReadyTransitionMediumMayHaveChanged);

            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Check));
            Assert.That(_initiator.RunIn(4, sense, s_requestSense18), Is.EqualTo(Good));
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x06));
            Assert.That(sense[12], Is.EqualTo(0x28));
            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good));
        }

        /// <summary>
        /// The setting for a drive that must never stop a command for unit attention (rule of this
        /// program).
        /// </summary>
        [Test]
        public void UnitAttention_SwitchedOff_TheFirstCommandIsCarriedOut()
        {
            HandTarget quiet = NewTarget(_bus, 4, false);

            Assert.That(_initiator.Run(4, s_testUnitReady), Is.EqualTo(Good));
            Assert.That(quiet.Commands, Is.EqualTo(1));
        }

        // ── Sense data ──────────────────────────────────────────────────────

        /// <summary>
        /// S2 8.2.14, p.113: sense data is kept until REQUEST SENSE fetches it, and is cleared then.
        /// </summary>
        [Test]
        public void SenseData_IsGivenOnce()
        {
            byte[] first = new byte[18];
            byte[] second = new byte[18];
            Assert.That(_initiator.Run(2, 0x1F, 0, 0, 0, 0, 0), Is.EqualTo(Check));

            Assert.That(_initiator.RunIn(2, first, s_requestSense18), Is.EqualTo(Good));
            Assert.That(_initiator.RunIn(2, second, s_requestSense18), Is.EqualTo(Good));

            Assert.That(first[2] & 0x0F, Is.EqualTo(0x05));
            Assert.That(first[7], Is.EqualTo(10), "additional sense length");
            Assert.That(first[12], Is.EqualTo(0x20));
            Assert.That(second[0], Is.EqualTo(0x70), "valid bit 0, error code 70h");
            Assert.That(second[2], Is.Zero, "NO SENSE");
            Assert.That(second[12], Is.Zero);
        }

        /// <summary>
        /// S2 8.2.14, p.113: sense data is cleared when any other command comes from the initiator.
        /// </summary>
        [Test]
        public void SenseData_IsClearedByAnotherCommand()
        {
            byte[] sense = new byte[18];
            Assert.That(_initiator.Run(2, 0x1F, 0, 0, 0, 0, 0), Is.EqualTo(Check));
            Assert.That(_initiator.Run(2, s_testUnitReady), Is.EqualTo(Good));

            Assert.That(_initiator.RunIn(2, sense, s_requestSense18), Is.EqualTo(Good));

            Assert.That(sense[2], Is.Zero);
            Assert.That(sense[12], Is.Zero);
        }

        /// <summary>
        /// S2 7.2.6, p.70: the allocation length is the most the target sends, and 0 means no data.
        /// S1 7.1.2, p.63: in the older standard 0 means four bytes of sense data; a setting gives
        /// that.
        /// </summary>
        /// <param name="allocation">
        /// The allocation length in the command.
        /// </param>
        /// <param name="zeroIsFour">
        /// True for a drive of the older standard, where an allocation length of 0 means four bytes.
        /// </param>
        /// <param name="expected">
        /// The number of bytes the target has to send.
        /// </param>
        [TestCase((byte)18, false, 18)]
        [TestCase((byte)255, false, 18)]
        [TestCase((byte)5, false, 5)]
        [TestCase((byte)0, false, 0)]
        [TestCase((byte)0, true, 4)]
        public void RequestSense_SendsNoMoreThanTheAllocationLength(byte allocation, bool zeroIsFour, int expected)
        {
            _target.SenseAllocationZeroIsFour = zeroIsFour;
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x03, 0, 0, 0, allocation, 0);
            int count = 0;
            while (_initiator.AwaitRequest() && _initiator.Phase == SCSIControl.PhaseDataIn)
            {
                _initiator.Take(SCSIControl.PhaseDataIn);
                count++;
            }

            Assert.That(count, Is.EqualTo(expected));
            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 7.6, p.78: after CHECK CONDITION the target keeps the sense data for that initiator. A
        /// target that keeps one set of sense data answers BUSY to other initiators until the first
        /// has fetched it.
        /// </summary>
        [Test]
        public void ContingentAllegiance_AnotherInitiatorGetsBusyUntilTheSenseIsFetched()
        {
            HandInitiator other = new(_bus, 6);
            byte[] sense = new byte[18];
            Assert.That(_initiator.Run(2, 0x1F, 0, 0, 0, 0, 0), Is.EqualTo(Check));
            int commands = _target.Commands;

            Assert.That(other.Run(2, s_testUnitReady), Is.EqualTo(BusyStatus));
            Assert.That(_target.Commands, Is.EqualTo(commands), "the command of the other initiator is not carried out");
            Assert.That(_initiator.RunIn(2, sense, s_requestSense18), Is.EqualTo(Good));
            Assert.That(sense[12], Is.EqualTo(0x20), "the sense data was kept through the BUSY");
            Assert.That(other.Run(2, s_testUnitReady), Is.EqualTo(Good));
        }

        /// <summary>
        /// S2 8.2.14, Table 65, p.114: the layout of the sense data, by the store's own call: valid
        /// bit, error code, filemark, end of medium, incorrect length, key, information with the
        /// highest byte first, additional length, code and qualifier.
        /// </summary>
        [Test]
        public void SenseStore_HasTheLayoutOfExtendedSenseData()
        {
            SenseDetails data = new()
            {
                Filemark = true,
                EndOfMedium = true,
                IncorrectLength = true,
                Deferred = true,
                Information = 0x01020304,
            };

            _target.ReportCheckCondition(SenseKey.MediumError, (SCSIAdditionalSenseCodes)0x1104, data);

            ByteStore store = _target.SenseStore;
            Assert.That(store[0], Is.EqualTo(0xF1));
            Assert.That(store[2], Is.EqualTo(0xE3));
            Assert.That(store[3], Is.EqualTo(0x01));
            Assert.That(store[4], Is.EqualTo(0x02));
            Assert.That(store[5], Is.EqualTo(0x03));
            Assert.That(store[6], Is.EqualTo(0x04));
            Assert.That(store[7], Is.EqualTo(10));
            Assert.That(store[12], Is.EqualTo(0x11));
            Assert.That(store[13], Is.EqualTo(0x04));

            data.InformationInvalid = true;
            _target.ReportCheckCondition(SenseKey.MediumError, (SCSIAdditionalSenseCodes)0x1104, data);
            Assert.That(store[0], Is.EqualTo(0x71), "valid bit 0");
        }

        /// <summary>
        /// S2 8.2.14, p.114: the valid bit says that the information field holds what the standard
        /// defines. A report without information has the bit at 0.
        /// </summary>
        [Test]
        public void SenseStore_WithoutInformation_HasTheValidBitAtZero()
        {
            _target.ReportInvalidCommandField();
            Assert.That(_target.SenseStore[0], Is.EqualTo(0x70));

            _target.StoreSense(false, SenseKey.NotReady, 0x04, 0x01);
            Assert.That(_target.SenseStore[0], Is.EqualTo(0x70));
            Assert.That(_target.SenseStore[12], Is.EqualTo(0x04));
            Assert.That(_target.SenseStore[13], Is.EqualTo(0x01));

            _target.ReportFilemark(3, false);
            Assert.That(_target.SenseStore[0], Is.EqualTo(0xF0), "with information the bit is 1");
        }

        /// <summary>
        /// S1 7.1.2.1, Table 7-4, p.64: non-extended sense data is four bytes: address valid bit with
        /// error class and code, then a logical block address of 21 bits.
        /// </summary>
        [Test]
        public void NonExtendedSense_IsFourBytes()
        {
            _target.ReportCheckCondition(SenseKey.MediumError, (SCSIAdditionalSenseCodes)0x1100, new SenseDetails { Information = 0x00FF1234 });
            ByteStore answer = new(8);

            int length = _target.BuildNonExtendedSense(answer, 0x25);

            Assert.That(length, Is.EqualTo(4));
            Assert.That(answer[0], Is.EqualTo(0xA5));
            Assert.That(answer[1], Is.EqualTo(0x1F));
            Assert.That(answer[2], Is.EqualTo(0x12));
            Assert.That(answer[3], Is.EqualTo(0x34));
        }

        /// <summary>
        /// S1 7.1.2.1, Table 7-4, p.64, and S1 7.1.2, p.63: a drive set to non-extended sense answers
        /// REQUEST SENSE with the four bytes, also when the allocation length is 0, and the sense
        /// data is cleared by it.
        /// </summary>
        /// <param name="allocation">
        /// The allocation length in the command.
        /// </param>
        /// <param name="expected">
        /// The number of bytes the target has to send.
        /// </param>
        [TestCase((byte)0, 4)]
        [TestCase((byte)4, 4)]
        [TestCase((byte)18, 4)]
        [TestCase((byte)2, 2)]
        public void NonExtendedSense_IsWhatRequestSenseSends(byte allocation, int expected)
        {
            _target.NonExtendedSense = true;
            Assert.That(_initiator.Run(2, 0x00, 0x20, 0, 0, 0, 0), Is.EqualTo(Check), "a command that fails");
            _target.SenseStore[0] |= 0x80;
            _target.SenseStore[5] = 0x12;
            _target.SenseStore[6] = 0x34;
            Assert.That(_initiator.SelectTarget(2, false), Is.True);
            _initiator.Command(0x03, 0, 0, 0, allocation, 0);
            byte[] sense = new byte[4];
            int count = 0;
            while (_initiator.AwaitRequest() && _initiator.Phase == SCSIControl.PhaseDataIn)
            {
                sense[count++] = _initiator.Take(SCSIControl.PhaseDataIn);
            }

            Assert.That(_initiator.Finish(), Is.EqualTo(Good));
            Assert.That(count, Is.EqualTo(expected));
            Assert.That(sense[0], Is.EqualTo(0x80), "address valid; the base has no error class or code of its own");
            if (expected == 4)
            {
                Assert.That(sense[2], Is.EqualTo(0x12));
                Assert.That(sense[3], Is.EqualTo(0x34));
            }

            Assert.That(_target.SenseStore[2], Is.Zero, "cleared once it is fetched");
        }

        // ── A unit the target has not ───────────────────────────────────────

        /// <summary>
        /// S2 7.5.3, p.75: a command for a unit the target has not ends with CHECK CONDITION, and the
        /// sense data is ILLEGAL REQUEST, logical unit not supported (25h 00h, S2 Table 71, p.122).
        /// </summary>
        [Test]
        public void MissingUnit_ACommandEndsWithCheckCondition()
        {
            Assert.That(_initiator.Run(2, 0x00, 0x20, 0, 0, 0, 0), Is.EqualTo(Check));
            Assert.That(_target.Commands, Is.Zero);
            AssertSense(0x05, 0x25, 0x00);
        }

        /// <summary>
        /// S2 7.5.3, p.75: INQUIRY for such a unit is answered, and S2 8.2.5.1, p.97: byte 0 of its
        /// data is 7Fh.
        /// </summary>
        [Test]
        public void MissingUnit_InquiryAnswersNoDevice()
        {
            byte[] data = new byte[36];

            Assert.That(_initiator.RunIn(2, data, 0x12, 0x20, 0, 0, 36, 0), Is.EqualTo(Good));

            Assert.That(data[0], Is.EqualTo(0x7F));
            Assert.That(data[1], Is.EqualTo(0x80), "the rest is the INQUIRY data of the device type");
        }

        /// <summary>
        /// S2 7.5.3, p.75: REQUEST SENSE for such a unit is answered with sense data ILLEGAL REQUEST,
        /// logical unit not supported.
        /// </summary>
        [Test]
        public void MissingUnit_RequestSenseSaysSo()
        {
            byte[] sense = new byte[18];

            Assert.That(_initiator.RunIn(2, sense, 0x03, 0x20, 0, 0, 18, 0), Is.EqualTo(Good));

            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x05));
            Assert.That(sense[12], Is.EqualTo(0x25));
        }

        /// <summary>
        /// The setting for a drive that takes a command whatever unit it names (rule of this
        /// program).
        /// </summary>
        [Test]
        public void MissingUnit_CheckSwitchedOff_TheCommandIsCarriedOut()
        {
            _target.ChecksLogicalUnit = false;

            Assert.That(_initiator.Run(2, 0x00, 0x20, 0, 0, 0, 0), Is.EqualTo(Good));
            Assert.That(_target.Commands, Is.EqualTo(1));
        }

        // ── Times ───────────────────────────────────────────────────────────

        /// <summary>
        /// S2 Table 7, p.35: the times of the bus, rounded up to whole clocks.
        /// </summary>
        [Test]
        public void Times_AreRoundedUpToWholeClocks()
        {
            Assert.That(ScsiBusTimes.ToClocks(ScsiBusTimes.BusSettleDelayNs, 10_000_000), Is.EqualTo(4), "400 ns at 100 ns a clock");
            Assert.That(ScsiBusTimes.ToClocks(ScsiBusTimes.DeskewDelayNs, 10_000_000), Is.EqualTo(1), "45 ns is rounded up");
            Assert.That(ScsiBusTimes.ToClocks(ScsiBusTimes.SelectionTimeoutDelayNs, 10_000_000), Is.EqualTo(2_500_000), "250 ms");
            Assert.That(ScsiBusTimes.ToClocks(ScsiBusTimes.SelectionTimeoutDelayNs, 40_000_000), Is.EqualTo(10_000_000), "250 ms at 40 MHz");
            Assert.That(ScsiBusTimes.ToClocks(ScsiBusTimes.BusSettleDelayNs, 0), Is.Zero, "no clock speed, no wait");
        }

        /// <summary>
        /// A device waits the times of the standard in clocks of its own speed. The one switch turns
        /// them to zero for a bus, and it is off when nobody has set it (rule of this program).
        /// </summary>
        [Test]
        public void Times_AreRealForADeviceUntilTheSwitchOfItsBusTurnsThemToZero()
        {
            SCSIBus bus = new();
            HandTarget target = new(bus, 2, 10_000_000);

            HandTarget noSpeed = new(bus, 3);

            Assert.That(ScsiBusTimes.ZeroWaits, Is.False);
            Assert.That(bus.ZeroWaits, Is.False);
            Assert.That(target.CalcTimeToTicks(250, SCSIDevice.TimeScale.MilliSecond), Is.EqualTo(2_500_000));
            Assert.That(target.CalcTimeToTicks(400, SCSIDevice.TimeScale.NanoSecond), Is.EqualTo(4));
            Assert.That(noSpeed.CalcTimeToTicks(250, SCSIDevice.TimeScale.MilliSecond), Is.Zero, "no clock speed, no wait");

            bus.ZeroWaits = true;

            Assert.That(target.CalcTimeToTicks(250, SCSIDevice.TimeScale.MilliSecond), Is.Zero);
        }

        /// <summary>
        /// S1 5.1.3.3, p.33 (selected for a bus settle delay); S1 5.1.5, p.36 (the phase lines are
        /// steady for a bus settle delay before REQ); S1 5.1.10, p.38 (a data release delay more
        /// before the target drives the data lines). With real times at 10 MHz the waits are there in
        /// bus clocks, and the bytes are the same.
        /// </summary>
        [Test]
        public void RealTimes_TheWaitsAreThereAndTheBytesAreTheSame()
        {
            SCSIBus bus = new();
            HandTarget target = new(bus, 2, 10_000_000) { UnitAttention = false };
            HandInitiator initiator = new(bus);

            Assert.That(initiator.BeginSelection(0x84, false), Is.True);
            Assert.That(initiator.ClocksWaited, Is.EqualTo(4), "bus settle delay, 400 ns");
            initiator.EndSelection();

            Assert.That(initiator.Request, Is.False, "REQ does not rise inside the initiator's write");
            Assert.That(initiator.AwaitRequest(), Is.True);
            Assert.That(initiator.ClocksWaited, Is.EqualTo(4), "bus settle delay before the first REQ");
            initiator.Command(0x08, 0, 0, 0, 3, 0);

            Assert.That(initiator.AwaitRequest(), Is.True);
            Assert.That(initiator.ClocksWaited, Is.EqualTo(4 + 4 + 1), "bus settle, data release, deskew with cable skew");
            Assert.That(initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x10));
            Assert.That(initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x11));
            Assert.That(initiator.ClocksWaited, Is.EqualTo(1), "deskew with cable skew before each REQ");
            Assert.That(initiator.Take(SCSIControl.PhaseDataIn), Is.EqualTo(0x12));
            Assert.That(initiator.Finish(), Is.EqualTo(Good));
            Assert.That(target.Commands, Is.EqualTo(1));
        }

        /// <summary>
        /// One call for a number of clocks does what that number of single clocks does, also for a
        /// target that is inside its waits (rule of this program).
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks gone through, once in one call and once one by one.
        /// </param>
        [TestCase(1)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(40)]
        public void RealTimes_RunDoesWhatSingleClocksDo(int clocks)
        {
            SCSIBus single = new();
            SCSIBus many = new();
            HandTarget a = new(single, 2, 10_000_000);
            HandTarget b = new(many, 2, 10_000_000);
            HandInitiator ia = new(single);
            HandInitiator ib = new(many);
            ia.Data(0x84);
            ia.Drive(SCSIControl.Select, SCSIControl.Select);
            ib.Data(0x84);
            ib.Drive(SCSIControl.Select, SCSIControl.Select);

            for (int i = 0; i < clocks; i++)
            {
                single.Clock();
            }

            many.Run(clocks);

            Assert.That(ib.Lines, Is.EqualTo(ia.Lines));
            Assert.That(b.State.Connection, Is.EqualTo(a.State.Connection));
            Assert.That(b.State.WaitClocks, Is.EqualTo(a.State.WaitClocks));
            Assert.That(many.ClocksUntilWork(), Is.EqualTo(single.ClocksUntilWork()));
        }

        // ── Speed ───────────────────────────────────────────────────────────

        /// <summary>
        /// A command with data takes no memory from the heap, on the bus or in the target (rule of
        /// this program).
        /// </summary>
        [Test]
        public void ACommandWithData_AllocatesNothing()
        {
            byte[] command = { 0x08, 0, 0, 0, 200, 0 };
            LeanRead(command);

            long before = GC.GetAllocatedBytesForCurrentThread();
            int sum = 0;
            for (int i = 0; i < 200; i++)
            {
                sum += LeanRead(command);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.Zero);
            Assert.That(sum, Is.EqualTo(200 * 202));
        }

        private static HandTarget NewTarget(SCSIBus bus, byte id, bool unitAttention)
        {
            return new HandTarget(bus, id)
            {
                UnitAttention = unitAttention,
                IsMountedCallback = Mounted,
            };
        }

        private static bool Mounted(string controllerId, int deviceNum)
        {
            return true;
        }

        // One READ through the bus with no test call in the loop. Returns the number of bytes that
        // moved towards the initiator: the data, the status and the message.
        private int LeanRead(byte[] command)
        {
            int refid = _initiator.BusSlot;
            _bus.DataWrite(refid, 0x84);
            _bus.ControlWrite(refid, SCSIControl.Select, SCSIControl.Select);
            _bus.Clock();
            _bus.DataWrite(refid, 0);
            _bus.ControlWrite(refid, 0, SCSIControl.Select);
            int moved = 0;
            int given = 0;
            while ((_bus.ControlRead() & (uint)SCSIControl.Request) != 0)
            {
                if ((_bus.ControlRead() & (uint)SCSIControl.Input) != 0)
                {
                    moved++;
                }
                else
                {
                    _bus.DataWrite(refid, command[given++]);
                }

                _bus.ControlWrite(refid, SCSIControl.Acknowledge, SCSIControl.Acknowledge);
                _bus.ControlWrite(refid, 0, SCSIControl.Acknowledge);
            }

            return moved;
        }

        private void SelectWithParity()
        {
            _bus.DataWriteWithParity(_initiator.BusSlot, 0x84, true);
            _initiator.Drive(SCSIControl.Select, SCSIControl.Select);
            _bus.Run(4);
            Assert.That(_initiator.Busy, Is.True, "selection with good parity");
            _initiator.Data(0);
            _initiator.Drive(0, SCSIControl.Select);
        }

        private void GiveWithParity(byte value, bool bad)
        {
            Assert.That(_initiator.AwaitRequest(), Is.True, "the target asks for a byte");
            _bus.DataWriteWithParity(_initiator.BusSlot, value, SCSIBus.OddParity(value) != bad);
            _initiator.Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            _initiator.Data(0);
            _initiator.Drive(0, SCSIControl.Acknowledge);
        }

        // Fetches the sense data with REQUEST SENSE and holds key, code and qualifier against it.
        private void AssertSense(int key, int code, int qualifier)
        {
            byte[] sense = new byte[18];
            Assert.That(_initiator.RunIn(2, sense, s_requestSense18), Is.EqualTo(Good), "REQUEST SENSE");
            Assert.That(sense[0] & 0x7F, Is.EqualTo(0x70), "error code");
            Assert.That(sense[2] & 0x0F, Is.EqualTo(key), "sense key");
            Assert.That(sense[12], Is.EqualTo(code), "additional sense code");
            Assert.That(sense[13], Is.EqualTo(qualifier), "additional sense code qualifier");
        }
    }
}
