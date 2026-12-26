//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// Tests the byte-stream <see cref="CharacterDeviceManager"/> — device registration,
    /// transport attach/detach bookkeeping, and lifecycle. Uses the real
    /// <see cref="MachineConsole"/> port and a tiny fake transport.
    /// </summary>
    [TestFixture]
    public class CharacterDeviceManagerTests
    {
        [Test]
        public void RegisterDevice_IsIdempotentByName()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole a = new MachineConsole("serial0", ConsoleKind.Serial);
            MachineConsole dup = new MachineConsole("serial0", ConsoleKind.Serial);

            mgr.RegisterDevice(a);
            mgr.RegisterDevice(a);     // same instance
            mgr.RegisterDevice(dup);   // same name, different instance

            Assert.That(mgr.Devices.Count, Is.EqualTo(1), "re-registering the same name must be a no-op");
            Assert.That(mgr.FindDevice("SERIAL0"), Is.SameAs(a), "lookup is case-insensitive");
            Assert.That(mgr.FindDevice("nope"), Is.Null);
        }

        [Test]
        public void Attach_AttachesTransportToDevice_AndTracksIt()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole port = new MachineConsole("ttya", ConsoleKind.Serial);
            mgr.RegisterDevice(port);
            FakeTransport t = new FakeTransport();

            bool ok = mgr.Attach("ttya", t, "tcp:listen:2323");

            Assert.That(ok, Is.True);
            Assert.That(t.AttachedTo, Is.SameAs(port), "the transport must be attached to the named port");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Device, Is.SameAs(port));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(t));
            Assert.That(mgr.AttachedTransports[0].Spec, Is.EqualTo("tcp:listen:2323"));
        }

        [Test]
        public void Attach_UnknownDevice_ReturnsFalse_AndDoesNotAttach()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            FakeTransport t = new FakeTransport();

            bool ok = mgr.Attach("missing", t, "null");

            Assert.That(ok, Is.False);
            Assert.That(t.AttachedTo, Is.Null, "a transport must not be attached to a non-existent device");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
        }

        [Test]
        public void Attach_PortThatAlreadyHasATransport_IsRefused_AndTheFirstStays()
        {
            // Two transports on one port send every typed byte to both hosts and mix both hosts'
            // output on one screen (seen 2026-12-11: a TDV 2200 on nd100x showed every character
            // twice and lost 1231 bytes). A second attach is refused and names what is there.
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole port = new MachineConsole("serial0", ConsoleKind.Serial);
            mgr.RegisterDevice(port);
            FakeTransport first = new FakeTransport();
            FakeTransport second = new FakeTransport();
            mgr.Attach("serial0", first, "tcp:client:127.0.0.1:9000:raw");

            System.InvalidOperationException? ex = Assert.Throws<System.InvalidOperationException>(
                () => mgr.Attach("SERIAL0", second, "tcp:client:127.0.0.1:9000:raw"));

            Assert.That(ex!.Message, Does.Contain("serial0"), "the message names the port");
            Assert.That(ex.Message, Does.Contain("tcp:client:127.0.0.1:9000:raw"), "the message names the connection already there");
            Assert.That(ex.Message, Does.Contain("console.detach serial0"), "the message says how to free the port");
            Assert.That(second.AttachedTo, Is.Null, "the refused transport is never attached");
            Assert.That(first.Detached, Is.False, "the first transport is untouched");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(first));
        }

        [Test]
        public void Attach_AfterDetach_IsAllowedAgain()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole port = new MachineConsole("serial0", ConsoleKind.Serial);
            mgr.RegisterDevice(port);
            mgr.Attach("serial0", new FakeTransport(), "x");
            mgr.Detach("serial0");
            FakeTransport again = new FakeTransport();

            bool ok = mgr.Attach("serial0", again, "y");

            Assert.That(ok, Is.True);
            Assert.That(again.AttachedTo, Is.SameAs(port));
        }

        [Test]
        public void Detach_ByDevice_DetachesAndRemoves_ThatDeviceOnly()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole a = new MachineConsole("ttya", ConsoleKind.Serial);
            MachineConsole b = new MachineConsole("ttyb", ConsoleKind.Serial);
            mgr.RegisterDevice(a);
            mgr.RegisterDevice(b);
            FakeTransport ta = new FakeTransport();
            FakeTransport tb = new FakeTransport();
            mgr.Attach("ttya", ta, "tcp:listen:2323");
            mgr.Attach("ttyb", tb, "stdio");

            int n = mgr.Detach("ttya");

            Assert.That(n, Is.EqualTo(1), "the one transport on ttya detaches");
            Assert.That(ta.Detached, Is.True);
            Assert.That(tb.Detached, Is.False, "ttyb's transport is untouched");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(tb));
        }

        [Test]
        public void Detach_Null_DetachesEverything()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("ttya", ConsoleKind.Serial));
            mgr.RegisterDevice(new MachineConsole("ttyb", ConsoleKind.Serial));
            FakeTransport t1 = new FakeTransport();
            FakeTransport t2 = new FakeTransport();
            mgr.Attach("ttya", t1, "x");
            mgr.Attach("ttyb", t2, "y");

            int n = mgr.Detach(null);

            Assert.That(n, Is.EqualTo(2));
            Assert.That(t1.Detached, Is.True);
            Assert.That(t2.Detached, Is.True);
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
        }

        [Test]
        public void UnregisterDevice_DetachesItsTransports_ThenRemoves()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole a = new MachineConsole("tape", ConsoleKind.Serial);
            mgr.RegisterDevice(a);
            FakeTransport t = new FakeTransport();
            mgr.Attach("tape", t, "file:game.tap");

            bool removed = mgr.UnregisterDevice("TAPE");

            Assert.That(removed, Is.True);
            Assert.That(t.Detached, Is.True, "unregistering a device tears down its transports first");
            Assert.That(mgr.Devices.Count, Is.EqualTo(0));
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
            Assert.That(mgr.UnregisterDevice("tape"), Is.False, "second unregister returns false");
        }

        // Minimal IConsoleTransport that records attach/detach without any real I/O.
        [Test]
        public void Attach_RaisesOnTransportAttached_BeforeTheTransportOpens_AndDetach_RaisesAfter()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            MachineConsole port = new MachineConsole("serial0", ConsoleKind.Serial);
            mgr.RegisterDevice(port);
            FakeTransport t = new FakeTransport();
            IMachineConsole? attachedDevice = null;
            IConsoleTransport? attachedTransport = null;
            bool attachedBeforeOpen = false;
            IConsoleTransport? detachedTransport = null;
            bool detachedAfterClose = false;
            mgr.OnTransportAttached += (device, transport) =>
            {
                attachedDevice = device;
                attachedTransport = transport;
                attachedBeforeOpen = t.AttachedTo == null;
            };
            mgr.OnTransportDetached += (device, transport) =>
            {
                detachedTransport = transport;
                detachedAfterClose = t.Detached;
            };

            mgr.Attach("serial0", t, "fake");
            Assert.That(attachedDevice, Is.SameAs(port));
            Assert.That(attachedTransport, Is.SameAs(t));
            Assert.That(attachedBeforeOpen, Is.True, "the attached event comes first, so a subscriber can hook OnStateChanged before the transport opens");

            mgr.DetachTransport(t);
            Assert.That(detachedTransport, Is.SameAs(t));
            Assert.That(detachedAfterClose, Is.True, "the detached event comes after the transport closed");

            FakeTransport t2 = new FakeTransport();
            mgr.Attach("serial0", t2, "fake");
            detachedTransport = null;
            mgr.Detach(null);
            Assert.That(detachedTransport, Is.SameAs(t2), "detach-all raises it too");
        }

        /// <summary>
        /// A connection a machine setting asks for before any host has supplied a builder is kept,
        /// and made the moment the builder arrives.
        /// </summary>
        [Test]
        public void SetConnection_BeforeTheBuilder_IsMadeWhenTheBuilderArrives()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            List<string> built = new List<string>();

            mgr.SetConnection("tty0", "tcp:server:2323");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0), "no builder yet: nothing can be made");

            mgr.TransportBuilder = spec => { built.Add(spec); return new FakeTransport(); };

            Assert.That(built, Is.EqualTo(new[] { "tcp:server:2323" }));
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Spec, Is.EqualTo("tcp:server:2323"));
            Assert.That(mgr.ConnectionOf("TTY0"), Is.EqualTo("tcp:server:2323"));
        }

        /// <summary>
        /// A setting for a device not registered yet waits for the device.
        /// </summary>
        [Test]
        public void SetConnection_BeforeTheDevice_IsMadeWhenTheDeviceIsRegistered()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.TransportBuilder = spec => new FakeTransport();

            mgr.SetConnection("tty2", "modem");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));

            MachineConsole port = new MachineConsole("tty2", ConsoleKind.Serial);
            mgr.RegisterDevice(port);

            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Device, Is.SameAs(port));
        }

        /// <summary>
        /// A new setting replaces the transport the old setting made, and an empty setting
        /// removes it.
        /// </summary>
        [Test]
        public void SetConnection_Again_ReplacesTheTransportTheSettingMade()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            List<FakeTransport> made = new List<FakeTransport>();
            mgr.TransportBuilder = spec => { FakeTransport t = new FakeTransport(); made.Add(t); return t; };

            mgr.SetConnection("tty0", "tcp:server:2323");
            mgr.SetConnection("tty0", "tcp:client:bbs.example:23");

            Assert.That(made.Count, Is.EqualTo(2));
            Assert.That(made[0].Detached, Is.True, "the first setting's transport goes");
            Assert.That(made[1].Detached, Is.False);
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(made[1]));

            mgr.SetConnection("tty0", string.Empty);
            Assert.That(made[1].Detached, Is.True, "an empty setting removes the setting's transport");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// One connection per port: while a transport attached by hand is on the port, a setting
        /// makes no second one (it is refused, said in the log) and the hand-attached one stays.
        /// </summary>
        [Test]
        public void SetConnection_WhileAHandAttachedTransportIsOn_MakesNoSecondOne()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            List<FakeTransport> made = new List<FakeTransport>();
            mgr.TransportBuilder = spec => { FakeTransport t = new FakeTransport(); made.Add(t); return t; };
            FakeTransport byHand = new FakeTransport();
            mgr.Attach("tty0", byHand, "file-write:log.txt");

            mgr.SetConnection("tty0", "tcp:server:2323");

            Assert.That(made.Count, Is.EqualTo(1));
            Assert.That(made[0].AttachedTo, Is.Null, "the setting's transport is never attached");
            Assert.That(byHand.Detached, Is.False, "the hand-attached transport stays");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(byHand));
        }

        /// <summary>
        /// A posted attach (the shared serial server's path) to a port that already has a
        /// connection is refused on the machine thread without throwing, and the refused
        /// transport is closed.
        /// </summary>
        [Test]
        public void PostedAttach_ToAPortWithAConnection_IsRefused_AndClosed()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            FakeTransport first = new FakeTransport();
            FakeTransport second = new FakeTransport();
            mgr.Attach("tty0", first, "tcp:server:2323");

            mgr.PostAttach("tty0", second, "shared-telnet");
            int done = mgr.ApplyPosted();

            Assert.That(done, Is.EqualTo(1));
            Assert.That(second.AttachedTo, Is.Null);
            Assert.That(second.Detached, Is.True, "the refused transport is closed");
            Assert.That(first.Detached, Is.False);
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// Taking the builder away (the host detached the machine) makes no new connection.
        /// </summary>
        [Test]
        public void TransportBuilder_SetToNull_MakesNothing()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            mgr.TransportBuilder = null;

            mgr.SetConnection("tty0", "modem");

            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// A device set to <c>shared</c> is offered by the shared serial server: the manager builds
        /// no transport for it (the server attaches one when a client picks the port), and says so
        /// through <see cref="CharacterDeviceManager.IsShared"/>.
        /// </summary>
        [Test]
        public void SetConnection_Shared_BuildsNothing_AndMarksTheDeviceShared()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            mgr.RegisterDevice(new MachineConsole("tty1", ConsoleKind.Serial));
            List<string> built = new List<string>();
            mgr.TransportBuilder = spec => { built.Add(spec); return new FakeTransport(); };

            mgr.SetConnection("tty0", CharacterDeviceManager.SharedSpec);

            Assert.That(built, Is.Empty, "shared is not a transport the host builds");
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(0));
            Assert.That(mgr.IsShared("TTY0"), Is.True);
            Assert.That(mgr.IsShared("tty1"), Is.False, "a port with no setting is not shared");
        }

        /// <summary>
        /// An attach or detach asked from another thread is not done there: it waits until the
        /// machine thread calls <see cref="CharacterDeviceManager.ApplyPosted"/> (through
        /// <c>MachineBase.DrainConsoleInput</c>), and requests are carried out in the order asked.
        /// </summary>
        [Test]
        public void PostedAttachAndDetach_WaitForTheMachineThread_AndKeepTheirOrder()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            FakeTransport first = new FakeTransport();
            FakeTransport second = new FakeTransport();

            System.Threading.Thread other = new System.Threading.Thread(() =>
            {
                mgr.PostAttach("tty0", first, "shared-telnet");
                mgr.PostDetach(first);
                mgr.PostAttach("tty0", second, "shared-telnet");
            });
            other.Start();
            other.Join();

            Assert.That(first.AttachedTo, Is.Null, "nothing is done on the asking thread");
            // Since 2026-11-18 a waiting request counts for IsBusy: the second attach is waiting,
            // so the port is already taken for any other client (it was "free" before).
            Assert.That(mgr.IsBusy("tty0"), Is.True);

            Assert.That(mgr.ApplyPosted(), Is.EqualTo(3));

            Assert.That(first.Detached, Is.True, "the detach asked before the second attach was done before it");
            Assert.That(second.AttachedTo, Is.Not.Null);
            Assert.That(mgr.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(mgr.AttachedTransports[0].Transport, Is.SameAs(second));
            Assert.That(mgr.ApplyPosted(), Is.EqualTo(0), "each request is done once");
        }

        /// <summary>
        /// A port being left is free from the moment the detach is asked for, at every point while
        /// the machine thread carries it out, and a waiting attach takes the port at once. Before
        /// 2026-11-18 a port being left counted as busy for a moment (the request was off the queue
        /// but the port still attached), and a shared-server client that picked the port it had
        /// just left was told "busy - in use on this computer" about one run in two.
        /// </summary>
        [Test]
        public void IsBusy_CountsWaitingRequests_AndAPortBeingLeftIsNeverBusy()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            FakeTransport client = new FakeTransport();

            mgr.PostAttach("tty0", client, "shared-telnet");
            Assert.That(mgr.IsBusy("tty0"), Is.True, "an attach asked for takes the port at once");
            mgr.ApplyPosted();
            Assert.That(mgr.IsBusy("tty0"), Is.True);

            bool busyWhileDetaching = true;
            client.OnDetach = () => busyWhileDetaching = mgr.IsBusy("tty0");
            mgr.PostDetach(client);
            Assert.That(mgr.IsBusy("tty0"), Is.False, "a detach asked for frees the port at once");
            mgr.ApplyPosted();
            Assert.That(client.Detached, Is.True);
            Assert.That(busyWhileDetaching, Is.False, "not busy while the machine thread is detaching it");
            Assert.That(mgr.IsBusy("tty0"), Is.False);

            FakeTransport quick = new FakeTransport();
            mgr.PostAttach("tty0", quick, "shared-telnet");
            mgr.PostDetach(quick);
            Assert.That(mgr.IsBusy("tty0"), Is.False, "an attach with its detach waiting after it does not count");
            mgr.ApplyPosted();
        }

        private delegate void FakeDetachSeen();

        private sealed class FakeTransport : IConsoleTransport
        {
            public IMachineConsole? AttachedTo;
            public bool Detached;
            public FakeDetachSeen? OnDetach;

            public string Name => "fake";
            public ConsoleTransportState State => ConsoleTransportState.Open;
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }

            public void Attach(IMachineConsole console) => AttachedTo = console;
            public void Detach() { OnDetach?.Invoke(); Detached = true; AttachedTo = null; }
        }
    }
}
