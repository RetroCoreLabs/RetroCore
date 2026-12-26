//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Services
{
    /// <summary>
    /// Minimal dictionary-backed <see cref="IRunnerServiceCollection"/>. No
    /// scoping, no factories, no lifetimes — just a type-to-instance map the
    /// runners build at startup and hand to the command context.
    /// </summary>
    public sealed class RunnerServiceCollection : IRunnerServiceCollection
    {
        private readonly Dictionary<Type, object> _registry;

        /// <summary>Constructs an empty collection.</summary>
        public RunnerServiceCollection()
        {
            _registry = new Dictionary<Type, object>();
        }

        /// <inheritdoc/>
        public void Add<TService>(TService instance) where TService : class
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            _registry[typeof(TService)] = instance;
        }

        /// <summary>Registers <paramref name="instance"/> keyed by its runtime type AND every non-system interface that runtime type implements.</summary>
        /// <remarks>
        /// <para>
        /// Useful when the caller only has an <see cref="object"/> reference (e.g. bootstrap iterating over a
        /// heterogeneous <c>CliBootstrapOptions.ExtraServices</c> list). Registering under interfaces matters
        /// when a command-module ctor asks for an interface (<c>IMachineRunControl</c>) rather than the
        /// concrete class: without the interface key, the lookup misses and the module silently runs without
        /// the optional dependency.
        /// </para>
        /// <para>
        /// System interfaces from <c>System.*</c> (<c>IDisposable</c>, <c>IEquatable</c>, <c>IComparable</c>,
        /// etc.) are excluded — they are implementation details, not service contracts, and registering under
        /// them would clobber other services that also happen to implement them.
        /// </para>
        /// </remarks>
        /// <param name="instance">Service instance to register.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instance"/> is <see langword="null"/>.</exception>
        public void AddByRuntimeType(object instance)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            Type runtime = instance.GetType();
            _registry[runtime] = instance;
            Type[] interfaces = runtime.GetInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                Type iface = interfaces[i];
                string? ns = iface.Namespace;
                if (ns != null && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)))
                {
                    continue;
                }
                _registry[iface] = instance;
            }
        }

        /// <inheritdoc/>
        public TService? Get<TService>() where TService : class
        {
            return _registry.TryGetValue(typeof(TService), out object? v) ? (TService)v : null;
        }

        /// <inheritdoc/>
        public object? GetService(Type serviceType)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            return _registry.TryGetValue(serviceType, out object? v) ? v : null;
        }
    }
}
