//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the Script Editor window: a missing file opens empty and says so, the template goes in
    /// at the caret, Save writes the file and clears the dirty star, Reload throws away edits, and
    /// "Save and run" saves first and then hands the path to the runner.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ScriptEditorWindowTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void MakeATempFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-script-editor-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void RemoveTheTempFolder()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        private string ScriptPath()
        {
            return Path.Combine(_folder, "Machines", "Test", "startup.cli");
        }

        [AvaloniaTest]
        public void MissingFile_OpensEmpty_TemplateGoesIn_SaveWritesIt()
        {
            string path = ScriptPath();
            ScriptEditorWindow window = new ScriptEditorWindow(path, "# template line\n", "Test machine", null);
            try
            {
                window.Show();
                Assert.That(window.Text, Is.Empty);
                Assert.That(window.IsDirty, Is.False);
                Assert.That(window.StatusText, Does.StartWith("New script"));
                Assert.That(LogicalTreeSearch.FindText(window, path), Is.Not.Null, "the path is shown");

                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Insert template")[0]);
                Assert.That(window.Text, Is.EqualTo("# template line\n"));
                Assert.That(window.IsDirty, Is.True);
                Assert.That(window.Title, Does.EndWith("*"));

                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Save")[0]);
                Assert.That(File.ReadAllText(path), Is.EqualTo("# template line\n"), "the folder was created and the file written");
                Assert.That(window.IsDirty, Is.False);
                Assert.That(window.Title, Does.Not.EndWith("*"));
                Assert.That(window.StatusText, Is.EqualTo("Saved."));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void Reload_ThrowsAwayEdits()
        {
            string path = ScriptPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "echo on disk");

            ScriptEditorWindow window = new ScriptEditorWindow(path, string.Empty, "Test machine", null);
            try
            {
                window.Show();
                Assert.That(window.Text, Is.EqualTo("echo on disk"));

                window.Text = "echo edited";
                Assert.That(window.IsDirty, Is.True);

                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Reload")[0]);
                Assert.That(window.Text, Is.EqualTo("echo on disk"));
                Assert.That(window.IsDirty, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void SaveAndRun_SavesFirst_ThenRunsThePath()
        {
            string path = ScriptPath();
            List<string> ran = new List<string>();
            string contentWhenRun = string.Empty;
            ScriptEditorWindow.ScriptRunner runner = p =>
            {
                ran.Add(p);
                contentWhenRun = File.ReadAllText(p);
                return true;
            };

            ScriptEditorWindow window = new ScriptEditorWindow(path, string.Empty, "Test machine", runner);
            try
            {
                window.Show();
                window.Text = "echo hello";
                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Save and run")[0]);

                Assert.That(ran, Is.EqualTo(new[] { path }));
                Assert.That(contentWhenRun, Is.EqualTo("echo hello"), "the file was on disk before the runner saw it");
                Assert.That(window.StatusText, Is.EqualTo("Saved and ran."));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void WithoutARunner_SaveAndRunIsDisabled()
        {
            ScriptEditorWindow window = new ScriptEditorWindow(ScriptPath(), string.Empty, "Test machine", null);
            try
            {
                window.Show();
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Save and run")[0].IsEnabled, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Raises the click of <paramref name="button"/> the way a user press does.
        /// </summary>
        /// <param name="button">
        /// The button to click.
        /// </param>
        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
