# TSV Configuration System

The TSV Configuration System is an editor-friendly, fail-fast data pipeline for Unity under namespace `NFramework`. It converts Tab-Separated Values (TSV) from local disk files or published Google Sheets TSV endpoints into strongly typed Unity `ScriptableObject` instances with Odin Inspector integration.

---

## 1. Key Features

- **Editor-Only Isolation (`#if UNITY_EDITOR`)**: All configuration metadata (`_category`, `_useEnvironmentConfigs`, source settings, `_lastSyncedTime`, `_lastSyncedEnvironment`) and fetch/open logic are compiled only in the Unity Editor. Runtime builds only retain serialized `_items` and `IReadOnlyList<T> Items`, preventing local paths or Google Sheet URLs from leaking into Player builds.
- **Generic POCO Data Mapping**: Deserializes rows into plain C# objects (`where T : class, new()`) without requiring boilerplate serialization schemas.
- **Flexible Column Attribute**: Maps table headers to fields or properties using `[TSVColumn("HeaderName")]`. Automatically falls back to member names (case-insensitive, ignoring leading `_`).
- **Rich Type Support**: Supports primitives (`int`, `long`, `float`, `double`, `decimal`, `bool`, `string`), Enums (by name or number), and delimited collections (`T[]`, `List<T>` separated by `,` or `;`).
- **Separated Source Settings (`TsvSourceType`)**:
  - `Local` (`TsvLocalSettings`): Uses relative project paths via `[FilePath(Extensions = "tsv")]`.
  - `GoogleSheet` (`TsvGoogleSheetSettings`): Separates `GoogleSheetUrl` (used by **Open Source**) from `PublishTsvUrl` (fetched directly without URL rewriting).
- **TSV & JSON Caching**: `TsvGoogleSheetSettings` supports optional disk caching (`CacheFile`) in `{CachePath}/{AssetName}.tsv` (default folder: `Assets/DataCache/TSV`), or `{CachePath}/{AssetName}.json` when `IsConvertJson` is enabled (indented JSON via `Newtonsoft.Json`).
- **Multi-Environment Support (`BuildEnvironment`)**: Optional `_useEnvironmentConfigs` toggle on each `TsvConfigSOBase` asset to configure independent `Development`, `Staging`, and `Production` sources resolved automatically from `DeviceHelper.BuildEnvironment`.
- **Tabbed Odin Inspector (`Settings` / `Diff` + Data Below)**: Pinned top header with active environment, `Last Synced` status, `Last Fetch` diff summary badge, and quick `Fetch / Sync` + `Open Source` buttons; `Settings` and `Diff` tabs above, with `_items` rendered directly below the tabs.
- **In-Memory Fetch Diff & Revert**: Index-based, field-level diff computed automatically on every fetch (`+Added`, `~Modified`, `-Removed`, `Unchanged`) with filtering, search, and one-click `Revert` to the previous snapshot (editor-only, non-serialized so `.asset` files stay clean).
- **Fail-Fast Error Handling**: Strictly conforms to `GEMINI.md`. Missing paths, invalid URLs, or type conversion errors log `Debug.LogError` (with asset name and active `BuildEnvironment`) and abort immediately without fallback.
- **Centralized Odin Editor Window**: `TsvManagerEditorWindow` under `Tools > NFramework > TSV Config Manager` displays the active `BuildEnvironment`, category tabs, search filtering, `Type`, `Synced Env`, and `Diff` columns (with popup `TsvDiffEditorWindow` viewer), inline `Path` editing, `Open` / `Ping` / `Fetch` buttons, and batch async fetching.

---

## 2. Architecture & Class Hierarchy

