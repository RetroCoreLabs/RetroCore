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
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The settings commands in the window app go through its in-memory settings
    /// (<see cref="WindowAppSettingsStore"/>), so the window's next save keeps what they change.
    /// Every test uses its own temporary config folder. The speed is only read here: saving it
    /// writes the preferences file of the real home, which a test must not touch.
    /// </summary>
    [TestFixture]
    public class WindowAppSettingsStoreTests
    {
        /// <summary>Throwaway config root, so a test never touches the real one.</summary>
        private string _root = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "retrocore-storetests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
            catch (IOException) { }
        }

        [Test]
        public void SettingsFavourite_ChangesTheWindowsOwnList()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);
            config.RecordMachineUsed("zx48");
            config.SetLastMachine("zx48");
            AppSettingsCommandModule module = new AppSettingsCommandModule(new WindowAppSettingsStore(config, ThemeManager.Instance));
            Context ctx = new Context();

            module.Favourite("c64", ctx);
            module.Show(ctx);

            Assert.That(config.IsFavouriteMachine("c64"), Is.True, "the star is in the window's in-memory config");
            Assert.That(new RetroCoreConfigService(_root).IsFavouriteMachine("c64"), Is.True, "and saved, as the gallery's star is");
            Assert.That(ctx.Text, Does.Contain("Machine used last: zx48").And.Contain("Favourites: c64").And.Contain("Recent: zx48"));
        }

        [Test]
        public void TheSavedSpeed_IsTheWindowsPreference()
        {
            WindowAppSettingsStore store = new WindowAppSettingsStore(new RetroCoreConfigService(_root), ThemeManager.Instance);

            Assert.That(store.SavedSpeedPercent(), Is.EqualTo(RetroCore.Machines.Base.MachineBase.ClampSpeedPercent(ThemeManager.Instance.SpeedPercent)));
            Assert.That(store.SavedFullSpeed(), Is.EqualTo(ThemeManager.Instance.FullSpeed));
        }

        /// <summary>A command context that keeps what was written.</summary>
        private sealed class Context : ICommandContext
        {
            private readonly Sink _sink = new Sink();

            public event ContextChanged? HostChanged;

            public string Text => _sink.Text.ToString();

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
        private sealed class Sink : ICommandOutputSink
        {
            public System.Text.StringBuilder Text { get; } = new System.Text.StringBuilder();

            public void WriteText(string text) { Text.Append(text); }

            public void WriteLine(string text) { Text.AppendLine(text); }

            public void WriteError(string message) { Text.AppendLine(message); }

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
