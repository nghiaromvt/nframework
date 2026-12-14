using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NFramework.UI
{
    public enum UILayer
    {
        Background = 0,
        Screen = 1,
        Popup = 2,
        Loading = 3,
        AlwaysOnTop = 4,
    }
    
    [RequireComponent(typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))]
    public class UIManager : PersistentSingletonMono<UIManager>
    {
        #region Nested Types

        [Serializable]
        private class UILayerEntry
        {
            public UILayer Layer;
            public RectTransform Container;
            public CanvasGroup CanvasGroup;
        }

        #endregion

        #region Events

        public static event Action<UIView, UIInputData> OnOpenedView;
        public static event Action<UIView> OnClosedView;
        public static event Action<bool> OnInteractableChanged;

        #endregion

        #region Fields

        [SerializeField] private List<UILayerEntry> _uiLayers = new();
        
        private readonly Dictionary<string, Stack<UIView>> _cachedView = new();
        private readonly Dictionary<UILayer, List<UIView>> _openedView = new();
        private readonly Dictionary<UILayer, RectTransform> _layerRectTfDict = new();
        private readonly List<object> _disableInteractRegisters = new();
        private readonly List<CanvasGroup> _layerCanvasGroups = new();
        private readonly HashSet<string> _unloadingAddressableViewIds = new();
#if ADDRESSABLES
        private readonly Dictionary<string, AssetHandle<GameObject>> _addressablePrefabHandles = new();
#endif
        private bool _interactable = true;
        private PointerEventData _pointerEventData;
        private readonly List<RaycastResult> _raycastResults = new();
        private Canvas _rootCanvas;

        #endregion

        #region Properties

        public Canvas RootCanvas
        {
            get
            {
                if (_rootCanvas == null)
                    _rootCanvas = GetComponent<Canvas>();
                
                return _rootCanvas;
            }
        }

        public static bool Interactable
        {
            get => I._interactable;
            private set
            {
                if (I._interactable == value) return;
                I._interactable = value;
                I._layerCanvasGroups.ForEach(group => group.blocksRaycasts = value);
                OnInteractableChanged?.Invoke(value);
            }
        }
        
        public static Camera UICamera
        {
            get => I.RootCanvas.worldCamera;
            set => I.RootCanvas.worldCamera = value;
        }

        #endregion

        #region Unity Lifecycle Functions

        protected override void Awake()
        {
            base.Awake();

            if (!InitializeLayers())
                return;

#if ADDRESSABLES
            AddressablesLoader.BeforeApplicationQuitting += CleanupAddressableHandles;
#endif
        }

        protected override void OnDestroy()
        {
#if ADDRESSABLES
            AddressablesLoader.BeforeApplicationQuitting -= CleanupAddressableHandles;
            CleanupAddressableHandles();
#endif
            base.OnDestroy();
        }

        private void CleanupAddressableHandles()
        {
#if ADDRESSABLES
            foreach (var handle in _addressablePrefabHandles.Values)
            {
                handle.Dispose();
            }
            _addressablePrefabHandles.Clear();
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            OnOpenedView = null;
            OnClosedView = null;
            OnInteractableChanged = null;
        }

        #endregion

        #region Custom Methods - Open View

#if ADDRESSABLES
        public static async UniTask<UIView> OpenAddressables(string id, UIInputData inputData = null, bool controlInteract = true, CancellationToken cancellationToken = default)
        {
            return await OpenAddressables<UIView>(id, inputData, controlInteract, cancellationToken);
        }

        public static async UniTask<T> OpenAddressables<T>(string id, UIInputData inputData = null,
            bool controlInteract = true, CancellationToken cancellationToken = default) where T : UIView
        {
            if (string.IsNullOrEmpty(id))
            {
                LogError($"OpenAddressables failed: 'id' cannot be null or empty for view type {typeof(T).Name}");
                return null;
            }

            var overrideLayer = inputData?.OverrideLayer;
            if (!ValidateOverrideLayer(overrideLayer, nameof(OpenAddressables)))
                return null;

            if ((overrideLayer == null || overrideLayer == UILayer.Screen) && TryGetOpenedScreen(id, out var openedScreen))
            {
                Log($"Screen [{id}] is already opened or opening. Skipping OpenAddressables.");
                return openedScreen as T;
            }

            var ct = ResolveToken(cancellationToken);
            T view = null;
            
            if (controlInteract) 
                DisableInteract(I);
        
            var hasCachedView = GetCachedViewCount(id) > 0;
            if (hasCachedView)
                view = OpenViewFromCached<T>(id);
            else
                view = await LoadAndInstantiateViewAddressables<T>(id, ct, overrideLayer);
        
            FinalizeOpen(view, inputData);
        
            if (controlInteract) 
                EnableInteract(I);
            
            return view;
        }
#endif

        public static UIView OpenResources(string id, UIInputData inputData = null)
        {
            return OpenResources<UIView>(id, inputData);
        }

        public static T OpenResources<T>(string id, UIInputData inputData = null) where T : UIView
        {
            if (string.IsNullOrEmpty(id))
            {
                LogError($"OpenResources failed: 'id' cannot be null or empty for view type {typeof(T).Name}");
                return null;
            }

            var overrideLayer = inputData?.OverrideLayer;
            if (!ValidateOverrideLayer(overrideLayer, nameof(OpenResources)))
                return null;

            if ((overrideLayer == null || overrideLayer == UILayer.Screen) && TryGetOpenedScreen(id, out var openedScreen))
            {
                Log($"Screen [{id}] is already opened or opening. Skipping OpenResources.");
                return openedScreen as T;
            }

            T view = null;
            
            var hasCachedView = GetCachedViewCount(id) > 0;
            if (hasCachedView)
                view = OpenViewFromCached<T>(id);
            else
                view = LoadAndInstantiateViewResources<T>(id, overrideLayer);

            FinalizeOpen(view, inputData);

            return view;
        }

        public static async UniTask<UIView> OpenResourcesAsync(string id, UIInputData inputData = null, bool controlInteract = true, CancellationToken cancellationToken = default)
        {
            return await OpenResourcesAsync<UIView>(id, inputData, controlInteract, cancellationToken);
        }

        public static async UniTask<T> OpenResourcesAsync<T>(string id, UIInputData inputData = null,
            bool controlInteract = true, CancellationToken cancellationToken = default) where T : UIView
        {
            if (string.IsNullOrEmpty(id))
            {
                LogError($"OpenResourcesAsync failed: 'id' cannot be null or empty for view type {typeof(T).Name}");
                return null;
            }

            var overrideLayer = inputData?.OverrideLayer;
            if (!ValidateOverrideLayer(overrideLayer, nameof(OpenResourcesAsync)))
                return null;

            if ((overrideLayer == null || overrideLayer == UILayer.Screen) && TryGetOpenedScreen(id, out var openedScreen))
            {
                Log($"Screen [{id}] is already opened or opening. Skipping OpenResourcesAsync.");
                return openedScreen as T;
            }

            var ct = ResolveToken(cancellationToken);
            T view = null;
            
            if (controlInteract)
                DisableInteract(I);
            
            var hasCachedView = GetCachedViewCount(id) > 0;
            if (hasCachedView)
                view = OpenViewFromCached<T>(id);
            else
                view = await LoadAndInstantiateViewResourcesAsync<T>(id, ct, overrideLayer);

            FinalizeOpen(view, inputData);
            
            if (controlInteract)
                EnableInteract(I);
            
            return view;
        }

        #endregion

        #region Custom Methods - Close View

        public static async UniTask Close(string id, bool destroy = false, bool ignoreAnim = false, CancellationToken cancellationToken = default)
        {
            if (IsSpecificViewShown(id, out var view))
            {
                await Close(view, destroy, ignoreAnim, cancellationToken);
                return;
            }
            
            Log($"Close failed: view [{id}] is not currently open");
        }

        public static async UniTask Close(UIView view, bool destroy = false, bool ignoreAnim = false, CancellationToken cancellationToken = default)
        {
            if (view == null) return;

            if (!I._openedView.TryGetValue(view.UILayer, out var views))
            {
                LogError($"Close failed: layer [{view.UILayer}] is not configured in UIManager");
                return;
            }

            var ct = ResolveToken(cancellationToken);
            await view.OnClose(ignoreAnim, ct);

            views.Remove(view);
            OnClosedView?.Invoke(view);

            FinalizeClose(view, destroy);
        }

        private static void FinalizeClose(UIView view, bool destroy)
        {
            if (view == null) return;

            if (destroy)
            {
                var id = view.ID;
                var isFromResources = view.IsFromResources;
                Destroy(view.gameObject);

                if (GetCachedViewCount(id) == 0 && GetOpenedView(id) == null)
                {
#if ADDRESSABLES
                    if (!isFromResources)
                        UnloadAddressableUI(id).Forget();
#endif
                }
            }
            else
            {
                view.SetOverrideLayer(null);
                view.gameObject.SetActive(false);
                I._cachedView[view.ID].Push(view);
            }
        }

        public static async UniTask CloseCurrentInLayer(UILayer layer, bool destroy = false, bool ignoreAnim = false, CancellationToken cancellationToken = default)
        {
            var views = I._openedView[layer];
            if (views.Count > 0)
                await Close(views[^1], destroy, ignoreAnim, cancellationToken);
        }

        public static async UniTask CloseAll(string id = null, bool destroy = false, bool ignoreAnim = false, List<UIView> ignoreList = null, CancellationToken cancellationToken = default)
        {
            var views = GetOpenedViews(id);
            var tasks = new List<UniTask>();

            foreach (var view in views)
            {
                if (!ignoreList.IsNullOrEmpty() && ignoreList.Contains(view))
                    continue;

                tasks.Add(Close(view, destroy, ignoreAnim, cancellationToken));
            }

            if (tasks.Count > 0)
                await UniTask.WhenAll(tasks);
        }

        public static async UniTask CloseAllInLayer(UILayer layer, bool destroy = false, bool ignoreAnim = false, List<UIView> ignoreList = null, CancellationToken cancellationToken = default)
        {
            var views = new List<UIView>(I._openedView[layer]);
            var tasks = new List<UniTask>();

            foreach (var view in views)
            {
                if (!ignoreList.IsNullOrEmpty() && ignoreList.Contains(view))
                    continue;

                tasks.Add(Close(view, destroy, ignoreAnim, cancellationToken));
            }

            if (tasks.Count > 0)
                await UniTask.WhenAll(tasks);
        }

        #endregion

        #region Custom Methods - Cache View

        public static int GetCachedViewCount(string id)
        {
            if (!I._cachedView.TryGetValue(id, out _))
                I._cachedView[id] = new Stack<UIView>();
            
            return I._cachedView[id].Count;
        }

#if ADDRESSABLES
        public static async UniTask<bool> TryCacheViewAddressables(string id, bool forceCacheMultiple = false, CancellationToken cancellationToken = default)
        {
            var ct = ResolveToken(cancellationToken);
            var curCachedViewCount = GetCachedViewCount(id);
            if (curCachedViewCount > 0 && !forceCacheMultiple)
                return false;
        
            await UniTask.WaitUntil(() => !I._unloadingAddressableViewIds.Contains(id), cancellationToken: ct);
        
            if (!I._addressablePrefabHandles.TryGetValue(id, out var handle))
            {
                handle = await AddressablesLoader.LoadAsset<GameObject>(id, cancellationToken: ct);
                if (handle == null || handle.Result == null)
                {
                    LogError($"Cannot load UI [{id}] from Addressables");
                    return false;
                }

                I._addressablePrefabHandles[id] = handle;
            }
        
            var prefab = handle.Result.GetComponent<UIView>();
            var cached = Instantiate(prefab, I._layerRectTfDict[prefab.DefaultUILayer]);
            cached.Initialize(id);
            cached.gameObject.SetActive(false);
            I._cachedView[id].Push(cached);
            return true;
        }
#endif

        public static async UniTask<bool> TryCacheViewResources(string id, bool forceCacheMultiple = false, CancellationToken cancellationToken = default)
        {
            var ct = ResolveToken(cancellationToken);
            var curCachedViewCount = GetCachedViewCount(id);
            if (curCachedViewCount > 0 && !forceCacheMultiple)
                return false;

            var request = Resources.LoadAsync<UIView>(id);
            var temp = await request.WithCancellation(ct);
            if (temp is not UIView prefab)
            {
                LogError($"Cannot load UI [{id}] from Resources");
                return false;
            }
            
            var cached = Instantiate(prefab, I._layerRectTfDict[prefab.DefaultUILayer]);
            cached.Initialize(id, isFromResources: true);
            cached.gameObject.SetActive(false);
            I._cachedView[id].Push(cached);
            return true;
        }

        public static void DestroyCachedViews(string id)
        {
            if (!I._cachedView.TryGetValue(id, out var stack) || stack.Count == 0)
                return;

            var isFromResources = stack.Peek().IsFromResources;
            var views = new List<UIView>(stack);
            stack.Clear();

            foreach (var view in views)
                Destroy(view.gameObject);

#if ADDRESSABLES
            if (!isFromResources && GetOpenedView(id) == null)
                UnloadAddressableUI(id).Forget();
#endif
        }

        #endregion

        #region Custom Methods - Query View

        private static bool TryGetOpenedScreen(string id, out UIView screen)
        {
            screen = null;
            if (!I._openedView.TryGetValue(UILayer.Screen, out var screenViews))
                return false;

            for (int i = screenViews.Count - 1; i >= 0; i--)
            {
                var view = screenViews[i];
                if (view.ID == id && view.ViewStatus is EViewStatus.Open or EViewStatus.Opening)
                {
                    screen = view;
                    return true;
                }
            }

            return false;
        }

        public static bool IsSpecificViewShown(string id, out UIView view)
        {
            view = GetOpenedView(id);
            return view != null;
        }

        public static bool IsAnyOpenedViewInLayer(UILayer layer) => I._openedView[layer].Count > 0;

        public static UIView GetOpenedView(string id)
        {
            foreach (var views in I._openedView.Values)
            {
                for (int i = views.Count - 1; i >= 0; i--)
                {
                    if (views[i].ID == id)
                        return views[i];
                }
            }
            return null;
        }

        public static T GetOpenedView<T>(string id = null) where T : UIView
        {
            id = string.IsNullOrEmpty(id) ? typeof(T).Name : id;
            var view = GetOpenedView(id);
            return view == null ? null : view as T;
        }

        public static List<UIView> GetOpenedViews(string id)
        {
            var openedViews = new List<UIView>();
            foreach (var views in I._openedView.Values)
            {
                foreach (var view in views)
                {
                    if (id.IsNullOrEmpty() || view.ID == id)
                        openedViews.Add(view);
                }
            }
            return openedViews;
        }

        public static List<UIView> GetOpenedViewsInLayer(UILayer layer)
        {
            var openedViews = new List<UIView>();
            foreach (var view in I._openedView[layer])
            {
                openedViews.Add(view);
            }
            return openedViews;
        }

        public static UIView GetTopmostOpenedView(UILayer topLayer = UILayer.AlwaysOnTop)
        {
            for (int i = (int)topLayer; i >= 0; --i)
            {
                var view = GetTopmostOpenedViewInLayer((UILayer)i);
                if (view != null)
                    return view;
            }
            return null;
        }

        public static UIView GetTopmostOpenedViewInLayer(UILayer layer)
        {
            var views = I._openedView[layer];
            return views.Count > 0 ? views[^1] : null;
        }

        #endregion

        #region Custom Methods - Interact Control

        [Button]
        public static void DisableInteract(object register = null)
        {
            if (register != null)
            {
                Log($"DisableInteract by: {register}");
                if (!I._disableInteractRegisters.Contains(register))
                    I._disableInteractRegisters.Add(register);
            }

            Interactable = false;
        }

        [Button]
        public static void EnableInteract(object register = null, bool force = false)
        {
            if (force)
            {
                Log($"Force EnableInteract by: {register}");
                I._disableInteractRegisters.Clear();
            }
            else if (register != null)
            {
                if (I._disableInteractRegisters.Contains(register))
                {
                    I._disableInteractRegisters.Remove(register);
                    Log($"EnableInteract by: {register}");
                }
                else
                {
                    LogError($"Cannot find register: {register}");
                }
            }

            if (I._disableInteractRegisters.Count == 0)
                Interactable = true;
        }

        #endregion

        #region Custom Methods - Utilities

        public static bool IsPointerOverUIObject()
        {
            if (EventSystem.current == null)
                return false;

            // 1. Direct check via EventSystem
#if ENABLE_INPUT_SYSTEM
            if (Touchscreen.current != null)
            {
                var touches = Touchscreen.current.touches;
                for (int i = 0; i < touches.Count; i++)
                {
                    if (touches[i].isInProgress && EventSystem.current.IsPointerOverGameObject(touches[i].touchId.ReadValue()))
                        return true;
                }
            }
            
            if (EventSystem.current.IsPointerOverGameObject())
                return true;
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.touchCount > 0 && EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId))
                return true;

            if (EventSystem.current.IsPointerOverGameObject())
                return true;
