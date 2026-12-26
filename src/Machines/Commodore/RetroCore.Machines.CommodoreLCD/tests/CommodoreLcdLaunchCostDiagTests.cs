//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: how many instructions a launch actually needs, against the budget it is given.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is being asked</b></para>
    /// A launch spends a fixed 16 million instructions establishing and a further 12 million
    /// settling, whether or not the application is already up — about 24 seconds every time. That
    /// is most of the Commodore LCD test suite's 19 minutes, and it is the wait after clicking an
    /// application name.
    ///
    /// <para><b>What would let it stop early</b></para>
    /// The KERNAL's current-application slot at <c>$0200</c>. The machine already trusts it
    /// elsewhere: the periodic autosave treats a zero there as "still mid-establish on a cold
    /// boot". So the establish is done once it goes non-zero, and the launch is done once it holds
    /// the application that was asked for. This measures when each of those happens so the budget
    /// can become a safety net rather than the normal path.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdLaunchCostDiagTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>The KERNAL's current-application slot.</summary>
        private const ushort CurrentAppSlot = 0x0200;

        /// <summary>Instructions per measuring step.</summary>
        private const int Step = 100_000;

        /// <summary>
        /// Reports where the app slot settles during a launch, for several applications.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports the instructions a launch really needs, per application.")]
        public void LaunchCost_IsReportedAgainstTheFixedBudget()
        {
            CommodoreLcdApp[] apps =
            {
                CommodoreLcdApp.Basic,
                CommodoreLcdApp.Menu,
                CommodoreLcdApp.Terminal,
                CommodoreLcdApp.WordProcessor,
            };

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("Budget today: 16 000 000 establish + 12 000 000 settle = 28 000 000")
                  .Append(Environment.NewLine).Append(Environment.NewLine);

            for (int i = 0; i < apps.Length; i++)
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();
                machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));

                // Drive the two phases by hand, the way BootToApp does, so each can be measured.
                Array.Clear(machine.Mmu.Ram, 0, machine.Mmu.Ram.Length);
                machine.Keyboard.ColdStart = true;
                machine.Reset();

                int establishAt = -1;
                int ran = 0;
                while (ran < 16_000_000)
                {
                    machine.Run(Step);
                    ran += Step;
                    if (establishAt < 0 && machine.Mmu.Ram[CurrentAppSlot] != 0)
                    {
                        establishAt = ran;
                        break;
                    }
                }

                // Phase two: plant the launch stub and see when the slot holds the app we asked
                // for, which is the KERNAL saying the application is up.
                machine.PlantLaunchStubForTests((byte)apps[i]);

                int settleAt = -1;
                int ran2 = 0;
                while (ran2 < 12_000_000)
                {
                    machine.Run(Step);
                    ran2 += Step;
                    if (machine.Mmu.Ram[CurrentAppSlot] == (byte)apps[i])
                    {
                        settleAt = ran2;
                        break;
                    }
                }

                report.Append(apps[i].ToString().PadRight(14))
                      .Append(" establish ")
                      .Append((establishAt < 0 ? "NEVER" : establishAt.ToString("N0")).PadLeft(12))
                      .Append("   settle ")
                      .Append((settleAt < 0 ? "NEVER" : settleAt.ToString("N0")).PadLeft(12))
                      .Append(Environment.NewLine);

                TestContext.Progress.WriteLine(
                    apps[i] + " establish=" + establishAt + " settle=" + settleAt);
            }

            TestContext.Out.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
