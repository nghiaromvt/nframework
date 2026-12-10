using UnityEngine;
#if UNITY_EDITOR
using System;
using System.IO;
using System.Threading.Tasks;
using Sirenix.OdinInspector;
#endif

namespace NFramework
{
#if UNITY_EDITOR
    public enum TsvSourceType
    {
        Local,
        GoogleSheet
    }

    [Serializable]
    public class TsvLocalSettings
    {
        [SerializeField, FilePath(Extensions = "tsv")] private string _targetFilePath = "";

        public string TargetFilePath
        {
            get => _targetFilePath;
            set => _targetFilePath = value;
        }
    }

    [Serializable]
    public class TsvGoogleSheetSettings
    {
        [SerializeField] private string _googleSheetUrl = "";
        [SerializeField] private string _publishTsvUrl = "";
        [SerializeField] private bool _cacheFile;
        [SerializeField, FolderPath, ShowIf(nameof(_cacheFile))] private string _cachePath = "";
        [SerializeField, ShowIf(nameof(_cacheFile))] private bool _isConvertJson;

        public string GoogleSheetUrl
        {
            get => _googleSheetUrl;
            set => _googleSheetUrl = value;
        }

        public string PublishTsvUrl
        {
            get => _publishTsvUrl;
            set => _publishTsvUrl = value;
        }

        public bool CacheFile
        {
            get => _cacheFile;
            set => _cacheFile = value;
        }

        public string CachePath
        {
            get => _cachePath;
            set => _cachePath = value;
        }

        public bool IsConvertJson
        {
            get => _isConvertJson;
            set => _isConvertJson = value;
        }
    }

    [Serializable]
    public class TsvSourceConfig
    {
        [SerializeField] private TsvSourceType _type = TsvSourceType.Local;
        [SerializeField, ShowIf(nameof(IsLocal)), InlineProperty, HideLabel] private TsvLocalSettings _localSettings = new();
        [SerializeField, ShowIf(nameof(IsGoogleSheet)), InlineProperty, HideLabel] private TsvGoogleSheetSettings _googleSheetSettings = new();

        public TsvSourceType Type
        {
            get => _type;
            set => _type = value;
        }

        public TsvLocalSettings LocalSettings => _localSettings;
        public TsvGoogleSheetSettings GoogleSheetSettings => _googleSheetSettings;

        public string FetchPath
        {
            get => _type == TsvSourceType.Local ? _localSettings.TargetFilePath : _googleSheetSettings.PublishTsvUrl;
            set
            {
                if (_type == TsvSourceType.Local)
                {
                    _localSettings.TargetFilePath = value;
                }
                else
                {
                    _googleSheetSettings.PublishTsvUrl = value;
                }
            }
        }

        private bool IsLocal => _type == TsvSourceType.Local;
        private bool IsGoogleSheet => _type == TsvSourceType.GoogleSheet;
    }
#endif

    public abstract class TsvConfigSOBase : ScriptableObject
    {
#if UNITY_EDITOR
        private const string DEFAULT_CACHE_FOLDER = "Assets/DataCache/TSV";

        [SerializeField] private string _category = "Default";
        [SerializeField] private bool _useEnvironmentConfigs;
        [SerializeField, HideIf(nameof(_useEnvironmentConfigs)), InlineProperty] private TsvSourceConfig _defaultSource = new();
        [SerializeField, ShowIf(nameof(_useEnvironmentConfigs)), BoxGroup("Environment Configs")] private TsvSourceConfig _devSource = new();
        [SerializeField, ShowIf(nameof(_useEnvironmentConfigs)), BoxGroup("Environment Configs")] private TsvSourceConfig _stagingSource = new();
        [SerializeField, ShowIf(nameof(_useEnvironmentConfigs)), BoxGroup("Environment Configs")] private TsvSourceConfig _prodSource = new();
        [SerializeField, ReadOnly] private string _lastSyncedTime = "";
        [SerializeField, ReadOnly] private BuildEnvironment _lastSyncedEnvironment;

        public string Category
        {
            get => _category;
            set => _category = value;
        }

        public bool UseEnvironmentConfigs
        {
            get => _useEnvironmentConfigs;
            set => _useEnvironmentConfigs = value;
        }

        public TsvSourceConfig DefaultSource => _defaultSource;
        public TsvSourceConfig DevSource => _devSource;
        public TsvSourceConfig StagingSource => _stagingSource;
        public TsvSourceConfig ProdSource => _prodSource;
        public string LastSyncedTime => _lastSyncedTime;
        public BuildEnvironment LastSyncedEnvironment => _lastSyncedEnvironment;

        public abstract void Fetch();

        public abstract Task FetchAsync();

        public TsvSourceConfig GetActiveSource() => GetSource(DeviceHelper.BuildEnvironment);

        public TsvSourceConfig GetSource(BuildEnvironment env)
        {
            if (!_useEnvironmentConfigs)
            {
                return _defaultSource;
            }

            return env switch
            {
                BuildEnvironment.Development => _devSource,
                BuildEnvironment.Staging => _stagingSource,
                BuildEnvironment.Production => _prodSource,
                _ => throw new ArgumentOutOfRangeException(nameof(env), env, "Unsupported BuildEnvironment.")
            };
        }

        public string GetCacheFilePath(TsvGoogleSheetSettings settings)
        {
            var folder = string.IsNullOrWhiteSpace(settings.CachePath)
                ? DEFAULT_CACHE_FOLDER
                : settings.CachePath.TrimEnd('/', '\\');
            var extension = settings.IsConvertJson ? "json" : "tsv";
            return $"{folder}/{name}.{extension}";
        }

        public static string ResolveLocalPath(string path)
        {
            if (Path.IsPathRooted(path))
            {
                return path;
            }

            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRoot, path));
        }

        [Button("Fetch / Sync", ButtonSizes.Large), PropertyOrder(10)]
        public async void FetchFromInspector()
        {
            try
            {
                await FetchAsync();
                NLogger.Log($"[TSV] Successfully fetched {name}.");
            }
            catch (Exception ex)
            {
                NLogger.LogError($"[TSV] Failed to fetch {name}: {ex.Message}");
            }
        }

        [Button("Open Source", ButtonSizes.Medium), PropertyOrder(11)]
        public void OpenSource()
        {
            var env = DeviceHelper.BuildEnvironment;
            var source = GetSource(env);

            if (source.Type == TsvSourceType.GoogleSheet)
            {
                var url = source.GoogleSheetSettings.GoogleSheetUrl;
                if (string.IsNullOrWhiteSpace(url) || !TsvParser.IsWebUrl(url))
                {
                    Debug.LogError($"[TSV] '{name}' ({env}): GoogleSheetUrl is empty or invalid.");
                    return;
                }

                Application.OpenURL(url);
                return;
            }

            var localPath = source.LocalSettings.TargetFilePath;
            if (string.IsNullOrWhiteSpace(localPath))
            {
                Debug.LogError($"[TSV] '{name}' ({env}): TargetFilePath is empty.");
                return;
            }

            var fullPath = ResolveLocalPath(localPath);
            if (!File.Exists(fullPath))
            {
                Debug.LogError($"[TSV] '{name}' ({env}): Local file not found at '{fullPath}'.");
                return;
            }

            UnityEditor.EditorUtility.RevealInFinder(fullPath);
        }

        protected void UpdateLastSyncedMetadata(BuildEnvironment env)
        {
            _lastSyncedTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _lastSyncedEnvironment = env;
        }
#endif
    }
}
