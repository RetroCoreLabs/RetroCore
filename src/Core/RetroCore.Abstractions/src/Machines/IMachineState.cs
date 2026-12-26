//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Sink a machine writes its persisted settings into. The machine owns the
    /// schema (the keys and their meaning); the host owns the file. Keys are
    /// dotted strings the machine chooses, for example <c>iec.8 = lle1571</c>.
    /// </summary>
    /// <remarks>
    /// This deliberately carries only string key/value pairs — the smallest
    /// surface that round-trips through a host config file (JSON, ini, …)
    /// without the machine depending on any serializer. A machine that needs
    /// structured data encodes it into the string itself.
    /// </remarks>
    public interface IMachineStateWriter
    {
        /// <summary>
        /// Store <paramref name="value"/> under <paramref name="key"/>. Writing
        /// the same key twice overwrites the earlier value.
        /// </summary>
        /// <param name="key">Machine-chosen dotted key, for example <c>iec.8</c>.</param>
        /// <param name="value">The value to persist.</param>
        void Write(string key, string value);
    }

    /// <summary>
    /// Source a machine reads its persisted settings back from at construction /
    /// restore time. The counterpart of <see cref="IMachineStateWriter"/>.
    /// </summary>
    public interface IMachineStateReader
    {
        /// <summary>
        /// Try to read the value stored under <paramref name="key"/>.
        /// </summary>
        /// <param name="key">The key the machine previously wrote.</param>
        /// <param name="value">Receives the stored value when present.</param>
        /// <returns><c>true</c> when the key exists.</returns>
        bool TryRead(string key, out string value);

        /// <summary>All keys currently present, so a machine can enumerate a family such as <c>iec.*</c>.</summary>
        IReadOnlyCollection<string> Keys { get; }
    }

    /// <summary>
    /// A simple dictionary-backed <see cref="IMachineStateWriter"/> and
    /// <see cref="IMachineStateReader"/>. Hosts use it to bridge a machine's
    /// persisted state to/from their own config store.
    /// </summary>
    /// <remarks>
    /// The host builds one from the saved blob, hands it to the machine as a
    /// reader; and hands an empty one to the machine as a writer, then copies
    /// <see cref="Values"/> back into the config file. No allocation on the hot
    /// path — this is construction/save-time only.
    /// </remarks>
    public sealed class DictionaryMachineState : IMachineStateWriter, IMachineStateReader
    {
        private readonly Dictionary<string, string> _values;

        /// <summary>Create an empty state store (used as a write target).</summary>
        public DictionaryMachineState()
        {
            _values = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Create a state store seeded from an existing map (used as a read source).</summary>
        /// <param name="seed">Initial key/value pairs, copied in. <c>null</c> yields an empty store.</param>
        public DictionaryMachineState(IReadOnlyDictionary<string, string>? seed)
            : this()
        {
            if (seed != null)
            {
                // No foreach (house rule) — drive the enumerator explicitly.
                IEnumerator<KeyValuePair<string, string>> e = seed.GetEnumerator();
                while (e.MoveNext())
                {
                    _values[e.Current.Key] = e.Current.Value;
                }
            }
        }

        /// <summary>The backing map, for the host to persist after a write pass.</summary>
        public IReadOnlyDictionary<string, string> Values => _values;

        /// <summary>Whether any value has been written.</summary>
        public bool HasValues => _values.Count > 0;

        /// <inheritdoc/>
        public void Write(string key, string value)
        {
            _values[key] = value;
        }

        /// <inheritdoc/>
        public bool TryRead(string key, out string value)
        {
            return _values.TryGetValue(key, out value!);
        }

        /// <inheritdoc/>
        public IReadOnlyCollection<string> Keys => _values.Keys;
    }
}
