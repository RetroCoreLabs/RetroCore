//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    [TestFixture]
    public sealed class MachineSessionTests
    {
        private static MachineCatalogueEntry MakeEntry(string id)
            => new MachineCatalogueEntry
            {
                Id = id,
                DisplayName = id,
                AssemblyPath = @"C:\fake\" + id + ".dll",
                MachineTypeFullName = "Fake." + id,
            };

        [Test]
        public void Attach_Sets_Current_And_Fires_OnAttached()
        {
            object machine = new object();
            MachineSession session = new MachineSession(factory: _ => machine);
            List<MachineCatalogueEntry?> attached = new List<MachineCatalogueEntry?>();
            session.OnAttached += (m, e) => attached.Add(e);

            MachineCatalogueEntry entry = MakeEntry("alpha");
            session.Attach(entry);

            Assert.That(session.Current, Is.SameAs(machine));
            Assert.That(session.CurrentEntry, Is.SameAs(entry));
            Assert.That(session.IsAttached, Is.True);
            Assert.That(attached, Has.Count.EqualTo(1));
            Assert.That(attached[0]!.Id, Is.EqualTo("alpha"));
        }

        [Test]
        public void Attach_When_Already_Attached_Throws()
        {
            MachineSession session = new MachineSession(factory: _ => new object());
            session.Attach(MakeEntry("alpha"));

            Assert.Throws<InvalidOperationException>(() => session.Attach(MakeEntry("beta")));
        }

        [Test]
        public void Detach_Clears_Current_And_Fires_OnDetached()
        {
            object machine = new object();
            bool shutdownCalled = false;
            MachineSession session = new MachineSession(
                factory: _ => machine,
                shutdown: m => shutdownCalled = m == machine);

            List<object> detached = new List<object>();
            session.OnDetached += (m, e) => detached.Add(m);

            session.Attach(MakeEntry("alpha"));
            session.Detach();

            Assert.That(session.Current, Is.Null);
            Assert.That(session.CurrentEntry, Is.Null);
            Assert.That(session.IsAttached, Is.False);
            Assert.That(shutdownCalled, Is.True, "Shutdown hook must run before the reference is released");
            Assert.That(detached, Has.Count.EqualTo(1));
        }

        [Test]
        public void Detach_When_Nothing_Attached_Is_A_Noop()
        {
            MachineSession session = new MachineSession();
            int fires = 0;
            session.OnDetached += (_, _) => fires++;

            session.Detach();

            Assert.That(fires, Is.EqualTo(0));
            Assert.That(session.Current, Is.Null);
        }

        [Test]
        public void Switch_Fires_Detached_Then_Attached_With_New_Machine_Visible()
        {
            object oldMachine = new object();
            object newMachine = new object();
            int call = 0;
            MachineSession session = new MachineSession(
                factory: _ =>
                {
                    call++;
                    return call == 1 ? oldMachine : newMachine;
                });

            List<string> events = new List<string>();
            // During the Detached callback, Current should already be the NEW machine
            // (that's the atomic-swap guarantee).
            session.OnDetached += (m, e) =>
            {
                events.Add("detach:" + (m == oldMachine ? "old" : "other"));
                events.Add("current-at-detach:" + (session.Current == newMachine ? "new" : (session.Current == null ? "null" : "other")));
            };
            session.OnAttached += (m, e) =>
            {
                events.Add("attach:" + (m == newMachine ? "new" : (m == oldMachine ? "old" : "other")));
            };

            session.Attach(MakeEntry("alpha"));
            events.Clear();

            session.Switch(MakeEntry("beta"));

            Assert.That(events, Is.EqualTo(new[]
            {
                "detach:old",
                "current-at-detach:new",
                "attach:new",
            }), "Switch must fire detach(old) then attach(new) with Current already pointing at the new machine");
            Assert.That(session.Current, Is.SameAs(newMachine));
            Assert.That(session.CurrentEntry!.Id, Is.EqualTo("beta"));
        }

        [Test]
        public void Switch_With_No_Previous_Machine_Only_Fires_Attached()
        {
            object machine = new object();
            MachineSession session = new MachineSession(factory: _ => machine);

            int detachCount = 0;
            int attachCount = 0;
            session.OnDetached += (_, _) => detachCount++;
            session.OnAttached += (_, _) => attachCount++;

            session.Switch(MakeEntry("alpha"));

            Assert.That(detachCount, Is.EqualTo(0), "No prior machine → no detach");
            Assert.That(attachCount, Is.EqualTo(1));
            Assert.That(session.Current, Is.SameAs(machine));
        }
    }
}
