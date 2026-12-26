#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Reflection;
using System.Threading;
using NekoLib.Data.Dynamic;

namespace NekoLib.Data.Mapping
{
    /// <summary>
    /// Builds and caches one DTO binding plan per target type and reader schema.
    /// </summary>
    internal static class ReaderDtoMapper
    {
        public static void ValidateTargetType(Type targetType)
        {
            if (targetType == null)
                throw new ArgumentNullException(nameof(targetType));
            if (targetType == typeof(object) || targetType == typeof(DynamicRow))
            {
                throw new InvalidOperationException(
                    "Object and DynamicRow targets belong to the dynamic API, not the DTO mapper.");
            }
            if (targetType.IsInterface || targetType.IsAbstract || targetType.ContainsGenericParameters)
            {
                throw new InvalidOperationException(
                    "DTO type '" + targetType.FullName + "' must be a concrete closed type.");
            }
            if (!targetType.IsValueType && targetType.GetConstructor(Type.EmptyTypes) == null)
            {
                throw new InvalidOperationException(
                    "DTO type '" + targetType.FullName + "' must have a public parameterless constructor.");
            }
        }

        // One instance per result set. No reader, row, policy or event handler is cached.
        internal struct ResultMapper<T>
        {
            private ReaderBindingPlan? _plan;

            public T Map(DbDataReader reader, DataMappingFailureMode failureMode,
                ReadTypeAdaptationContext adaptationContext)
            {
                ValidateFailureMode(failureMode);
                _plan ??= PlanCache<T>.Resolve(reader);
                return (T)_plan.Map(reader, failureMode, adaptationContext);
            }
        }

        // Share immutable property metadata and eight slots per DTO type.
        // Readers keep their own plan reference even after eviction.
        private static class PlanCache<T>
        {
            private static readonly Dictionary<string, PropertyInfo> Properties = WritableProperties(typeof(T));
            private static readonly ReaderBindingPlan?[] Plans = new ReaderBindingPlan?[8];
            private static readonly object PublishLock = new object();
            private static int _next = -1;
            private static uint _state = 0x85ebca6bu;
            private static int _hand;
            private static int _refresh;

            public static ReaderBindingPlan Resolve(DbDataReader reader)
            {
                for (int i = 0; i < Plans.Length; i++)
                {
                    var plan = Volatile.Read(ref Plans[i]);
                    if (plan != null && plan.Matches(reader))
                        return plan.MarkUsed();
                }

                // Capture the schema outside the lock. A provider may block or reenter the gateway.
                var names = new string[reader.FieldCount];
                var types = new Type[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = reader.GetName(i);
                    types[i] = FieldType(reader, i);
                }

                lock (PublishLock)
                {
                    // A competing reader may have published this shape during the first scan.
                    foreach (var plan in Plans)
                        if (plan != null && plan.Matches(names, types))
                            return plan.MarkUsed();

                    var created = CreatePlan(names, types);
                    int publication = unchecked(++_next);
                    int slot = Plans[Plans.Length - 1] == null ? publication : ReplacementSlot();
                    Volatile.Write(ref Plans[slot], created);
                    return created;
                }
            }

            // Only accessed under PublishLock. A nonzero xorshift state breaks
            // the fixed alignment between a scan and the order of eviction.
            private static int NextSlot()
            {
                uint x = _state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                _state = x;
                return (int)(x >> 29);
            }

            private static int ReplacementSlot()
            {
                // Usually retry the last slot when the new plan has not been reused.
                // Occasionally move on to let a changing workload replace old plans.
                if (_refresh > 0 || NextSlot() == 0)
                {
                    if (_refresh > 0) _refresh--;
                    _hand = (_hand + 1) % Plans.Length;
                }

                // Readers can set the hint concurrently. Bound this pass to one turn.
                int skipped = 0;
                while (skipped < Plans.Length && Plans[_hand]!.RecentlyUsed)
                {
                    Plans[_hand]!.RecentlyUsed = false;
                    _hand = (_hand + 1) % Plans.Length;
                    skipped++;
                }
                // After clearing a nearly full set of hints, give the following
                // misses a pass through the cache before retrying a slot.
                if (skipped >= Plans.Length - 1)
                    _refresh = Plans.Length - 1;
                return _hand;
            }

            private static ReaderBindingPlan CreatePlan(string[] names, Type[] types)
            {
                var bindings = new List<ReaderPropertyBinding>();
                for (int ordinal = 0; ordinal < names.Length; ordinal++)
                {
                    if (Properties.TryGetValue(names[ordinal], out var property))
                        bindings.Add(new ReaderPropertyBinding(names[ordinal], ordinal, property));
                }
                return new ReaderBindingPlan(typeof(T), names, types, bindings.ToArray());
            }
        }

