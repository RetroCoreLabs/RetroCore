//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base.Registers;
using NumericPresentation = RetroCore.Common.Numeric.NumericPresentation;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Base class concrete CPU register-containers inherit from.
    ///
    /// Concrete CPUs declare their architectural registers as virtual properties
    /// decorated with <see cref="RegisterAttribute"/>; classes group them with one or
    /// more <see cref="RegisterGroupAttribute"/> entries. At debugger-integration time
    /// (NOT on the hot path) <see cref="GetRegisterInfo"/> / <see cref="GetRegisterLayout"/>
    /// reflect over those attributes and produce a <see cref="RegisterInfo"/> /
    /// <see cref="RegisterLayout"/> snapshot the UI or GDB stub can render.
    ///
    /// Hot-path register access does NOT go through this class — concrete CPUs use
    /// direct field/struct access (Unsafe.Add on CpuState) for fetch/decode/execute.
    /// </summary>
    public class RegistersBase
    {

        #region Common registers across CPU's
        /// <summary>
        /// Program Counter - Points to the next instruction to execute
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter", IsPC = true, IsAddressRegister = true)]
        public virtual uint PC { get; set; } = 0x0000;

        /// <summary>
        /// FLAGS register - virtual property that CPUs can override
        /// Can be mapped to enum [Flags], individual bools, or integer representation
        /// </summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "CPU Status Register", IsFlagsRegister = true)]
        public virtual uint FLAGS { get; set; } = 0x0000;

        /// <summary>Returns the CPU's FLAGS register as an ASCII string in a CPU-specific format.</summary>
        /// <remarks>Base implementation returns an empty string; concrete CPUs override with their specific flag layout (e.g. <c>"SzAPc"</c> where uppercase = set and lowercase = clear).</remarks>
        /// <returns>String representation of the current flag state, or empty when the CPU has no override.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual string GetFlagsAsString()
        {
            return "";
        }

        /// <summary>Sets the CPU's FLAGS register from an ASCII string in a CPU-specific format.</summary>
        /// <remarks>Default implementation parses the <c>[XXXX]</c> hex form; concrete CPUs override to accept their per-flag character format.</remarks>
        /// <param name="flagsString">String representation of flags to parse and apply.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual void SetFlagsFromString(string flagsString)
        {
            // Default implementation: try to parse as hex if it looks like [XXXX] format
            if (flagsString.StartsWith("[") && flagsString.EndsWith("]") && flagsString.Length >= 3)
            {
                var hexPart = flagsString.Substring(1, flagsString.Length - 2);
                if (uint.TryParse(hexPart, System.Globalization.NumberStyles.HexNumber, null, out uint value))
                {
                    FLAGS = value;
                }
            }
        }

        /// <summary>
        /// Flags as ASCII string - editable property for GUI and console commands
        /// Shows flag state as readable text (e.g., "SzAPc" where uppercase = set, lowercase = clear)
        /// </summary>
        [Register("Flags", Group = "Core", DisplayOrder = 2, Description = "CPU Status Flags as ASCII (uppercase=set, lowercase=clear)")]
        public virtual string Flags
        {
            get => GetFlagsAsString();
            set => SetFlagsFromString(value);
        }

        #endregion


        #region Runtime registers

        /// <summary>IRQ latch — bits correspond to <see cref="IrqType"/> values.</summary>
        /// <remarks>Access via <see cref="SetIrqFlag"/> / <see cref="ClearIrqFlag"/> / <see cref="ReadIrqFlag"/> so subclasses can hook on every transition through <see cref="OnIrqFlagsChanged"/>.</remarks>
        private IrqType IrqFlags = IrqType.NONE;

        /// <summary>Construct a RegistersBase; all IRQ flags start cleared.</summary>
        public RegistersBase()
        {
            ClearAllIrqFlags();
        }

        /// <summary>Reset every IRQ bit to 0.</summary>
        public void ClearAllIrqFlags()
        {
            IrqFlags = IrqType.NONE;
            OnIrqFlagsChanged(IrqFlags);
        }

        /// <summary>Clear the bit(s) in <paramref name="type"/>.</summary>
        public void ClearIrqFlag(IrqType type)
        {
            IrqFlags &= ~type;
            OnIrqFlagsChanged(IrqFlags);
        }

        /// <summary>Set the bit(s) in <paramref name="type"/>.</summary>
        public void SetIrqFlag(IrqType type)
        {
            IrqFlags |= type;
            OnIrqFlagsChanged(IrqFlags);
        }

        /// <summary>True when any of the bits in <paramref name="type"/> are set.</summary>
        public bool ReadIrqFlag(IrqType type)
        {
            return (IrqFlags & type) != 0;
        }

        /// <summary>Hook fired whenever <see cref="IrqFlags"/> changes via <see cref="SetIrqFlag"/>, <see cref="ClearIrqFlag"/>, or <see cref="ClearAllIrqFlags"/>.</summary>
        /// <remarks>Concrete CPUs override to mirror the bitmask into a hot-path struct field — the MC6809 uses this to replace three <see cref="ReadIrqFlag"/> method calls per instruction with a single byte check. Default implementation is empty so every other CPU gets zero behavioural change.</remarks>
        /// <param name="current">New value of <see cref="IrqFlags"/> after the set / clear that triggered this call.</param>
        protected virtual void OnIrqFlagsChanged(IrqType current)
        {
        }


        /// <summary>
        /// Generate RegisterInfo automatically from RegisterAttribute-marked properties,
        /// falls back to PC register only if no attributes found
        /// </summary>
        /// <returns>Snapshot of this CPU's public registers with metadata.</returns>
        public virtual RegisterInfo GetRegisterInfo()
        {
            var ri = new RegisterInfo();
            ri.Flags = "";

            bool hasAttributedRegisters = false;
            var registerType = this.GetType();

            // First pass: look for RegisterAttribute-marked properties
            foreach (var property in registerType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var registerAttr = property.GetCustomAttribute<RegisterAttribute>();
                if (registerAttr != null)
                {
                    // Respect IsVisible — internal debug aids
                    // (FetchedValue, AddressAbsolute, …) keep the attribute
                    // so other tooling can find them, but they must NOT
                    // leak into the DAP variables surface that an IDE
                    // shows the user.
                    if (!registerAttr.IsVisible) continue;
                    hasAttributedRegisters = true;
                    var name = registerAttr.Name ?? property.Name;
                    var value = property.GetValue(this);
                    var alias = registerAttr.Alias;
                    var isPC = registerAttr.IsPC;
                    var format = registerAttr.Format;
                    var bitWidth = registerAttr.BitWidth;

                    RegisterDetail detail;

                    // Auto-detect bit width if not specified
                    if (bitWidth == 0)
                    {
                        bitWidth = GetBitWidthFromType(property.PropertyType);
                    }

                    // Create RegisterDetail with proper bit width
                    switch (value)
                    {
                        case byte byteVal:
                            detail = new RegisterDetail(name, byteVal, alias);
                            break;
                        case ushort ushortVal:
                            detail = new RegisterDetail(name, ushortVal, format, alias, isPC);
                            break;
                        case uint uintVal:
                            detail = new RegisterDetail(name, uintVal, alias, isPC);
                            break;
                        case ulong ulongVal:
                            detail = new RegisterDetail(name, ulongVal, alias, isPC);
                            break;
                        case bool boolVal:
                            detail = new RegisterDetail(name, boolVal, alias);
                            break;
                        case string stringVal:
                            detail = new RegisterDetail(name, stringVal, alias);
                            break;
                        default:
                            // Try to convert to uint as fallback
                            try
                            {
                                var convertedVal = Convert.ToUInt32(value);
                                detail = new RegisterDetail(name, convertedVal, alias, isPC);
                            }
                            catch
                            {
                                continue; // Skip this property
                            }
                            break;
                    }

                    detail.registerDescription = registerAttr.Description ?? "";

                    // Apply the resolved width: the author's explicit BitWidth when they set one,
                    // otherwise the width auto-detected from the property's CLR type above. Re-reading
                    // registerAttr.BitWidth here (instead of the resolved local) is what used to throw
                    // the auto-detected value away, so every register that omitted BitWidth was
                    // reported at the attribute's old non-zero default width.
                    //
                    // String registers are the one exception: they are display-only text (FetchedName,
                    // the 6809 NAME / MODE probes) and their constructor sets registerSize = 0 on
                    // purpose, which is what keeps them out of the GDB index and off the DAP register
                    // surface. Never widen those.
                    if (value is not string)
                    {
                        detail.registerSize = GetRegisterSizeFromBitWidth(bitWidth);
                    }

                    if (format != NumericPresentation.Default)
                    {
                        detail.registerPresentation = format;
                    }

                    // Carry the execution-trace metadata so the generic tracer can
                    // select + order trace columns without a second reflection pass.
                    detail.ShowInTrace = registerAttr.ShowInTrace;
                    detail.TraceOrder = registerAttr.TraceOrder;

                    ri.AddRegister(detail);
                }
            }

            // Fallback: if no attributed registers found, add PC register
            if (!hasAttributedRegisters)
            {
                ri.AddRegister(new RegisterDetail("PC", (uint)this.PC));
            }

            return ri;
        }

        // ── Layout schema cache (one entry per concrete register-class Type) ──
        //
        // GetRegisterLayout used to walk reflection on every call: enumerate
        // RegisterGroupAttribute, enumerate properties, GetCustomAttribute on
        // each, sort by GroupOrder / DisplayOrder. DAP "Variables" requests
        // fire on every debugger step — running that walk at step rate is
        // wasteful when the metadata never changes for a given type.
        //
        // We now cache the *shape* of the layout per Type:
        //   - which groups exist, in what GroupOrder
        //   - which PropertyInfo + RegisterAttribute belong to each group,
        //     pre-sorted by DisplayOrder
        // Per-call we only do the work that actually changes — PropertyInfo.GetValue
        // for the current values + allocation of the result tree.

        private sealed class GroupSchema
        {
            public string GroupName = string.Empty;
            public string DisplayTitle = string.Empty;
            public int GroupOrder;
            public string Description = string.Empty;
            // Properties pre-sorted by DisplayOrder. Parallel arrays.
            public PropertyInfo[] Properties = Array.Empty<PropertyInfo>();
            public RegisterAttribute[] Metadata = Array.Empty<RegisterAttribute>();
        }

        private sealed class LayoutSchema
        {
            // Groups pre-sorted by GroupOrder; empty groups already dropped.
            public GroupSchema[] Groups = Array.Empty<GroupSchema>();
        }

        private static readonly ConcurrentDictionary<Type, LayoutSchema> _layoutSchemaCache = new ConcurrentDictionary<Type, LayoutSchema>();

        /// <summary>
        /// Generate register layout from RegisterGroupAttribute and RegisterAttribute metadata
        /// This method provides rich layout information with group headers and organization.
        /// </summary>
        /// <remarks>
        /// Reflection over the register-class attributes runs once per concrete type and is
        /// cached. Subsequent calls only allocate the result tree and call <c>GetValue</c>
        /// on each property — DAP "Variables" requests at step rate stay cheap.
        /// </remarks>
        /// <returns>RegisterLayout with organized groups and registers</returns>
        public virtual RegisterLayout GetRegisterLayout()
        {
            LayoutSchema schema = _layoutSchemaCache.GetOrAdd(this.GetType(), BuildLayoutSchema);

            RegisterLayout layout = new RegisterLayout();
            for (int g = 0; g < schema.Groups.Length; g++)
            {
                GroupSchema gs = schema.Groups[g];
                RegisterGroup group = new RegisterGroup
                {
                    GroupName = gs.GroupName,
                    DisplayTitle = gs.DisplayTitle,
                    GroupOrder = gs.GroupOrder,
                    Description = gs.Description
                };

                for (int p = 0; p < gs.Properties.Length; p++)
                {
                    PropertyInfo prop = gs.Properties[p];
                    RegisterAttribute meta = gs.Metadata[p];
                    RegisterEntry entry = new RegisterEntry
                    {
                        Name = prop.Name,
                        Value = prop.GetValue(this),
                        ValueType = prop.PropertyType,
                        Metadata = meta,
                        IsSpacerAfter = meta.IsSpacerAfter
                    };
                    group.Registers.Add(entry);
                }

                layout.Groups.Add(group);
            }
            return layout;
        }

        /// <summary>Build the structural schema for a register-class type. Runs once per Type — result cached in <see cref="_layoutSchemaCache"/>.</summary>
        private static LayoutSchema BuildLayoutSchema(Type type)
        {
            // Collect group attribute set.
            object[] rawGroupAttrs = type.GetCustomAttributes(typeof(RegisterGroupAttribute), inherit: false);
            List<RegisterGroupAttribute> groupAttrs = new List<RegisterGroupAttribute>(rawGroupAttrs.Length);
            for (int i = 0; i < rawGroupAttrs.Length; i++)
            {
                groupAttrs.Add((RegisterGroupAttribute)rawGroupAttrs[i]);
            }

            // Sort by GroupOrder (selection sort — group count is tiny, ~3-8).
            for (int i = 0; i < groupAttrs.Count - 1; i++)
            {
                int minIndex = i;
                for (int j = i + 1; j < groupAttrs.Count; j++)
                {
                    if (groupAttrs[j].GroupOrder < groupAttrs[minIndex].GroupOrder)
                    {
                        minIndex = j;
                    }
                }
                if (minIndex != i)
                {
                    RegisterGroupAttribute tmp = groupAttrs[i];
                    groupAttrs[i] = groupAttrs[minIndex];
                    groupAttrs[minIndex] = tmp;
                }
            }

            // Collect every [Register]-decorated property once.
            PropertyInfo[] allProps = type.GetProperties();
            List<PropertyInfo> regProps = new List<PropertyInfo>();
            List<RegisterAttribute> regMeta = new List<RegisterAttribute>();
            for (int i = 0; i < allProps.Length; i++)
            {
                RegisterAttribute? attr = allProps[i].GetCustomAttribute<RegisterAttribute>();
                if (attr != null)
                {
                    regProps.Add(allProps[i]);
                    regMeta.Add(attr);
                }
            }

            // Bucket properties into groups + drop empty groups.
            List<GroupSchema> groups = new List<GroupSchema>(groupAttrs.Count);
            for (int gi = 0; gi < groupAttrs.Count; gi++)
            {
                RegisterGroupAttribute groupAttr = groupAttrs[gi];

                List<PropertyInfo> gprops = new List<PropertyInfo>();
                List<RegisterAttribute> gmeta = new List<RegisterAttribute>();
                for (int i = 0; i < regProps.Count; i++)
                {
                    RegisterAttribute m = regMeta[i];
                    if (m.Group == groupAttr.GroupName && m.IsVisible)
                    {
                        gprops.Add(regProps[i]);
                        gmeta.Add(m);
                    }
                }

                if (gprops.Count == 0) continue;

                // Sort the group's props by DisplayOrder (parallel sort).
                for (int i = 0; i < gprops.Count - 1; i++)
                {
                    int minIndex = i;
                    for (int j = i + 1; j < gprops.Count; j++)
                    {
                        if (gmeta[j].DisplayOrder < gmeta[minIndex].DisplayOrder)
                        {
                            minIndex = j;
                        }
                    }
                    if (minIndex != i)
                    {
                        PropertyInfo tmpP = gprops[i]; gprops[i] = gprops[minIndex]; gprops[minIndex] = tmpP;
                        RegisterAttribute tmpM = gmeta[i]; gmeta[i] = gmeta[minIndex]; gmeta[minIndex] = tmpM;
                    }
                }

                groups.Add(new GroupSchema
                {
                    GroupName = groupAttr.GroupName,
                    DisplayTitle = groupAttr.DisplayTitle,
                    GroupOrder = groupAttr.GroupOrder,
                    Description = groupAttr.Description,
                    Properties = gprops.ToArray(),
                    Metadata = gmeta.ToArray()
                });
            }

            return new LayoutSchema { Groups = groups.ToArray() };
        }

        /// <summary>Clear a halt condition. Used by CPUs that have explicit halt latches (PDP/ND family).</summary>
        public virtual void ClearHalt()
        {
            //used for cpu PDP and ND
        }

        /// <summary>
        /// Get bit width from property type for auto-detection
        /// </summary>
        private static int GetBitWidthFromType(Type propertyType)
        {
            if (propertyType == typeof(byte) || propertyType == typeof(sbyte))
                return 8;
            if (propertyType == typeof(ushort) || propertyType == typeof(short))
                return 16;
            if (propertyType == typeof(uint) || propertyType == typeof(int))
                return 32;
            if (propertyType == typeof(ulong) || propertyType == typeof(long))
                return 64;
            if (propertyType == typeof(bool))
                return 1;

            // For enum types, get the underlying type
            if (propertyType.IsEnum)
                return GetBitWidthFromType(Enum.GetUnderlyingType(propertyType));

            // Default to 32 for unknown types
            return 32;
        }

        /// <summary>
        /// Convert bit width to registerSize used by RegisterDetail
        /// </summary>
        private static byte GetRegisterSizeFromBitWidth(int bitWidth)
        {
            switch (bitWidth)
            {
                case 1: return 1;  // bool
                case 8: return 2;  // byte
                case 16: return 4; // ushort
                case 32: return 8; // uint
                case 64: return 16; // ulong (if needed)
                default: return 8; // Default to 32-bit
            }
        }

        #endregion

        #region Register watch — live accessor compilation

        // ── Live-accessor cache (one entry per concrete register-class Type + register name) ──
        //
        // A register watch (CpuBase.ArmRegisterWatch) samples a single register on EVERY
        // instruction while the debugger runs the CPU at full speed waiting for the trigger.
        // We therefore must NOT go through PropertyInfo.GetValue per sample — that boxes the
        // value type on every call and would shower the GC during a watched "continue".
        //
        // Instead we compile, once per (Type, register name), a strongly-typed accessor that
        // reads the [Register] property and zero-extends it to ulong with no boxing. The
        // compiled delegate is cached and reused for the lifetime of the process.
        //
        // NOTE: System.Linq.Expressions is compile-time metaprogramming, NOT LINQ query
        // operators (Where/Select/…). The "NO LINQ" rule targets per-element enumerator/
        // closure allocations on the hot path; building a cached accessor at arm-time is the
        // opposite of that — it removes the per-instruction allocation a reflective read has.

        private static readonly ConcurrentDictionary<(Type Type, string Name), (RegisterReadAccessor Read, int BitWidth)> _liveAccessorCache
            = new ConcurrentDictionary<(Type, string), (RegisterReadAccessor, int)>();

        /// <summary>
        /// Resolve a <see cref="RegisterAttribute"/>-decorated register by name and compile a
        /// zero-boxing accessor for it, suitable for per-instruction sampling by a register watch.
        /// </summary>
        /// <remarks>
        /// The accessor and its bit width are cached per concrete register-class type and register
        /// name, so the reflection + expression-compile cost is paid once. Matching is by the
        /// register's <see cref="RegisterAttribute.Name"/> (falling back to the property name),
        /// case-insensitive. Registers whose CLR type cannot be widened to an integral value
        /// (for example <see cref="string"/>) are rejected.
        /// </remarks>
        /// <param name="name">Register name as it appears in the debugger (e.g. <c>"USP"</c>).</param>
        /// <param name="read">On success, the compiled accessor.</param>
        /// <param name="bitWidth">On success, the register's bit width (explicit or auto-detected).</param>
        /// <returns><see langword="true"/> when a watchable register was found and an accessor built.</returns>
        public bool TryBuildLiveAccessor(string name, out RegisterReadAccessor read, out int bitWidth)
        {
            read = null!;
            bitWidth = 0;
            if (string.IsNullOrEmpty(name)) return false;

            Type concreteType = this.GetType();
            (Type, string) key = (concreteType, name);

            if (_liveAccessorCache.TryGetValue(key, out (RegisterReadAccessor Read, int BitWidth) cached))
            {
                // A previously-cached failure stores a null accessor — propagate it as "not found".
                if (cached.Read == null) return false;
                read = cached.Read;
                bitWidth = cached.BitWidth;
                return true;
            }

            (RegisterReadAccessor? Read, int BitWidth) built = BuildLiveAccessor(concreteType, name);
            _liveAccessorCache.TryAdd(key, (built.Read!, built.BitWidth));

            if (built.Read == null) return false;
            read = built.Read;
            bitWidth = built.BitWidth;
            return true;
        }

        /// <summary>
        /// The property behind a register the debugger shows, by the name it shows.
        /// </summary>
        /// <param name="name">
        /// The register's shown name, or the name of its property; upper and lower case are the same.
        /// </param>
        /// <returns>
        /// The property, or null when no shown register has that name.
        /// </returns>
        public PropertyInfo? FindRegisterProperty(string name) => FindRegisterProperty(GetType(), name, out _);

        // The shown name goes first: a class may show one register under the property name of another.
        private static PropertyInfo? FindRegisterProperty(Type concreteType, string name, out RegisterAttribute? attribute)
        {
            PropertyInfo[] props = concreteType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            PropertyInfo? byProperty = null;
            attribute = null;
            for (int i = 0; i < props.Length; i++)
            {
                RegisterAttribute? attr = props[i].GetCustomAttribute<RegisterAttribute>();
                if (attr == null) continue;
                if (string.Equals(attr.Name ?? props[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    attribute = attr;
                    return props[i];
                }
                if (byProperty == null && string.Equals(props[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    byProperty = props[i];
                    attribute = attr;
                }
            }
            return byProperty;
        }

        /// <summary>
        /// Compile the accessor for <paramref name="name"/> on <paramref name="concreteType"/>.
        /// Returns a null accessor when no matching watchable register exists.
        /// </summary>
        private static (RegisterReadAccessor? Read, int BitWidth) BuildLiveAccessor(Type concreteType, string name)
        {
            // Find the [Register] property whose attribute Name (or, failing that, property
            // name) matches case-insensitively. We scan public instance properties — the same
            // surface GetRegisterInfo()/GetRegisterLayout() expose.
            PropertyInfo? match = FindRegisterProperty(concreteType, name, out RegisterAttribute? matchAttr);

            if (match == null || matchAttr == null) return (null, 0);
            if (match.GetGetMethod() == null) return (null, 0); // write-only — nothing to read

            // Build: (RegistersBase r) => (ulong)(unsigned-widened)((ConcreteType)r).Property
            ParameterExpression param = Expression.Parameter(typeof(RegistersBase), "r");
            Expression instance = Expression.Convert(param, concreteType);
            Expression value = Expression.Property(instance, match);

            Expression? widened = WidenToUInt64(value, match.PropertyType);
            if (widened == null) return (null, 0); // e.g. string / unsupported — not watchable

            int bitWidth = matchAttr.BitWidth > 0
                ? matchAttr.BitWidth
                : GetBitWidthFromType(match.PropertyType);

            Expression<RegisterReadAccessor> lambda = Expression.Lambda<RegisterReadAccessor>(widened, param);
            RegisterReadAccessor accessor = lambda.Compile();
            return (accessor, bitWidth);
        }

        /// <summary>
        /// Produce an expression that zero-extends <paramref name="value"/> (of CLR type
        /// <paramref name="clrType"/>) into a <see cref="ulong"/>, or null when the type is
        /// not a watchable scalar.
        /// </summary>
        /// <remarks>
        /// Signed integral types are first converted to their unsigned counterpart of the same
        /// width so the widen is a zero-extension (a negative <see cref="int"/> register reads
        /// as its 32-bit two's-complement pattern, not a sign-extended 64-bit value). Booleans
        /// map to 0 / 1. Enums use their underlying integral type.
        /// </remarks>
        private static Expression? WidenToUInt64(Expression value, Type clrType)
        {
            // Enum → underlying integral, then fall through to the integral handling.
            if (clrType.IsEnum)
            {
                Type underlying = Enum.GetUnderlyingType(clrType);
                value = Expression.Convert(value, underlying);
                clrType = underlying;
            }

            if (clrType == typeof(bool))
            {
                // false → 0UL, true → 1UL (no direct bool→ulong conversion exists).
                return Expression.Condition(
                    value,
                    Expression.Constant(1UL, typeof(ulong)),
                    Expression.Constant(0UL, typeof(ulong)));
            }

            if (clrType == typeof(ulong)) return value;
            if (clrType == typeof(uint) || clrType == typeof(ushort) || clrType == typeof(byte) || clrType == typeof(char))
                return Expression.Convert(value, typeof(ulong));

            // Signed integrals: widen through the same-width unsigned type to zero-extend.
            // long → ulong is a direct bit-reinterpret of the full 64 bits.
            if (clrType == typeof(long))
                return Expression.Convert(value, typeof(ulong));
            if (clrType == typeof(int))
                return Expression.Convert(Expression.Convert(value, typeof(uint)), typeof(ulong));
            if (clrType == typeof(short))
                return Expression.Convert(Expression.Convert(value, typeof(ushort)), typeof(ulong));
            if (clrType == typeof(sbyte))
                return Expression.Convert(Expression.Convert(value, typeof(byte)), typeof(ulong));

            // string and anything else — not a watchable scalar register.
            return null;
        }

        #endregion
    }
}
