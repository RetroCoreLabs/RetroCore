//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using NUnit.Framework;

using RetroCore.Common;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The licences of the work of others are inside the program, and its window shows them.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class LicencesWindowTests
    {
        /// <summary>Every part that holds ported code or a library is found, also one no machine has loaded.</summary>
        [Test]
        public void TheProgram_CarriesTheNoticesOfItsParts()
        {
            string[] wanted =
            {
                ".NET", "RetroCore", "RetroCore.Buses.NDBus", "RetroCore.Buses.SCSI", "RetroCore.Chips.Apple", "RetroCore.Chips.GeneralInstruments",
                "RetroCore.Chips.MOS", "RetroCore.Chips.Motorola", "RetroCore.Chips.Ncr", "RetroCore.Chips.Zilog", "RetroCore.Common.SoftFloat",
                "RetroCore.CPU.MC68K", "RetroCore.CPU.ND100", "RetroCore.Devices.SCSI", "RetroCore.Machines.AppleII", "RetroCore.Machines.Base",
                "RetroCore.Machines.Coco", "Skia and HarfBuzz",
            };

            Assert.That(RetroCore.Hosting.Machines.Bootstrap.CliIntegrationBootstrap.LoadBundledAssemblies(typeof(App).Assembly), Is.Zero);
            ThirdPartyNotice[] notices = ThirdPartyNotices.FindAll();
            List<string> titles = new List<string>();
            for (int i = 0; i < notices.Length; i++)
            {
                titles.Add(notices[i].Title);
                Assert.That(notices[i].Text, Has.Length.GreaterThan(400), notices[i].Title);
            }

            Assert.That(titles, Is.SupersetOf(wanted));
        }

        /// <summary>A library added to the program needs its licence in the list.</summary>
        [Test]
        public void EveryLibraryOfTheProgram_IsInItsNotices()
        {
            string folder = TestContext.CurrentContext.TestDirectory;
            string notices = Array.Find(ThirdPartyNotices.FindAll(), n => n.Title == "RetroCore")!.Text;
            using JsonDocument parts = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "RetroCore.deps.json")));
            List<string> without = new List<string>();
            int packages = 0;
            string target = parts.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
            JsonElement libraries = parts.RootElement.GetProperty("libraries");
            foreach (JsonProperty library in parts.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject())
            {
                if (libraries.GetProperty(library.Name).GetProperty("type").GetString() != "package") continue;
                // A package with no file in the program is a tool of the build.
                if (!library.Value.TryGetProperty("runtime", out _) && !library.Value.TryGetProperty("runtimeTargets", out _) && !library.Value.TryGetProperty("native", out _)) continue;
                packages++;
                string name = library.Name.Substring(0, library.Name.IndexOf('/'));
                // Ours, under the same licence as the program; and the parts of System.IO.Ports for each system.
                if (name.StartsWith("RetroIO.", StringComparison.Ordinal) || name.StartsWith("RetroFrame.", StringComparison.Ordinal)) continue;
                if (name.StartsWith("runtime.", StringComparison.Ordinal) && name.EndsWith(".System.IO.Ports", StringComparison.Ordinal)) continue;
                if (!System.Text.RegularExpressions.Regex.IsMatch(notices, @"(?<![\w.])" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?![\w.])")) without.Add(name);
            }

            Assert.That(packages, Is.GreaterThan(30), "precondition: the libraries were found");
            Assert.That(without, Is.Empty, "add these to THIRD-PARTY-NOTICES.txt of the program");
        }

        /// <summary>The window shows the text of the part chosen; Esc closes it.</summary>
        [AvaloniaTest]
        public void TheWindow_ShowsTheTextOfThePartChosen()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreLicences");
            MainWindow window = new MainWindow((string?)null);
            window.Show();
            try
            {
                window.OpenLicences();
                Pump();
                LicencesWindow licences = window.LicencesWindowForTests!;
                ListBox list = licences.FindDescendantOfType<ListBox>()!;
                list.SelectedItem = "RetroCore.Buses.SCSI";
                Pump();
                Assert.That(licences.StateText, Is.EqualTo("RetroCore.Buses.SCSI"));
                Assert.That(Text(licences).IsEffectivelyVisible, Is.True);
                Assert.That(Text(licences).Text, Does.Contain("Copyright Olivier Galibert"));

                window.OpenLicences();
                Assert.That(window.LicencesWindowForTests, Is.SameAs(licences), "one window");
                string? folder = Environment.GetEnvironmentVariable("RETROCORE_HELP_PICTURES");
                if (folder != null)
                {
                    using global::Avalonia.Media.Imaging.WriteableBitmap? picture = licences.CaptureRenderedFrame();
                    picture!.Save(Path.Combine(folder, "licences.png"));
                }

                licences.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Pump();
                Assert.That(window.LicencesWindowForTests, Is.Null);
            }
            finally
            {
                window.Close();
                Pump();
            }
        }

        private static SelectableTextBlock Text(LicencesWindow licences)
        {
            foreach (Visual visual in licences.GetVisualDescendants())
            {
                if (visual is SelectableTextBlock { Name: "LicencesText" } text) return text;
            }

            throw new InvalidOperationException("no text");
        }

        private static void Pump()
        {
            for (int i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }
    }
}
