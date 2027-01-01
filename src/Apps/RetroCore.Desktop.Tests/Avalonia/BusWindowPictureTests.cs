//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Saves pictures of the bus activity window over real, running machines, for a person to look at.
    /// </summary>
    /// <remarks>
    /// The run settings are <c>BusPictures</c>, the folder for the pictures, and <c>BusMedia</c>, a folder with COPIES of
    /// the disks: <c>c64.d64</c>, <c>sun4m.img</c> and <c>pcat.img</c>. The machines write to them.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class BusWindowPictureTests
    {
        private const string RootPrefix = "RetroCoreBusPictures";

        /// <summary>A C64 loads the first program of a disk from a 1541 over the serial bus.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes pictures to look at; needs ROM files and the copy of a disk.")]
        public async Task C64_LoadsFromA1541()
        {
            await Run("c64", typeof(RetroCore.Machines.C64.C64Machine), async (host, folder) =>
            {
                Command(host, "machine.start c64");
                await PumpFor(4000);
                Command(host, "machine.mount drive \"" + Media("c64.d64") + "\" --unit 0 --keep=false");
                Command(host, "machine.iec.mode bitlevel");
                Command(host, "machine.iec.list");
                Command(host, "bus.trace on iec");
                Command(host, "kb.queue LOAD\"NOTHING\",8\\r");
                await PumpFor(5000);
                Command(host, "kb.queue LOAD\"$\",8\\r");
                await PumpFor(9000);
                Command(host, "kb.queue LOAD\"*\",8,1\\r");
                await PumpFor(5000);
                BusActivityWindow live = new BusActivityWindow(host.Engine, host.TryRunCommand) { Width = 1200, Height = 800 };
                live.Show();
                live.SelectBus("iec");
                await Picture(live, folder, "c64-iec-while-loading-dark");
                live.SelectBus("memory");
                Command(host, "bus.trace on memory --mode newest");
                await Picture(live, folder, "c64-memory-dark");
                Command(host, "bus.trace off memory");
                live.Close();
                await PumpFor(4000);
                await Pictures(host, folder, "c64-iec", "iec");
            });
        }

        /// <summary>A SPARCstation 5 starts SunOS from a SCSI disk.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes pictures to look at; needs ROM files and the copy of a disk.")]
        public async Task Sun4m_StartsSunOs()
        {
            await Run("sun4m-ss5", typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine), async (host, folder) =>
            {
                Command(host, "machine.create sun4m-ss5");
                Command(host, "machine.mount scsi0 \"" + Media("sun4m.img") + "\" --unit 3 --type disk --keep=false");
                Command(host, "bus.trace on scsi --mode newest");
                Command(host, "machine.speed full");
                Command(host, "machine.run");
                // A new machine's settings memory makes its PROM try the network; L1-A (F11 is L1) stops that.
                await MachineSeconds(host, 45);
                Command(host, "kb.keys F11 A");
                await MachineSeconds(host, 5);
                Command(host, "kb.queue boot disk\\r");
                await MachineSeconds(host, Seconds("SunSeconds", 12));
                await Pictures(host, folder, "sun4m-scsi", "scsi");
            });
        }

        /// <summary>A PC/AT with a 486 starts from its IDE disk.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes pictures to look at; needs ROM files and the copy of a disk.")]
        public async Task PcAt_StartsFromItsDisk()
        {
            await Run("pcat486", typeof(RetroCore.Machines.PCAT.PcAt486Machine), async (host, folder) =>
            {
                Command(host, "machine.create pcat486");
                Command(host, "machine.mount hdd \"" + Media("pcat.img") + "\" --unit 0 --keep=false");
                Command(host, "bus.trace on ide");
                Command(host, "bus.trace on isa");
                Command(host, "machine.speed full");
                Command(host, "machine.run");
                await PumpFor(Seconds("PcSeconds", 30) * 1000);
                await Pictures(host, folder, "pcat-ide", "ide");
                await Pictures(host, folder, "pcat-isa", "isa");
            });
        }

        /// <summary>
        /// What recording costs: the same start of the same machine, as fast as it goes, in turn with every bus off and
        /// with the bus that works on. Each run prints the seconds of machine time in one real second and in one second of processor time.
        /// </summary>
        /// <param name="machineId">The machine.</param>
        /// <param name="machineType">Its class.</param>
        /// <param name="bus">The bus that records.</param>
        /// <param name="mount">The command that puts the disk in.</param>
        /// <param name="machineSeconds">How much machine time a run covers.</param>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Measures speed; only worth something in a Release build on a quiet computer.")]
        [TestCase("sun4m-ss5", typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine), "scsi", "machine.mount scsi0 \"{0}sun4m.img\" --unit 3 --type disk --keep=false", 3)]
        [TestCase("pcat486", typeof(RetroCore.Machines.PCAT.PcAt486Machine), "ide", "machine.mount hdd \"{0}pcat.img\" --unit 0 --keep=false", 20)]
        [TestCase("c64", typeof(RetroCore.Machines.C64.C64Machine), "iec", "machine.mount drive \"{0}c64.d64\" --unit 0 --keep=false", 30)]
        public async Task RecordingCost(string machineId, Type machineType, string bus, string mount, int machineSeconds)
        {
            string media = TestContext.Parameters.Get("BusMedia", TestContext.CurrentContext.WorkDirectory) + Path.DirectorySeparatorChar;
            int runs = Seconds("CostRuns", 5);
            for (int run = 0; run < runs * 2; run++)
            {
                bool on = (run & 1) != 0;
                await Run(machineId, machineType, async (host, folder) =>
                {
                    Command(host, "machine.create " + machineId, false);
                    Command(host, string.Format(System.Globalization.CultureInfo.InvariantCulture, mount, media), false);
                    if (machineId == "c64") Command(host, "machine.iec.mode bitlevel", false);
                    Command(host, "machine.speed full", false);
                    if (bus == "scsi")
                    {
                        // Measured while it reads its disk: before that nothing goes over the bus.
                        Command(host, "machine.run", false);
                        await MachineSeconds(host, 45);
                        Command(host, "kb.keys F11 A", false);
                        await MachineSeconds(host, 5);
                        Command(host, "machine.pause", false);
                        Command(host, "kb.queue boot disk\\r", false);
                    }
                    if (on) Command(host, "bus.trace on " + bus + " --mode newest", false);
                    if (machineId == "c64") Command(host, "kb.queue LOAD\"*\",8,1\\r", false);
                    RetroCore.Machines.Base.BusDebugRegistry buses = host.Engine.CurrentMachine!.DebugBuses;
                    double clockHz = host.Engine.CurrentMachine!.CpuClockHz;
                    ulong wanted = (ulong)(clockHz * machineSeconds);
                    TimeSpan processor = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                    System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                    Command(host, "machine.run", false);
                    ulong from = buses.Clock!();
                    while (buses.Clock!() - from < wanted && watch.Elapsed.TotalSeconds < 300) await PumpFor(5);
                    double real = watch.Elapsed.TotalSeconds;
                    double used = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - processor).TotalSeconds;
                    double done = (buses.Clock!() - from) / clockHz;
                    long records = on ? buses.Order.Last : 0;
                    TestContext.Out.WriteLine("COST " + machineId + (on ? " on  " : " off ") + (done / real).ToString("0.000") + " s per real s, "
                        + (done / used).ToString("0.000") + " s per processor s, " + records + " records");
                });
            }
        }

        private delegate Task Scene(RetroCoreHost host, string folder);

        private static async Task Run(string machineId, Type machineType, Scene scene)
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.CreateWithRoms(RootPrefix, machineType);
            string folder = TestContext.Parameters.Get("BusPictures", Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots"));
            Directory.CreateDirectory(folder);
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                await scene(host, folder);
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, machineId + " did not start");
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                host.Shutdown();
            }
        }

        private static async Task Pictures(RetroCoreHost host, string folder, string name, string bus)
        {
            Command(host, "bus.list");
            Command(host, "bus.transfers " + bus + " 30");
            // For reading the story beside the raw records.
            Command(host, "bus.save " + bus + " \"" + Path.Combine(folder, name + "-records.txt") + "\" --replace");
            Command(host, "bus.save " + bus + " \"" + Path.Combine(folder, name + "-transfers.txt") + "\" --transfers --replace");
            for (int t = 0; t < 2; t++)
            {
                ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                string theme = t == 0 ? "-dark" : "-light";
                BusActivityWindow window = new BusActivityWindow(host.Engine, host.TryRunCommand) { Width = 1200, Height = 800 };
                window.Show();
                window.SelectBus(bus);
                BusPage page = (BusPage)window.Page!;
                await Picture(window, folder, name + "-page" + theme);
                page.TimeLine.ShowWhole();
                page.Area.Detail.Part = BusDetailPart.Steps;
                page.Area.Choose(bus, MiddleTransfer(host, bus));
                await Picture(window, folder, name + "-transfer" + theme);
                if (page.Area.NextProblem())
                {
                    await Picture(window, folder, name + "-problem" + theme);
                    page.Area.Choose(bus, MiddleTransfer(host, bus));
                    await PumpFor(300);
                }
                page.TimeLine.ShowTransfer(page.Area.Chosen);
                // Of the long LOAD the line changes are still kept; those of what went before it are dropped by now.
                if (bus == "iec") page.Area.Choose(bus, 0);
                page.Area.Detail.Part = bus == "iec" ? BusDetailPart.Lines : BusDetailPart.Bytes;
                await Picture(window, folder, name + (bus == "iec" ? "-lines" : "-bytes") + theme);
                page.Area.Detail.Part = BusDetailPart.Records;
                await Picture(window, folder, name + "-raw" + theme);
                page.Area.CloseDetail();
                page.Area.Choose(bus, 0);
                page.Area.ShowRecords = true;
                await Picture(window, folder, name + "-records" + theme);
                page.Area.ShowRecords = false;
                window.SelectBus(BusActivityWindow.AllKey);
                await Picture(window, folder, name + "-all" + theme);
                window.SelectBus(bus);
                window.Width = 800;
                window.Height = 600;
                await Picture(window, folder, name + "-narrow" + theme);
                page.Area.Choose(bus, MiddleTransfer(host, bus));
                await Picture(window, folder, name + "-narrow-transfer" + theme);
                window.SelectBus(BusActivityWindow.AllKey);
                await Picture(window, folder, name + "-narrow-all" + theme);
                window.Close();
                await PumpFor(50);
            }
        }

        // One that moved data, from the middle of what is kept.
        private static int MiddleTransfer(RetroCoreHost host, string bus)
        {
            int id = 0;
            host.Engine.Invoke(() =>
            {
                System.Collections.Generic.IReadOnlyList<RetroCore.Machines.Base.DebugBusEntry> buses = host.Engine.CurrentMachine!.DebugBuses.Buses;
                for (int i = 0; i < buses.Count; i++)
                {
                    if (buses[i].Id != bus) continue;
                    System.Collections.Generic.IReadOnlyList<BusTransfer> all = ((IBusTransferSource)buses[i].Trace!).Transfers;
                    for (int k = all.Count / 2; k < all.Count && id == 0; k++)
                    {
                        if (all[k].BytesToDevice + all[k].BytesFromDevice > 1) id = all[k].Id;
                    }
                    if (id == 0 && all.Count > 0) id = all[all.Count - 1].Id;
                }
            });
            return id;
        }

        private static async Task Picture(Window window, string folder, string name)
        {
            await PumpFor(900);
            Save(window, Path.Combine(folder, name + ".png"));
        }

        private static int Seconds(string setting, int otherwise)
        {
            return int.Parse(TestContext.Parameters.Get(setting, otherwise.ToString(System.Globalization.CultureInfo.InvariantCulture)), System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Media(string file)
        {
            string path = Path.Combine(TestContext.Parameters.Get("BusMedia", TestContext.CurrentContext.WorkDirectory), file);
            Assert.That(File.Exists(path), Is.True, "no copy of a disk at " + path);
            return path;
        }

        private static void Command(RetroCoreHost host, string line, bool print = true)
        {
            bool worked = host.TryRunCommand(line, out string answer);
            if (worked && !print) return;
            TestContext.Out.WriteLine("> " + line + (worked ? string.Empty : "   FAILED"));
            TestContext.Out.WriteLine(answer);
        }

        // Until the machine's own clock has gone on so far, however long that takes here.
        private static async Task MachineSeconds(RetroCoreHost host, int seconds)
        {
            RetroCore.Machines.Base.BusDebugRegistry buses = host.Engine.CurrentMachine!.DebugBuses;
            ulong until = buses.Clock!() + (ulong)(host.Engine.CurrentMachine!.CpuClockHz * seconds);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            while (buses.Clock!() < until && watch.Elapsed.TotalSeconds < 900) await PumpFor(10);
            TestContext.Out.WriteLine(seconds + " machine seconds took " + watch.Elapsed.TotalSeconds.ToString("0.0") + " s");
        }

        private static async Task PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // Waiting this way lets the window's own timer run.
                await Task.Delay(10);
            }
        }

        private static void Save(Window window, string path)
        {
            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null, "the headless renderer gave no picture");
            frame!.Save(path);
            TestContext.Out.WriteLine("Saved " + path);
        }
    }
}
