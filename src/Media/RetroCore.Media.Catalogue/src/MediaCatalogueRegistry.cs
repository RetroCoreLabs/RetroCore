//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Media.Catalogue.Providers;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The site providers by id, and the lookup that turns a machine's entries in the shipped
    /// sources (<see cref="ShippedOnlineSources"/>) and the user's file into sources to search.
    /// </summary>
    public sealed class MediaCatalogueRegistry
    {
        private const string CacheFolderName = "Cache";

        private const string CacheSubfolderName = "MediaCatalogue";

        private static readonly object s_hostLock = new object();

        /// <summary>
        /// Values the host program gives every source of a site, by site id then name: the Demozoo
        /// key from <c>--demozoo-key</c> or the preferences file. Copied into the app's own registry
        /// by <see cref="CreateDefault()"/> only, never into a registry a test builds.
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, string>> s_hostSiteParameters = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private readonly List<IMediaCatalogueProvider> _providers = new List<IMediaCatalogueProvider>();

        /// <summary>
        /// Values given to every source of a site, by site id then name (<see cref="UseSiteParameter"/>).
        /// </summary>
        private readonly Dictionary<string, Dictionary<string, string>> _siteParameters = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The user's own sources, read once when the registry is made; null when none is wanted
        /// (a registry built in a test).
        /// </summary>
        private OnlineSourcesFile? _userSources;

        /// <summary>
        /// Where the services of this registry write what they do; a log of its own until
        /// <see cref="UseActivityLog"/> names another.
        /// </summary>
        private MediaCatalogueActivityLog _activity = new MediaCatalogueActivityLog(MediaCatalogueActivityLog.DefaultCapacity);

        /// <summary>
        /// The folder the providers keep their indexes in, and the ratings indexes live under; null
        /// for a registry built by hand, which then has no ratings.
        /// </summary>
        private string? _cacheDirectory;

        /// <summary>
        /// The HTTP seam the providers were given, kept so a service can fetch a ratings database
        /// over the same one; null for a registry built by hand.
        /// </summary>
        private IMediaCatalogueTransport? _transport;

        /// <summary>
        /// The sources shipped with the program, by machine id; a test hands in its own list.
        /// </summary>
        private ShippedOnlineSources _shippedSources = ShippedOnlineSources.LoadShipped();

        /// <summary>
        /// Creates an empty registry. Add providers with <see cref="Add"/>, or use <see cref="CreateDefault()"/>.
        /// </summary>
        public MediaCatalogueRegistry()
        {
        }

        /// <summary>
        /// The registered providers in registration order.
        /// </summary>
        public IReadOnlyList<IMediaCatalogueProvider> Providers => _providers;

        /// <summary>
        /// The activity log the services of this registry write to: <see cref="MediaCatalogueActivityLog.Shared"/>
        /// for the app's registry, a log of its own for one built in a test.
        /// </summary>
        public MediaCatalogueActivityLog Activity => _activity;

        /// <summary>
        /// The cache folder the providers keep their indexes in, or null for a registry built by
        /// hand; the ratings indexes are read from its <c>ratings</c> folder.
        /// </summary>
        public string? CacheDirectory
        {
            get => _cacheDirectory;
            set => _cacheDirectory = value;
        }

        /// <summary>
        /// The HTTP seam the built-in providers talk through, or null for a registry built by hand;
        /// the ratings download uses it too, so a test's fake transport answers that as well.
        /// </summary>
        public IMediaCatalogueTransport? Transport
        {
            get => _transport;
            set => _transport = value;
        }

        /// <summary>
        /// Creates the registry with every built-in provider, talking HTTP for real and caching
        /// indexes under <c>Cache/MediaCatalogue</c> in the RetroCore root.
        /// </summary>
        /// <returns>The registry.</returns>
        public static MediaCatalogueRegistry CreateDefault()
        {
            MediaCatalogueRegistry registry = CreateDefault(HttpMediaCatalogueTransport.CreateObeyingRobotsTxt(), DefaultCacheDirectory());
            // The app's registry always reads the user's file; a test builds its own with a transport.
            registry.UseUserSources(OnlineSourcesFile.LoadDefault());
            // And takes the values the host program set for whole sites (the Demozoo key).
            registry.UseHostSiteParameters();
            // And writes to the one log of the process, so the Activity tab of a picker opened
            // later still shows the refresh an earlier one started.
            registry.UseActivityLog(MediaCatalogueActivityLog.Shared);
            // A pack shipped beside the program fills the gaps of an empty or partial cache, so a
            // new user's first search is answered from disk.
            registry.SeedFromPack(MediaCataloguePack.DefaultPackPath());
            return registry;
        }

        /// <summary>
        /// Copies the files of a catalogue pack the cache does not have yet into <see cref="CacheDirectory"/>.
        /// </summary>
        /// <param name="packPath">
        /// The pack; nothing happens when it does not exist.
        /// </param>
        /// <returns>
        /// The files copied.
        /// </returns>
        /// <remarks>
        /// A pack that cannot be read is an error line in <see cref="Activity"/>, and the catalogue
        /// goes on without it: the sites are walked as if there were no pack.
        /// </remarks>
        public int SeedFromPack(string packPath)
        {
            if (_cacheDirectory == null || !File.Exists(packPath))
            {
                return 0;
            }
            try
            {
                int copied = MediaCataloguePack.Seed(packPath, _cacheDirectory);
                if (copied > 0)
                {
                    _activity.Add(MediaCatalogueActivityLevel.Info, string.Empty, string.Empty,
                        copied.ToString(System.Globalization.CultureInfo.InvariantCulture) + " index file(s) copied from the shipped catalogue pack " + packPath);
                }
                return copied;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                _activity.AddError(string.Empty, string.Empty, "The shipped catalogue pack " + packPath + " could not be used; the sites are walked instead", ex);
                return 0;
            }
        }

        /// <summary>
        /// Creates the registry with every built-in provider on the given transport and cache folder.
        /// </summary>
        /// <param name="transport">The HTTP seam; a fake in tests.</param>
        /// <param name="cacheDirectory">Where providers keep their index files.</param>
        /// <returns>The registry.</returns>
        public static MediaCatalogueRegistry CreateDefault(IMediaCatalogueTransport transport, string cacheDirectory)
        {
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = cacheDirectory, Transport = transport };
            registry.Add(new WorldOfDragonProvider(transport, cacheDirectory));
            registry.Add(new InternetArchiveProvider(transport));
            registry.Add(new BbcMicroProvider(transport));
            registry.Add(new FolderIndexProvider(transport, cacheDirectory));
            registry.Add(new ListPageProvider(transport, cacheDirectory));
            registry.Add(new DemozooProvider(transport, cacheDirectory));
            registry.Add(new ArchiveFolderProvider());
            return registry;
        }

        /// <summary>
        /// The shipped sources this registry starts from, by machine id.
        /// </summary>
        public ShippedOnlineSources ShippedSources => _shippedSources;

        /// <summary>
        /// Replaces the shipped sources, so a test can give its fake machines sites of their own.
        /// </summary>
        /// <param name="sources">
        /// The list to use.
        /// </param>
        public void UseShippedSources(ShippedOnlineSources sources)
        {
            _shippedSources = sources ?? throw new ArgumentNullException(nameof(sources));
        }

        /// <summary>
        /// Sets, for the whole process, a value the app's registry gives every source of a site.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The host program calls this once at start-up, before any picker or <c>media.*</c>
        /// command makes its registry: the RetroCore app passes the Demozoo key from
        /// <c>--demozoo-key</c> or the <c>demozoo-key</c> line of its preferences file (Ronny,
        /// 2026-10-31: the key is the user's own, on their Demozoo account). Only
        /// <see cref="CreateDefault()"/> takes these values, so a registry built in a test never
        /// sends a real key.
        /// </para>
        /// <para>
        /// A value in an entry of the user's <c>online-sources.json</c> for the same site and root
        /// still wins, so a key typed there for one source is not overruled.
        /// </para>
        /// </remarks>
        /// <param name="siteId">
        /// The site, such as <c>demozoo</c>.
        /// </param>
        /// <param name="name">
        /// The value's name, such as <c>apikey</c>.
        /// </param>
        /// <param name="value">
        /// The value; null or empty takes it away.
        /// </param>
        public static void SetHostSiteParameter(string siteId, string name, string? value)
        {
            lock (s_hostLock)
            {
                SetInto(s_hostSiteParameters, siteId, name, value);
            }
        }

        /// <summary>
        /// Copies the values set with <see cref="SetHostSiteParameter"/> into this registry.
        /// </summary>
        /// <remarks>
        /// <see cref="CreateDefault()"/> does this; a test calls it to check the copy.
        /// </remarks>
        public void UseHostSiteParameters()
        {
            lock (s_hostLock)
            {
                Dictionary<string, Dictionary<string, string>>.Enumerator site = s_hostSiteParameters.GetEnumerator();
                while (site.MoveNext())
                {
                    Dictionary<string, string>.Enumerator value = site.Current.Value.GetEnumerator();
                    while (value.MoveNext())
                    {
                        SetInto(_siteParameters, site.Current.Key, value.Current.Key, value.Current.Value);
                    }
                }
            }
        }

        /// <summary>
        /// Gives every source of a site in this registry a value, under the source's own values.
        /// </summary>
        /// <param name="siteId">
        /// The site, such as <c>demozoo</c>.
        /// </param>
        /// <param name="name">
        /// The value's name, such as <c>apikey</c>.
        /// </param>
        /// <param name="value">
        /// The value; null or empty takes it away.
        /// </param>
        public void UseSiteParameter(string siteId, string name, string? value)
        {
            SetInto(_siteParameters, siteId, name, value);
        }

        /// <summary>
        /// The user's sources file this registry lays over the shipped sources, or null.
        /// </summary>
        public OnlineSourcesFile? UserSources => _userSources;

        /// <summary>
        /// Lays the user's sources file over the machines' declarations: its enabled entries are
        /// added for the machines they name, and a disabled entry switches off the shipped
        /// declaration with the same site and root.
        /// </summary>
        /// <param name="file">The file, already loaded.</param>
        public void UseUserSources(OnlineSourcesFile file)
        {
            _userSources = file ?? throw new ArgumentNullException(nameof(file));
        }

        /// <summary>
        /// The id a machine class answers to in the user's file: the <c>Id</c> of its <c>[Machine]</c>
        /// attribute, or the class name when it has none.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <returns>The id.</returns>
        public static string MachineIdOf(Type machineType)
        {
            if (machineType == null)
            {
                throw new ArgumentNullException(nameof(machineType));
            }
            object[] attrs = machineType.GetCustomAttributes(typeof(RetroCore.Abstractions.Machines.MachineAttribute), inherit: false);
            if (attrs.Length > 0)
            {
                string id = ((RetroCore.Abstractions.Machines.MachineAttribute)attrs[0]).Id;
                if (!string.IsNullOrEmpty(id))
                {
                    return id;
                }
            }
            return machineType.Name;
        }

        /// <summary>
        /// Gets or sets the index cache folder for this process when no folders were given to
        /// <see cref="RetroCorePaths.UseFolders"/>, or null for the user's own. A test run sets it to
        /// a temporary folder, so no test deletes or writes the indexes the user's program keeps.
        /// </summary>
        public static string? CacheDirectoryForThisProcess { get; set; }

        /// <summary>
        /// The default index cache folder: <c>Cache/MediaCatalogue</c> in RetroCore's data root
        /// (<see cref="RetroCorePaths.GetCacheRoot"/>), where it always was: house UI guide section 17
        /// as settled on 2026-12-04 keeps everything RetroCore keeps in the data root, Cache too; only
        /// the logs are in the hidden folder.
        /// </summary>
        /// <returns>The absolute path; not created here.</returns>
        public static string DefaultCacheDirectory()
        {
            if (!RetroCorePaths.HasGivenFolders && CacheDirectoryForThisProcess != null)
            {
                return CacheDirectoryForThisProcess;
            }
            return Path.Combine(RetroCorePaths.GetCacheRoot(), CacheSubfolderName);
        }

        /// <summary>
        /// Makes the services of this registry write to <paramref name="log"/>.
        /// </summary>
        /// <param name="log">
        /// The log.
        /// </param>
        public void UseActivityLog(MediaCatalogueActivityLog log)
        {
            _activity = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// Registers a provider. A second provider with the same id replaces the first.
        /// </summary>
        /// <param name="provider">The provider.</param>
        public void Add(IMediaCatalogueProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }
            for (int i = 0; i < _providers.Count; i++)
            {
                if (string.Equals(_providers[i].SiteId, provider.SiteId, StringComparison.OrdinalIgnoreCase))
                {
                    _providers[i] = provider;
                    return;
                }
            }
            _providers.Add(provider);
        }

        /// <summary>
        /// Finds a provider by site id.
        /// </summary>
        /// <param name="siteId">The id, case-insensitive.</param>
        /// <returns>The provider, or null when none is registered under that id.</returns>
        public IMediaCatalogueProvider? Find(string siteId)
        {
            for (int i = 0; i < _providers.Count; i++)
            {
                if (string.Equals(_providers[i].SiteId, siteId, StringComparison.OrdinalIgnoreCase))
                {
                    return _providers[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The sites a machine type has: the shipped list's sources for its id, with the user's file laid over them.
        /// </summary>
        /// <param name="machineType">
        /// The concrete machine type; its <c>[Machine]</c> id names it in both lists.
        /// </param>
        /// <param name="unknownSiteIds">
        /// Filled with the site ids no provider is registered for, and with parameter refusals; may be null.
        /// </param>
        /// <returns>
        /// The usable sources: the shipped ones in file order, then the user's own.
        /// </returns>
        public MediaCatalogueSource[] GetSourcesFor(Type machineType, List<string>? unknownSiteIds)
        {
            if (machineType == null)
            {
                throw new ArgumentNullException(nameof(machineType));
            }
            return GetSourcesFor(MachineIdOf(machineType), unknownSiteIds);
        }

        /// <summary>
        /// The sites a machine id has: the shipped list's sources for it, with the user's file laid over them.
        /// </summary>
        /// <remarks>
        /// A user entry with <c>enabled</c> false switches off the shipped source with the same site
        /// and root; an enabled one for the same site and root adds its params to it (that is where
        /// a key a site needs goes, such as Demozoo's <c>apikey</c>); any other enabled entry is a
        /// source of the user's own.
        /// </remarks>
        /// <param name="machineId">
        /// The machine's id.
        /// </param>
        /// <param name="unknownSiteIds">
        /// Filled with the site ids no provider is registered for, and with parameter refusals; may be null.
        /// </param>
        /// <returns>
        /// The usable sources.
        /// </returns>
        public MediaCatalogueSource[] GetSourcesFor(string machineId, List<string>? unknownSiteIds)
        {
            MediaSourceDeclaration[] shippedList = _shippedSources.ForMachine(machineId ?? string.Empty);
            OnlineSourcesFile.Entry[] userEntries = _userSources != null ? _userSources.ForMachine(machineId ?? string.Empty) : Array.Empty<OnlineSourcesFile.Entry>();
            List<MediaCatalogueSource> sources = new List<MediaCatalogueSource>(shippedList.Length + userEntries.Length);
            for (int i = 0; i < shippedList.Length; i++)
            {
                MediaSourceDeclaration d = shippedList[i];
                if (IsSwitchedOff(userEntries, d))
                {
                    continue;
                }
                IMediaCatalogueProvider? provider = Find(d.SiteId);
                if (provider == null)
                {
                    unknownSiteIds?.Add(d.SiteId);
                    continue;
                }
                MediaCatalogueSource shipped = new MediaCatalogueSource(provider, WithUserParameters(WithSiteParameters(d), userEntries));
                if (!TryUseParameters(shipped, unknownSiteIds))
                {
                    continue;
                }
                sources.Add(shipped);
            }
            for (int i = 0; i < userEntries.Length; i++)
            {
                OnlineSourcesFile.Entry entry = userEntries[i];
                if (!entry.Enabled || AlreadyListed(sources, entry))
                {
                    continue;
                }
                IMediaCatalogueProvider? provider = Find(entry.Site);
                if (provider == null)
                {
                    unknownSiteIds?.Add(entry.Site);
                    continue;
                }
                MediaSourceDeclaration declaration = WithSiteParameters(new MediaSourceDeclaration(entry.Site, entry.Root, entry.Description, entry.Parameters, string.Empty));
                MediaCatalogueSource user = new MediaCatalogueSource(provider, declaration, MediaCatalogueSourceOrigin.UserFile);
                if (!TryUseParameters(user, unknownSiteIds))
                {
                    continue;
                }
                sources.Add(user);
            }
            return sources.ToArray();
        }

        /// <summary>
        /// True when the shipped list or the user's file gives the machine at least one source,
        /// whether or not a provider exists for it.
        /// </summary>
        /// <param name="machineType">
        /// The concrete machine type.
        /// </param>
        /// <returns>
        /// True when it has a source.
        /// </returns>
        public bool DeclaresSources(Type machineType)
        {
            if (machineType == null)
            {
                return false;
            }
            string id = MachineIdOf(machineType);
            return _shippedSources.Names(id) || (_userSources != null && _userSources.ForMachine(id).Length > 0);
        }

        /// <summary>
        /// Hands a source's parameters to its provider. A provider that refuses them (a value it
        /// does not take) is reported in <paramref name="problems"/> as <c>site: message</c>, and
        /// the source is left out, so a mistyped entry shows up instead of silently doing nothing.
        /// </summary>
        /// <param name="source">
        /// The source being built.
        /// </param>
        /// <param name="problems">
        /// Where the refusal is written, or null.
        /// </param>
        /// <returns>
        /// True when the provider took the parameters.
        /// </returns>
        private static bool TryUseParameters(MediaCatalogueSource source, List<string>? problems)
        {
            try
            {
                source.Provider.UseParameters(source.Root, source.Parameters);
                return true;
            }
            catch (ArgumentException ex)
            {
                problems?.Add(source.SiteId + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// The shipped declaration with the params of an enabled user entry for the same site and
        /// root added; a user value replaces a shipped value of the same name.
        /// </summary>
        /// <param name="declaration">
        /// The shipped declaration.
        /// </param>
        /// <param name="userEntries">
        /// The user's entries for the machine.
        /// </param>
        /// <returns>
        /// The declaration itself when no user entry adds anything, otherwise a copy.
        /// </returns>
        private static MediaSourceDeclaration WithUserParameters(MediaSourceDeclaration declaration, OnlineSourcesFile.Entry[] userEntries)
        {
            for (int i = 0; i < userEntries.Length; i++)
            {
                OnlineSourcesFile.Entry entry = userEntries[i];
                if (entry.Enabled && entry.Parameters.Count > 0 && entry.SameSource(declaration.SiteId, declaration.Root))
                {
                    return declaration.WithParameters(entry.Parameters);
                }
            }
            return declaration;
        }

        /// <summary>
        /// The declaration with this registry's values for its site added under its own: a value
        /// the declaration already has is kept.
        /// </summary>
        /// <param name="declaration">
        /// A shipped declaration, or one built from the user's file.
        /// </param>
        /// <returns>
        /// The declaration itself when the site has no values here, otherwise a copy.
        /// </returns>
        private MediaSourceDeclaration WithSiteParameters(MediaSourceDeclaration declaration)
        {
            if (!_siteParameters.TryGetValue(declaration.SiteId, out Dictionary<string, string>? values) || values.Count == 0)
            {
                return declaration;
            }
            Dictionary<string, string> merged = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            IEnumerator<KeyValuePair<string, string>> own = declaration.Parameters.GetEnumerator();
            while (own.MoveNext())
            {
                merged[own.Current.Key] = own.Current.Value;
            }
            return new MediaSourceDeclaration(declaration.SiteId, declaration.Root, declaration.Description, merged, declaration.About);
        }

        private static void SetInto(Dictionary<string, Dictionary<string, string>> table, string siteId, string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(siteId) || string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A site value needs a site id and a name.");
            }
            if (!table.TryGetValue(siteId, out Dictionary<string, string>? values))
            {
                if (string.IsNullOrEmpty(value))
                {
                    return;
                }
                values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                table[siteId] = values;
            }
            if (string.IsNullOrEmpty(value))
            {
                values.Remove(name);
            }
            else
            {
                values[name] = value;
            }
        }

        private static bool IsSwitchedOff(OnlineSourcesFile.Entry[] userEntries, MediaSourceDeclaration declaration)
        {
            for (int i = 0; i < userEntries.Length; i++)
            {
                if (!userEntries[i].Enabled && userEntries[i].SameSource(declaration.SiteId, declaration.Root))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AlreadyListed(List<MediaCatalogueSource> sources, OnlineSourcesFile.Entry entry)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                if (entry.SameSource(sources[i].SiteId, sources[i].Root))
                {
                    return true;
                }
            }
            return false;
        }

    }
}
