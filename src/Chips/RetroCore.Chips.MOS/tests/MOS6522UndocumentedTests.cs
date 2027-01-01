//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// NO DOCUMENT SAYS THESE THINGS. This fixture holds what RetroCore's 6522 does today at points
    /// for which no data sheet, application note or recorded measurement was found.
    /// </summary>
    /// <remarks>
    /// A test that fails here says that the behaviour has changed, not that it is wrong. Look at the
    /// change, find a real chip or a document if possible, and then keep the behaviour or the test.
    /// The tests in the category <see cref="OtherInCircuitModel"/> hold behaviour that differs from a
    /// circuit model made from photographs of the NMOS chip; each says what the model shows. A chip
    /// built after that model fails them. For those in the category <see cref="NothingKnown"/> nothing at all was
    /// found, not in the circuit model either; a chip that does something else there is as good.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522UndocumentedTests
    {
        /// <summary>
        /// Category of the tests whose behaviour differs from the circuit model.
        /// </summary>
        public const string OtherInCircuitModel = "OtherInCircuitModel";

        /// <summary>
        /// Category of the tests for which neither document nor circuit model says anything.
        /// </summary>
        public const string NothingKnown = "NothingKnown";

        private static void Drive(MOS6522VIA via, int line, bool level)
        {
            switch (line)
            {
                case 0:
                    via.SetCa1(level);
                    break;
                case 1:
                    via.SetCa2Input(level);
                    break;
                case 2:
                    via.SetCb1(level);
                    break;
                default:
                    via.SetCb2Input(level);
                    break;
            }
        }

        private static void StartTimer(MOS6522VIA via, bool isTimer1, int value)
        {
            if (isTimer1)
            {
                ViaRig.StartTimer1(via, value);
            }
            else
            {
                ViaRig.StartTimer2(via, value);
            }
        }

        // ---- Today's behaviour, the same as in the circuit model ---------------------------

        /// <summary>
        /// A line that keeps its level through a reset sets no flag, also when the same level is given
        /// again: it takes a change.
        /// </summary>
        /// <param name="line">
        /// 0 CA1, 1 CA2, 2 CB1, 3 CB2.
        /// </param>
        /// <param name="level">
        /// The steady level.
        /// </param>
        [Test]
        public void SteadyLevelAfterAReset_SetsNoFlag([Range(0, 3)] int line, [Values] bool level)
        {
            MOS6522VIA via = ViaRig.NewChip();
            Drive(via, line, level);
            via.Tick();
            via.Reset();
            ViaRig.Run(via, 5);
            Assert.That(ViaRig.FlagsOf(via), Is.Zero, "after the reset");

            Drive(via, line, level);
            ViaRig.Run(via, 5);
            Assert.That(ViaRig.FlagsOf(via), Is.Zero, "the same level given again");
        }

        /// <summary>
        /// Register 13 written one clock before the clock of a time-out does not keep the flag away.
        /// </summary>
        [Test]
        public void FlagRegisterWrittenOneClockBeforeTheTimeOut_TheFlagComes([Values] bool isTimer1, [Range(0, 20)] int value)
        {
            MOS6522VIA via = ViaRig.NewChip();
            StartTimer(via, isTimer1, value);
            ViaRig.Run(via, value + 1);
            via.WriteByte(ViaRig.Flags, 0x7F);
            via.Tick();

            Assert.That(ViaRig.Flag(via, isTimer1 ? ViaRig.FlagTimer1 : ViaRig.FlagTimer2), Is.EqualTo(1));
        }

        /// <summary>
        /// A port read or written in the clock in which the active edge has come clears the flag at
        /// once: a program never sees it.
        /// </summary>
        [Test]
        public void PortAccessInTheClockOfTheEdge_ClearsTheFlag([Values] bool isPortB, [Values] bool isWrite)
        {
            MOS6522VIA via = ViaRig.NewChip();
            Drive(via, isPortB ? 2 : 0, true);
            via.Tick();
            Drive(via, isPortB ? 2 : 0, false);
            if (isWrite)
            {
                via.WriteByte(isPortB ? ViaRig.PortB : ViaRig.PortA, 0);
            }
            else
            {
                via.ReadByte(isPortB ? ViaRig.PortB : ViaRig.PortA);
            }

            via.Tick();

            Assert.That(ViaRig.FlagsOf(via), Is.Zero);
        }

        /// <summary>
        /// A shift mode set after a reset starts nothing: the first transfer needs an access to
        /// register 10, in mode 4 too. The byte written before in mode 0 does not count as one.
        /// </summary>
        [Test]
        public void ShiftModeAlone_StartsNothing([Values(1, 2, 4, 5, 6)] int shiftMode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Timer2Low, 3);
            ViaRig.Put(via, ViaRig.Timer2High, 0xFF);
            ViaRig.Put(via, ViaRig.Shift, 0x35);

            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            ViaRig.Run(via, 200);

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "flag");
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)0x35), "register");
        }

        /// <summary>
        /// Modes 3 and 7 without an access to register 10 since the mode was set: no flag comes, however
        /// many edges there are on CB1.
        /// </summary>
        [Test]
        public void OutsideClockWithoutAnAccess_GivesNoFlag([Values(3, 7)] int shiftMode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            via.SetCb1(true);
            via.Tick();
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            for (int pulse = 0; pulse < 20; pulse++)
            {
                via.SetCb1(false);
                ViaRig.Run(via, 3);
                via.SetCb1(true);
                ViaRig.Run(via, 3);
            }

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero);
        }

        // ---- Today's behaviour, where the circuit model shows something else or nothing ----

        /// <summary>
        /// The low counter byte read in the clock of the time-out, the one that shows $FFFF: the read
        /// gives $FF and the flag is cleared. In the circuit model the flag is not lost and stands from
        /// the next clock on.
        /// </summary>
        [Test]
        [Category(OtherInCircuitModel)]
        public void LowCounterReadInTheClockOfTheTimeOut_ClearsTheFlag([Values] bool isTimer1, [Range(1, 20)] int value)
        {
            MOS6522VIA via = ViaRig.NewChip();
            StartTimer(via, isTimer1, value);
            ViaRig.Run(via, value + 2);

            Assert.That(via.ReadByte(isTimer1 ? ViaRig.Timer1Low : ViaRig.Timer2Low), Is.EqualTo((byte)0xFF));
            via.Tick();

            Assert.That(ViaRig.FlagsOf(via), Is.Zero);
        }

        /// <summary>
        /// Register 10 read in clock 16 of a mode 6 transfer, the clock of the flag, clears the flag. In
        /// the circuit model the flag stands from the next clock on.
        /// </summary>
        [Test]
        [Category(OtherInCircuitModel)]
        public void ShiftRegisterReadInTheClockOfTheFlag_ClearsTheFlag()
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, 0x18);
            via.WriteByte(ViaRig.Shift, 0x81);
            ViaRig.Run(via, 16);

            Assert.That(via.ReadByte(ViaRig.Shift), Is.EqualTo((byte)0x81));
            via.Tick();

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero);
        }





    }
}
