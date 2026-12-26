//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Memory;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The lamp rows follow the state of a running program. Lamp places: A22-6908-0 Appendix E
    /// (Model 50) and Y25-0501-2 pages 17-18 (Model 65).
    /// </summary>
    public class S370PanelLampTests
    {
        /// <summary>The lamps at both kinds of run loop: full speed and a number.</summary>
        private static readonly string[] Speeds = { "full", "1000000" };

        /// <summary>
        /// A loop that loads a word from 1000 and branches back: the storage rows show the sampled
        /// references, a lamp of the address 1000 glows, and one of the word there.
        /// </summary>
        /// <param name="speed">The instructions-per-second setting.</param>
        [TestCaseSource(nameof(Speeds))]
        public void Storage_rows_follow_the_references_of_a_running_program(string speed)
        {
            using System370Machine m = Watching(speed, "360-50", Loop());
            m.Run(1000);
            OperatorPanelSnapshot snap = Take(m);
            int address = snap.BrightnessOf(S370MachineBase.SourceStorageAddress, 12);
            int data = snap.BrightnessOf(S370MachineBase.SourceStorageData, 31);
            Assert.That(address, Is.InRange(20000, 45000), "address 1000 is the last reference of every second instruction");
            Assert.That(data, Is.InRange(20000, 45000), "and the word there has bit 0 on");
            Assert.That(snap.BrightnessOf(S370MachineBase.SourceStorageAddress, 9), Is.InRange(20000, 45000), "the other half: the branch at 20x");
            Assert.That(snap.BrightnessOf(S370MachineBase.SourceStorageAddress, 20), Is.EqualTo(0));

            // Roller CPU 1 position 5, SAR: address bit 12 of 24 (bit 19 of the word) is on lamp 13.
            int[] lamps = { 13 };
            m.ConfigureFromArgs(new[] { "--panel-sample=1" });
            Set(m, "roller-select3", 4);
            m.Run(1000);
            snap = Take(m);
            Assert.That(snap.BrightnessOf(S370MachineBase.SourceRoller + 2, 35 - lamps[0]), Is.InRange(20000, 45000), "SAR on the roller");
            Assert.That(snap.BrightnessOf(S370MachineBase.SourceRoller + 2, 35 - 9), Is.EqualTo(0), "the parity lamp stays dark");
        }

        /// <summary>
        /// The bus's streamer slot is given back after every run, also one that ends in a wait, and
        /// whoever had it still got the records.
        /// </summary>
        /// <param name="speed">The instructions-per-second setting.</param>
        [TestCaseSource(nameof(Speeds))]
        public void The_streamer_slot_is_given_back(string speed)
        {
            byte[] image = Loop();
            image[0x204] = 0x82; // LPSW 220: an enabled wait
            image[0x205] = 0x00;
            image[0x206] = 0x02;
            image[0x207] = 0x20;
            image[0x220] = 0xFE;
            image[0x221] = 0x02;
            using System370Machine m = Watching(speed, "generic", image);
            Counting mine = new Counting();
            m.Bus.MemoryStreamer = mine;
            m.Run(200);
            Assert.That(m.S370.Registers.WaitState, Is.True);
            Assert.That(m.Bus.MemoryStreamer, Is.SameAs(mine));
            Assert.That(mine.Records, Is.GreaterThan(0), "the records were passed on");
            m.Bus.MemoryStreamer = null;
            m.PanelValues.RemoveWatcher();
            m.Run(200);
            Assert.That(m.Bus.MemoryStreamer, Is.Null);
        }

        /// <summary>The Model 65 PSW row and the E register follow a running program.</summary>
        [Test]
        public void Model65_psw_and_e_register_follow_a_running_program()
        {
            byte[] image = Loop();
            image[0] = 0x01; // external mask
            image[4] = 0x15; // condition code 1, fixed overflow and lost significance masks
            using System370Machine m = Watching("1000000", "360-65", image);
            Set(m, "roller-select4", 0);
            Set(m, "roller-select5", 2);
            m.Run(1000);
            OperatorPanelSnapshot snap = Take(m);
            ulong psw = snap.Values[S370MachineBase.SourceRoller + 3];
            Assert.That(Lit(snap, 3, 8), Is.EqualTo(65535), "system mask 7");
            Assert.That(Lit(snap, 3, 1), Is.EqualTo(0), "system mask 0");
            Assert.That(Lit(snap, 3, 20), Is.EqualTo(0), "condition code 2");
            Assert.That(Lit(snap, 3, 21), Is.EqualTo(65535), "condition code 1");
            Assert.That(Lit(snap, 3, 23), Is.EqualTo(65535), "decimal overflow mask");
            Assert.That(Lit(snap, 3, 25), Is.EqualTo(65535), "lost significance mask");
            Assert.That(psw, Is.Not.EqualTo(0ul));

            // L is 58, BC is 47: bit 3 (lamp 22) is on in L only, bit 7 (lamp 26) in BC only, bit 1 (lamp 20) in both.
            Assert.That(Lit(snap, 4, 20), Is.EqualTo(65535));
            Assert.That(Lit(snap, 4, 22), Is.InRange(20000, 45000), "L's operation code bit 3");
            Assert.That(Lit(snap, 4, 26), Is.InRange(20000, 45000), "BC's operation code bit 7");
            Assert.That(Lit(snap, 4, 18), Is.EqualTo(0), "parity dark");
        }

        /// <summary>Model 65: the interrupt key, a channel's interruption request and the rate switch have their lamps.</summary>
        [Test]
        public void Model65_interrupt_lamps_follow_the_requests()
        {
            using System370Machine m = Watching("1000000", "360-65", Loop());
            Set(m, "roller-select4", 4);
            Set(m, "roller-select3", 0);
            OperatorPanelSnapshot snap = Now(m);
            Assert.That(snap.Values[S370MachineBase.SourceRoller + 3], Is.EqualTo(0ul), "nothing pending");
            m.PressInterruptKey();
            m.Channels.InstallChannel(2, S370ChannelType.Selector);
            m.Channels.Attach(0x290, new TimedDevice(10_000));
            Start(m, 0x290, 0x03);
            m.Run(200);
            snap = Now(m);
            Assert.That(snap.Values[S370MachineBase.SourceRoller + 3], Is.EqualTo((1ul << (35 - 20)) | (1ul << (35 - 29))), "console signal and channel 2");
            Set(m, "rate", 1);
            Assert.That(Now(m).Values[S370MachineBase.SourceRoller + 2], Is.EqualTo(1ul << (35 - 18)), "INSN STEP");
        }

        /// <summary>Model 50: the selector-channel rows show the operation while it runs, for the channel of the display switch.</summary>
        [Test]
        public void Model50_selector_rows_follow_a_channel_program()
        {
            using System370Machine m = Watching("1000000", "360-50", Loop());
            m.Channels.InstallChannel(1, S370ChannelType.Selector);
            m.Channels.InstallChannel(2, S370ChannelType.Selector);
            m.Channels.Attach(0x290, new TimedDevice(500_000));
            Set(m, "roller-select2", 4);
            Set(m, "selector-display", 1);
            Assert.That(Row(m, 1), Is.EqualTo(1ul << (35 - 8)), "INSN SCAN: idle");
            Start(m, 0x290, 0x02);
            m.Run(100);
            Assert.That(Row(m, 1), Is.EqualTo(1ul << (35 - 9)), "CHAN IN USE");
            Set(m, "roller-select2", 2);
            Assert.That(Row(m, 1), Is.EqualTo(1ul << (35 - 21)), "READ OP");
            Set(m, "roller-select2", 5);
            Assert.That(Row(m, 1), Is.EqualTo(1ul << (35 - 13)), "the SLI flag");
            Set(m, "selector-display", 0);
            Assert.That(Row(m, 1), Is.EqualTo(0ul), "channel 1 does nothing");
            Set(m, "selector-display", 2);
            Set(m, "roller-select2", 4);
            Assert.That(Row(m, 1), Is.EqualTo(0ul), "channel 3 is not installed: dark");
            Set(m, "selector-display", 1);
            m.Run(1000);
            Assert.That(Row(m, 1), Is.EqualTo(1ul << (35 - 8)), "idle again");
        }

        /// <summary>Model 50: the multiplexor's POLL and IB FULL lamps.</summary>
        [Test]
        public void Model50_multiplexor_lamps_follow_channel_0()
        {
            using System370Machine m = Watching("1000000", "360-50", Loop());
            m.Channels.InstallChannel(0);
            m.Channels.Attach(0x00C, new TimedDevice(500_000));
            Set(m, "roller-select1", 5);
            Assert.That(Row(m, 0), Is.EqualTo(1ul << (35 - 16)), "POLL: idle");
            Start(m, 0x00C, 0x03);
            m.Run(100);
            Assert.That(Row(m, 0), Is.EqualTo(0ul), "busy");
            m.Run(1000);
            Assert.That(Row(m, 0), Is.EqualTo((1ul << (35 - 16)) | (1ul << (35 - 15))), "idle with an interruption pending");
        }

        /// <summary>PSW RESTART takes the PSW at location 0 (A22-6898-1 page 17).</summary>
        [Test]
        public void Psw_restart_starts_at_the_psw_in_location_0()
        {
            using System370Machine m = Watching("1000000", "360-50", Loop());
            m.S370.Registers.PC = 0x400;
            Press(m, "psw-restart");
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x200u));
            Assert.That(m.S370.Stopped, Is.False, "operating state");
        }

        /// <summary>A PSW to 200; 200: L 1,1000(0) with base 0 through register 2 (= 1000); 204: BC 15,200. Word 1000 = 80000001.</summary>
        /// <returns>The image.</returns>
        private static byte[] Loop()
        {
            byte[] image = new byte[0x1004];
            image[6] = 0x02;
            byte[] code = { 0x58, 0x10, 0x20, 0x00, 0x47, 0xF0, 0x02, 0x00 };
            code.CopyTo(image, 0x200);
            image[0x1000] = 0x80;
            image[0x1003] = 0x01;
            return image;
        }

        /// <summary>A watched machine that samples every second instruction boundary it can.</summary>
        /// <param name="speed">The speed setting.</param>
        /// <param name="panel">The panel setting.</param>
        /// <param name="image">The storage image.</param>
        /// <returns>The machine.</returns>
        private static System370Machine Watching(string speed, string panel, byte[] image)
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=" + speed, "--panel=" + panel, "--panel-sample=1" });
            Assert.That(((IProgramLoadable)m).LoadProgram(image, false), Is.True);
            m.S370.Registers.SetGeneral(2, 0x1000);
            m.PanelValues.AddWatcher();
            return m;
        }

        /// <summary>The published snapshot of the last run.</summary>
        /// <param name="m">The machine.</param>
        /// <returns>The snapshot.</returns>
        private static OperatorPanelSnapshot Take(System370Machine m)
        {
            Assert.That(m.PanelValues.TryTake(out OperatorPanelSnapshot snap), Is.True);
            return snap;
        }

        /// <summary>The panel as it is now.</summary>
        /// <param name="m">The machine.</param>
        /// <returns>The snapshot.</returns>
        private static OperatorPanelSnapshot Now(System370Machine m)
        {
            OperatorPanelSnapshot s = new OperatorPanelSnapshot(m.PanelValues.Sources);
            m.CapturePanel(s);
            return s;
        }

        /// <summary>A roller row as it is now.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="roller">Which.</param>
        /// <returns>The bits.</returns>
        private static ulong Row(System370Machine m, int roller) => Now(m).Values[S370MachineBase.SourceRoller + roller];

        /// <summary>The brightness of a lamp of a roller row.</summary>
        /// <param name="snap">The snapshot.</param>
        /// <param name="roller">Which row.</param>
        /// <param name="lamp">The lamp from the left.</param>
        /// <returns>The brightness.</returns>
        private static int Lit(OperatorPanelSnapshot snap, int roller, int lamp) => snap.BrightnessOf(S370MachineBase.SourceRoller + roller, 35 - lamp);

        /// <summary>Turn a switch.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="name">Its name.</param>
        /// <param name="value">The value.</param>
        private static void Set(System370Machine m, string name, ulong value)
        {
            ((OperatorSwitch)Element(m, name)).Set(value);
        }

        /// <summary>Press a key.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="name">Its name.</param>
        private static void Press(System370Machine m, string name) => ((OperatorKey)Element(m, name)).Press(null);

        /// <summary>Find an element.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="name">Its name.</param>
        /// <returns>The element.</returns>
        private static OperatorPanelElement Element(System370Machine m, string name)
        {
            for (int i = 0; i < m.OperatorPanel.Count; i++)
            {
                if (m.OperatorPanel[i].Name == name) return m.OperatorPanel[i];
            }

            throw new AssertionException("No element " + name);
        }

        /// <summary>Start a one-CCW channel program with the SLI flag through SIO in the loop's place.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="device">The device.</param>
        /// <param name="command">The command.</param>
        private static void Start(System370Machine m, ushort device, byte command)
        {
            byte[] ccw = { command, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x01 };
            ccw.CopyTo(m.MainStorage, 0x300);
            byte[] caw = { 0x00, 0x00, 0x03, 0x00 };
            caw.CopyTo(m.MainStorage, 72);
            Assert.That(m.Channels.StartIo(device, false), Is.EqualTo(0), "started");
        }

        /// <summary>Counts records.</summary>
        private sealed class Counting : IMemoryStreamer
        {
            public int Records;

            public bool IsEnabled => true;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType) => Records++;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space) => Records++;
        }

        private sealed class TimedDevice : IS370Device
        {
            private readonly long _nanoseconds;

            public TimedDevice(long nanoseconds) => _nanoseconds = nanoseconds;

            public bool Started { get; private set; }

            public ushort DeviceType => 0x9999;

            public S370UnitStatus PendingStatus => S370UnitStatus.None;

            public bool Busy => false;

            public void ClearPendingStatus()
            {
            }

            public S370UnitStatus Select(byte command) => S370UnitStatus.None;

            public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
            {
                Started = true;
                nanoseconds = _nanoseconds;
                data.TryTakeByte(out _);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }
        }
    }
}
