using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;
#if UNITY_EDITOR
using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
#endif

namespace NFramework
{
    public abstract class TsvConfigSO<T> : TsvConfigSOBase where T : class, new()
    {
        [SerializeField, Searchable, PropertyOrder(10)] private List<T> _items = new();

        public IReadOnlyList<T> Items => _items;

#if UNITY_EDITOR
        [NonSerialized] private List<T> _previousItems;
        [NonSerialized] private string _previousSyncedTime;
        [NonSerialized] private BuildEnvironment _previousSyncedEnvironment;
        [NonSerialized] private bool _hasSnapshot;

        public override bool CanRevert => _hasSnapshot;
        public override void Fetch()
        {
            var env = DeviceHelper.BuildEnvironment;
            var source = GetSource(env);
            var target = ResolveFetchTarget(source, env);
            var rawContent = TsvParser.FetchContent(target);
            ProcessRawTsv(rawContent, source, env);
        }

        public override async Task FetchAsync()
        {
            var env = DeviceHelper.BuildEnvironment;
            var source = GetSource(env);
            var target = ResolveFetchTarget(source, env);
            var rawContent = await TsvParser.FetchContentAsync(target);
            ProcessRawTsv(rawContent, source, env);
        }

        protected virtual void OnAfterFetched()
        {
        }

        private string ResolveFetchTarget(TsvSourceConfig source, BuildEnvironment env)
        {
            if (source.Type == TsvSourceType.Local)
            {
                var path = source.LocalSettings.TargetFilePath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    var message = $"[TSV] '{name}' ({env}): TargetFilePath is empty.";
                    Debug.LogError(message);
                    throw new InvalidOperationException(message);
                }

                return ResolveLocalPath(path);
            }

            var url = source.GoogleSheetSettings.PublishTsvUrl;
            if (string.IsNullOrWhiteSpace(url) || !TsvParser.IsWebUrl(url))
            {
                var message = $"[TSV] '{name}' ({env}): PublishTsvUrl is empty or invalid.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }

            return url;
        }

        public override void RevertLastFetch()
        {
            if (!_hasSnapshot)
            {
                Debug.LogError($"[TSV] '{name}': No previous snapshot available to revert.");
                return;
            }

            _items = _previousItems ?? new List<T>();
            RestoreLastSyncedMetadata(_previousSyncedTime, _previousSyncedEnvironment);
            _previousItems = null;
            _hasSnapshot = false;
            SetLastDiff(null);
            OnAfterFetched();
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public override void ClearDiff()
        {
            base.ClearDiff();
            _previousItems = null;
            _hasSnapshot = false;
        }

        private void ProcessRawTsv(string rawContent, TsvSourceConfig source, BuildEnvironment env)
        {
            var newItems = TsvParser.Parse<T>(rawContent);

            _previousItems = _items != null ? new List<T>(_items) : new List<T>();
            _previousSyncedTime = LastSyncedTime;
            _previousSyncedEnvironment = LastSyncedEnvironment;
            _hasSnapshot = true;

            SetLastDiff(TsvDiffCalculator.Compute(_previousItems, newItems));
            _items = newItems;

            if (source.Type == TsvSourceType.GoogleSheet && source.GoogleSheetSettings.CacheFile)
            {
                var cachePath = GetCacheFilePath(source.GoogleSheetSettings);
                var content = source.GoogleSheetSettings.IsConvertJson
                    ? JsonConvert.SerializeObject(_items, Formatting.Indented)
                    : rawContent;
                TsvParser.SaveToCache(cachePath, content);
            }

            UpdateLastSyncedMetadata(env);
            OnAfterFetched();
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