```
TSV Configuration Pipeline
├── TSVColumnAttribute              ← [TSVColumn("name")] decoration for POCO fields/properties
├── TsvParser                       ← Static parsing, type conversion, direct web/file fetcher
├── TsvDiff / TsvDiffCalculator     ← (#if UNITY_EDITOR) Index-based, field-level diff model & calculator
├── TsvSourceType / Settings        ← (#if UNITY_EDITOR) TsvLocalSettings, TsvGoogleSheetSettings, TsvSourceConfig
├── TsvConfigSOBase                 ← Non-generic base ScriptableObject (Pinned header, Settings/Diff tabs, Fetch/Revert abstraction)
│   └── TsvConfigSO<T>              ← Generic container (Runtime: _items below tabs; Editor: Fetch, Diff, Snapshot/Revert, Cache)
│       └── ConcreteConfigSO        ← Game-specific table (e.g., ItemTableSO, QuestTableSO)
├── TsvDiffDrawer / Window          ← Shared IMGUI Diff renderer & popup TsvDiffEditorWindow
└── TsvManagerEditorWindow          ← Odin Editor Window (Tools > NFramework > TSV Config Manager)
```

### Core Components

| Class / Enum | Role | Key APIs / Properties |
|---|---|---|
| [`TSVColumnAttribute`](file:///Users/nghia/Projects/nframework/Assets/NFramework/Core/TSVConfigSO/TSVColumnAttribute.cs) | Custom header mapping | `string Name` |
| [`TsvParser`](file:///Users/nghia/Projects/nframework/Assets/NFramework/Core/TSVConfigSO/TsvParser.cs) | Parsing & network/file fetching | `Parse<T>()`, `IsWebUrl()`, `FetchContent()`, `FetchContentAsync()`, `SaveToCache()` |
| [`TsvConfigSOBase`](file:///Users/nghia/Projects/nframework/Assets/NFramework/Core/TSVConfigSO/TsvConfigSOBase.cs) | Non-generic base for discovery & tooling | Editor-only: `Category`, `UseEnvironmentConfigs`, `GetActiveSource()`, `GetSource()`, `LastSyncedTime`, `LastSyncedEnvironment`, `Fetch()`, `FetchAsync()`, `OpenSource()` |
| [`TsvConfigSO<T>`](file:///Users/nghia/Projects/nframework/Assets/NFramework/Core/TSVConfigSO/TsvConfigSO.cs) | Generic data holder | Runtime: `IReadOnlyList<T> Items` / Editor-only: `Fetch()`, `FetchAsync()`, `OnAfterFetched()` |
| [`TsvManagerEditorWindow`](file:///Users/nghia/Projects/nframework/Assets/NFramework/Core/Editor/TSVConfigSO/TsvManagerEditorWindow.cs) | Batch management tool | `Tools > NFramework > TSV Config Manager` |

---

## 3. Usage Guide

### Step 1: Define the POCO Item Class

Decorate fields or properties using `[TSVColumn("Header")]` if header names differ from field names. Private/protected fields marked with `[SerializeField]` are supported.

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using NFramework;

public enum ItemRarity
{
    Common,
    Rare,
    Epic,
    Legendary
}

[Serializable]
public class ItemData
{
    [TSVColumn("Item ID")]
    public int Id;

    [TSVColumn("Item Name")]
    public string Name;

    [SerializeField]
    private float _price;
    public float Price => _price;

    public bool IsAvailable;
    public ItemRarity Rarity;
    public List<string> Tags; // Parsed from comma- or semicolon-separated text
}
```

### Step 2: Create the ScriptableObject Subclass

Inherit from `TsvConfigSO<T>`. If you override `OnAfterFetched()`, **you must wrap it in `#if UNITY_EDITOR ... #endif`** because `OnAfterFetched()` only exists in the Editor.

```csharp
using System.Collections.Generic;
using UnityEngine;
using NFramework;

[CreateAssetMenu(fileName = "ItemTableSO", menuName = "Game/Configs/Item Table")]
public class ItemTableSO : TsvConfigSO<ItemData>
{
#if UNITY_EDITOR
    protected override void OnAfterFetched()
    {
        base.OnAfterFetched();
        // Editor-only post-fetch validation or indexing
    }
#endif
}
```

### Step 3: Configure Source & Fetch

1. Right-click in the Project view and select **Create > Game > Configs > Item Table**.
2. In the Inspector:
   - **Category**: Set group name (e.g., `Items`, `Economy`, `Quests`).
   - **Use Environment Configs**: Leave unchecked for a single `_defaultSource`, or enable to configure separate `_devSource`, `_stagingSource`, and `_prodSource` entries.
   - **Type**: Choose `Local` or `GoogleSheet`:
     - `Local`: Set `TargetFilePath` to a project-relative `.tsv` file (e.g., `Assets/Data/items.tsv`).
     - `GoogleSheet`: Set `GoogleSheetUrl` (for **Open Source** in browser) and `PublishTsvUrl` (direct published TSV URL, e.g., `.../pub?output=tsv`). Optionally enable `CacheFile`, `CachePath` (defaults to `Assets/DataCache/TSV`), and `IsConvertJson`.
3. Click **Fetch / Sync** to parse and populate `_items`.
4. Click **Open Source** to open `GoogleSheetUrl` in your browser or reveal the local `.tsv` file in Finder/Explorer.

### Step 4: Runtime Access

Access items through the read-only `Items` property:

```csharp
[SerializeField] private ItemTableSO _itemTable;

private void Start()
{
    foreach (var item in _itemTable.Items)
    {
        Debug.Log($"Loaded {item.Name} with Price {item.Price}");
    }
}
```

---

## 4. Google Sheets Setup

Because `TsvParser` fetches `PublishTsvUrl` directly without rewriting URLs:
1. In Google Sheets, use **File > Share > Publish to web**, select the target sheet tab, and choose **Tab-separated values (.tsv)**.
2. Paste the generated `.../pub?output=tsv` link into **Publish Tsv Url**.
3. Paste the regular editor URL (`https://docs.google.com/spreadsheets/d/{SHEET_ID}/edit#gid={GRID_ID}`) into **Google Sheet Url** so **Open Source** opens the editable sheet.

---

## 5. Odin Editor Window (`TSV Config Manager`)

Open via menu: **Tools > NFramework > TSV Config Manager**

### Window Capabilities
- **Environment Banner**: Displays the active `DeviceHelper.BuildEnvironment` (`Development`, `Staging`, or `Production`) read-only at the top.
- **Category Toolbar**: Dynamically scans all `TsvConfigSOBase` assets and generates tabs (`All`, `Default / Uncategorized`, and any custom category strings).
- **Search Bar**: Live filters table entries by asset name or active `FetchPath`.
- **Select All / Deselect All**: Toggles checkboxes for visible filtered entries only.
- **Columns**: Displays `Selected`, `Status`, `Name`, `Category`, `Type` (`Local` / `GoogleSheet`), `Path` (inline-editable for the active environment's `TargetFilePath` or `PublishTsvUrl`), `LastSynced`, and `Synced Env`.
- **Actions**: `Open` (calls `OpenSource()`), `Ping` (highlights the asset), and `Fetch` (async single-table sync).
- **Non-Blocking Asynchronous Batch Fetch**: Syncs all checked tables in sequence with a progress bar, **Cancel Fetch** button, and color-coded **Fetch Logs** console.

---

## 6. Migration Note (From Legacy Schema)

- Legacy `GoogleSheetConfigSO` and `GoogleSheetHelper` have been removed; migrate any remaining tables to subclasses of `TsvConfigSO<T>`.
- Existing `TsvConfigSO<T>` `.asset` files lose the old `_tsvPath`, `_enableCache`, and `_cachePath` serialized fields (serialized `_items` data is preserved). Re-enter source paths/URLs under `DefaultSource` (or per-environment sources) in the Inspector or `TSV Config Manager`.
- Any concrete `TsvConfigSO<T>` subclass that overrides `OnAfterFetched()` must wrap that override in `#if UNITY_EDITOR ... #endif` so Player builds compile cleanly.
