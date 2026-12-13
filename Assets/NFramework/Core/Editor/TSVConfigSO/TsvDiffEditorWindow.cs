using System;
using UnityEditor;
using UnityEngine;

namespace NFramework.Editor
{
    public sealed class TsvDiffEditorWindow : EditorWindow
    {
        private TsvConfigSOBase _target;
        private Action _onReverted;

        public static void Open(TsvConfigSOBase target, Action onReverted = null)
        {
            if (target == null)
            {
                return;
            }

            var window = GetWindow<TsvDiffEditorWindow>($"TSV Diff - {target.name}");
            window._target = target;
            window._onReverted = onReverted;
            window.minSize = new Vector2(460, 320);
            window.Show();
            window.Focus();
        }

        private void OnGUI()
        {
            if (_target == null)
            {
                EditorGUILayout.HelpBox("Target asset is no longer available.", MessageType.Warning);
                return;
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(_target.name, EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Ping Asset", EditorStyles.toolbarButton, GUILayout.Width(75)))
            {
                Selection.activeObject = _target;
                EditorGUIUtility.PingObject(_target);
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(4);

            TsvDiffDrawer.DrawForTarget(_target, HandleReverted, useScrollView: true);
        }

        private void HandleReverted()
        {
            _onReverted?.Invoke();
            Repaint();
        }
    }
}
