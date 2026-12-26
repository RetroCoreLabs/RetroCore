//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Raised by <see cref="CommandRegistry"/> whenever the active command set
    /// may have changed — after <c>BindContext</c>, <c>DiscoverFromAssembly</c>,
    /// <c>AddModule</c>, and on every <c>HostChanged</c>. UI menu builders
    /// subscribe to rebuild their menu without polling.
    /// </summary>
    /// <param name="registry">The registry that changed.</param>
    public delegate void ActiveCommandsChanged(CommandRegistry registry);

    /// <summary>
    /// Holds the discovered module set, tracks per-module activation against
    /// the current <see cref="ICommandContext"/>, and exposes lookups used by
    /// <see cref="Dispatch.CommandDispatcher"/>, the help index, and the
    /// completion engine.
    /// </summary>
    public sealed class CommandRegistry
    {
        private readonly ReflectionDiscoverer _discoverer;
        private readonly List<ModuleEntry> _modules;
        private readonly Dictionary<string, CompiledCommand> _byPath;      // path or alias → command
        private readonly ReaderWriterLockSlim _lock;

        private ICommandContext? _currentContext;

        /// <summary>Construct an empty registry.</summary>
        public CommandRegistry()
        {
            _discoverer = new ReflectionDiscoverer();
            _modules = new List<ModuleEntry>();
            _byPath = new Dictionary<string, CompiledCommand>(StringComparer.OrdinalIgnoreCase);
            _lock = new ReaderWriterLockSlim();
        }

        /// <summary>Current context the registry is evaluated against.</summary>
        public ICommandContext? CurrentContext => _currentContext;

        /// <summary>
        /// Raised after any mutation that may have changed the active command
        /// set: binding a context, discovering modules from an assembly,
        /// adding an explicit module, or reacting to a <c>HostChanged</c>
        /// event from the tracked context. The registry guarantees the event
        /// fires outside its internal lock so subscribers can safely call
        /// back into <see cref="GetActiveCommands"/> without deadlocking.
        /// </summary>
        public event ActiveCommandsChanged? OnActiveCommandsChanged;

        /// <summary>
        /// Snapshot of every discovered module (active or not). UI adapters
        /// use this to render a master catalogue with inactive entries dimmed.
        /// </summary>
        public IReadOnlyList<ModuleEntry> AllModules
        {
            get
            {
                _lock.EnterReadLock();
                try
                {
                    ModuleEntry[] copy = new ModuleEntry[_modules.Count];
                    for (int i = 0; i < _modules.Count; i++) copy[i] = _modules[i];
                    return copy;
                }
                finally { _lock.ExitReadLock(); }
            }
        }

        /// <summary>Bind the registry to a context, subscribe to its <see cref="ICommandContext.HostChanged"/>, and evaluate activation.</summary>
        /// <param name="context">The context to track.</param>
        public void BindContext(ICommandContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            _lock.EnterWriteLock();
            try
            {
                if (_currentContext != null) _currentContext.HostChanged -= OnHostChanged;
                _currentContext = context;
                context.HostChanged += OnHostChanged;
                ReevaluateActivationLocked(context);
            }
            finally { _lock.ExitWriteLock(); }
            RaiseActiveCommandsChanged();
        }

        /// <summary>Discover all <see cref="CommandModuleAttribute"/> types in <paramref name="assembly"/> and register them.</summary>
        /// <param name="assembly">Assembly to scan.</param>
        /// <remarks>
        /// When a bound context is present its <see cref="ICommandContext.Services"/>
        /// is used to resolve constructor arguments for modules without a
        /// parameterless constructor. Use the overload taking an explicit
        /// provider for cases where services need to come from somewhere other
        /// than the bound context.
        /// </remarks>
        public void DiscoverFromAssembly(Assembly assembly)
        {
            DiscoverFromAssembly(assembly, _currentContext?.Services);
        }

        /// <summary>
        /// Modules an assembly scan found but could not activate in this host, with the reason.
        /// Use it to explain a missing command group — e.g. <c>dap.cpu.*</c> is absent when the
        /// host registered no <c>DapDebugSession</c>.
        /// </summary>
        public IReadOnlyList<ReflectionDiscoverer.SkippedModule> SkippedModules => _discoverer.SkippedModules;

        /// <summary>Discover all <see cref="CommandModuleAttribute"/> types in <paramref name="assembly"/> using an explicit service provider for constructor injection.</summary>
        /// <param name="assembly">Assembly to scan.</param>
        /// <param name="services">Service provider used to satisfy non-parameterless module constructors. May be <see langword="null"/> when every module has a parameterless constructor.</param>
        public void DiscoverFromAssembly(Assembly assembly, IServiceProvider? services)
        {
            DiscoverFromAssembly(assembly, services, extraSkipNames: null);
        }

        /// <summary>
        /// Discovery overload accepting an extra set of module names to
        /// skip — in addition to the ones already present in the registry.
        /// Useful for callers that know some optional modules in the
        /// scanned assembly can't be activated in this host (their ctor
        /// dependencies aren't available), so trying to activate them
        /// would throw.
        /// </summary>
        /// <param name="assembly">Assembly to scan.</param>
        /// <param name="services">Service provider for ctor injection. May be <see langword="null"/>.</param>
        /// <param name="extraSkipNames">Extra module names to skip. May be <see langword="null"/>.</param>
        public void DiscoverFromAssembly(Assembly assembly, IServiceProvider? services, ISet<string>? extraSkipNames)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));

            // Snapshot the names already in the registry so the discoverer can
            // skip types whose canonical instance the host has already added.
            // This matters for OPTIONAL modules with injected dependencies
            // (DebugCommandModule needing IDapRequestSink): the reflection
            // pass would otherwise try to activate them and throw if the
            // service isn't registered. Skipping by NAME before activation
            // means hosts that don't have the optional dependency simply
            // won't see the module — no crash.
            System.Collections.Generic.HashSet<string> skipNames =
                new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _lock.EnterReadLock();
            try { for (int i = 0; i < _modules.Count; i++) skipNames.Add(_modules[i].Name); }
            finally { _lock.ExitReadLock(); }
            if (extraSkipNames != null)
            {
                foreach (string extra in extraSkipNames)
                {
                    if (!string.IsNullOrEmpty(extra)) skipNames.Add(extra);
                }
            }

            List<ModuleEntry> discovered = _discoverer.DiscoverFromAssembly(assembly, services, skipNames);
            if (discovered.Count == 0) return;
            _lock.EnterWriteLock();
            try
            {
                for (int i = 0; i < discovered.Count; i++)
                {
                    ModuleEntry entry = discovered[i];
                    // Reflection discovery is best-effort — silently skip names that
                    // are already registered (happens when the host explicitly wires
                    // a canonical instance before scanning). AddModule keeps the
                    // strict throw behaviour for explicit registration.
                    if (!IsModuleNameRegisteredLocked(entry.Name))
                    {
                        RegisterModuleLocked(entry);
                    }
                }
                if (_currentContext != null) ReevaluateActivationLocked(_currentContext);
            }
            finally { _lock.ExitWriteLock(); }
            RaiseActiveCommandsChanged();
        }

        /// <summary>Register an explicit module instance (skipping reflection discovery).</summary>
        /// <typeparam name="T">The module type. Must have <see cref="CommandModuleAttribute"/>.</typeparam>
        /// <param name="instance">An instance of the module class.</param>
        public void AddModule<T>(T instance) where T : class
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            ModuleEntry? entry = _discoverer.BuildModule(typeof(T), instance);
            if (entry == null)
            {
                throw new InvalidOperationException(
                    "Type " + typeof(T).FullName + " is not marked with [CommandModule]");
            }
            _lock.EnterWriteLock();
            try
            {
                RegisterModuleLocked(entry);
                if (_currentContext != null) ReevaluateActivationLocked(_currentContext);
            }
            finally { _lock.ExitWriteLock(); }
            RaiseActiveCommandsChanged();
        }

        /// <summary>Look up a compiled command by path or alias. Returns <see langword="null"/> when not found.</summary>
        /// <param name="commandPath">Dotted path or alias.</param>
        public CompiledCommand? FindCommand(string commandPath)
        {
            if (commandPath == null) return null;
            _lock.EnterReadLock();
            try { _byPath.TryGetValue(commandPath, out CompiledCommand? cmd); return cmd; }
            finally { _lock.ExitReadLock(); }
        }

        /// <summary>Return a snapshot list of every currently-active command descriptor.</summary>
        public IReadOnlyList<ICommandDescriptor> GetActiveCommands()
        {
            _lock.EnterReadLock();
            try
            {
                List<ICommandDescriptor> result = new List<ICommandDescriptor>();
                for (int i = 0; i < _modules.Count; i++)
                {
                    ModuleEntry m = _modules[i];
                    if (!m.Active) continue;
                    for (int j = 0; j < m.Commands.Count; j++)
                    {
                        result.Add(m.Commands[j].Descriptor);
                    }
                }
                return result;
            }
            finally { _lock.ExitReadLock(); }
        }

        /// <summary>
        /// Return the top up-to-<paramref name="maxResults"/> command-name
        /// suggestions for <paramref name="partial"/>, active commands only.
        /// Ranking: exact match before prefix match before substring match.
        /// Substring matches are useful for "did you mean?" recovery after a
        /// dispatch failure — call <see cref="SuggestCommandNamesByPrefix"/>
        /// for Tab completion, which should never fold substring matches in.
        /// </summary>
        /// <param name="partial">Partial text typed by the user.</param>
        /// <param name="maxResults">Maximum number of suggestions.</param>
        public List<string> SuggestCommandNames(string partial, int maxResults)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(partial) || maxResults <= 0) return result;
            string needle = partial.ToLowerInvariant();

            // Three passes: exact / prefix / substring.
            _lock.EnterReadLock();
            try
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int i = 0; i < _modules.Count && result.Count < maxResults; i++)
                    {
                        ModuleEntry m = _modules[i];
                        if (!m.Active) continue;
                        for (int j = 0; j < m.Commands.Count && result.Count < maxResults; j++)
                        {
                            string path = m.Commands[j].Descriptor.Path;
                            string lp = path.ToLowerInvariant();
                            bool match = pass == 0 ? lp == needle
                                : pass == 1 ? lp.StartsWith(needle, StringComparison.Ordinal) && lp != needle
                                : lp.IndexOf(needle, StringComparison.Ordinal) >= 0
                                    && !lp.StartsWith(needle, StringComparison.Ordinal);
                            if (!match) continue;
                            if (!ContainsIgnoreCase(result, path)) result.Add(path);
                        }
                    }
                }
            }
            finally { _lock.ExitReadLock(); }
            return result;
        }

        /// <summary>
        /// Prefix-only command-name completion. Used by Tab completion so the
        /// list contains candidates the user can continue typing — never
        /// substring / fuzzy matches. An empty <paramref name="partial"/>
        /// returns every active command path (callers typically pass a
        /// non-empty prefix).
        /// </summary>
        /// <param name="partial">Prefix the user has typed (case-insensitive).</param>
        /// <param name="maxResults">Maximum number of suggestions.</param>
        public List<string> SuggestCommandNamesByPrefix(string partial, int maxResults)
        {
            List<string> result = new List<string>();
            if (maxResults <= 0) return result;
            string needle = (partial ?? string.Empty).ToLowerInvariant();

            _lock.EnterReadLock();
            try
            {
                for (int i = 0; i < _modules.Count && result.Count < maxResults; i++)
                {
                    ModuleEntry m = _modules[i];
                    if (!m.Active) continue;
                    for (int j = 0; j < m.Commands.Count && result.Count < maxResults; j++)
                    {
                        string path = m.Commands[j].Descriptor.Path;
                        if (needle.Length == 0
                            || path.ToLowerInvariant().StartsWith(needle, StringComparison.Ordinal))
                        {
                            if (!ContainsIgnoreCase(result, path)) result.Add(path);
                        }
                    }
                }
            }
            finally { _lock.ExitReadLock(); }
            return result;
        }

        private static bool ContainsIgnoreCase(List<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private bool IsModuleNameRegisteredLocked(string name)
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                if (string.Equals(_modules[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void RegisterModuleLocked(ModuleEntry entry)
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                if (string.Equals(_modules[i].Name, entry.Name, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Module with name '" + entry.Name + "' is already registered");
                }
            }
            _modules.Add(entry);
            for (int i = 0; i < entry.Commands.Count; i++)
            {
                CompiledCommand cc = entry.Commands[i];
                string path = cc.Descriptor.Path;
                if (_byPath.ContainsKey(path))
                {
                    throw new InvalidOperationException(
                        "Duplicate command path '" + path + "' in module '" + entry.Name + "'");
                }
                _byPath.Add(path, cc);
                for (int a = 0; a < cc.Descriptor.Aliases.Count; a++)
                {
                    string alias = cc.Descriptor.Aliases[a];
                    if (_byPath.ContainsKey(alias))
                    {
                        throw new InvalidOperationException(
                            "Alias '" + alias + "' for command '" + path + "' collides with an existing command");
                    }
                    _byPath.Add(alias, cc);
                }
            }
        }

        private void ReevaluateActivationLocked(ICommandContext ctx)
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                ModuleEntry m = _modules[i];
                m.Active = m.EvaluateActive(ctx);
            }
        }

        private void OnHostChanged(ICommandContext? previous, ICommandContext? current)
        {
            // HostChanged fires on the context whose host changed — rebuild activation
            // using the current tracked context (which may be the same object).
            _lock.EnterWriteLock();
            try
            {
                if (_currentContext != null) ReevaluateActivationLocked(_currentContext);
            }
            finally { _lock.ExitWriteLock(); }
            RaiseActiveCommandsChanged();
        }

        private void RaiseActiveCommandsChanged()
        {
            // Snapshot the handler reference to avoid a race with concurrent
            // unsubscribes and to fire outside the write lock so subscribers
            // can call back into GetActiveCommands() without deadlocking.
            ActiveCommandsChanged? handler = OnActiveCommandsChanged;
            if (handler != null) handler(this);
        }
    }
}
