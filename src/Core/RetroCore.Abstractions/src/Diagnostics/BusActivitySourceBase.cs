//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// The shared shape of an <see cref="IBusActivitySource"/>: a ring the bus pushes into from
    /// the emulation thread, a map the ring drains into on the viewer's thread. A bus package
    /// subclasses this, hooks and unhooks its bus events in <see cref="OnAttach"/> /
    /// <see cref="OnDetach"/>, and calls <see cref="Push"/> from the event handlers.
    /// </summary>
    public abstract class BusActivitySourceBase : IBusActivitySource
    {
        private readonly BusActivityRing _ring;
        private BusActivityMap? _map;

        /// <summary>Build the source.</summary>
        /// <param name="name">Picker name.</param>
        /// <param name="positionLabel">What a position is on this bus.</param>
        /// <param name="extent">Number of positions.</param>
        /// <param name="kinds">Kinds this bus records.</param>
        /// <param name="ringCapacity">Slots in the hand-off ring.</param>
        protected BusActivitySourceBase(string name, string positionLabel, ulong extent, BusActivityKind kinds, int ringCapacity = 4096)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            PositionLabel = positionLabel ?? throw new ArgumentNullException(nameof(positionLabel));
            Extent = extent == 0 ? 1 : extent;
            Kinds = kinds;
            _ring = new BusActivityRing(ringCapacity);
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string PositionLabel { get; }

        /// <inheritdoc/>
        public ulong Extent { get; }

        /// <inheritdoc/>
        public BusActivityKind Kinds { get; }

        /// <inheritdoc/>
        public bool IsAttached
        {
            get { return _map != null; }
        }

        /// <inheritdoc/>
        public virtual long Dropped
        {
            get { return _ring.Dropped; }
        }

        /// <summary>The map being filled, or null when detached.</summary>
        protected BusActivityMap? Map
        {
            get { return _map; }
        }

        /// <inheritdoc/>
        public void Attach(BusActivityMap map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (_map != null) Detach();
            _map = map;
            _ring.Clear();
            OnAttach();
        }

        /// <inheritdoc/>
        public void Detach()
        {
            if (_map == null) return;
            OnDetach();
            _map = null;
            _ring.Clear();
        }

        /// <inheritdoc/>
        public virtual int Pump(IBusActivityRecentSink? recent)
        {
            BusActivityMap? map = _map;
            if (map == null) return 0;
            return _ring.Drain(map, recent);
        }

        /// <inheritdoc/>
        public virtual string DescribePosition(ulong position)
        {
            return "0x" + position.ToString("X", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public virtual string DescribeSample(BusActivitySample sample)
        {
            return BusActivityKinds.NameOf(sample.Kind) + " " + DescribePosition(sample.Position)
                + " = 0x" + sample.Value.ToString("X", CultureInfo.InvariantCulture);
        }

        /// <summary>Hook the bus events. Called on the viewer's thread with <see cref="Map"/> set.</summary>
        protected abstract void OnAttach();

        /// <summary>Unhook the bus events. Called on the viewer's thread before <see cref="Map"/> is cleared.</summary>
        protected abstract void OnDetach();

        /// <summary>Queue one event. Emulation thread. Never blocks, never allocates.</summary>
        /// <param name="position">Where on the bus.</param>
        /// <param name="kind">What happened.</param>
        /// <param name="value">A value carried with the event.</param>
        protected void Push(ulong position, BusActivityKind kind, uint value)
        {
            _ring.Push(position, kind, value);
        }
    }
}