#else
            if (EventSystem.current.IsPointerOverGameObject())
                return true;
#endif

            // 2. Graphic Raycast fallback
            Vector2 screenPosition;

#if ENABLE_INPUT_SYSTEM
            if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed)
                screenPosition = Touchscreen.current.primaryTouch.position.ReadValue();
            else if (Mouse.current != null)
                screenPosition = Mouse.current.position.ReadValue();
            else
                return false;
#elif ENABLE_LEGACY_INPUT_MANAGER
            screenPosition = Input.mousePosition;
#else
            return false;
#endif

            I._pointerEventData ??= new PointerEventData(EventSystem.current);
            I._pointerEventData.position = screenPosition;
            I._raycastResults.Clear();

            EventSystem.current.RaycastAll(I._pointerEventData, I._raycastResults);
            return I._raycastResults.Count > 0;
        }

#if ADDRESSABLES
        public static async UniTask UnloadAddressableUI(string id, bool force = false, CancellationToken cancellationToken = default)
        {
            var ct = ResolveToken(cancellationToken);
            if (I._unloadingAddressableViewIds.Contains(id)) 
                return;
            
            if (GetCachedViewCount(id) > 0)
            {
                if (force) DestroyCachedViews(id);
                return;
            }
        
            if (GetOpenedView(id) != null)
            {
                if (force) await CloseAll(id, true, cancellationToken: ct);
                return;
            }
            
            I._unloadingAddressableViewIds.Add(id);
            Log($"UnloadAddressableUI: {id}");
            await UniTask.DelayFrame(1, cancellationToken: ct);
            if (I._addressablePrefabHandles.Remove(id, out var handle))
            {
                handle.Dispose();
            }
            I._unloadingAddressableViewIds.Remove(id);
        }
