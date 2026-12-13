using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace NFramework.Editor
{
    [InitializeOnLoad]
    public static class TsvDiffDrawer
    {
        private sealed class DiffViewState
        {
            public bool ShowAdded = true;
            public bool ShowModified = true;
            public bool ShowRemoved = true;
            public string SearchQuery = string.Empty;
            public readonly HashSet<int> ExpandedRows = new();
            public Vector2 ScrollPosition;
        }

        private static readonly Dictionary<int, DiffViewState> _states = new();

        private static readonly Color _addedColor = new(0.35f, 0.85f, 0.4f);
        private static readonly Color _modifiedColor = new(1f, 0.78f, 0.25f);
        private static readonly Color _removedColor = new(0.95f, 0.35f, 0.35f);
        private static readonly Color _unchangedColor = new(0.65f, 0.65f, 0.65f);

        static TsvDiffDrawer()
        {
            TsvConfigSOBase.DrawDiffTabCallback = target => DrawForTarget(target, null);
        }

        public static void DrawForTarget(TsvConfigSOBase target, Action onReverted = null, bool useScrollView = false)
        {
            if (target == null)
            {
                return;
            }

            var diff = target.LastDiff;
            if (diff == null)
            {
                EditorGUILayout.HelpBox("No diff available yet. Click 'Fetch / Sync' to compare changes.", MessageType.Info);
                return;
            }

            var state = GetState(target.GetInstanceID());
            DrawSummaryBar(target, diff, onReverted);
            DrawFilterBar(state);

            if (!diff.HasChanges)
            {
                EditorGUILayout.HelpBox($"All {diff.UnchangedCount} row(s) are identical to the previous snapshot.", MessageType.Info);
                return;
            }

            if (useScrollView)
            {
                state.ScrollPosition = EditorGUILayout.BeginScrollView(state.ScrollPosition);
            }

            int visibleCount = 0;
            for (int i = 0; i < diff.Rows.Count; i++)
            {
                var row = diff.Rows[i];
                if (!MatchesFilter(row, state))
                {
                    continue;
                }

                visibleCount++;
                DrawRowDiff(row, state);
            }

            if (visibleCount == 0)
            {
                EditorGUILayout.HelpBox("No diff rows match the current filter.", MessageType.None);
            }

            if (useScrollView)
            {
                EditorGUILayout.EndScrollView();
            }
        }

        private static DiffViewState GetState(int instanceId)
        {
            if (!_states.TryGetValue(instanceId, out var state))
            {
                state = new DiffViewState();
                _states[instanceId] = state;
            }

            return state;
        }

        private static void DrawSummaryBar(TsvConfigSOBase target, TsvDiffResult diff, Action onReverted)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

            DrawColoredCount($"+{diff.AddedCount} Added", _addedColor);
            GUILayout.Space(8);
            DrawColoredCount($"~{diff.ModifiedCount} Modified", _modifiedColor);
            GUILayout.Space(8);
            DrawColoredCount($"-{diff.RemovedCount} Removed", _removedColor);
            GUILayout.Space(8);
            DrawColoredCount($"{diff.UnchangedCount} Unchanged", _unchangedColor);

            GUILayout.FlexibleSpace();

            GUI.enabled = target.CanRevert;
            if (GUILayout.Button("Revert", GUILayout.Width(60)))
            {
                target.RevertLastFetch();
                onReverted?.Invoke();
                GUIUtility.ExitGUI();
            }

            GUI.enabled = true;
            if (GUILayout.Button("Clear", GUILayout.Width(50)))
            {
                target.ClearDiff();
                GUIUtility.ExitGUI();
            }

            EditorGUILayout.EndHorizontal();
        }

        private static void DrawColoredCount(string label, Color color)
        {
            var prev = GUI.contentColor;
            GUI.contentColor = color;
            GUILayout.Label(label, EditorStyles.miniBoldLabel);
            GUI.contentColor = prev;
        }

        private static void DrawFilterBar(DiffViewState state)
        {
            EditorGUILayout.BeginHorizontal();
            state.ShowAdded = GUILayout.Toggle(state.ShowAdded, "Added", EditorStyles.miniButtonLeft, GUILayout.Width(55));
            state.ShowModified = GUILayout.Toggle(state.ShowModified, "Modified", EditorStyles.miniButtonMid, GUILayout.Width(65));
            state.ShowRemoved = GUILayout.Toggle(state.ShowRemoved, "Removed", EditorStyles.miniButtonRight, GUILayout.Width(65));
            GUILayout.Space(6);
            state.SearchQuery = EditorGUILayout.TextField(state.SearchQuery, EditorStyles.toolbarSearchField);
            if (!string.IsNullOrEmpty(state.SearchQuery) && GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(20)))
            {
                state.SearchQuery = string.Empty;
                GUI.FocusControl(null);
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(4);
        }

        private static bool MatchesFilter(TsvRowDiff row, DiffViewState state)
        {
            bool typeVisible = row.ChangeType switch
            {
                TsvRowDiffType.Added => state.ShowAdded,
                TsvRowDiffType.Modified => state.ShowModified,
                TsvRowDiffType.Removed => state.ShowRemoved,
                _ => true
            };

            if (!typeVisible)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(state.SearchQuery))
            {
                return true;
            }

            var query = state.SearchQuery.Trim();
            if ($"Row [{row.RowIndex}]".IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            for (int i = 0; i < row.Fields.Count; i++)
            {
                var f = row.Fields[i];
                if ((f.FieldName != null && f.FieldName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (f.OldValue != null && f.OldValue.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (f.NewValue != null && f.NewValue.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
            }

            return false;
        }

        private static void DrawRowDiff(TsvRowDiff row, DiffViewState state)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            var prevColor = GUI.contentColor;
            if (row.ChangeType == TsvRowDiffType.Modified)
            {
                GUI.contentColor = _modifiedColor;
                EditorGUILayout.LabelField($"~ Row [{row.RowIndex}] ({row.Fields.Count} field(s) changed)", EditorStyles.boldLabel);
                GUI.contentColor = prevColor;

                for (int i = 0; i < row.Fields.Count; i++)
                {
                    var field = row.Fields[i];
                    EditorGUILayout.LabelField($"  {field.FieldName}:  {field.OldValue}  →  {field.NewValue}", EditorStyles.wordWrappedMiniLabel);
                }
            }
            else
            {
                bool isAdded = row.ChangeType == TsvRowDiffType.Added;
                GUI.contentColor = isAdded ? _addedColor : _removedColor;
                string prefix = isAdded ? "+" : "-";
                string label = $"{prefix} Row [{row.RowIndex}] ({row.ChangeType}, {row.Fields.Count} fields)";

                bool isExpanded = state.ExpandedRows.Contains(row.RowIndex);
                bool nextExpanded = EditorGUILayout.Foldout(isExpanded, label, true, EditorStyles.foldoutHeader);
                GUI.contentColor = prevColor;

                if (nextExpanded != isExpanded)
                {
                    if (nextExpanded)
                    {
                        state.ExpandedRows.Add(row.RowIndex);
                    }
                    else
                    {
                        state.ExpandedRows.Remove(row.RowIndex);
                    }
                }

                if (nextExpanded)
                {
                    for (int i = 0; i < row.Fields.Count; i++)
                    {
                        var field = row.Fields[i];
                        var value = isAdded ? field.NewValue : field.OldValue;
                        EditorGUILayout.LabelField($"  {field.FieldName}: {value}", EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }

            EditorGUILayout.EndVertical();
        }
    }
}
