//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Machines.Config;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The settings both programs share (<see cref="AppSettings"/>): the machine list in
    /// config.json and the speed choice in preferences.txt, written so the window app's other
    /// settings in the same files are kept. Every test works in its own temporary home.
    /// </summary>
    [TestFixture]
    public sealed class AppSettingsTests
    {
        /// <summary>The temporary home.</summary>
        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "AppSettingsTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_home);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_home)) Directory.Delete(_home, recursive: true);
        }

        [Test]
        public void RecordMachineStarted_SetsLastAndRecent_AndKeepsTheWindowAppsOtherSettings()
        {
            string config = Path.Combine(_home, "config.json");
            // What the window app writes: other sections it owns, and its machine list.
            File.WriteAllText(config, "{ \"LastMachineId\": \"c64\", \"RecentMachineIds\": [\"c64\", \"zx48\"], \"FavouriteMachineIds\": [\"bbcb\"], \"Window\": { \"Width\": 800 }, \"MachineGrouping\": \"brand\" }");

            AppSettings settings = new AppSettings(_home);
            settings.RecordMachineStarted("zx48");

            MachineListSettings list = settings.LoadMachineList();
            Assert.That(list.LastMachineId, Is.EqualTo("zx48"));
            Assert.That(list.RecentMachineIds, Is.EqualTo(new[] { "zx48", "c64" }), "moved up, not listed twice");
            Assert.That(list.FavouriteMachineIds, Is.EqualTo(new[] { "bbcb" }));
            string text = File.ReadAllText(config);
            Assert.That(text, Does.Contain("\"Width\": 800"), "the window app's window size is kept");
            Assert.That(text, Does.Contain("\"MachineGrouping\": \"brand\""));
        }

        // The line about the help: once per machine, never after "Do not show again", and the window app's own keys stay.
        [Test]
        public void TakeHelpLine_IsTrueOnce_AndNeverAfterDoNotShowAgain()
        {
            string config = Path.Combine(_home, "config.json");
            File.WriteAllText(config, "{ \"HelpShownMachineIds\": [\"c64\"], \"LastMachineId\": \"c64\" }");

            Assert.That(new AppSettings(_home).TakeHelpLine("c64"), Is.True, "shown in the window app, but not here");
            Assert.That(new AppSettings(_home).TakeHelpLine("C64"), Is.False, "remembered in the file");
            Assert.That(new AppSettings(_home).TakeHelpLine("c128"), Is.True);
            Assert.That(File.ReadAllText(config), Does.Contain("HelpShownMachineIds").And.Contain("LastMachineId"));

            File.WriteAllText(config, "{ \"HelpAtStartOff\": true }");
            Assert.That(new AppSettings(_home).TakeHelpLine("vic20"), Is.False);
        }

        // Help nobody asked for is not shown when something else than a person drives the program.
        [TestCase(true, new string[0])]
        [TestCase(true, new[] { "--machine", "c64", "--window" })]
        [TestCase(false, new[] { "--mcp" })]
        [TestCase(false, new[] { "--mcp=45000" })]
        [TestCase(false, new[] { "--dap" })]
        [TestCase(false, new[] { "--console" })]
        public void HelpAtStart_IsForAPersonAtTheWindow(bool allowed, string[] arguments)
        {
            Assert.That(MachineHelpAtStart.IsAllowed(StartOptions.Parse(arguments)), Is.EqualTo(allowed));
        }

        [Test]
        public void HelpAtStart_IsNotShown_WithAScript()
        {
            string script = Path.Combine(_home, "run.ini");
            File.WriteAllText(script, "machine.list");
            Assert.That(MachineHelpAtStart.IsAllowed(StartOptions.Parse(new[] { "--script", script })), Is.False);
        }

        // config.json stays at the top of the data root, where it always was (house UI guide section
        // 17, settled 2026-12-04: nothing is moved): read there, saved there, no Settings folder.
        [Test]
        public void Config_IsReadAndSaved_AtTheTopOfTheDataRoot()
        {
            File.WriteAllText(Path.Combine(_home, "config.json"), "{ \"FavouriteMachineIds\": [\"appleiiplus\"] }");
            AppSettings settings = new AppSettings(_home);

            Assert.That(settings.ConfigPath, Is.EqualTo(Path.Combine(_home, "config.json")));
            Assert.That(settings.PreferencesPath, Is.EqualTo(Path.Combine(_home, "preferences.txt")));
            Assert.That(settings.LoadMachineList().FavouriteMachineIds, Is.EqualTo(new[] { "appleiiplus" }));
            settings.RecordMachineStarted("c64");
            Assert.That(File.ReadAllText(Path.Combine(_home, "config.json")), Does.Contain("c64"), "the save writes the same file");
            Assert.That(Directory.Exists(Path.Combine(_home, "Settings")), Is.False, "no Settings folder");
            Assert.That(settings.LoadMachineList().FavouriteMachineIds, Is.EqualTo(new[] { "appleiiplus" }));
        }

        [Test]
        public void PromoteRecent_KeepsAtMostTheLimit()
        {
            string[] list = Array.Empty<string>();
            for (int i = 0; i < AppSettings.MaxRecentMachines + 3; i++)
            {
                list = AppSettings.PromoteRecent(list, "m" + i, AppSettings.MaxRecentMachines);
            }

            Assert.That(list.Length, Is.EqualTo(AppSettings.MaxRecentMachines));
            Assert.That(list[0], Is.EqualTo("m" + (AppSettings.MaxRecentMachines + 2)));
        }

        [Test]
        public void ToggleFavourite_StarsThenUnstars()
        {
            AppSettings settings = new AppSettings(_home);

            Assert.That(settings.ToggleFavourite("c64"), Is.True);
            Assert.That(settings.LoadMachineList().FavouriteMachineIds, Is.EqualTo(new[] { "c64" }));
            Assert.That(settings.ToggleFavourite("C64"), Is.False, "ids compare without case, as in the window app");
            Assert.That(settings.LoadMachineList().FavouriteMachineIds, Is.Null);
        }

        [Test]
        public void Speed_IsReadAndWritten_InTheWindowAppsForm_KeepingOtherLines()
        {
            string prefs = Path.Combine(_home, "preferences.txt");
            File.WriteAllText(prefs, "theme=dark\nfull-speed=False\nspeed-percent=100\ndap-port=4712\n");
            AppSettings settings = new AppSettings(_home);

            Assert.That(settings.SavedSpeedPercent(), Is.EqualTo(100));
            Assert.That(settings.SavedFullSpeed(), Is.False);

            settings.SaveSpeed(250, true);

            Assert.That(settings.SavedSpeedPercent(), Is.EqualTo(250));
            Assert.That(settings.SavedFullSpeed(), Is.True);
            string[] lines = File.ReadAllLines(prefs);
            Assert.That(lines, Is.EqualTo(new[] { "theme=dark", "full-speed=True", "speed-percent=250", "dap-port=4712" }));
        }

        [Test]
        public void NoFiles_ReadAsNoSettings()
        {
            AppSettings settings = new AppSettings(_home);

            Assert.That(settings.SavedSpeedPercent(), Is.EqualTo(0));
            Assert.That(settings.SavedFullSpeed(), Is.False);
            Assert.That(settings.LoadMachineList().LastMachineId, Is.Null);
            Assert.That(Directory.Exists(Path.Combine(_home, "Settings")), Is.False, "reading makes nothing");
        }

        [Test]
        public void SettingsCommands_ShowAndChange_TheSharedFiles()
        {
            AppSettings settings = new AppSettings(_home);
            AppSettingsCommandModule module = new AppSettingsCommandModule(settings);
            RecordingContext ctx = new RecordingContext();

            module.Favourite("c64", ctx);
            module.Speed("full", ctx);
            module.Speed("150", ctx);
            module.Speed("quick", ctx);
            settings.RecordMachineStarted("zx48");
            module.Show(ctx);

            Assert.That(settings.LoadMachineList().FavouriteMachineIds, Is.EqualTo(new[] { "c64" }));
            Assert.That(settings.SavedSpeedPercent(), Is.EqualTo(150));
            Assert.That(settings.SavedFullSpeed(), Is.False, "a percentage is not full speed");
            Assert.That(ctx.Errors, Does.Contain("'quick' is not a percentage"));
            Assert.That(ctx.Text, Does.Contain("Machine used last: zx48").And.Contain("Favourites: c64").And.Contain("Saved speed: 150 %"));
        }

        [Test]
        public void SavedPortsAndLogChoices_AreRead_AsTheWindowAppWritesThem()
        {
            string prefs = Path.Combine(_home, "preferences.txt");
            File.WriteAllText(prefs, string.Join(Environment.NewLine, "dap-port=4800", "mcp-port=46100", "log-to=console,file", "log-file=C:/x.log", "nats-server="));
            AppSettings settings = new AppSettings(_home);

            Assert.That(settings.SavedDapPort(), Is.EqualTo(4800));
            Assert.That(settings.SavedMcpPort(), Is.EqualTo(46100));
            Assert.That(settings.SavedText(AppSettings.LogToKey), Is.EqualTo("console,file"));
            Assert.That(settings.SavedText(AppSettings.LogFileKey), Is.EqualTo("C:/x.log"));
            Assert.That(settings.SavedText(AppSettings.NatsServerKey), Is.Null, "an empty value is none");
            Assert.That(settings.SavedText(AppSettings.NatsSubjectKey), Is.Null);

            File.WriteAllText(prefs, string.Join(Environment.NewLine, "dap-port=0", "mcp-port=port"));
            Assert.That(settings.SavedDapPort(), Is.Null, "0 is not a port");
            Assert.That(settings.SavedMcpPort(), Is.Null);
        }

        [Test]
        public void SettingsCommands_GoThroughTheStoreTheyAreGiven()
        {
            MemoryStore store = new MemoryStore();
            AppSettingsCommandModule module = new AppSettingsCommandModule(store);
            RecordingContext ctx = new RecordingContext();

            module.Speed("250%", ctx);
            Assert.That(store.Percent, Is.EqualTo(250));
            module.Speed("5000", ctx);
            Assert.That(store.Percent, Is.EqualTo(1000), "held to the range, as --speed is");
            module.Speed("full", ctx);
            Assert.That(store.Full, Is.True);
            module.Favourite("c64", ctx);
            Assert.That(store.Toggled, Is.EqualTo("c64"));
            module.Show(ctx);
            Assert.That(ctx.Text, Does.Contain("Files: mem-config, mem-prefs"));
            Assert.That(ctx.Errors, Is.Empty);
        }

        /// <summary>A store kept in memory, as the window app's is.</summary>
        private sealed class MemoryStore : IAppSettingsStore
        {
            public int Percent { get; private set; }

            public bool Full { get; private set; }

            public string? Toggled { get; private set; }

            public string ConfigPath => "mem-config";

            public string PreferencesPath => "mem-prefs";

            public MachineListSettings LoadMachineList() => new MachineListSettings();

            public bool ToggleFavourite(string machineId)
            {
                Toggled = machineId;
                return true;
            }

            public int SavedSpeedPercent() => Percent;

            public bool SavedFullSpeed() => Full;

            public void SaveSpeed(int percent, bool fullSpeed)
            {
                Percent = percent;
                Full = fullSpeed;
            }
        }

        /// <summary>A command context that keeps what was written.</summary>
        private sealed class RecordingContext : ICommandContext
        {
            private readonly RecordingSink _sink = new RecordingSink();

            public event ContextChanged? HostChanged;

            public string Text => _sink.Text.ToString();

            public string Errors => _sink.Errors.ToString();

            public object? Host => null;

            public ICommandOutputSink Output => _sink;

            public System.Collections.Generic.IDictionary<string, object?> State { get; } = new System.Collections.Generic.Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NullServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            private sealed class NullServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        /// <summary>An output sink that keeps the text.</summary>
        private sealed class RecordingSink : ICommandOutputSink
        {
            public System.Text.StringBuilder Text { get; } = new System.Text.StringBuilder();

            public System.Text.StringBuilder Errors { get; } = new System.Text.StringBuilder();

            public void WriteText(string text) { Text.Append(text); }

            public void WriteLine(string line) { Text.AppendLine(line); }

            public void WriteError(string message) { Errors.AppendLine(message); }

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
