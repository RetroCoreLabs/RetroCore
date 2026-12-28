//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Parsing;

namespace RetroCore.Commands.Binding
{
    /// <summary>
    /// Converts parsed tokens (or a UI-supplied value map) into a typed
    /// argument array ready to pass to a compiled handler delegate. Runs
    /// validators and applies defaults.
    /// </summary>
    public sealed class CommandBinder
    {
        private readonly List<ITypeConverter> _converters;

        /// <summary>
        /// Construct a binder with the default converter set. Callers may
        /// register additional converters via <see cref="AddConverter"/>
        /// before dispatching any commands.
        /// </summary>
        /// <param name="numericParser">Parser for integer literal bases.</param>
        public CommandBinder(INumericParser numericParser)
        {
            if (numericParser == null) throw new ArgumentNullException(nameof(numericParser));
            _converters = new List<ITypeConverter>
            {
                new StringTypeConverter(),
                new IntegerTypeConverter(numericParser),
                new FloatTypeConverter(),
                new BoolTypeConverter(),
                new EnumTypeConverter(),
                new FileInfoTypeConverter(),
                new DirectoryInfoTypeConverter(),
            };
        }

        /// <summary>Register an additional converter. Inserted at the front so it wins over defaults.</summary>
        /// <param name="converter">The converter to add.</param>
        public void AddConverter(ITypeConverter converter)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            _converters.Insert(0, converter);
        }

        /// <summary>
        /// Bind positional arguments and options from a structured invocation
        /// to a command's handler parameter array. Appends an <see cref="ICommandContext"/>
        /// into the final slot if the handler expects one.
        /// </summary>
        /// <param name="descriptor">The resolved command descriptor.</param>
        /// <param name="invocation">The incoming invocation.</param>
        /// <param name="ctx">The current context, injected as the final argument when required.</param>
        /// <param name="expectsContext"><see langword="true"/> when the handler's last parameter is an <see cref="ICommandContext"/>.</param>
        public BindResult Bind(
            ICommandDescriptor descriptor,
            ICommandInvocation invocation,
            ICommandContext ctx,
            bool expectsContext)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            if (invocation == null) throw new ArgumentNullException(nameof(invocation));

            // A word beyond what the command takes stops it: a misspelt option, or a word in the
            // wrong place, must not be dropped without anybody noticing (Ronny, 2026-12-28).
            if (invocation.Arguments.Count > descriptor.Parameters.Count)
            {
                return BindResult.Fail(TooManyWords(descriptor, invocation));
            }

            int paramCount = descriptor.Parameters.Count + descriptor.Options.Count + (expectsContext ? 1 : 0);
            object?[] args = new object?[paramCount];
            int cursor = 0;

            // Positional arguments.
            for (int i = 0; i < descriptor.Parameters.Count; i++)
            {
                IParameterDescriptor p = descriptor.Parameters[i];
                object? raw = i < invocation.Arguments.Count ? invocation.Arguments[i] : null;
                if (raw == null)
                {
                    if (p.Required)
                    {
                        return BindResult.Fail("Missing required argument '" + p.Name + "'");
                    }
                    args[cursor++] = p.DefaultValue;
                    continue;
                }

                if (!TryConvert(raw, p.Type, p.ClrType, out object? converted, out string? convertError))
                {
                    return BindResult.Fail("Argument '" + p.Name + "': " + convertError);
                }

                if (p.Validator != null)
                {
                    string? validationError = p.Validator(converted, ctx);
                    if (validationError != null)
                    {
                        return BindResult.Fail("Argument '" + p.Name + "': " + validationError);
                    }
                }

                args[cursor++] = converted;
            }

            // Named options.
            for (int i = 0; i < descriptor.Options.Count; i++)
            {
                IOptionDescriptor o = descriptor.Options[i];
                bool present = invocation.Options.TryGetValue(o.Name, out object? raw);
                if (!present)
                {
                    for (int a = 0; a < o.Aliases.Count && !present; a++)
                    {
                        present = invocation.Options.TryGetValue(o.Aliases[a], out raw);
                    }
                }
                if (!present)
                {
                    if (o.Required)
                    {
                        return BindResult.Fail("Missing required option '--" + o.Name + "'");
                    }
                    args[cursor++] = o.DefaultValue ?? DefaultFor(o.ClrType);
                    continue;
                }

                // Flag options: presence with no value implies 'true'.
                if (o.IsFlag && raw == null)
                {
                    args[cursor++] = true;
                    continue;
                }

                if (!TryConvert(raw, o.Type, o.ClrType, out object? converted, out string? convertError))
                {
                    return BindResult.Fail("Option '--" + o.Name + "': " + convertError);
                }

                if (o.Validator != null)
                {
                    string? validationError = o.Validator(converted, ctx);
                    if (validationError != null)
                    {
                        return BindResult.Fail("Option '--" + o.Name + "': " + validationError);
                    }
                }

                args[cursor++] = converted;
            }

            if (expectsContext)
            {
                args[cursor++] = ctx;
            }

            return BindResult.Ok(args);
        }

        /// <summary>The message for a word the command does not take.</summary>
        /// <param name="descriptor">The command.</param>
        /// <param name="invocation">The words given.</param>
        private static string TooManyWords(ICommandDescriptor descriptor, ICommandInvocation invocation)
        {
            int takes = descriptor.Parameters.Count;
            string word = invocation.Arguments[takes]?.ToString() ?? string.Empty;
            string count = takes == 0
                ? "takes no words"
                : "takes " + takes.ToString(System.Globalization.CultureInfo.InvariantCulture) + (takes == 1 ? " word" : " words");
            string kind = word.Length > 1 && word[0] == '-' && (word[1] == '-' || char.IsLetter(word[1])) ? " (it has no such option)" : string.Empty;
            return "'" + descriptor.Path + "' " + count + "; '" + word + "' is one too many" + kind;
        }

        private bool TryConvert(object? raw, ParameterType pt, Type clrType, out object? converted, out string? error)
        {
            for (int i = 0; i < _converters.Count; i++)
            {
                ITypeConverter conv = _converters[i];
                if (!conv.CanConvert(pt, clrType)) continue;
                if (conv.TryConvert(raw, clrType, out converted, out error)) return true;
                return false;       // first matching converter is authoritative
            }
            converted = null;
            error = "No converter registered for " + clrType.FullName;
            return false;
        }

        private static object? DefaultFor(Type t)
        {
            if (!t.IsValueType) return null;
            return Activator.CreateInstance(t);
        }
    }
}
