//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Minimal service-container contract used by the Cli hosts. A runner
    /// builds one instance at startup, registers its host-specific sinks,
    /// prompter, display surface, log bridge, and machine session, then hands
    /// the container to the command context (<c>ICommandContext.Services</c>)
    /// so command modules can resolve what they need.
    ///
    /// <para>This is deliberately tiny — no scoping, no factories, no
    /// lifetime enums. Hosts that want
    /// <c>Microsoft.Extensions.DependencyInjection</c> can adapt it in one
    /// short file; hosts that want zero dependencies get a small
    /// hand-written implementation in the Cli.Hosts runtime package.</para>
    /// </summary>
    public interface IRunnerServiceCollection : IServiceProvider
    {
        /// <summary>
        /// Registers <paramref name="instance"/> as the service for
        /// <typeparamref name="TService"/>. When a service is already
        /// registered for the same type the existing entry is replaced.
        /// </summary>
        /// <typeparam name="TService">The public contract being registered. Usually an interface.</typeparam>
        /// <param name="instance">The instance to return from <see cref="IServiceProvider.GetService"/>.</param>
        void Add<TService>(TService instance) where TService : class;

        /// <summary>
        /// Returns the registered service for <typeparamref name="TService"/>,
        /// or <see langword="null"/> when none has been registered. Shortcut
        /// for <see cref="IServiceProvider.GetService"/> with a generic type
        /// parameter.
        /// </summary>
        /// <typeparam name="TService">The contract to resolve.</typeparam>
        /// <returns>The registered instance, or <see langword="null"/>.</returns>
        TService? Get<TService>() where TService : class;
    }
}
