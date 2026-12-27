using System;
using System.Diagnostics;
using NUnit.Framework;
using RetroCore.Machines.ND100;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class ZZRtcPoll
    {
        private static NDBusRTC FindRtc(ND100Machine m)
        {
            var devs = ((RetroCore.Abstractions.ISystemBus)m.mem).GetIODevices16();
            for (int i = 0; i < devs.Count; i++) if (devs[i] is NDBusRTC r) return r;
            return null;
        }

        // The SCSI bootstrap's settle loop @064767: IOX 13 (ctrl bit13=0x2000), then poll IOX 12 for bit 3.
        private static bool PollLikeBootstrap(NDBusRTC rtc, int msBudget, out long clocks)
        {
            rtc.Write(3, 0x2000);           // IOX 13: clear ready-for-transfer
            var sw = Stopwatch.StartNew();
            clocks = 0;
            while (sw.ElapsedMilliseconds < msBudget)
            {
                rtc.Clock(); clocks++;
                if ((rtc.Read(2) & 0x0008) != 0) return true;   // IOX 12: status bit 3
            }
            return false;
        }

        // The "rtc" machine setting: "Config rtc wall|ticks", or "--rtc=wall|ticks" on a
        // "cpu config" line in a machine script.

        [Test]
        public void RtcSetting_DefaultIsWallClock_OutsideTheTestEnvironment()
        {
            var console = new ND100Machine(MachineEnvironment.Console);
            Assert.That(console.GetCpuConfigValue("rtc"), Is.EqualTo("wall"));
            Assert.That(FindRtc(console).WallClockPacing, Is.True);

            // The headless test environment keeps tick pacing so its runs repeat exactly.
            var test = new ND100Machine(MachineEnvironment.Test);
            Assert.That(test.GetCpuConfigValue("rtc"), Is.EqualTo("ticks"));
        }

        [Test]
        public void RtcSetting_IsListed_AndSwitchesTheLiveClockDevice()
        {
            var m = new ND100Machine(MachineEnvironment.Test);
            Assert.That(Array.IndexOf(m.GetCpuConfigKeys(), "rtc"), Is.GreaterThanOrEqualTo(0), "\"Config\" must list the key");
            Assert.That(m.GetCpuConfigValidValues("rtc"), Is.EquivalentTo(new[] { "wall", "ticks" }));

            Assert.That(m.SetCpuConfigValue("rtc", "wall"), Is.True);
            Assert.That(FindRtc(m).WallClockPacing, Is.True);
            Assert.That(m.GetCpuConfigValue("rtc"), Is.EqualTo("wall"));

            Assert.That(m.SetCpuConfigValue("rtc", "TICKS"), Is.True, "values are not case sensitive");
            Assert.That(FindRtc(m).WallClockPacing, Is.False);
            Assert.That(m.GetCpuConfigValue("rtc"), Is.EqualTo("ticks"));

            Assert.That(m.SetCpuConfigValue("rtc", "fast"), Is.False, "an unknown value is refused");
            Assert.That(m.GetCpuConfigValue("rtc"), Is.EqualTo("ticks"), "and changes nothing");
        }

        [Test]
        public void RtcSetting_SurvivesACpuConfigRebuild()
        {
            // "cpu config --rtc=wall --memory=4096": the memory change rebuilds ND100Memory and
            // with it the clock device. The setting must be put on the NEW device.
            var m = new ND100Machine(MachineEnvironment.Test);
            NDBusRTC before = FindRtc(m);
            Assert.That(m.SetCpuConfigValue("rtc", "wall"), Is.True);
            Assert.That(m.SetCpuConfigValue("memory", "4096"), Is.True);
            Assert.That(m.ApplyCpuConfig(), Is.True);

            NDBusRTC after = FindRtc(m);
            Assert.That(after, Is.Not.SameAs(before), "the rebuild made a new clock device");
            Assert.That(after.WallClockPacing, Is.True, "the new clock device has the configured time base");
            Assert.That(m.GetCpuConfigValue("rtc"), Is.EqualTo("wall"));
        }

        [Test]
        public void UsersExactSequence_ND_then_cpuconfig_then_bootPoll()
        {
            // 1. "ND" + a reset for best case
            var m = new ND100Machine(MachineEnvironment.Test);
            m.Reset();
            Console.WriteLine($"RESULT after ND+Reset      : bit3 sets = {PollLikeBootstrap(FindRtc(m), 500, out _)}");

            // 2. "cpu config --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=2048"  -> new ND100Memory -> NEW RTC
            m.SetCpuConfigValue("memory", "2048");
            bool applied = m.ApplyCpuConfig();
            Console.WriteLine($"RESULT cpu config applied  : {applied}  (ND100Memory + RTC recreated, no Reset)");

            // 3. "boot si0" -> bootstrap RTC settle poll on the NEW rtc
            var rtc2 = FindRtc(m);
            bool ok = PollLikeBootstrap(rtc2, 1000, out long clocks);
            Console.WriteLine($"RESULT after cpu config    : bit3 sets = {ok} after {clocks} clocks / 1000ms  <== boot si0 HANGS HERE");

            // 4. What SINTRAN does on the SMD path: IOX 011 first (ClearRealTimeClockCounter)
            rtc2.Write(1, 0310);            // IOX 11 -> ClearClockTicks() -> stopwatch.Restart()
            bool ok2 = PollLikeBootstrap(rtc2, 500, out long clocks2);
            Console.WriteLine($"RESULT after IOX 011 write : bit3 sets = {ok2} after {clocks2} clocks  <== why boot bd0 works");
        }
    }
}
