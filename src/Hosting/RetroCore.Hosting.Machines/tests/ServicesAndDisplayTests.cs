//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Display;
using RetroCore.Hosting.Machines.Services;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    [TestFixture]
    public sealed class RunnerServiceCollectionTests
    {
        private interface ISampleService { string Name { get; } }

        private sealed class SampleServiceImpl : ISampleService { public string Name => "sample"; }

        [Test]
        public void Add_And_Get_Roundtrip_Works()
        {
            RunnerServiceCollection svc = new RunnerServiceCollection();
            ISampleService impl = new SampleServiceImpl();

            svc.Add<ISampleService>(impl);

            Assert.That(svc.Get<ISampleService>(), Is.SameAs(impl));
            Assert.That(svc.GetService(typeof(ISampleService)), Is.SameAs(impl));
        }

        [Test]
        public void Get_Unknown_Returns_Null()
        {
            RunnerServiceCollection svc = new RunnerServiceCollection();

            Assert.That(svc.Get<ISampleService>(), Is.Null);
            Assert.That(svc.GetService(typeof(ISampleService)), Is.Null);
        }

        [Test]
        public void Add_Replaces_Existing_Registration()
        {
            RunnerServiceCollection svc = new RunnerServiceCollection();
            ISampleService first = new SampleServiceImpl();
            ISampleService second = new SampleServiceImpl();

            svc.Add<ISampleService>(first);
            svc.Add<ISampleService>(second);

            Assert.That(svc.Get<ISampleService>(), Is.SameAs(second));
        }

        [Test]
        public void Add_Null_Instance_Throws()
        {
            RunnerServiceCollection svc = new RunnerServiceCollection();

            Assert.Throws<ArgumentNullException>(() => svc.Add<ISampleService>(null!));
        }
    }

    [TestFixture]
    public sealed class NullDisplaySurfaceTests
    {
        [Test]
        public void IsAvailable_Is_False()
        {
            NullDisplaySurface s = new NullDisplaySurface();

            Assert.That(s.IsAvailable, Is.False);
            Assert.That(s.IsOpen, Is.False);
        }

        [Test]
        public void Open_Throws_With_Informative_Message()
        {
            NullDisplaySurface s = new NullDisplaySurface();

            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => s.Open(new object()))!;
            Assert.That(ex.Message, Does.Contain("No display surface"));
        }

        [Test]
        public void Close_Is_Safe_To_Call()
        {
            NullDisplaySurface s = new NullDisplaySurface();

            Assert.DoesNotThrow(() => s.Close());
        }

        [Test]
        public void Event_Subscribe_And_Unsubscribe_Are_Safe_Noops()
        {
            NullDisplaySurface s = new NullDisplaySurface();

            SurfaceOpened opened = (_, _) => { };
            SurfaceClosed closed = _ => { };

            Assert.DoesNotThrow(() =>
            {
                s.OnOpened += opened;
                s.OnOpened -= opened;
                s.OnClosed += closed;
                s.OnClosed -= closed;
            });
        }
    }
}
