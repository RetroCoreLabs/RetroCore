//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Machines.OperatorPanel;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The System/370 keys and load lamp on the shared operator panel, listed and pressed through
    /// the command stack retrocore-cli and the window app both build (<see cref="CliIntegrationBootstrap"/>).
    /// </summary>
    [TestFixture]
    public class S370OperatorPanelTests
    {
        [Test]
        public void The_panel_describes_the_operator_keys_and_the_load_lamp()
        {
            using System370Machine m = new System370Machine();
            IReadOnlyList<OperatorPanelElement> panel = ((IOperatorPanelMachine)m).OperatorPanel;
            string[] keys = { "load", "start", "store-status", "interrupt", "restart", "request" };
            for (int i = 0; i < keys.Length; i++)
            {
                Assert.That(OperatorPanels.FindKey(m, keys[i]), Is.Not.Null, keys[i]);
            }

            OperatorKey request = OperatorPanels.FindKey(m, "request")!;
            Assert.That(request.TakesArgument, Is.True);
            Assert.That(request.ArgumentDefault!(), Is.EqualTo("009"), "the default console 3215 at 009");
            // The full panel (2026-12-02) has many lamps; the LOAD lamp is the one the strip shows.
            Assert.That(OperatorPanels.Find(m, "load-light"), Is.InstanceOf<OperatorLamp>());
            Assert.That(panel.Count, Is.GreaterThan(6));
        }

        [Test]
        public void Keys_are_listed_and_pressed_through_the_shared_command_stack()
        {
            Sink sink = new Sink();
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new Prompter() });
            r.Session.Attach(r.Catalogue.FindById("s370-generic")!);
            S370MachineBase m = (S370MachineBase)r.Context.Host!;
            try
            {
                Assert.That(r.Dispatcher.InvokeText("panel.keys", r.Context).Success, Is.True);
                string all = string.Join("\n", sink.Lines);
                Assert.That(all, Does.Contain("key  load").And.Contain("key  request <address>").And.Contain("lamp load-light  [LOAD]  off"));

                // Store status needs the stopped state; the key then stores general register 5 at 384 + 20.
                m.S370.CpuReset();
                m.S370.Registers.SetGeneral(5, 0x12345678);
                r.Dispatcher.InvokeText("panel.press store-status", r.Context);
                Assert.That(m.MainStorage[384 + 20], Is.EqualTo((byte)0x12), "the key reached the machine");
                Assert.That(sink.Lines[sink.Lines.Count - 1], Does.Contain("status stored"));

                r.Dispatcher.InvokeText("panel.press start", r.Context);
                Assert.That(m.S370.Stopped, Is.False, "the start key left the stopped state");

                // The load key with an IPL device that is not there: the lamp stays lit (GA22-7000-4 page 55).
                m.ConfigureFromArgs(new[] { "--ipl-device=190" });
                r.Dispatcher.InvokeText("panel.press load", r.Context);
                Assert.That(sink.Lines[sink.Lines.Count - 1], Does.Contain("not operational"));
                Assert.That(m.LoadIndicator, Is.True);
                sink.Lines.Clear();
                r.Dispatcher.InvokeText("panel.keys", r.Context);
                Assert.That(string.Join("\n", sink.Lines), Does.Contain("lamp load-light  [LOAD]  lit"));

                r.Dispatcher.InvokeText("panel.press request 01F", r.Context);
                Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("01F"));
                int errors = sink.Errors.Count;
                r.Dispatcher.InvokeText("panel.press request 009", r.Context);
                Assert.That(sink.Errors.Count, Is.EqualTo(errors), "the console at 009 takes the REQUEST key");
            }
            finally
            {
                m.Dispose();
            }
        }

        [Test]
        public void A_device_lists_its_keys_with_s370_button()
        {
            Sink sink = new Sink();
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new Prompter() });
            r.Session.Attach(r.Catalogue.FindById("s370-generic")!);
            S370MachineBase m = (S370MachineBase)r.Context.Host!;
            try
            {
                m.ConfigureFromArgs(new[] { "--device1=2540R:00C" });
                r.Dispatcher.InvokeText("s370.button 00C", r.Context);
                string all = string.Join("\n", sink.Lines);
                Assert.That(all, Does.Contain("ready").And.Contain("not-ready").And.Contain("eof"));
                sink.Lines.Clear();
                r.Dispatcher.InvokeText("s370.button 009", r.Context);
                Assert.That(string.Join("\n", sink.Lines), Does.Contain("request").And.Not.Contain("eof"));
                r.Dispatcher.InvokeText("s370.button 00C jam", r.Context);
                Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("no key named 'jam'"));
            }
            finally
            {
                m.Dispose();
            }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type _pin = typeof(System370Machine);
    }
}