#endif

        #endregion

        #region Custom Methods - Editor

#if UNITY_EDITOR
        [Button]
        [DisableInPlayMode]
        public void SetupLayers()
        {
            if (Application.isPlaying)
                return;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Setup UI Layers");
            Undo.RecordObject(this, "Setup UI Layers");

            var newEntries = new List<UILayerEntry>();
            var claimedContainers = new HashSet<RectTransform>();
            int lastLayerSiblingIndex = -1;

            foreach (UILayer layer in Enum.GetValues(typeof(UILayer)))
            {
                RectTransform rectTf = FindExistingLayerContainer(layer, claimedContainers);
                bool isNew = rectTf == null;

                if (isNew)
                {
                    var go = new GameObject(layer.ToString(), typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
                    go.layer = gameObject.layer;
                    Undo.RegisterCreatedObjectUndo(go, "Setup UI Layers");
                    Undo.SetTransformParent(go.transform, transform, "Setup UI Layers");

                    rectTf = go.GetComponent<RectTransform>();
                    rectTf.StretchFullParent();

                    var canvas = go.GetComponent<Canvas>();
                    canvas.overrideSorting = false;

                    rectTf.SetSiblingIndex(lastLayerSiblingIndex >= 0 ? lastLayerSiblingIndex + 1 : 0);
                }
                else
                {
                    EnsureRequiredLayerComponent<Canvas>(rectTf.gameObject);
                    EnsureRequiredLayerComponent<GraphicRaycaster>(rectTf.gameObject);
                }

                var canvasGroup = EnsureRequiredLayerComponent<CanvasGroup>(rectTf.gameObject);

                claimedContainers.Add(rectTf);
                lastLayerSiblingIndex = rectTf.GetSiblingIndex();
                newEntries.Add(new UILayerEntry
                {
                    Layer = layer,
                    Container = rectTf,
                    CanvasGroup = canvasGroup,
                });
            }

            _uiLayers = newEntries;
            EditorUtility.SetDirty(this);
            PrefabUtility.RecordPrefabInstancePropertyModifications(this);
            Undo.CollapseUndoOperations(undoGroup);
        }

        private RectTransform FindExistingLayerContainer(UILayer layer, HashSet<RectTransform> claimedContainers)
        {
            if (_uiLayers != null)
            {
                foreach (var entry in _uiLayers)
                {
                    if (entry != null &&
                        entry.Layer == layer &&
                        entry.Container != null &&
                        entry.Container.parent == transform &&
                        !claimedContainers.Contains(entry.Container))
                    {
                        return entry.Container;
                    }
                }
            }

            var child = transform.Find(layer.ToString());
            if (child != null &&
                child.TryGetComponent<RectTransform>(out var rectTf) &&
                !claimedContainers.Contains(rectTf))
            {
                return rectTf;
            }

            return null;
        }

        private static T EnsureRequiredLayerComponent<T>(GameObject go) where T : Component
        {
            if (!go.TryGetComponent<T>(out var component))
                component = Undo.AddComponent<T>(go);

            return component;
        }
#endif

        #endregion

        #region Custom Methods - Private Helpers

        private bool InitializeLayers()
        {
            if (_uiLayers == null || _uiLayers.Count == 0)
            {
                LogError("UIManager has no configured UI layers. Click SetupLayers in the Inspector.");
                return false;
            }

            foreach (var entry in _uiLayers)
            {
                if (entry == null || entry.Container == null || entry.CanvasGroup == null)
                {
                    LogError($"UIManager layer entry [{entry?.Layer}] has a null Container or CanvasGroup. Click SetupLayers in the Inspector.");
                    ClearLayerRuntimeState();
                    return false;
                }

                if (_layerRectTfDict.ContainsKey(entry.Layer))
                {
                    LogError($"UIManager contains duplicate UILayer entry [{entry.Layer}].");
                    ClearLayerRuntimeState();
                    return false;
                }

                _layerRectTfDict[entry.Layer] = entry.Container;
                _openedView.Add(entry.Layer, new List<UIView>());
                _layerCanvasGroups.Add(entry.CanvasGroup);
            }

            foreach (UILayer layer in Enum.GetValues(typeof(UILayer)))
            {
                if (!_layerRectTfDict.ContainsKey(layer))
                {
                    LogError($"UIManager is missing required UILayer [{layer}]. Click SetupLayers in the Inspector.");
                    ClearLayerRuntimeState();
                    return false;
                }
            }

            return true;
        }

        private void ClearLayerRuntimeState()
        {
            _layerRectTfDict.Clear();
            _openedView.Clear();
            _layerCanvasGroups.Clear();
        }

        private static CancellationToken ResolveToken(CancellationToken token)
        {
            return token == default 
                ? I.destroyCancellationToken 
                : CancellationTokenSource.CreateLinkedTokenSource(token, I.destroyCancellationToken).Token;
        }

        private static bool ValidateOverrideLayer(UILayer? overrideLayer, string methodName)
        {
            if (!overrideLayer.HasValue || I._layerRectTfDict.ContainsKey(overrideLayer.Value))
                return true;

            LogError($"{methodName} failed: override layer [{overrideLayer.Value}] is not configured in UIManager");
            return false;
        }

        private static void FinalizeOpen(UIView view, UIInputData inputData)
        {
            if (view == null) return;

            var overrideLayer = inputData?.OverrideLayer;
            var targetLayer = overrideLayer ?? view.DefaultUILayer;
            if (!I._layerRectTfDict.TryGetValue(targetLayer, out var targetContainer))
            {
                LogError($"FinalizeOpen failed: layer [{targetLayer}] is not configured in UIManager");
                return;
            }

            view.SetOverrideLayer(overrideLayer);
            if (view.transform.parent != targetContainer)
                view.transform.SetParent(targetContainer, false);

            view.transform.SetAsLastSibling();
            view.OnOpen(inputData);
            I._openedView[targetLayer].Add(view);
            OnOpenedView?.Invoke(view, inputData);
        }

        private static T OpenViewFromCached<T>(string id) where T : UIView
        {
            if (I._cachedView[id].Count == 0)
            {
                LogError($"Cannot push view [{id}] because no cached found");
                return null;
            }

            var view = I._cachedView[id].Pop() as T;
            view.gameObject.SetActive(true);
            return view;
        }

#if ADDRESSABLES
        private static async UniTask<T> LoadAndInstantiateViewAddressables<T>(string id, CancellationToken cancellationToken, UILayer? overrideLayer = null) where T : UIView
        {
            await UniTask.WaitUntil(() => !I._unloadingAddressableViewIds.Contains(id), cancellationToken: cancellationToken);
            
            if (!I._addressablePrefabHandles.TryGetValue(id, out var handle))
            {
                handle = await AddressablesLoader.LoadAsset<GameObject>(id, cancellationToken: cancellationToken);
                if (handle == null || handle.Result == null)
                {
                    LogError($"Cannot load UI [{id}] from Addressables");
                    return null;
                }

                I._addressablePrefabHandles[id] = handle;
            }
        
            var prefab = handle.Result.GetComponent<T>();
            var view = Instantiate(prefab, I._layerRectTfDict[overrideLayer ?? prefab.DefaultUILayer]);
            view.Initialize(id);
            return view;
        }
#endif

        private static T LoadAndInstantiateViewResources<T>(string id, UILayer? overrideLayer = null) where T : UIView
        {
            var temp = Resources.Load<UIView>(id);
            if (temp is not T prefab)
            {
                LogError($"Cannot load UI [{id}] from Resources");
                return null;
            }
            
            var view = Instantiate(prefab, I._layerRectTfDict[overrideLayer ?? prefab.DefaultUILayer]);
            view.Initialize(id, isFromResources: true);
            return view;
        }

        private static async UniTask<T> LoadAndInstantiateViewResourcesAsync<T>(string id, CancellationToken cancellationToken, UILayer? overrideLayer = null) where T : UIView
        {
            var request = Resources.LoadAsync<UIView>(id);
            var temp = await request.WithCancellation(cancellationToken);
            if (temp is not T prefab)
            {
                LogError($"Cannot load UI [{id}] from Resources");
                return null;
            }
            
            var view = Instantiate(prefab, I._layerRectTfDict[overrideLayer ?? prefab.DefaultUILayer]);
            view.Initialize(id, isFromResources: true);
            return view;
        }

        #endregion

        #region Custom Methods - Logging

        public static void Log(string message)
        {
            NLogger.Log(message, I, Color.blue);
        }

        public static void LogError(string message)
        {
            NLogger.LogError(message, I);
        }

        #endregion
    }
}
