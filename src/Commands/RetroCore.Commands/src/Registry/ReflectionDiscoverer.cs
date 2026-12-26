//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Scans a type for <see cref="CommandModuleAttribute"/> and builds a
    /// <see cref="ModuleEntry"/> plus one <see cref="CompiledCommand"/> per
    /// <see cref="CommandAttribute"/>-marked method. Uses expression-tree
    /// compilation so per-invocation cost is a single delegate call.
    /// </summary>
    /// <remarks>
    /// The discoverer is called once per module type at registration time.
    /// Reflection cost is amortised — no reflection happens on the hot path.
    /// </remarks>
    public sealed class ReflectionDiscoverer
    {
        private readonly List<SkippedModule> _skipped = new List<SkippedModule>();

        /// <summary>
        /// Modules an assembly scan found but could not activate, with the reason. A host can
        /// print this to explain why an expected command group is missing.
        /// </summary>
        /// <remarks>
        /// Assembly scanning is best-effort: a module whose constructor dependencies are not
        /// registered in THIS host is simply not available here, which is not an error. It is
        /// recorded rather than thrown so the omission stays visible instead of silent.
        /// </remarks>
        public IReadOnlyList<SkippedModule> SkippedModules => _skipped;

        /// <summary>One module that an assembly scan could not activate, and why.</summary>
        public readonly struct SkippedModule
        {
            /// <summary>The module class that could not be built.</summary>
            public readonly Type ModuleType;

            /// <summary>Why activation failed — typically an unresolvable constructor dependency.</summary>
            public readonly string Reason;

            /// <summary>Create a skipped-module record.</summary>
            /// <param name="moduleType">The module class that could not be built.</param>
            /// <param name="reason">Why activation failed.</param>
            public SkippedModule(Type moduleType, string reason)
            {
                ModuleType = moduleType;
                Reason = reason;
            }
        }

        /// <summary>
        /// Build a <see cref="ModuleEntry"/> (with compiled commands) for
        /// <paramref name="moduleType"/>. Returns <see langword="null"/> when
        /// the type is not annotated with <see cref="CommandModuleAttribute"/>.
        /// </summary>
        /// <param name="moduleType">The module class type.</param>
        /// <param name="instance">An instance of the module class (supplied by the caller or activated here).</param>
        /// <param name="services">Optional service provider used to resolve constructor arguments when <paramref name="instance"/> is <see langword="null"/> and the module has no parameterless constructor.</param>
        public ModuleEntry? BuildModule(Type moduleType, object? instance = null, IServiceProvider? services = null)
        {
            if (moduleType == null) throw new ArgumentNullException(nameof(moduleType));

            CommandModuleAttribute? modAttr =
                (CommandModuleAttribute?)Attribute.GetCustomAttribute(moduleType, typeof(CommandModuleAttribute));
            if (modAttr == null) return null;

            object moduleInstance = instance ?? ActivateModuleInstance(moduleType, services);

            string name = string.IsNullOrWhiteSpace(modAttr.Name)
                ? StripCommandModuleSuffix(moduleType.Name)
                : modAttr.Name;

            ModuleEntry entry = new ModuleEntry(
                name,
                modAttr.Description,
                modAttr.Category,
                moduleInstance,
                modAttr.RequireContextType,
                modAttr.RequireCapabilities,
                customPredicate: null);

            MethodInfo[] methods = moduleType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);

            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                CommandAttribute? cmdAttr =
                    (CommandAttribute?)Attribute.GetCustomAttribute(m, typeof(CommandAttribute));
                if (cmdAttr == null) continue;

                CompiledCommand cc = BuildCommand(entry, m, cmdAttr);
                entry.Commands.Add(cc);
            }

            return entry;
        }

        /// <summary>
        /// Discover every module type annotated with
        /// <see cref="CommandModuleAttribute"/> in <paramref name="assembly"/>
        /// and yield their <see cref="ModuleEntry"/> records.
        /// </summary>
        /// <param name="assembly">Assembly to scan.</param>
        /// <param name="services">Optional service provider used to resolve constructor arguments for modules without a parameterless constructor.</param>
        public List<ModuleEntry> DiscoverFromAssembly(Assembly assembly, IServiceProvider? services = null)
        {
            return DiscoverFromAssembly(assembly, services, skipNames: null);
        }

        /// <summary>
        /// Discovery overload that honours a caller-supplied set of
        /// already-registered module names. Types whose
        /// <see cref="CommandModuleAttribute.Name"/> appears in
        /// <paramref name="skipNames"/> are skipped <b>before</b>
        /// activation — which matters for optional modules whose ctor
        /// dependencies aren't satisfiable in this host. The registry's
        /// own <c>DiscoverFromAssembly</c> uses this overload to pass
        /// every already-registered module name, so a pre-registered
        /// canonical instance (supplied by the host to satisfy its
        /// dependencies) shields the reflection pass from activating
        /// the same module a second time.
        /// </summary>
        /// <param name="assembly">Assembly to scan.</param>
        /// <param name="services">Service provider for ctor injection.</param>
        /// <param name="skipNames">Module names to skip. May be <see langword="null"/>.</param>
        public List<ModuleEntry> DiscoverFromAssembly(Assembly assembly, IServiceProvider? services, ISet<string>? skipNames)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            List<ModuleEntry> results = new List<ModuleEntry>();
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types != null ? FilterNonNull(ex.Types) : Array.Empty<Type>(); }

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t.IsAbstract || t.IsInterface) continue;
                if (skipNames != null && skipNames.Count > 0)
                {
                    CommandModuleAttribute? peek = (CommandModuleAttribute?)Attribute.GetCustomAttribute(t, typeof(CommandModuleAttribute));
                    if (peek == null) continue;
                    string peekName = string.IsNullOrWhiteSpace(peek.Name) ? StripCommandModuleSuffix(t.Name) : peek.Name;
                    if (skipNames.Contains(peekName)) continue;
                }
                // Best-effort by design: one module whose dependencies this host does not
                // register must not take down every other module in the assembly. Before this
                // catch, an unactivatable optional module (dap.cpu.* needing a DapDebugSession)
                // threw straight out of the whole CliIntegrationBootstrap, so a host that simply
                // had no DAP server got NO commands at all. Hosts previously had to know every
                // such module's name up front and pass it in skipNames, which does not scale.
                //
                // Explicit registration keeps the strict contract: AddModule passes an instance,
                // and a direct BuildModule call still throws.
                ModuleEntry? entry;
                try
                {
                    entry = BuildModule(t, instance: null, services: services);
                }
                catch (InvalidOperationException ex)
                {
                    _skipped.Add(new SkippedModule(t, ex.Message));
                    continue;
                }
                if (entry != null) results.Add(entry);
            }
            return results;
        }

        /// <summary>
        /// Instantiates a module type. Prefers the parameterless constructor
        /// when present; otherwise picks the widest public constructor whose
        /// every parameter resolves against <paramref name="services"/>.
        /// </summary>
        /// <param name="moduleType">The class to activate.</param>
        /// <param name="services">Optional service provider; required when no parameterless constructor exists.</param>
        /// <returns>The constructed instance.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the type has no parameterless constructor and either no
        /// service provider was supplied or no constructor could be fully
        /// resolved against the one that was.
        /// </exception>
        private static object ActivateModuleInstance(Type moduleType, IServiceProvider? services)
        {
            ConstructorInfo? parameterless = moduleType.GetConstructor(Type.EmptyTypes);
            if (parameterless != null) return parameterless.Invoke(null);

            if (services == null)
            {
                throw new InvalidOperationException(
                    "Cannot instantiate module type " + moduleType.FullName +
                    ": no parameterless constructor, and no IServiceProvider was supplied for constructor injection");
            }

            ConstructorInfo[] ctors = moduleType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            ConstructorInfo? best = null;
            object?[]? bestArgs = null;
            int bestLen = -1;

            for (int i = 0; i < ctors.Length; i++)
            {
                ConstructorInfo c = ctors[i];
                ParameterInfo[] parms = c.GetParameters();
                bool resolvable = true;
                object?[] args = new object?[parms.Length];
                for (int j = 0; j < parms.Length; j++)
                {
                    object? resolved = services.GetService(parms[j].ParameterType);
                    if (resolved == null)
                    {
                        resolvable = false;
                        break;
                    }
                    args[j] = resolved;
                }
                if (resolvable && parms.Length > bestLen)
                {
                    best = c;
                    bestArgs = args;
                    bestLen = parms.Length;
                }
            }

            if (best == null || bestArgs == null)
            {
                throw new InvalidOperationException(
                    "No constructor on module type " + moduleType.FullName +
                    " could be fully resolved from the service provider");
            }

            return best.Invoke(bestArgs);
        }

        private CompiledCommand BuildCommand(ModuleEntry entry, MethodInfo method, CommandAttribute cmdAttr)
        {
            ParameterInfo[] parameters = method.GetParameters();

            List<IParameterDescriptor> argDescriptors = new List<IParameterDescriptor>();
            List<IOptionDescriptor> optDescriptors = new List<IOptionDescriptor>();
            bool expectsContext = false;
            int positionCounter = 0;

            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo p = parameters[i];

                if (p.ParameterType == typeof(ICommandContext))
                {
                    if (i != parameters.Length - 1)
                    {
                        throw new InvalidOperationException(
                            "ICommandContext parameter must be last on method " + method.Name);
                    }
                    expectsContext = true;
                    continue;
                }

                OptAttribute? opt = (OptAttribute?)Attribute.GetCustomAttribute(p, typeof(OptAttribute));
                ArgAttribute? arg = (ArgAttribute?)Attribute.GetCustomAttribute(p, typeof(ArgAttribute));

                if (opt != null && arg != null)
                {
                    throw new InvalidOperationException(
                        "Parameter '" + p.Name + "' on method " + method.Name +
                        " is decorated with both [Arg] and [Opt]");
                }

                bool hasDefault = p.HasDefaultValue;
                object? defaultValue = hasDefault ? p.DefaultValue : null;

                if (opt != null)
                {
                    optDescriptors.Add(BuildOption(p, opt, hasDefault, defaultValue));
                }
                else
                {
                    // [Arg] is optional — untagged parameters are treated as positional arguments.
                    argDescriptors.Add(BuildArg(p, arg, positionCounter++, hasDefault, defaultValue));
                }
            }

            CommandDescriptor desc = new CommandDescriptor(
                path: cmdAttr.Name,
                description: cmdAttr.Description,
                category: cmdAttr.Category ?? entry.Category,
                detailedHelp: cmdAttr.DetailedHelp,
                aliases: cmdAttr.Aliases,
                parameters: argDescriptors,
                options: optDescriptors,
                moduleName: entry.Name,
                hidden: cmdAttr.Hidden,
                requiresMachineThread: cmdAttr.RequiresMachineThread);

            CompiledCommand.HandlerInvoker invoker = CompileInvoker(method);

            bool returnsVoid = method.ReturnType == typeof(void);
            bool returnsResult = typeof(ICommandResult).IsAssignableFrom(method.ReturnType);

            return new CompiledCommand(desc, entry, invoker, expectsContext, returnsVoid, returnsResult);
        }

        private static IParameterDescriptor BuildArg(
            ParameterInfo p, ArgAttribute? arg, int position, bool hasDefault, object? defaultValue)
        {
            string name = arg != null && !string.IsNullOrWhiteSpace(arg.Name) ? arg.Name : p.Name ?? "arg" + position;
            string desc = arg?.Description ?? string.Empty;
            ParameterType pt = arg != null ? arg.Type : InferParameterType(p.ParameterType);

            // Required resolution:
            //  1. [Arg(Required = true)] wins outright.
            //  2. CLR default value → optional.
            //  3. [Arg(Required = false)] on a reference type → optional
            //     (reference types accept null naturally).
            //  4. Otherwise → required.
            bool required;
            if (arg != null && arg.Required) required = true;
            else if (hasDefault) required = false;
            else if (arg != null && !arg.Required && !p.ParameterType.IsValueType) required = false;
            else required = true;

            object? def = hasDefault ? defaultValue : arg?.DefaultValue;
            return new ParameterDescriptor(
                name: name,
                description: desc,
                type: pt,
                clrType: p.ParameterType,
                position: position,
                required: required,
                defaultValue: def,
                completions: null,
                validator: null)
            {
                IsRest = arg?.Rest ?? false,
            };
        }

        private static IOptionDescriptor BuildOption(
            ParameterInfo p, OptAttribute opt, bool hasDefault, object? defaultValue)
        {
            string name = string.IsNullOrWhiteSpace(opt.Name) ? (p.Name ?? "opt") : opt.Name;
            ParameterType pt = opt.Type;
            if (pt == ParameterType.String) pt = InferParameterType(p.ParameterType);
            bool isFlag = p.ParameterType == typeof(bool);
            bool required = opt.Required;
            object? def = hasDefault ? defaultValue : opt.DefaultValue;
            return new OptionDescriptor(
                name: name,
                aliases: opt.Aliases,
                description: opt.Description,
                type: pt,
                clrType: p.ParameterType,
                required: required,
                isFlag: isFlag,
                defaultValue: def,
                completions: null,
                validator: null);
        }

        private static ParameterType InferParameterType(Type t)
        {
            if (t == typeof(bool)) return ParameterType.Bool;
            if (t == typeof(int) || t == typeof(short) || t == typeof(byte)
                || t == typeof(uint) || t == typeof(ushort) || t == typeof(sbyte)) return ParameterType.Int;
            if (t == typeof(long) || t == typeof(ulong)) return ParameterType.Long;
            if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return ParameterType.Double;
            if (t.IsEnum) return ParameterType.Enum;
            if (t == typeof(System.IO.FileInfo)) return ParameterType.File;
            if (t == typeof(System.IO.DirectoryInfo)) return ParameterType.Directory;
            return ParameterType.String;
        }

        private static CompiledCommand.HandlerInvoker CompileInvoker(MethodInfo method)
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            ParameterExpression argsParam = Expression.Parameter(typeof(object?[]), "args");

            ParameterInfo[] parms = method.GetParameters();
            Expression[] argExprs = new Expression[parms.Length];
            for (int i = 0; i < parms.Length; i++)
            {
                Expression indexed = Expression.ArrayIndex(argsParam, Expression.Constant(i));
                argExprs[i] = Expression.Convert(indexed, parms[i].ParameterType);
            }

            Expression call;
            if (method.IsStatic)
            {
                call = Expression.Call(method, argExprs);
            }
            else
            {
                Expression castInstance = Expression.Convert(instanceParam, method.DeclaringType!);
                call = Expression.Call(castInstance, method, argExprs);
            }

            Expression body;
            if (method.ReturnType == typeof(void))
            {
                Expression nullReturn = Expression.Constant(null, typeof(object));
                body = Expression.Block(call, nullReturn);
            }
            else
            {
                body = Expression.Convert(call, typeof(object));
            }

            Expression<CompiledCommand.HandlerInvoker> lambda =
                Expression.Lambda<CompiledCommand.HandlerInvoker>(body, instanceParam, argsParam);
            return lambda.Compile();
        }

        private static string StripCommandModuleSuffix(string name)
        {
            if (name.EndsWith("CommandModule", StringComparison.Ordinal))
                return name.Substring(0, name.Length - "CommandModule".Length);
            if (name.EndsWith("Module", StringComparison.Ordinal))
                return name.Substring(0, name.Length - "Module".Length);
            return name;
        }

        private static Type[] FilterNonNull(Type?[] input)
        {
            int count = 0;
            for (int i = 0; i < input.Length; i++) if (input[i] != null) count++;
            Type[] result = new Type[count];
            int cursor = 0;
            for (int i = 0; i < input.Length; i++)
            {
                Type? t = input[i];
                if (t != null) result[cursor++] = t;
            }
            return result;
        }
    }
}
