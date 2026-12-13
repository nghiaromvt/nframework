#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace NFramework
{
    public enum TsvRowDiffType
    {
        Added,
        Modified,
        Removed
    }

    public sealed class TsvFieldDiff
    {
        public string FieldName { get; }
        public string OldValue { get; }
        public string NewValue { get; }

        public TsvFieldDiff(string fieldName, string oldValue, string newValue)
        {
            FieldName = fieldName;
            OldValue = oldValue;
            NewValue = newValue;
        }
    }

    public sealed class TsvRowDiff
    {
        public int RowIndex { get; }
        public TsvRowDiffType ChangeType { get; }
        public IReadOnlyList<TsvFieldDiff> Fields { get; }

        public TsvRowDiff(int rowIndex, TsvRowDiffType changeType, IReadOnlyList<TsvFieldDiff> fields)
        {
            RowIndex = rowIndex;
            ChangeType = changeType;
            Fields = fields;
        }
    }

    public sealed class TsvDiffResult
    {
        public int AddedCount { get; }
        public int ModifiedCount { get; }
        public int RemovedCount { get; }
        public int UnchangedCount { get; }
        public bool HasChanges => AddedCount > 0 || ModifiedCount > 0 || RemovedCount > 0;
        public IReadOnlyList<TsvRowDiff> Rows { get; }

        public TsvDiffResult(
            int addedCount,
            int modifiedCount,
            int removedCount,
            int unchangedCount,
            IReadOnlyList<TsvRowDiff> rows)
        {
            AddedCount = addedCount;
            ModifiedCount = modifiedCount;
            RemovedCount = removedCount;
            UnchangedCount = unchangedCount;
            Rows = rows;
        }

        public string GetSummaryText()
        {
            if (!HasChanges)
            {
                return "No changes";
            }

            var parts = new List<string>(3);
            if (AddedCount > 0)
            {
                parts.Add($"+{AddedCount}");
            }

            if (ModifiedCount > 0)
            {
                parts.Add($"~{ModifiedCount}");
            }

            if (RemovedCount > 0)
            {
                parts.Add($"-{RemovedCount}");
            }

            return string.Join(" ", parts);
        }
    }

    public static class TsvDiffCalculator
    {
        private readonly struct MemberAccessor
        {
            public readonly string DisplayName;
            public readonly Func<object, object> Getter;

            public MemberAccessor(string displayName, Func<object, object> getter)
            {
                DisplayName = displayName;
                Getter = getter;
            }
        }

        public static TsvDiffResult Compute<T>(IReadOnlyList<T> oldItems, IReadOnlyList<T> newItems) where T : class
        {
            var oldCount = oldItems?.Count ?? 0;
            var newCount = newItems?.Count ?? 0;
            var minCount = Math.Min(oldCount, newCount);

            var accessors = BuildAccessors(typeof(T));
            var rows = new List<TsvRowDiff>();
            int addedCount = 0;
            int modifiedCount = 0;
            int removedCount = 0;
            int unchangedCount = 0;

            for (int i = 0; i < minCount; i++)
            {
                var oldItem = oldItems[i];
                var newItem = newItems[i];
                var changedFields = new List<TsvFieldDiff>();

                for (int m = 0; m < accessors.Count; m++)
                {
                    var accessor = accessors[m];
                    var oldVal = oldItem != null ? accessor.Getter(oldItem) : null;
                    var newVal = newItem != null ? accessor.Getter(newItem) : null;

                    if (!AreValuesEqual(oldVal, newVal))
                    {
                        changedFields.Add(new TsvFieldDiff(
                            accessor.DisplayName,
                            FormatValue(oldVal),
                            FormatValue(newVal)));
                    }
                }

                if (changedFields.Count > 0)
                {
                    modifiedCount++;
                    rows.Add(new TsvRowDiff(i, TsvRowDiffType.Modified, changedFields));
                }
                else
                {
                    unchangedCount++;
                }
            }

            for (int i = oldCount; i < newCount; i++)
            {
                var newItem = newItems[i];
                var fields = new List<TsvFieldDiff>(accessors.Count);

                for (int m = 0; m < accessors.Count; m++)
                {
                    var accessor = accessors[m];
                    var newVal = newItem != null ? accessor.Getter(newItem) : null;
                    fields.Add(new TsvFieldDiff(accessor.DisplayName, string.Empty, FormatValue(newVal)));
                }

                addedCount++;
                rows.Add(new TsvRowDiff(i, TsvRowDiffType.Added, fields));
            }

            for (int i = newCount; i < oldCount; i++)
            {
                var oldItem = oldItems[i];
                var fields = new List<TsvFieldDiff>(accessors.Count);

                for (int m = 0; m < accessors.Count; m++)
                {
                    var accessor = accessors[m];
                    var oldVal = oldItem != null ? accessor.Getter(oldItem) : null;
                    fields.Add(new TsvFieldDiff(accessor.DisplayName, FormatValue(oldVal), string.Empty));
                }

                removedCount++;
                rows.Add(new TsvRowDiff(i, TsvRowDiffType.Removed, fields));
            }

            return new TsvDiffResult(addedCount, modifiedCount, removedCount, unchangedCount, rows);
        }

        private static List<MemberAccessor> BuildAccessors(Type targetType)
        {
            const BindingFlags FLAGS = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var accessors = new List<MemberAccessor>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var field in targetType.GetFields(FLAGS))
            {
                if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), true))
                {
                    continue;
                }

                var columnAttr = field.GetCustomAttribute<TSVColumnAttribute>(true);
                var displayName = columnAttr != null ? columnAttr.Name : field.Name.TrimStart('_');
                if (seenNames.Add(displayName))
                {
                    var captured = field;
                    accessors.Add(new MemberAccessor(displayName, instance => captured.GetValue(instance)));
                }
            }

            foreach (var prop in targetType.GetProperties(FLAGS))
            {
                if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                var columnAttr = prop.GetCustomAttribute<TSVColumnAttribute>(true);
                if (columnAttr == null)
                {
                    continue;
                }

                var displayName = columnAttr.Name;
                if (seenNames.Add(displayName))
                {
                    var captured = prop;
                    accessors.Add(new MemberAccessor(displayName, instance => captured.GetValue(instance)));
                }
            }

            return accessors;
        }

        private static bool AreValuesEqual(object a, object b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a == null || b == null)
            {
                return false;
            }

            if (a is IList listA && b is IList listB)
            {
                if (listA.Count != listB.Count)
                {
                    return false;
                }

                for (int i = 0; i < listA.Count; i++)
                {
                    if (!AreValuesEqual(listA[i], listB[i]))
                    {
                        return false;
                    }
                }

                return true;
            }

            return Equals(a, b);
        }

        private static string FormatValue(object value)
        {
            if (value == null)
            {
                return "<null>";
            }

            if (value is IList list)
            {
                var items = new string[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    items[i] = FormatValue(list[i]);
                }

                return $"[{string.Join(", ", items)}]";
            }

            if (value is IFormattable formattable)
            {
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            }

            return value.ToString();
        }
    }
}
#endif
