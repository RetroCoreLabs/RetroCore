//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Logging;
using NUnit.Framework;
using EmuLogger = RetroCore.Common.Logger;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Covers <see cref="LoggerLogBridge"/>: the adapter that finally puts an implementation behind
    /// <see cref="ILogBridge"/>.
    ///
    /// <para>These tests run against the REAL static logger rather than a fake, because the whole
    /// point of the class is what it does to that global object — switching its destination and
    /// widening its level, then putting both back. A fake logger would test the parts that were
    /// never in doubt and skip the part that can actually break a host.</para>
    ///
    /// <para>The static logger is process-wide, so every test restores it in a finally block. NUnit
    /// runs fixtures in parallel by default in some configurations; this fixture is deliberately
    /// NOT parallelisable for that reason.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class LoggerLogBridgeTests
    {
        private EmuLogger.LogDestination _destinationBefore;
        private EmuLogger.LogLevel _levelBefore;

        [SetUp]
        public void CaptureLoggerState()
        {
            _destinationBefore = EmuLogger.GetDestination();
            _levelBefore = EmuLogger.GetLogLevel();
        }

        [TearDown]
        public void RestoreLoggerState()
        {
            EmuLogger.SetDestination(_destinationBefore);
            EmuLogger.SetLogLevel(_levelBefore);
        }

        /// <summary>Collect everything a bridge emits.</summary>
        /// <param name="bridge">Bridge to listen to.</param>
        /// <returns>The live list the handler appends to.</returns>
        private static List<string> Collect(LoggerLogBridge bridge)
        {
            List<string> seen = new List<string>();
            bridge.OnEntry += (level, category, message, at) => seen.Add(level + "|" + category + "|" + message);
            return seen;
        }

        [Test]
        public void SubscribedBridge_ReceivesAMessageLoggedAfterwards()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            List<string> seen = Collect(bridge);

            bridge.Subscribe(LogLevel.Information);
            EmuLogger.Log("[TestSubsystem] hello from the machine", EmuLogger.LogLevel.Information);

            Assert.That(seen, Has.Count.EqualTo(1), "The bridge did not deliver the logged message.");
            Assert.That(seen[0], Is.EqualTo("Information|TestSubsystem|hello from the machine"),
                "Level, category and body must all survive the trip.");
        }

        [Test]
        public void UnsubscribingRestoresTheDestinationAndLevelTheProcessHadBefore()
        {
            // A console-logging host is the case that matters: opening and closing a log window
            // must not leave its console silent afterwards.
            EmuLogger.SetDestination(EmuLogger.LogDestination.Console);
            EmuLogger.SetLogLevel(EmuLogger.LogLevel.Warning);

            using (LoggerLogBridge bridge = new LoggerLogBridge())
            {
                bridge.Subscribe(LogLevel.Trace);

                Assert.That(EmuLogger.GetDestination(),
                    Is.EqualTo(EmuLogger.LogDestination.Console | EmuLogger.LogDestination.Event),
                    "While subscribed the event channel must be added, and the console kept on.");

                bridge.Unsubscribe();
            }

            Assert.That(EmuLogger.GetDestination(), Is.EqualTo(EmuLogger.LogDestination.Console),
                "Unsubscribing must put the previous destination back.");
            Assert.That(EmuLogger.GetLogLevel(), Is.EqualTo(EmuLogger.LogLevel.Warning),
                "Unsubscribing must put the previous level back.");
        }

        [Test]
        public void FileLoggingKeepsRunningWhileTheWindowIsOpen()
        {
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "logbridge-" + Guid.NewGuid().ToString("N") + ".txt");
            EmuLogger.SetLogFile(file);
            EmuLogger.SetDestination(EmuLogger.LogDestination.File);
            try
            {
                using (LoggerLogBridge bridge = new LoggerLogBridge())
                {
                    List<string> seen = Collect(bridge);
                    bridge.Subscribe(LogLevel.Information);
                    EmuLogger.Log("[Disk] both places", EmuLogger.LogLevel.Warning);

                    Assert.That(seen, Has.Count.EqualTo(1), "The window must get the line.");
                }

                Assert.That(EmuLogger.GetDestination(), Is.EqualTo(EmuLogger.LogDestination.File),
                    "Closing the window must take only the event channel away.");

                EmuLogger.SetLogFile(null);
                Assert.That(System.IO.File.ReadAllText(file), Does.Contain("both places"),
                    "The file must get the same line while the window is open.");
            }
            finally
            {
                EmuLogger.SetLogFile(null);
                System.IO.File.Delete(file);
            }
        }

        [Test]
        public void MessagesBelowEverySubscriberMinimum_AreDropped()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            List<string> seen = Collect(bridge);

            bridge.Subscribe(LogLevel.Warning);
            EmuLogger.Log("routine progress", EmuLogger.LogLevel.Information);
            EmuLogger.Log("something is wrong", EmuLogger.LogLevel.Warning);

            Assert.That(seen, Has.Count.EqualTo(1), "Only the warning should have passed the filter.");
            Assert.That(seen[0], Does.Contain("something is wrong"));
        }

        [Test]
        public void TheLowestSubscriberMinimumWins_AndIsGivenUpOnUnsubscribe()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();

            bridge.Subscribe(LogLevel.Warning);
            bridge.Subscribe(LogLevel.Debug);

            Assert.That(bridge.EffectiveMinimum, Is.EqualTo(LogLevel.Debug),
                "With two subscribers the widest request must win.");

            bridge.Unsubscribe();

            Assert.That(bridge.EffectiveMinimum, Is.EqualTo(LogLevel.Warning),
                "Dropping the wide subscriber must narrow back to the one still listening.");
            Assert.That(bridge.IsAttached, Is.True,
                "One subscriber remains, so the bridge must stay attached to the source.");
        }

        [Test]
        public void HistoryRingReplaysWhatWasLoggedBeforeTheWindowOpened()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Information);

            // Nothing is listening to OnEntry here — this is exactly the case the ring exists for:
            // a machine boots, then the user opens the log window and wants the boot lines.
            EmuLogger.Log("[Boot] stage one", EmuLogger.LogLevel.Information);
            EmuLogger.Log("[Boot] stage two", EmuLogger.LogLevel.Information);

            LogRingEntry[] history = bridge.Snapshot();

            Assert.That(history, Has.Length.EqualTo(2));
            Assert.That(history[0].Message, Is.EqualTo("stage one"), "History must be oldest-first.");
            Assert.That(history[1].Message, Is.EqualTo("stage two"));
            Assert.That(history[0].Category, Is.EqualTo("Boot"));
        }

        [Test]
        public void HistoryRingKeepsTheNewestEntriesWhenItWrapsAround()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge(capacity: 3);
            bridge.Subscribe(LogLevel.Information);

            for (int i = 1; i <= 5; i++)
            {
                EmuLogger.Log("entry " + i, EmuLogger.LogLevel.Information);
            }

            LogRingEntry[] history = bridge.Snapshot();

            Assert.That(history, Has.Length.EqualTo(3), "The ring must not grow past its capacity.");
            Assert.That(history[0].Message, Is.EqualTo("entry 3"),
                "After wrapping, the oldest surviving entry must come first — a wrapped ring read in "
                + "raw array order would start at 'entry 4' and put the newest lines in the middle.");
            Assert.That(history[2].Message, Is.EqualTo("entry 5"));
        }

        [Test]
        public void SnapshotFiltersByLevelAndBySearchText()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Trace);

            EmuLogger.Log("[Rom] required ROM slot missing", EmuLogger.LogLevel.Error);
            EmuLogger.Log("[Rom] optional ROM slot missing", EmuLogger.LogLevel.Warning);
            EmuLogger.Log("[Cpu] reset complete", EmuLogger.LogLevel.Information);

            Assert.That(bridge.Snapshot(LogLevel.Error), Has.Length.EqualTo(1),
                "Only the error entry is at or above Error.");
            Assert.That(bridge.Snapshot(LogLevel.Trace, "rom slot"), Has.Length.EqualTo(2),
                "Search must be case-insensitive and match the message body.");
            Assert.That(bridge.Snapshot(LogLevel.Warning, "reset"), Has.Length.EqualTo(0),
                "Level and search must both apply, not either.");
        }

        [Test]
        public void EveryLoggerLevelKeepsItsOwnName()
        {
            // The window shows the logger's own levels. Collapsing Opcodes, CPU, Device and Machine
            // onto one level, or Fatal onto Error, would hide which kind of line it was.
            EmuLogger.LogLevel[] source = Enum.GetValues<EmuLogger.LogLevel>();
            for (int i = 0; i < source.Length; i++)
            {
                LogLevel mapped = LoggerLogBridge.MapLevel(source[i]);
                Assert.That(mapped.ToString(), Is.EqualTo(source[i].ToString()));
                Assert.That(LoggerLogBridge.MapToSourceLevel(mapped), Is.EqualTo(source[i]));
            }
        }

        [Test]
        public void OpcodesIsAskedForOnlyWhileSubscribed_ThenTheLevelNarrowsBack()
        {
            EmuLogger.SetLogLevel(EmuLogger.LogLevel.Information);

            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Machine);
            bridge.Subscribe(LogLevel.Opcodes);

            Assert.That(EmuLogger.GetLogLevel(), Is.EqualTo(EmuLogger.LogLevel.Opcodes),
                "Picking Opcodes must turn opcode logging on.");

            bridge.Unsubscribe();

            Assert.That(EmuLogger.GetLogLevel(), Is.EqualTo(EmuLogger.LogLevel.Machine),
                "Giving up Opcodes must turn the per-instruction logging off again.");
        }

        [Test]
        public void SubscribingNeverNarrowsALevelTheProcessAlreadyChose()
        {
            // A host that deliberately turned on Device-level logging must not have it switched off
            // by someone opening an errors-only log window.
            EmuLogger.SetLogLevel(EmuLogger.LogLevel.Device);

            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Error);

            Assert.That(EmuLogger.GetLogLevel(), Is.EqualTo(EmuLogger.LogLevel.Device),
                "The bridge may widen the source level but must never narrow it.");
        }

        [Test]
        public void AMessageThatMerelyStartsWithABracketIsNotTreatedAsACategory()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Information);
            List<string> seen = Collect(bridge);

            EmuLogger.Log("[this is a long sentence in brackets, not a subsystem tag] tail",
                EmuLogger.LogLevel.Information);

            Assert.That(seen[0], Does.StartWith("Information||"),
                "A long bracketed phrase is message text; taking it as a category would produce a "
                + "junk column and hide the start of the message.");
        }

        [Test]
        public void ClearHistoryEmptiesTheRing()
        {
            using LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Information);
            EmuLogger.Log("something", EmuLogger.LogLevel.Information);

            Assert.That(bridge.HistoryCount, Is.EqualTo(1));

            bridge.ClearHistory();

            Assert.That(bridge.HistoryCount, Is.EqualTo(0));
            Assert.That(bridge.Snapshot(), Is.Empty);
        }

        [Test]
        public void DisposeDetachesEvenWithSubscribersStillRegistered()
        {
            EmuLogger.SetDestination(EmuLogger.LogDestination.Console);

            LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(LogLevel.Trace);
            bridge.Subscribe(LogLevel.Trace);
            bridge.Dispose();

            Assert.That(EmuLogger.GetDestination(), Is.EqualTo(EmuLogger.LogDestination.Console),
                "Dispose must restore the source even when subscribers never unsubscribed — a UI "
                + "that is torn down abruptly is the normal case, not the exception.");
        }
    }
}
