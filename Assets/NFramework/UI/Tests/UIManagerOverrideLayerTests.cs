using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NFramework.UI.Tests
{
    [TestFixture]
    public class UIManagerOverrideLayerTests
    {
        private const string POPUP_VIEW_ID = "TestPopupView";
        private const string SCREEN_VIEW_ID = "TestScreenView";

        private GameObject _uiManagerGo;
        private UIManager _uiManager;
        private Dictionary<UILayer, RectTransform> _layerContainers;
        private Dictionary<string, Stack<UIView>> _cachedViews;

        [SetUp]
        public void SetUp()
        {
            _uiManagerGo = new GameObject("TestUIManager");
            _uiManagerGo.SetActive(false);

            _uiManagerGo.AddComponent<Canvas>();
            _uiManagerGo.AddComponent<CanvasScaler>();
            _uiManagerGo.AddComponent<GraphicRaycaster>();
            _uiManager = _uiManagerGo.AddComponent<UIManager>();
            _uiManager.SetupLayers();

            _uiManagerGo.SetActive(true);

            _layerContainers = GetPrivateField<Dictionary<UILayer, RectTransform>>(_uiManager, "_layerRectTfDict");
            _cachedViews = GetPrivateField<Dictionary<string, Stack<UIView>>>(_uiManager, "_cachedView");
        }

        [TearDown]
        public void TearDown()
        {
            if (_uiManagerGo != null)
            {
                Object.DestroyImmediate(_uiManagerGo);
            }
        }

        [Test]
        public void Open_WithoutOverrideLayer_UsesDefaultLayerAndContainer()
        {
            var view = CreateCachedView(POPUP_VIEW_ID, UILayer.Popup);

            var opened = UIManager.OpenResources(POPUP_VIEW_ID);

            Assert.AreSame(view, opened);
            Assert.AreEqual(UILayer.Popup, opened.DefaultUILayer);
            Assert.AreEqual(UILayer.Popup, opened.UILayer);
            Assert.AreSame(_layerContainers[UILayer.Popup], opened.transform.parent);
            CollectionAssert.Contains(UIManager.GetOpenedViewsInLayer(UILayer.Popup), opened);
        }

        [Test]
        public void Open_WithOverrideLayer_ParentsToOverrideContainerAndTracksOverrideLayer()
        {
            var view = CreateCachedView(POPUP_VIEW_ID, UILayer.Popup);

            var opened = UIManager.OpenResources(POPUP_VIEW_ID, new UIInputData
            {
                OverrideLayer = UILayer.AlwaysOnTop
            });

            Assert.AreSame(view, opened);
            Assert.AreEqual(UILayer.Popup, opened.DefaultUILayer);
            Assert.AreEqual(UILayer.AlwaysOnTop, opened.UILayer);
            Assert.AreSame(_layerContainers[UILayer.AlwaysOnTop], opened.transform.parent);
            CollectionAssert.Contains(UIManager.GetOpenedViewsInLayer(UILayer.AlwaysOnTop), opened);
            CollectionAssert.DoesNotContain(UIManager.GetOpenedViewsInLayer(UILayer.Popup), opened);
        }

        [Test]
        public void Close_OverriddenViewToCache_NotifiesWithActiveLayerAndResetsOverride()
        {
            var view = CreateCachedView(POPUP_VIEW_ID, UILayer.Popup);
            var opened = UIManager.OpenResources(POPUP_VIEW_ID, new UIInputData
            {
                OverrideLayer = UILayer.AlwaysOnTop
            });

            UILayer? closedEventLayer = null;
            void HandleClosed(UIView closedView)
            {
                if (closedView == opened)
                {
                    closedEventLayer = closedView.UILayer;
                }
            }

            UIManager.OnClosedView += HandleClosed;
            try
            {
                UIManager.Close(opened, destroy: false, ignoreAnim: true).GetAwaiter().GetResult();
            }
            finally
            {
                UIManager.OnClosedView -= HandleClosed;
            }

            Assert.AreEqual(UILayer.AlwaysOnTop, closedEventLayer);
            Assert.AreEqual(UILayer.Popup, view.UILayer);
            Assert.AreEqual(UILayer.Popup, view.DefaultUILayer);
            CollectionAssert.IsEmpty(UIManager.GetOpenedViewsInLayer(UILayer.AlwaysOnTop));
            Assert.AreEqual(1, UIManager.GetCachedViewCount(POPUP_VIEW_ID));
        }

        [Test]
        public void ReopenFromCache_WithoutOverride_ReparentsBackToDefaultLayerPreservingRectTransform()
        {
            var view = CreateCachedView(POPUP_VIEW_ID, UILayer.Popup);
            var rectTf = (RectTransform)view.transform;
            rectTf.anchorMin = new Vector2(0.1f, 0.2f);
            rectTf.anchorMax = new Vector2(0.9f, 0.8f);
            rectTf.offsetMin = new Vector2(12f, 16f);
            rectTf.offsetMax = new Vector2(-12f, -16f);

            UIManager.OpenResources(POPUP_VIEW_ID, new UIInputData
            {
                OverrideLayer = UILayer.AlwaysOnTop
            });
            UIManager.Close(view, destroy: false, ignoreAnim: true).GetAwaiter().GetResult();

            var reopened = UIManager.OpenResources(POPUP_VIEW_ID);

            Assert.AreSame(view, reopened);
            Assert.AreEqual(UILayer.Popup, reopened.UILayer);
            Assert.AreSame(_layerContainers[UILayer.Popup], reopened.transform.parent);
            Assert.AreEqual(new Vector2(0.1f, 0.2f), rectTf.anchorMin);
            Assert.AreEqual(new Vector2(0.9f, 0.8f), rectTf.anchorMax);
            Assert.AreEqual(new Vector2(12f, 16f), rectTf.offsetMin);
            Assert.AreEqual(new Vector2(-12f, -16f), rectTf.offsetMax);
            CollectionAssert.Contains(UIManager.GetOpenedViewsInLayer(UILayer.Popup), reopened);
        }

        [Test]
        public void Open_WithInvalidOverrideLayer_LogsErrorAndReturnsNull()
        {
            CreateCachedView(POPUP_VIEW_ID, UILayer.Popup);
            const UILayer invalidLayer = (UILayer)999;

            LogAssert.Expect(LogType.Error, new Regex($"OpenResources failed: override layer \\[{invalidLayer}\\] is not configured in UIManager"));
            var opened = UIManager.OpenResources(POPUP_VIEW_ID, new UIInputData
            {
                OverrideLayer = invalidLayer
            });

            Assert.IsNull(opened);
            Assert.AreEqual(1, UIManager.GetCachedViewCount(POPUP_VIEW_ID));
        }

        [Test]
        public void Open_ScreenViewAlreadyOpen_SkipsDefaultOpenButAllowsOverrideToPopup()
        {
            var screenInstance = CreateCachedView(SCREEN_VIEW_ID, UILayer.Screen);
            var popupInstance = CreateCachedView(SCREEN_VIEW_ID, UILayer.Screen);

            var firstOpen = UIManager.OpenResources(SCREEN_VIEW_ID);
            var duplicateDefaultOpen = UIManager.OpenResources(SCREEN_VIEW_ID);
            var overrideOpen = UIManager.OpenResources(SCREEN_VIEW_ID, new UIInputData
            {
                OverrideLayer = UILayer.Popup
            });

            Assert.AreSame(popupInstance, firstOpen);
            Assert.AreSame(firstOpen, duplicateDefaultOpen);
            Assert.AreSame(screenInstance, overrideOpen);
            Assert.AreEqual(UILayer.Screen, firstOpen.UILayer);
            Assert.AreEqual(UILayer.Popup, overrideOpen.UILayer);
            CollectionAssert.Contains(UIManager.GetOpenedViewsInLayer(UILayer.Screen), firstOpen);
            CollectionAssert.Contains(UIManager.GetOpenedViewsInLayer(UILayer.Popup), overrideOpen);
        }

        private UIView CreateCachedView(string id, UILayer defaultLayer)
        {
            var go = new GameObject(id, typeof(RectTransform), typeof(UIView));
            go.transform.SetParent(_layerContainers[defaultLayer], false);

            var view = go.GetComponent<UIView>();
            SetPrivateField(view, "_uiLayer", defaultLayer);
            view.Initialize(id, isFromResources: true);
            go.SetActive(false);

            if (!_cachedViews.TryGetValue(id, out var stack))
            {
                stack = new Stack<UIView>();
                _cachedViews[id] = stack;
            }

            stack.Push(view);
            return view;
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
            return (T)field.GetValue(target);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
            field.SetValue(target, value);
        }
    }
}
