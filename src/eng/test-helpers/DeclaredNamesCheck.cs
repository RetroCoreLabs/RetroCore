//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace RetroCore.Testing
{
    /// <summary>
    /// Looks at the names a package declares and tells which of them are not written as the C# standard of
    /// this repository wants them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The naming rules in <c>.editorconfig</c> stop a build on a name with the wrong first letter or the
    /// wrong prefix. They cannot say that no underscore stands inside a name, so <c>Read_Byte</c> passes
    /// them. This check is for that, and it looks at the prefixes and first letters too.
    /// </para>
    /// <para>
    /// A test method may have underscores (<c>Read_OfAnEmptyStore_GivesZero</c>). Names of locals are not
    /// in a compiled package, so they are not seen here.
    /// </para>
    /// </remarks>
    internal static class DeclaredNamesCheck
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>
        /// Looks at every type of a package in one namespace and below it.
        /// </summary>
        /// <param name="assembly">
        /// The compiled package.
        /// </param>
        /// <param name="nameSpace">
        /// The namespace.
        /// </param>
        /// <returns>
        /// One line for each wrong name, or an empty text when all are right.
        /// </returns>
        public static string WrongNames(Assembly assembly, string nameSpace)
        {
            StringBuilder wrong = new StringBuilder();
            Type[] types = assembly.GetTypes();
            int looked = 0;
            for (int i = 0; i < types.Length; i++)
            {
                string? own = types[i].Namespace;
                if (own == null || !own.StartsWith(nameSpace, StringComparison.Ordinal)) continue;
                LookAt(types[i], wrong);
                looked++;
            }

            if (looked == 0) wrong.Append("no type in ").Append(nameSpace);
            return wrong.ToString();
        }

        /// <summary>
        /// Looks at one type and all it declares.
        /// </summary>
        /// <param name="type">
        /// The type.
        /// </param>
        /// <returns>
        /// One line for each wrong name, or an empty text when all are right.
        /// </returns>
        public static string WrongNames(Type type)
        {
            StringBuilder wrong = new StringBuilder();
            LookAt(type, wrong);
            return wrong.ToString();
        }

        private static void LookAt(Type type, StringBuilder wrong)
        {
            if (IsMadeByTheCompiler(type)) return;

            string name = type.Name;
            int generic = name.IndexOf('`');
            if (generic >= 0) name = name.Substring(0, generic);
            if (!IsPascalCase(name)) Report(type, "type", name, wrong);

            MemberInfo[] members = type.GetMembers(Declared);
            for (int i = 0; i < members.Length; i++)
            {
                MemberInfo member = members[i];
                if (member is Type || IsMadeByTheCompiler(member)) continue;
                if (member is FieldInfo field)
                {
                    if (!field.IsSpecialName && !IsRight(field)) Report(type, "field", field.Name, wrong);
                }
                else if (member is MethodBase method)
                {
                    LookAtMethod(type, method, wrong);
                }
                else if (!IsPascalCase(LastPart(member.Name)))
                {
                    Report(type, member is EventInfo ? "event" : "property", member.Name, wrong);
                }
            }
        }

        private static void LookAtMethod(Type type, MethodBase method, StringBuilder wrong)
        {
            if (!method.IsSpecialName && !IsTestMethod(method) && !IsPascalCase(LastPart(method.Name)))
            {
                Report(type, "method", method.Name, wrong);
            }

            ParameterInfo[] parameters = method.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                string? name = parameters[i].Name;
                if (name != null && !IsCamelCase(name, 0)) Report(type, "parameter of " + method.Name, name, wrong);
            }
        }

        private static bool IsRight(FieldInfo field)
        {
            if (!field.IsPrivate || field.IsLiteral) return IsPascalCase(field.Name);
            if (field.IsStatic) return field.Name.StartsWith("s_", StringComparison.Ordinal) && IsCamelCase(field.Name, 2);
            return field.Name.Length > 1 && field.Name[0] == '_' && IsCamelCase(field.Name, 1);
        }

        private static bool IsPascalCase(string name)
        {
            return name.Length > 0 && char.IsUpper(name[0]) && name.IndexOf('_') < 0;
        }

        private static bool IsCamelCase(string name, int start)
        {
            return name.Length > start && char.IsLower(name[start]) && name.IndexOf('_', start) < 0;
        }

        // The name behind the interface of a member that is written for one interface only.
        private static string LastPart(string name)
        {
            return name.Substring(name.LastIndexOf('.') + 1);
        }

        private static bool IsMadeByTheCompiler(MemberInfo member)
        {
            return member.Name.IndexOf('<') >= 0 || member.IsDefined(typeof(CompilerGeneratedAttribute), false);
        }

        private static bool IsTestMethod(MethodBase method)
        {
            IList<CustomAttributeData> attributes = method.GetCustomAttributesData();
            for (int i = 0; i < attributes.Count; i++)
            {
                if (attributes[i].AttributeType.Namespace == "NUnit.Framework") return true;
            }
            return false;
        }

        private static void Report(Type type, string what, string name, StringBuilder wrong)
        {
            wrong.Append(type.FullName).Append(": ").Append(what).Append(' ').Append(name).Append('\n');
        }
    }
}