        private static Type FieldType(DbDataReader reader, int ordinal)
        {
            try { return reader.GetFieldType(ordinal) ?? typeof(object); }
            catch { return typeof(object); }
        }

        private static Dictionary<string, PropertyInfo> WritableProperties(Type targetType)
        {
            var properties = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.CanWrite)
                    properties[property.Name] = property;
            }
            return properties;
        }

        private static void ValidateFailureMode(DataMappingFailureMode failureMode)
        {
            if (failureMode != DataMappingFailureMode.Strict &&
                failureMode != DataMappingFailureMode.Lenient)
            {
                throw new ArgumentOutOfRangeException(nameof(failureMode));
            }
        }

        private sealed class ReaderBindingPlan
        {
            // This hint only affects eviction. Bindings are immutable, and
            // in-flight mappers can keep using a plan after it leaves the cache.
            public volatile bool RecentlyUsed;

            public ReaderBindingPlan MarkUsed()
            {
                if (!RecentlyUsed) RecentlyUsed = true;
                return this;
            }

            private readonly Type _targetType;
            private readonly string[] _names;
            private readonly Type[] _types;
            private readonly ReaderPropertyBinding[] _bindings;

            public ReaderBindingPlan(Type targetType, string[] names, Type[] types, ReaderPropertyBinding[] bindings)
            {
                _targetType = targetType;
                _names = names;
                _types = types;
                _bindings = bindings;
            }

            public bool Matches(string[] names, Type[] types)
            {
                if (_names.Length != names.Length)
                    return false;
                for (int i = 0; i < names.Length; i++)
                {
                    if (!string.Equals(_names[i], names[i], StringComparison.Ordinal) || _types[i] != types[i])
                        return false;
                }
                return true;
            }

            public bool Matches(DbDataReader reader)
            {
                if (_names.Length != reader.FieldCount)
                    return false;
                for (int i = 0; i < _names.Length; i++)
                {
                    if (!string.Equals(_names[i], reader.GetName(i), StringComparison.Ordinal) ||
                        _types[i] != FieldType(reader, i))
                        return false;
                }
                return true;
            }

            public object Map(
                DbDataReader reader,
                DataMappingFailureMode failureMode,
                ReadTypeAdaptationContext? adaptationContext)
            {
                object? instance = Activator.CreateInstance(_targetType);
                if (instance == null)
                {
                    throw new InvalidOperationException(
                        "Could not construct DTO type '" + _targetType.FullName + "'.");
                }

                for (int index = 0; index < _bindings.Length; index++)
                {
                    ReaderPropertyBinding binding = _bindings[index];
                    try
                    {
                        object rawValue = reader.GetValue(binding.Ordinal);
                        TypeAdaptationEventArgs? completedAdaptation;
                        object? converted = DataValueConverter.ConvertValue(
                            rawValue,
                            binding.Property.PropertyType,
                            adaptationContext,
                            _targetType,
                            binding.Property.Name,
                            binding.ColumnName,
                            out completedAdaptation);
                        binding.Property.SetValue(instance, converted, null);
                        if (completedAdaptation != null)
                            adaptationContext!.Report(completedAdaptation);
                    }
                    catch (Exception ex)
                    {
                        Exception cause = ex is TargetInvocationException && ex.InnerException != null
                            ? ex.InnerException
                            : ex;
                        TypeAdaptationException? adaptationFailure = cause as TypeAdaptationException;
                        bool policyFailure = adaptationFailure != null &&
                            (adaptationFailure.ReasonCode ==
                                TypeAdaptationReasonCode.LossyAdaptationNotAuthorized ||
                             adaptationFailure.ReasonCode ==
                                TypeAdaptationReasonCode.MaterializationRuleMissing);
                        if (failureMode == DataMappingFailureMode.Lenient && !policyFailure)
                            continue;

                        Type sourceType = GetSourceType(reader, binding);
                        throw new DataMappingException(
                            binding.ColumnName,
                            binding.Property.Name,
                            sourceType,
                            binding.Property.PropertyType,
                            cause);
                    }
                }

                return instance;
            }

            private static Type GetSourceType(
                DbDataReader reader,
                ReaderPropertyBinding binding)
            {
                try
                {
                    object value = reader.GetValue(binding.Ordinal);
                    return value == null || value is DBNull
                        ? FieldType(reader, binding.Ordinal)
                        : value.GetType();
                }
                catch
                {
                    return FieldType(reader, binding.Ordinal);
                }
            }
        }

        private sealed class ReaderPropertyBinding
        {
            public ReaderPropertyBinding(
                string columnName,
                int ordinal,
                PropertyInfo property)
            {
                ColumnName = columnName;
                Ordinal = ordinal;
                Property = property;
            }

            public string ColumnName { get; }
            public int Ordinal { get; }
            public PropertyInfo Property { get; }
        }
    }
}
