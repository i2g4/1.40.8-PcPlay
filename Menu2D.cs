using System;
using System.Collections.Generic;
using System.Reflection;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using HarmonyLib;
using SiraUtil.Tools.FPFC;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zenject;

namespace PcPlay
{
    internal class TabClickCatcher : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler, UnityEngine.EventSystems.IPointerClickHandler
    {
        internal Menu2D Owner;
        private bool _wasOpen;

        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData eventData)
        {
            _wasOpen = Owner != null && Owner.OptionsTabOpen;
        }

        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData)
        {
            if (Owner != null) Owner.TabCellClicked(_wasOpen);
            _wasOpen = false;
        }
    }

    internal class Menu2D : MonoBehaviour
    {
        internal static Menu2D Instance;
        internal static bool LockCamera;

        private const float FlatRadius = 100000f;
        private const float MainY = -12f;
        private const float CameraFov = 70f;

        private enum Panel { None, Left, Right }

        private class Moved
        {
            public RectTransform Rt;
            public Transform Parent;
            public int Sibling;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;
            public Vector2 AnchorMin;
            public Vector2 AnchorMax;
            public Vector2 Pivot;
            public Vector2 SizeDelta;
            public Vector2 Size;
            public Canvas Canvas;
            public bool OverrideSorting;
            public int SortingOrder;
        }

        private const int OrderPanels = 1;
        private const int OrderBackdrop = 99;
        private const int OrderPlate = 100;
        private const int OrderOpenPanel = 101;
        private const int OrderButtons = 200;
        private const string OptionsTabHint = "Modifiers & Options";

        [InjectOptional] private MainCamera _mainCamera = null;
        [InjectOptional] private IFPFCSettings _fpfcSettings = null;
        [InjectOptional] private DiContainer _container = null;

        private HMUI.ScreenSystem _screens;
        private bool _active;
        private bool _failed;
        private Panel _panel = Panel.None;
        private int _orderedFor = -1;
        private GameObject _root;
        private RectTransform _rootRt;
        private CanvasScaler _scaler;
        private GameObject _backdrop;
        private RectTransform _plate;
        private RectTransform _leftButton;
        private RectTransform _rightButton;
        private bool _leftDocked;
        private Rect _hole;
        private bool _holdBlockUntilRelease;
        private StandardLevelDetailView _detailView;
        private readonly Dictionary<HMUI.Screen, Rect> _bounds = new Dictionary<HMUI.Screen, Rect>();
        private readonly List<UnityEngine.EventSystems.BaseRaycaster> _blockedRaycasters = new List<UnityEngine.EventSystems.BaseRaycaster>();
        private readonly List<UnityEngine.EventSystems.BaseRaycaster> _raycasterScratch = new List<UnityEngine.EventSystems.BaseRaycaster>();
        private readonly Dictionary<Canvas, int> _lifted = new Dictionary<Canvas, int>();
        private readonly List<Canvas> _canvasScratch = new List<Canvas>();
        private readonly List<Graphic> _graphicScratch = new List<Graphic>();
        private static readonly Vector3[] s_corners = new Vector3[4];
        private HMUI.Screen _liftedScreen;
        private AnnotatedBeatmapLevelCollectionsGridView _pendingGrid;
        private static bool s_gridBypass;
        private HMUI.Screen _pmScreen;
        private Transform _pmRoot;
        private readonly Dictionary<HMUI.Screen, float> _boundsTakenAt = new Dictionary<HMUI.Screen, float>();
        private SelectLevelCategoryViewController _categoryVc;
        private HMUI.IconSegmentedControl _tabControl;
        private int _tabPrevCell;
        private CanvasGroup _rootGroup;
        [InjectOptional] private GameScenesManager _gameScenesManager = null;
        private static readonly Dictionary<string, Sprite> s_sprites = new Dictionary<string, Sprite>();
        private readonly Dictionary<HMUI.Screen, Moved> _moved = new Dictionary<HMUI.Screen, Moved>();
        private readonly List<KeyValuePair<HMUI.CurvedCanvasSettings, float>> _flattened = new List<KeyValuePair<HMUI.CurvedCanvasSettings, float>>();
        private readonly Dictionary<GameObject, TMP_Text> _hiddenStats = new Dictionary<GameObject, TMP_Text>();
        private float _savedFov = -1f;
        private float _nextTidy;
        private bool _tidyErrorLogged;
        private static FieldInfo s_leftController;
        private static FieldInfo s_rightController;
        private static FieldInfo s_rootViewController;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (_active || _suspended) Exit();
            if (Instance == this) Instance = null;
        }

        private bool _suspended;

        private void OnDisable()
        {
            if (!_active) return;
            try { Suspend(); }
            catch (Exception e)
            {
                Plugin.Log.Warn("[2D] Pausing the flat menu failed: " + e);
                _active = false;
                LockCamera = false;
            }
        }

        private void Suspend()
        {
            SetPanel(Panel.None);
            _holdBlockUntilRelease = false;
            UnblockInput();
            RestoreCursors();
            _pendingGrid = null;
            _active = false;
            _suspended = true;
            LockCamera = false;
        }

        private bool Live { get { return _active && isActiveAndEnabled; } }

        private Camera MenuCamera
        {
            get
            {
                if (_mainCamera != null && _mainCamera.camera != null) return _mainCamera.camera;
                return Camera.main;
            }
        }

        private bool ShouldBeActive()
        {
            if (_failed || Plugin.Config == null || !Plugin.Config.Menu2D) return false;
            if (PcPlayController.Instance != null) return false;
            Camera cam = MenuCamera;
            if (cam == null || !cam.isActiveAndEnabled) return false;
            if (!FpfcHelper.IsActive(_fpfcSettings)) return false;
            if (_screens == null) _screens = FindObjectOfType<HMUI.ScreenSystem>();
            return _screens != null && _screens.isActiveAndEnabled;
        }

        private void Update()
        {
            bool active = ShouldBeActive();
            if (!active)
            {
                if (_active || _suspended) Exit();
                return;
            }
            if (_suspended)
            {
                _suspended = false;
                _active = true;
                _orderedFor = -1;
            }
            if (!_active)
            {
                try { Enter(); }
                catch (Exception e)
                {
                    Plugin.Log.Error("2D menu could not start; using the normal menu " + e);
                    _failed = true;
                    Exit();
                    return;
                }
            }

            LockCamera = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            UpdateButtons();
            CheckPendingPackGrid();

            bool changingScenes = _gameScenesManager != null && _gameScenesManager.isInTransition;
            if (_rootGroup != null)
            {
                _rootGroup.alpha = Mathf.MoveTowards(_rootGroup.alpha, changingScenes ? 0f : 1f, Time.unscaledDeltaTime / 0.15f);
                _rootGroup.interactable = !changingScenes;
                _rootGroup.blocksRaycasts = !changingScenes;
            }

            if (_panel != Panel.None && !_leftDocked && Input.GetMouseButtonDown(0) && !PointerInsideOpenPanel())
            {
                _holdBlockUntilRelease = true;
                ClosePanel();
            }
            if (_holdBlockUntilRelease && !Input.GetMouseButton(0))
            {
                _holdBlockUntilRelease = false;
                if (_panel == Panel.None) UnblockInput();
            }

            if (Time.unscaledTime >= _nextTidy)
            {
                _nextTidy = Time.unscaledTime + 0.4f;
                try { Tidy(); }
                catch (Exception e)
                {
                    if (!_tidyErrorLogged) Plugin.Log.Warn("2D menu tidy-up failed: " + e);
                    _tidyErrorLogged = true;
                }
            }
        }

        private void LateUpdate()
        {
            if (!_active) return;
            Layout();
            KeepCamera();
        }

        private void Enter()
        {
            Camera cam = MenuCamera;
            _savedFov = cam.fieldOfView;

            _root = new GameObject("PcPlay 2D Menu", typeof(RectTransform));
            _rootRt = (RectTransform)_root.transform;
            Canvas canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1;
            _rootGroup = _root.AddComponent<CanvasGroup>();
            _rootGroup.alpha = 0f;
            Canvas original = _screens.mainScreen != null ? _screens.mainScreen.GetComponentInParent<Canvas>() : null;
            canvas.additionalShaderChannels = original != null
                ? original.rootCanvas.additionalShaderChannels
                : (AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2
                   | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent);
            _scaler = _root.AddComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            _scaler.scaleFactor = ComputeScale();
            float ppu = original != null ? original.rootCanvas.referencePixelsPerUnit : 10f;
            if (ppu <= 0f || ppu > 50f) ppu = 10f;
            _scaler.referencePixelsPerUnit = ppu;
            _scaler.dynamicPixelsPerUnit = 3.44f;
            if (_container != null)
            {
                try { _container.InstantiateComponent<VRUIControls.VRGraphicRaycaster>(_root); }
                catch (Exception e) { Plugin.Log.Warn("[2D] Could not add a pointer raycaster to the flat menu: " + e.Message); }
            }

            MoveScreen(_screens.mainScreen);
            MoveScreen(_screens.topScreen);
            MoveScreen(_screens.bottomScreen);
            MoveScreen(_screens.leftScreen);
            MoveScreen(_screens.rightScreen);
            _backdrop = CreateBackdrop();
            _plate = CreatePlate();
            CreateButtons();

            _active = true;
            _panel = Panel.None;
            _leftDocked = false;
            _orderedFor = -1;
            SelectLevelCategoryViewController categories = FindObjectOfType<SelectLevelCategoryViewController>();
            if (categories != null) TrackCategoryBar(categories);
            FindPackRow();
            FindPlaylistFolders();
            Layout();
            Plugin.Log.Info("2D menu on.");
        }

        private void Exit()
        {
            _active = false;
            _suspended = false;
            LockCamera = false;
            RestoreCursors();
            _holdBlockUntilRelease = false;
            UnblockInput();
            UnliftAll();
            if (_panel == Panel.Left && _leftDocked) TabClosed();
            if (_tabCell != null) _tabCell.selectionDidChangeEvent -= HandleTabCellSelection;
            _tabCell = null;
            _tabHost = null;
            _tabControl = null;
            _categoryVc = null;
            _pendingGrid = null;
            _packGrid = null;
            _packViewport = null;
            _packContent = null;
            _packCells.Clear();
            _packOpen = false;
            RestoreFloored();
            _bounds.Clear();
            _panel = Panel.None;
            _leftDocked = false;

            UnhideAll();
            _hiddenStats.Clear();

            foreach (KeyValuePair<HMUI.CurvedCanvasSettings, float> kv in _flattened)
            {
                if (kv.Key != null) kv.Key.SetRadius(kv.Value);
            }
            _flattened.Clear();
            foreach (Moved m in _moved.Values)
            {
                if (m.Rt != null) RebuildGraphics(m.Rt);
            }

            foreach (Moved m in _moved.Values)
            {
                if (m.Rt == null) continue;
                m.Rt.SetParent(m.Parent, false);
                m.Rt.anchorMin = m.AnchorMin;
                m.Rt.anchorMax = m.AnchorMax;
                m.Rt.pivot = m.Pivot;
                m.Rt.sizeDelta = m.SizeDelta;
                m.Rt.localPosition = m.LocalPosition;
                m.Rt.localRotation = m.LocalRotation;
                m.Rt.localScale = m.LocalScale;
                if (m.Parent != null && m.Sibling < m.Parent.childCount) m.Rt.SetSiblingIndex(m.Sibling);
                if (m.Canvas != null)
                {
                    m.Canvas.overrideSorting = m.OverrideSorting;
                    m.Canvas.sortingOrder = m.SortingOrder;
                }
            }
            _moved.Clear();
            _pmScreen = null;
            _pmRoot = null;
            _boundsTakenAt.Clear();

            if (_root != null) Destroy(_root);
            _root = null;
            _rootRt = null;
            _rootGroup = null;
            _backdrop = null;
            _plate = null;
            _leftButton = null;
            _rightButton = null;

            Camera cam = MenuCamera;
            if (cam != null)
            {
                if (_savedFov > 0f) cam.fieldOfView = _savedFov;
                FpfcHelper.SyncCameraState(cam.transform);
            }
            _savedFov = -1f;
            if (FpfcHelper.IsActive(_fpfcSettings))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            Plugin.Log.Info("2D menu off.");
        }

        private void MoveScreen(HMUI.Screen screen)
        {
            if (screen == null || _moved.ContainsKey(screen)) return;
            RectTransform rt = screen.transform as RectTransform;
            if (rt == null) return;
            Moved m = new Moved();
            m.Rt = rt;
            m.Parent = rt.parent;
            m.Sibling = rt.GetSiblingIndex();
            m.LocalPosition = rt.localPosition;
            m.LocalRotation = rt.localRotation;
            m.LocalScale = rt.localScale;
            m.AnchorMin = rt.anchorMin;
            m.AnchorMax = rt.anchorMax;
            m.Pivot = rt.pivot;
            m.SizeDelta = rt.sizeDelta;
            m.Size = rt.rect.size;
            m.Canvas = screen.GetComponent<Canvas>();
            if (m.Canvas != null)
            {
                m.OverrideSorting = m.Canvas.overrideSorting;
                m.SortingOrder = m.Canvas.sortingOrder;
            }
            _moved[screen] = m;

            rt.SetParent(_rootRt, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = m.Size;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.anchoredPosition3D = Vector3.zero;

            foreach (HMUI.CurvedCanvasSettings c in screen.GetComponentsInChildren<HMUI.CurvedCanvasSettings>(true))
            {
                _flattened.Add(new KeyValuePair<HMUI.CurvedCanvasSettings, float>(c, c.radius));
                c.SetRadius(FlatRadius);
            }
            RebuildGraphics(screen.transform);
        }

        private static void RebuildGraphics(Transform root)
        {
            if (root == null) return;
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
            {
                if (g == null) continue;
                TMP_Text t = g as TMP_Text;
                if (t != null)
                {
                    t.havePropertiesChanged = true;
                    if (t.isActiveAndEnabled)
                    {
                        try { t.ForceMeshUpdate(true, true); }
                        catch (Exception) { }
                    }
                }
                g.SetAllDirty();
            }
        }

        private static float ComputeScale()
        {
            return Mathf.Max(0.1f, Mathf.Min(UnityEngine.Screen.width / 222f, UnityEngine.Screen.height / 124f));
        }

        private Vector2 SizeOf(HMUI.Screen screen, Vector2 fallback)
        {
            Moved m;
            if (screen != null && _moved.TryGetValue(screen, out m) && m.Size.x > 1f && m.Size.y > 1f) return m.Size;
            return fallback;
        }

        private void Layout()
        {
            if (_scaler != null) _scaler.scaleFactor = ComputeScale();
            HMUI.Screen main = _screens.mainScreen, top = _screens.topScreen, bottom = _screens.bottomScreen;
            HMUI.Screen left = _screens.leftScreen, right = _screens.rightScreen;
            Vector2 mainSize = SizeOf(main, new Vector2(160f, 80f));
            Vector2 topSize = SizeOf(top, new Vector2(160f, 14f));
            Vector2 bottomSize = SizeOf(bottom, new Vector2(160f, 14f));
            Vector2 leftSize = SizeOf(left, new Vector2(120f, 80f));
            Vector2 rightSize = SizeOf(right, new Vector2(120f, 80f));
            float mainTop = MainY + mainSize.y * 0.5f;
            float titleTop = mainTop + topSize.y;

            Place(main, 0f, MainY, 1f);
            Place(top, 0f, mainTop + topSize.y * 0.5f, 1f);
            float mainBottom = MainY - mainSize.y * 0.5f;
            float below = mainBottom - 1f;
            float screenBottom = -VisibleHalfHeight() + 1f;
            if (_pmScreen != null && _moved.ContainsKey(_pmScreen))
            {
                Vector2 pmSize = SizeOf(_pmScreen, new Vector2(75f, 25f));
                bool pmShown = _pmRoot != null && _pmRoot.gameObject.activeInHierarchy;
                if (pmShown)
                {
                    float pScale = Mathf.Clamp((below - screenBottom) / pmSize.y, 0.3f, 1f);
                    Place(_pmScreen, 0f, below - pmSize.y * 0.5f * pScale, pScale);
                    below -= pmSize.y * pScale + 1f;
                }
                else
                {
                    Place(_pmScreen, 0f, below - pmSize.y * 0.5f, 1f);
                }
            }
            Place(bottom, 0f, below - bottomSize.y * 0.5f, 1f);

            Rect hole = new Rect(0f, 0f, 0f, 0f);
            if (_panel == Panel.Left)
            {
                Rect b = PanelBounds(left, leftSize);
                if (_leftDocked)
                {
                    Rect dock = DockRect(mainSize, mainTop);
                    float s = Mathf.Min(1f, Mathf.Min(dock.width / b.width, dock.height / b.height));
                    Vector2 c = dock.center - b.center * s;
                    Place(left, c.x, c.y, s);
                    hole = dock;
                }
                else
                {
                    float s = Mathf.Min(1f, (VisibleHalfHeight() * 2f - 4f) / b.height);
                    float x = -mainSize.x * 0.5f + 1.5f - b.xMin * s;
                    float y = MainY - b.center.y * s;
                    Place(left, x, y, s);
                    hole = new Rect(x + b.xMin * s - 1.5f, y + b.yMin * s - 1.5f, b.width * s + 3f, b.height * s + 3f);
                }
            }
            else
            {
                Place(left, -100000f, MainY, 1f);
            }

            if (_panel == Panel.Right)
            {
                Rect b = PanelBounds(right, rightSize);
                float topY = titleTop - 0.5f;
                float bottomY = -VisibleHalfHeight() + 2f;
                float s = Mathf.Min(1f, (topY - bottomY) / b.height);
                float x = -b.center.x * s;
                float y = topY - b.yMax * s;
                Place(right, x, y, s);
                hole = new Rect(x + b.xMin * s - 1.5f, y + b.yMin * s - 1.5f, b.width * s + 3f, b.height * s + 3f);
            }
            else
            {
                Place(right, 100000f, mainTop - rightSize.y * 0.5f, 1f);
            }
            _hole = hole;

            if (_rightButton != null) SetRect(_rightButton, 0f, titleTop + 5f, 28f, 8f);
            if (_leftButton != null) SetRect(_leftButton, -mainSize.x * 0.5f + 8.5f, mainTop - 9f, 7f, 7f);
            bool dim = _panel != Panel.None && !_leftDocked;
            if (_backdrop != null && _backdrop.activeSelf != dim) _backdrop.SetActive(dim);
            if (_plate != null)
            {
                bool showPlate = _panel != Panel.None;
                if (showPlate) SetRect(_plate, hole.center.x, hole.center.y, hole.width, hole.height);
                if (_plate.gameObject.activeSelf != showPlate) _plate.gameObject.SetActive(showPlate);
            }

            PlaceTabCell();
            if (_orderedFor != (int)_panel) Order(main, top, bottom, left, right);
            if (_panel != Panel.None) LiftOpenPanel(_panel == Panel.Left ? left : right);
            else if (_liftedScreen != null) UnliftAll();
        }

        private float VisibleHalfHeight()
        {
            float scale = _scaler != null && _scaler.scaleFactor > 0f ? _scaler.scaleFactor : ComputeScale();
            return UnityEngine.Screen.height / (2f * scale);
        }

        private Rect DockRect(Vector2 mainSize, float mainTop)
        {
            float left = -mainSize.x * 0.5f + 1f;
            float bottom = MainY - mainSize.y * 0.5f + 1f;
            float top = mainTop - 12f;
            float right = left + mainSize.x * 0.5f;
            Rect r;
            if (_tabControl != null && TryRootRect(_tabControl.transform as RectTransform, out r)) top = r.yMin - 1f;
            if (_detailView != null && _detailView.isActiveAndEnabled && TryRootRect(_detailView.transform as RectTransform, out r)
                && r.xMin > left + 30f) right = r.xMin - 1f;
            if (top - bottom < 30f) top = bottom + 30f;
            return Rect.MinMaxRect(left, bottom, right, top);
        }

        private bool TryRootRect(RectTransform rt, out Rect r)
        {
            r = new Rect(0f, 0f, 0f, 0f);
            if (rt == null || _rootRt == null || !rt.gameObject.activeInHierarchy) return false;
            rt.GetWorldCorners(s_corners);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = _rootRt.InverseTransformPoint(s_corners[i]);
                xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
            }
            r = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return r.width > 0.5f && r.height > 0.5f;
        }

        private Rect PanelBounds(HMUI.Screen screen, Vector2 fallback)
        {
            Rect r;
            if (screen == null) return new Rect(-fallback * 0.5f, fallback);
            bool have = _bounds.TryGetValue(screen, out r);
            float since;
            if (!_boundsTakenAt.TryGetValue(screen, out since))
            {
                since = Time.unscaledTime;
                _boundsTakenAt[screen] = since;
            }
            if (have && Time.unscaledTime - since > 1f) return r;
            Rect now = MeasureContent(screen);
            if (now.width < 10f || now.height < 10f) now = new Rect(-fallback * 0.5f, fallback);
            if (have) now = Rect.MinMaxRect(Mathf.Min(r.xMin, now.xMin), Mathf.Min(r.yMin, now.yMin), Mathf.Max(r.xMax, now.xMax), Mathf.Max(r.yMax, now.yMax));
            _bounds[screen] = now;
            return now;
        }

        private Rect MeasureContent(HMUI.Screen screen)
        {
            Transform st = screen.transform;
            bool any = false;
            float xMin = 0f, yMin = 0f, xMax = 0f, yMax = 0f;
            screen.GetComponentsInChildren(false, _graphicScratch);
            foreach (Graphic g in _graphicScratch)
            {
                if (g == null || !g.isActiveAndEnabled || g.color.a < 0.05f) continue;
                CanvasRenderer cr = g.canvasRenderer;
                if (cr == null || cr.cull || cr.GetInheritedAlpha() < 0.05f) continue;
                Rect own = g.rectTransform.rect;
                if (own.width < 0.05f || own.height < 0.05f) continue;
                g.rectTransform.GetWorldCorners(s_corners);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 p = st.InverseTransformPoint(s_corners[i]);
                    if (!any) { xMin = xMax = p.x; yMin = yMax = p.y; any = true; continue; }
                    xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                    yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
                }
            }
            _graphicScratch.Clear();
            if (!any) return new Rect(0f, 0f, 0f, 0f);
            return Rect.MinMaxRect(Mathf.Max(xMin, -110f), Mathf.Max(yMin, -75f), Mathf.Min(xMax, 110f), Mathf.Min(yMax, 75f));
        }

        private void Place(HMUI.Screen screen, float x, float y, float scale)
        {
            Moved m;
            if (screen == null || !_moved.TryGetValue(screen, out m) || m.Rt == null) return;
            RectTransform rt = m.Rt;
            if (rt.parent != _rootRt) rt.SetParent(_rootRt, false);
            Vector3 want = new Vector3(x, y, 0f);
            if (rt.anchoredPosition3D != want) rt.anchoredPosition3D = want;
            if (rt.localRotation != Quaternion.identity) rt.localRotation = Quaternion.identity;
            Vector3 size = new Vector3(scale, scale, scale);
            if (rt.localScale != size) rt.localScale = size;
        }

        private static void SetRect(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition3D = new Vector3(x, y, 0f);
        }

        private void Order(HMUI.Screen main, HMUI.Screen top, HMUI.Screen bottom, HMUI.Screen left, HMUI.Screen right)
        {
            _orderedFor = (int)_panel;
            FloorSortedCanvases();
            SetOrder(main, OrderPanels);
            SetOrder(top, OrderPanels);
            SetOrder(bottom, OrderPanels);
            SetOrder(_pmScreen, OrderPanels);
            SetOrder(left, _panel == Panel.Left ? OrderOpenPanel : OrderPanels);
            SetOrder(right, _panel == Panel.Right ? OrderOpenPanel : OrderPanels);
            if (_backdrop != null) _backdrop.transform.SetAsLastSibling();
            Moved m;
            if (_panel == Panel.Left && left != null && _moved.TryGetValue(left, out m) && m.Rt != null) m.Rt.SetAsLastSibling();
            if (_panel == Panel.Right && right != null && _moved.TryGetValue(right, out m) && m.Rt != null) m.Rt.SetAsLastSibling();
            if (_leftButton != null) _leftButton.SetAsLastSibling();
            if (_rightButton != null) _rightButton.SetAsLastSibling();
        }

        private void LiftOpenPanel(HMUI.Screen screen)
        {
            if (!ReferenceEquals(screen, _liftedScreen))
            {
                UnliftAll();
                _liftedScreen = screen;
            }
            if (screen == null) return;
            Canvas own = screen.GetComponent<Canvas>();
            screen.GetComponentsInChildren(true, _canvasScratch);
            foreach (Canvas c in _canvasScratch)
            {
                if (c == null || c == own || !c.overrideSorting) continue;
                int before;
                if (_lifted.TryGetValue(c, out before) && c.sortingOrder == before + OrderOpenPanel) continue;
                _lifted[c] = c.sortingOrder;
                c.sortingOrder = c.sortingOrder + OrderOpenPanel;
            }
            _canvasScratch.Clear();
        }

        private void UnliftAll()
        {
            foreach (KeyValuePair<Canvas, int> kv in _lifted)
            {
                if (kv.Key != null && kv.Key.sortingOrder == kv.Value + OrderOpenPanel) kv.Key.sortingOrder = kv.Value;
            }
            _lifted.Clear();
            _liftedScreen = null;
        }

        private void BlockInput()
        {
            if (_panel == Panel.None) return;
            if (_leftDocked)
            {
                BlockUnder(FindObjectOfType<LevelCollectionViewController>());
                BlockUnder(FindObjectOfType<AnnotatedBeatmapLevelCollectionsViewController>());
                return;
            }
            BlockUnder(_screens.mainScreen);
            BlockUnder(_screens.topScreen);
            BlockUnder(_screens.bottomScreen);
            BlockUnder(_pmScreen);
            BlockUnder(_panel == Panel.Left ? _screens.rightScreen : _screens.leftScreen);
        }

        private void BlockUnder(Component root)
        {
            if (root == null) return;
            root.GetComponentsInChildren(true, _raycasterScratch);
            foreach (UnityEngine.EventSystems.BaseRaycaster r in _raycasterScratch)
            {
                if (r == null || !r.enabled) continue;
                r.enabled = false;
                _blockedRaycasters.Add(r);
            }
            _raycasterScratch.Clear();
        }

        private void UnblockInput()
        {
            foreach (UnityEngine.EventSystems.BaseRaycaster r in _blockedRaycasters)
            {
                if (r != null) r.enabled = true;
            }
            _blockedRaycasters.Clear();
        }

        private bool PointerInsideOpenPanel()
        {
            Vector2 p;
            if (_rootRt == null
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_rootRt, Input.mousePosition, null, out p)) return true;
            if (_hole.Contains(p) || InsideButton(_leftButton, p) || InsideButton(_rightButton, p)) return true;
            HMUI.Screen open = _panel == Panel.Left ? _screens.leftScreen : _screens.rightScreen;
            Moved m;
            if (open == null || !_moved.TryGetValue(open, out m) || m.Rt == null) return false;
            Rect b = MeasureContent(open);
            float s = m.Rt.localScale.x;
            Vector2 c = m.Rt.anchoredPosition;
            return new Rect(c.x + b.xMin * s, c.y + b.yMin * s, b.width * s, b.height * s).Contains(p);
        }

        private static bool InsideButton(RectTransform rt, Vector2 p)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return false;
            return new Rect(rt.anchoredPosition - rt.sizeDelta * 0.5f, rt.sizeDelta).Contains(p);
        }

        private void SetOrder(HMUI.Screen screen, int order)
        {
            Moved m;
            if (screen == null || !_moved.TryGetValue(screen, out m) || m.Canvas == null) return;
            m.Canvas.overrideSorting = true;
            m.Canvas.sortingOrder = order;
        }

        private void MakeLayer(GameObject go, int order, bool clickable)
        {
            Canvas c = go.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = order;
            Canvas root = _root != null ? _root.GetComponent<Canvas>() : null;
            if (root != null) c.additionalShaderChannels = root.additionalShaderChannels;
            if (clickable && _container != null)
            {
                try { _container.InstantiateComponent<VRUIControls.VRGraphicRaycaster>(go); }
                catch (Exception e) { Plugin.Log.Warn("[2D] Could not add a pointer raycaster to " + go.name + ": " + e.Message); }
            }
        }

        private void KeepCamera()
        {
            Camera cam = MenuCamera;
            if (cam == null) return;
            Transform origin = cam.transform.parent;
            Vector3 pos = origin != null ? origin.TransformPoint(new Vector3(0f, 1.6f, 0f)) : new Vector3(0f, 1.6f, 0f);
            Quaternion rot = (origin != null ? origin.rotation : Quaternion.identity) * Quaternion.Euler(20f, 0f, 0f);
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.fieldOfView = CameraFov;
        }

        private GameObject CreateBackdrop()
        {
            GameObject go = new GameObject("PcPlay Backdrop", typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(_rootRt, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Image img = go.AddComponent<Image>();
            img.material = BeatSaberMarkupLanguage.Utilities.ImageResources.NoGlowMat;
            img.color = new Color(0f, 0f, 0f, 0.7f);
            img.raycastTarget = false;
            MakeLayer(go, OrderBackdrop, false);
            go.SetActive(false);
            return go;
        }

        private RectTransform CreatePlate()
        {
            GameObject go = new GameObject("PcPlay Panel Plate", typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(_rootRt, false);
            Image img = go.AddComponent<Image>();
            img.material = BeatSaberMarkupLanguage.Utilities.ImageResources.NoGlowMat;
            Sprite rounded = FindSprite("RoundRect10");
            if (rounded != null)
            {
                img.sprite = rounded;
                img.type = Image.Type.Sliced;
            }
            img.color = new Color(0.06f, 0.065f, 0.09f, 1f);
            img.raycastTarget = false;
            MakeLayer(go, OrderPlate, false);
            go.SetActive(false);
            return rt;
        }

        private static Sprite FindSprite(string name)
        {
            Sprite s;
            if (s_sprites.TryGetValue(name, out s) && s != null) return s;
            s = null;
            foreach (Sprite candidate in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                if (candidate != null && candidate.name == name) { s = candidate; break; }
            }
            s_sprites[name] = s;
            return s;
        }

        private void CreateButtons()
        {
            _leftButton = CreateHost("PcPlay Panel Button");
            _rightButton = CreateHost("PcPlay Scores Button");
            MakeLayer(_leftButton.gameObject, OrderButtons, true);
            MakeLayer(_rightButton.gameObject, OrderButtons, true);
            try
            {
                Image tile = _leftButton.gameObject.AddComponent<Image>();
                tile.material = BeatSaberMarkupLanguage.Utilities.ImageResources.NoGlowMat;
                tile.color = new Color(0.1f, 0.11f, 0.16f, 0.9f);
                tile.raycastTarget = false;
                BSMLParser.Instance.Parse("<clickable-image src='#SettingsIcon' on-click='toggle-left' hover-hint='Options and mods' preserve-aspect='true'/>",
                    _leftButton.gameObject, this);
                Stretch(_leftButton, 1.2f);
                BSMLParser.Instance.Parse("<button text='Scores' on-click='toggle-right' pref-width='28' pref-height='8'/>",
                    _rightButton.gameObject, this);
                Stretch(_rightButton, 0f);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("[2D] Could not create the menu buttons: " + e);
            }
        }

        private RectTransform CreateHost(string name)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(_rootRt, false);
            return rt;
        }

        private static void Stretch(RectTransform host, float padding)
        {
            for (int i = 0; i < host.childCount; i++)
            {
                RectTransform child = host.GetChild(i) as RectTransform;
                if (child == null) continue;
                child.anchorMin = Vector2.zero;
                child.anchorMax = Vector2.one;
                child.offsetMin = new Vector2(padding, padding);
                child.offsetMax = new Vector2(-padding, -padding);
                child.localScale = Vector3.one;
            }
        }

        [UIAction("toggle-left")]
        private void ToggleLeft()
        {
            if (InSongSelect())
            {
                TabCellClicked(OptionsTabOpen);
                return;
            }
            SetPanel(_panel == Panel.Left ? Panel.None : Panel.Left);
        }

        [UIAction("toggle-right")]
        private void ToggleRight()
        {
            SetPanel(_panel == Panel.Right ? Panel.None : Panel.Right);
        }

        private void ClosePanel()
        {
            SetPanel(Panel.None);
        }

        private void SetPanel(Panel panel)
        {
            if (_panel == panel) return;
            Panel old = _panel;
            _panel = panel;
            _orderedFor = -1;
            _bounds.Clear();
            _boundsTakenAt.Clear();

            if (old == Panel.Left && _leftDocked) TabClosed();
            _leftDocked = panel == Panel.Left && InSongSelect();
            if (_leftDocked) TabOpened();

            if (!_holdBlockUntilRelease) UnblockInput();
            if (panel != Panel.None)
            {
                UnblockInput();
                BlockInput();
            }
        }

        private void UpdateButtons()
        {
            bool tab = OptionsTabAvailable();
            bool leftAvailable = HasContent(_screens.leftScreen);
            bool rightAvailable = HasContent(_screens.rightScreen);
            bool showGear = leftAvailable && !(InSongSelect() && _tabCell != null);
            if (_leftButton != null && _leftButton.gameObject.activeSelf != showGear) _leftButton.gameObject.SetActive(showGear);
            if (_rightButton != null && _rightButton.gameObject.activeSelf != rightAvailable) _rightButton.gameObject.SetActive(rightAvailable);
            if (_panel == Panel.Left && leftAvailable && !_leftDocked && tab)
            {
                _leftDocked = true;
                _orderedFor = -1;
                _bounds.Clear();
                _boundsTakenAt.Clear();
                UnblockInput();
                BlockInput();
                TabOpened();
            }
            if ((_panel == Panel.Left && (!leftAvailable || (_leftDocked && !InSongSelect()))) || (_panel == Panel.Right && !rightAvailable))
            {
                SetPanel(Panel.None);
            }
        }

        private HMUI.IconSegmentedControlCell _tabCell;
        private RectTransform _tabHost;
        private bool _tabCellFailed;

        private bool OptionsTabAvailable()
        {
            return _tabControl != null && _tabControl.isActiveAndEnabled && _categoryVc != null && _categoryVc.isActiveAndEnabled;
        }

        private bool InSongSelect()
        {
            return OptionsTabAvailable() || (_tabControl != null && _tabControl.gameObject.activeInHierarchy && _tabCell != null);
        }

        private bool OptionsTabShown()
        {
            return _tabCell != null && _tabHost != null && _tabHost.gameObject.activeInHierarchy;
        }

        internal void OnCategorySetup(SelectLevelCategoryViewController vc)
        {
            if (!_active) return;
            if (_panel == Panel.Left && _leftDocked) SetPanel(Panel.None);
            TrackCategoryBar(vc);
        }

        private void TrackCategoryBar(SelectLevelCategoryViewController vc)
        {
            if (vc == null) return;
            _categoryVc = vc;
            _tabControl = PcPlayController.GetPrivateField<HMUI.IconSegmentedControl>(vc, "_levelFilterCategoryIconSegmentedControl");
            EnsureTabCell();
        }

        private void EnsureTabCell()
        {
            if (_tabCell != null || _tabCellFailed || _tabControl == null || _rootRt == null) return;
            try
            {
                HMUI.IconSegmentedControlCell prefab = PcPlayController.GetPrivateField<HMUI.IconSegmentedControlCell>(_tabControl, "_singleCellPrefab")
                    ?? PcPlayController.GetPrivateField<HMUI.IconSegmentedControlCell>(_tabControl, "_firstCellPrefab");
                Sprite icon = FindSprite("SettingsIcon");
                if (prefab == null || icon == null || _container == null)
                {
                    _tabCellFailed = true;
                    return;
                }
                _tabHost = CreateHost("PcPlay Options Tab");
                MakeLayer(_tabHost.gameObject, OrderButtons, true);
                GameObject go = _container.InstantiatePrefab(prefab.gameObject, _tabHost);
                RectTransform rt = (RectTransform)go.transform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                rt.localScale = Vector3.one;
                rt.localRotation = Quaternion.identity;
                rt.anchoredPosition3D = Vector3.zero;
                _tabCell = go.GetComponent<HMUI.IconSegmentedControlCell>();
                _tabCell.sprite = icon;
                _tabCell.hintText = OptionsTabHint;
                object hideBg = AccessTools.Field(typeof(HMUI.IconSegmentedControl), "_hideCellBackground").GetValue(_tabControl);
                if (hideBg is bool) _tabCell.hideBackgroundImage = (bool)hideBg;
                object overrideSize = AccessTools.Field(typeof(HMUI.IconSegmentedControl), "_overrideCellSize").GetValue(_tabControl);
                object iconSize = AccessTools.Field(typeof(HMUI.IconSegmentedControl), "_iconSize").GetValue(_tabControl);
                if (overrideSize is bool && (bool)overrideSize && iconSize is float) _tabCell.iconSize = (float)iconSize;
                _tabCell.SetSelected(false, HMUI.SelectableCell.TransitionType.Instant, this, true);
                _tabCell.selectionDidChangeEvent += HandleTabCellSelection;
                go.AddComponent<TabClickCatcher>().Owner = this;
                _tabHost.gameObject.SetActive(false);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("[2D] Could not make the options tab; using the square button instead: " + e);
                _tabCellFailed = true;
                if (_tabHost != null) Destroy(_tabHost.gameObject);
                _tabHost = null;
                _tabCell = null;
            }
        }

        private void PlaceTabCell()
        {
            if (_tabHost == null) return;
            bool show = _tabCell != null && InSongSelect();
            if (show)
            {
                IReadOnlyList<HMUI.SegmentedControlCell> cells = _tabControl.cells;
                Rect first, second;
                if (cells.Count > 0 && cells[0] != null && TryRootRect(cells[0].transform as RectTransform, out first))
                {
                    float pitch = first.width + 0.5f;
                    if (cells.Count > 1 && cells[1] != null && TryRootRect(cells[1].transform as RectTransform, out second)
                        && second.center.x - first.center.x > 1f) pitch = second.center.x - first.center.x;
                    SetRect(_tabHost, first.center.x - pitch, first.center.y, first.width, first.height);
                }
                else
                {
                    show = false;
                }
            }
            if (_tabHost.gameObject.activeSelf != show) _tabHost.gameObject.SetActive(show);
            if (!OptionsTabOpen && _categoriesCleared) RestoreCategory();
            MirrorTabCell();
        }

        private void HandleTabCellSelection(HMUI.SelectableCell cell, HMUI.SelectableCell.TransitionType transition, object changeOwner)
        {
            if (!ReferenceEquals(changeOwner, this)) MirrorTabCell();
        }

        private void MirrorTabCell()
        {
            bool open = OptionsTabOpen;
            if (_tabCell != null && _tabCell.selected != open)
                _tabCell.SetSelected(open, HMUI.SelectableCell.TransitionType.Instant, this, false);
        }

        internal void TabCellClicked(bool wasOpen)
        {
            if (!_active) return;
            if (wasOpen) SetPanel(Panel.None);
            else if (InSongSelect()) SetPanel(Panel.Left);
            MirrorTabCell();
        }

        private bool _categoriesCleared;

        private void TabOpened()
        {
            if (_tabControl != null && _tabControl.selectedCellNumber >= 0)
            {
                _tabPrevCell = _tabControl.selectedCellNumber;
                foreach (HMUI.SegmentedControlCell c in _tabControl.cells)
                {
                    if (c != null && c.selected) c.SetSelected(false, HMUI.SelectableCell.TransitionType.Instant, _tabControl, false);
                }
                _categoriesCleared = true;
            }
            MirrorTabCell();
        }

        private void TabClosed()
        {
            RestoreCategory();
            MirrorTabCell();
        }

        private void RestoreCategory()
        {
            if (_categoriesCleared && _tabControl != null)
            {
                int sel = _tabControl.selectedCellNumber;
                try { if (sel >= 0) _tabControl.SelectCellWithNumber(sel); }
                catch (Exception) { }
            }
            _categoriesCleared = false;
        }

        internal bool IsActive { get { return _active; } }

        internal bool OptionsTabOpen { get { return _active && _panel == Panel.Left && _leftDocked; } }

        internal void CloseOptionsTab()
        {
            if (OptionsTabOpen) SetPanel(Panel.None);
        }

        internal bool OnCategorySelected(SelectLevelCategoryViewController vc, int index)
        {
            if (!_active || !ReferenceEquals(vc, _categoryVc)) return true;
            if (_panel == Panel.Left && _leftDocked)
            {
                _tabPrevCell = index;
                SetPanel(Panel.None);
            }
            return true;
        }

        internal bool IsOptionsTabOpen(SelectLevelCategoryViewController vc)
        {
            return _active && _panel == Panel.Left && _leftDocked && ReferenceEquals(vc, _categoryVc)
                && _tabControl != null && _tabControl.selectedCellNumber < 0;
        }

        private AnnotatedBeatmapLevelCollectionsGridView _packGrid;
        private RectTransform _packViewport;
        private RectTransform _packContent;
        private readonly List<AnnotatedBeatmapLevelCollectionCell> _packCells = new List<AnnotatedBeatmapLevelCollectionCell>();
        private bool _packOpen;
        private int _packInsideFrame = -1;
        private bool _packInside;
        private static readonly FieldInfo s_packSelectedCell = typeof(AnnotatedBeatmapLevelCollectionsGridView).GetField("_selectedCellIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        private void FindPlaylistFolders()
        {
            if (_pmScreen != null) return;
            foreach (BeatSaberMarkupLanguage.FloatingScreen.FloatingScreen fs in Resources.FindObjectsOfTypeAll<BeatSaberMarkupLanguage.FloatingScreen.FloatingScreen>())
            {
                Transform root = fs != null && fs.gameObject.scene.IsValid() ? FindDescendant(fs.transform, "PlaylistManagerFoldersView") : null;
                if (root == null) continue;
                MoveScreen(fs);
                if (_moved.ContainsKey(fs))
                {
                    _pmScreen = fs;
                    _pmRoot = root;
                    _orderedFor = -1;
                    Plugin.Log.Info("[2D] PlaylistManager's folder row is now part of the flat menu.");
                }
                return;
            }
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDescendant(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private void FindPackRow()
        {
            _packGrid = FindObjectOfType<AnnotatedBeatmapLevelCollectionsGridView>();
            Component animator = _packGrid != null ? PcPlayController.GetPrivateField<Component>(_packGrid, "_animator") : null;
            _packViewport = PcPlayController.GetPrivateField<RectTransform>(animator, "_viewportTransform");
            _packContent = PcPlayController.GetPrivateField<RectTransform>(animator, "_contentTransform");
            _packCells.Clear();
            if (_packContent != null) _packContent.GetComponentsInChildren(false, _packCells);
        }

        internal void OnPackOpened() { _packOpen = true; }
        internal void OnPackClosed() { _packOpen = false; }

        private static bool TryScreenRect(RectTransform rt, out Rect r)
        {
            r = new Rect(0f, 0f, 0f, 0f);
            if (rt == null) return false;
            rt.GetWorldCorners(s_corners);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                xMin = Mathf.Min(xMin, s_corners[i].x); xMax = Mathf.Max(xMax, s_corners[i].x);
                yMin = Mathf.Min(yMin, s_corners[i].y); yMax = Mathf.Max(yMax, s_corners[i].y);
            }
            r = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return r.width > 1f && r.height > 1f;
        }

        private bool TryVisiblePackRow(out Rect row)
        {
            row = new Rect(0f, 0f, 0f, 0f);
            if (_packGrid == null || _packContent == null || s_packSelectedCell == null) return false;
            int selected = (int)s_packSelectedCell.GetValue(_packGrid);
            AnnotatedBeatmapLevelCollectionCell cell = null;
            foreach (AnnotatedBeatmapLevelCollectionCell c in _packCells)
            {
                if (c != null && c.isActiveAndEnabled && c.cellIndex == selected) { cell = c; break; }
            }
            Rect cr;
            if (cell == null || !TryScreenRect(cell.transform as RectTransform, out cr)) return false;
            Rect across;
            if (!(TryScreenRect(_packViewport, out across) && across.Contains(cr.center)) && !TryScreenRect(_packContent, out across))
                across = cr;
            row = Rect.MinMaxRect(across.xMin, cr.yMin, across.xMax, cr.yMax);
            return true;
        }

        private bool MouseOnVisiblePackRow()
        {
            if (_packInsideFrame == Time.frameCount) return _packInside;
            _packInsideFrame = Time.frameCount;
            Rect row;
            _packInside = !TryVisiblePackRow(out row) || row.Contains(Input.mousePosition);
            return _packInside;
        }

        internal void FilterRaycast(List<UnityEngine.EventSystems.RaycastResult> results)
        {
            if (!Live || _packOpen || results == null || results.Count == 0 || _packContent == null) return;
            if (!_packContent.gameObject.activeInHierarchy || MouseOnVisiblePackRow()) return;
            for (int i = results.Count - 1; i >= 0; i--)
            {
                GameObject go = results[i].gameObject;
                if (go != null && go.transform.IsChildOf(_packContent)) results.RemoveAt(i);
            }
        }

        private readonly Dictionary<Canvas, int> _floored = new Dictionary<Canvas, int>();

        private void FloorSortedCanvases()
        {
            HMUI.Screen[] screens = { _screens.mainScreen, _screens.topScreen, _screens.bottomScreen, _screens.leftScreen, _screens.rightScreen, _pmScreen };
            foreach (HMUI.Screen s in screens)
            {
                if (s == null) continue;
                s.GetComponentsInChildren(true, _canvasScratch);
                foreach (Canvas c in _canvasScratch)
                {
                    if (c == null || !c.overrideSorting || c.sortingOrder >= 1) continue;
                    if (!_floored.ContainsKey(c)) _floored[c] = c.sortingOrder;
                    c.sortingOrder = 1;
                }
                _canvasScratch.Clear();
            }
        }

        private void RestoreFloored()
        {
            foreach (KeyValuePair<Canvas, int> kv in _floored)
            {
                if (kv.Key != null && kv.Key.sortingOrder == 1) kv.Key.sortingOrder = kv.Value;
            }
            _floored.Clear();
        }

        internal static bool PackGridEnter(AnnotatedBeatmapLevelCollectionsGridView grid)
        {
            Menu2D m = Instance;
            if (s_gridBypass || m == null || !m.Live || grid == null) return true;
            if (!ReferenceEquals(grid, m._packGrid)) m.FindPackRow();
            bool onRow = m.MouseOnVisiblePackRow();
            if (onRow)
            {
                m._pendingGrid = null;
                return true;
            }
            m._pendingGrid = grid;
            return false;
        }

        internal static bool PackGridExit(AnnotatedBeatmapLevelCollectionsGridView grid)
        {
            Menu2D m = Instance;
            if (m == null || !m.Live || m._pendingGrid == null || !ReferenceEquals(m._pendingGrid, grid)) return true;
            m._pendingGrid = null;
            return false;
        }

        private void CheckPendingPackGrid()
        {
            if (_pendingGrid == null) return;
            if (!_pendingGrid.isActiveAndEnabled)
            {
                _pendingGrid = null;
                return;
            }
            if (!MouseOnVisiblePackRow()) return;
            AnnotatedBeatmapLevelCollectionsGridView grid = _pendingGrid;
            _pendingGrid = null;
            s_gridBypass = true;
            try { grid.OnPointerEnter(null); }
            catch (Exception e) { Plugin.Log.Warn("[2D] Could not open the song-pack row: " + e.Message); }
            finally { s_gridBypass = false; }
        }

        private static object RootViewController(HMUI.Screen screen)
        {
            if (screen == null) return null;
            if (s_rootViewController == null) s_rootViewController = typeof(HMUI.Screen).GetField("_rootViewController", BindingFlags.Instance | BindingFlags.NonPublic);
            return s_rootViewController != null ? s_rootViewController.GetValue(screen) : null;
        }

        private static bool HasContent(HMUI.Screen screen)
        {
            if (screen == null || !screen.isActiveAndEnabled) return false;
            MonoBehaviour vc = RootViewController(screen) as MonoBehaviour;
            return vc != null && vc.isActiveAndEnabled;
        }

        internal void AimPointer(VRUIControls.VRInputModule module)
        {
            if (!Live || module == null || _rootRt == null) return;
            VRUIControls.VRPointer pointer = module.vrPointer;
            if (pointer == null) return;
            if (s_leftController == null)
            {
                s_leftController = typeof(VRUIControls.VRPointer).GetField("_leftVRController", BindingFlags.Instance | BindingFlags.NonPublic);
                s_rightController = typeof(VRUIControls.VRPointer).GetField("_rightVRController", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            Vector3 onMenu;
            if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(_rootRt, Input.mousePosition, null, out onMenu)) return;
            Vector3 dir = _rootRt.forward;
            Vector3 origin = onMenu - dir * 10f;
            if (s_leftController != null) Place(s_leftController.GetValue(pointer) as VRController, origin, dir, _rootRt.up);
            if (s_rightController != null) Place(s_rightController.GetValue(pointer) as VRController, origin, dir, _rootRt.up);
        }

        private static readonly string[] s_cursorFields = { "_cursorTransform", "_leftCursorTransform", "_rightCursorTransform" };
        private readonly Dictionary<Transform, Vector3> _cursorScales = new Dictionary<Transform, Vector3>();

        internal void AfterPointer(VRUIControls.VRInputModule module)
        {
            if (!Live || module == null) return;
            VRUIControls.VRPointer pointer = module.vrPointer;
            if (pointer == null) return;
            foreach (string field in s_cursorFields)
            {
                Transform t = PcPlayController.GetPrivateField<Transform>(pointer, field);
                if (t == null) continue;
                if (!_cursorScales.ContainsKey(t)) _cursorScales[t] = t.localScale;
                if (t.localScale != Vector3.zero) t.localScale = Vector3.zero;
            }
        }

        private void RestoreCursors()
        {
            foreach (KeyValuePair<Transform, Vector3> kv in _cursorScales)
            {
                if (kv.Key != null) kv.Key.localScale = kv.Value;
            }
            _cursorScales.Clear();
        }

        private static void Place(VRController controller, Vector3 origin, Vector3 dir, Vector3 up)
        {
            if (controller == null) return;
            Transform c = controller.transform;
            Transform a = controller.viewAnchorTransform != null ? controller.viewAnchorTransform : c;
            Quaternion want = Quaternion.LookRotation(dir, up);
            if (a == c)
            {
                c.SetPositionAndRotation(origin, want);
                return;
            }
            Quaternion relRot = Quaternion.Inverse(c.rotation) * a.rotation;
            Vector3 relPos = Quaternion.Inverse(c.rotation) * (a.position - c.position);
            Quaternion cRot = want * Quaternion.Inverse(relRot);
            c.SetPositionAndRotation(origin - cRot * relPos, cRot);
        }

        private void Tidy()
        {
            LevelCollectionTableView list = FindObjectOfType<LevelCollectionTableView>();
            if (list != null)
            {
                HMUI.ScrollView sv = list.GetComponentInChildren<HMUI.ScrollView>(true);
                if (sv != null)
                {
                    Button upButton = PcPlayController.GetPrivateField<Button>(sv, "_pageUpButton");
                    Component indicator = PcPlayController.GetPrivateField<Component>(sv, "_verticalScrollIndicator");
                    if (indicator != null) Hide(indicator.gameObject);
                    Transform bar = upButton != null ? upButton.transform.parent : null;
                    if (bar != null)
                    {
                        for (int i = 0; i < bar.childCount; i++)
                        {
                            Transform child = bar.GetChild(i);
                            if (sv.viewportTransform != null && (sv.viewportTransform == child || sv.viewportTransform.IsChildOf(child))) continue;
                            if (list.transform == child || list.transform.IsChildOf(child)) continue;
                            Hide(child.gameObject);
                        }
                    }
                }
            }

            HMUI.Screen main = _screens.mainScreen;
            if (main != null)
            {
                foreach (TMP_Text t in main.GetComponentsInChildren<TMP_Text>(false))
                {
                    if (t == null || t.text != "Sort") continue;
                    for (Transform p = t.transform.parent; p != null && p != main.transform; p = p.parent)
                    {
                        if (!ContainsText(p, "Filter")) continue;
                        if (p.GetComponentInChildren<LevelCollectionTableView>(true) == null
                            && p.GetComponentInChildren<StandardLevelDetailView>(true) == null) Hide(p.gameObject);
                        break;
                    }
                }
            }

            StandardLevelDetailView detail = FindObjectOfType<StandardLevelDetailView>();
            _detailView = detail;
            if (detail != null)
            {
                foreach (TMP_Text t in detail.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t == null || t.transform.parent == null || !t.gameObject.activeSelf) continue;
                    GameObject cell = t.transform.parent.gameObject;
                    if (cell == detail.gameObject || cell.transform.childCount > 4 || !cell.activeSelf) continue;
                    if (t.text != null && t.text.Trim() == "?")
                    {
                        Hide(cell);
                        _hiddenStats[cell] = t;
                    }
                }
            }
            List<GameObject> back = null;
            foreach (KeyValuePair<GameObject, TMP_Text> kv in _hiddenStats)
            {
                TMP_Text t = kv.Value;
                if (kv.Key == null || t == null || t.text == null || t.text.Trim() != "?")
                {
                    if (back == null) back = new List<GameObject>();
                    back.Add(kv.Key);
                }
            }
            if (back != null)
            {
                foreach (GameObject g in back)
                {
                    Unhide(g);
                    _hiddenStats.Remove(g);
                }
            }
            FindPackRow();
            FindPlaylistFolders();
            if (_packGrid == null || !_packGrid.isActiveAndEnabled) _packOpen = false;
            FloorSortedCanvases();
            if (!OptionsTabAvailable())
            {
                SelectLevelCategoryViewController categories = FindObjectOfType<SelectLevelCategoryViewController>();
                if (categories != null && categories.isActiveAndEnabled) TrackCategoryBar(categories);
            }
            EnsureTabCell();
            if (_panel != Panel.None) BlockInput();
        }

        private static bool ContainsText(Transform root, string text)
        {
            foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t != null && t.text == text) return true;
            }
            return false;
        }

        private class HiddenGroup
        {
            public CanvasGroup Group;
            public bool Added;
            public float Alpha;
            public bool Interactable;
            public bool BlocksRaycasts;
        }

        private readonly Dictionary<GameObject, HiddenGroup> _hiddenGroups = new Dictionary<GameObject, HiddenGroup>();

        private void Hide(GameObject go)
        {
            if (go == null || _hiddenGroups.ContainsKey(go)) return;
            HiddenGroup h = new HiddenGroup();
            h.Group = go.GetComponent<CanvasGroup>();
            if (h.Group == null)
            {
                h.Group = go.AddComponent<CanvasGroup>();
                h.Added = true;
            }
            h.Alpha = h.Group.alpha;
            h.Interactable = h.Group.interactable;
            h.BlocksRaycasts = h.Group.blocksRaycasts;
            h.Group.alpha = 0f;
            h.Group.interactable = false;
            h.Group.blocksRaycasts = false;
            _hiddenGroups[go] = h;
        }

        private void Unhide(GameObject go)
        {
            HiddenGroup h;
            if (go == null || !_hiddenGroups.TryGetValue(go, out h)) return;
            _hiddenGroups.Remove(go);
            if (h.Group == null) return;
            if (h.Added)
            {
                Destroy(h.Group);
            }
            else
            {
                h.Group.alpha = h.Alpha;
                h.Group.interactable = h.Interactable;
                h.Group.blocksRaycasts = h.BlocksRaycasts;
            }
        }

        private void UnhideAll()
        {
            foreach (KeyValuePair<GameObject, HiddenGroup> kv in _hiddenGroups)
            {
                HiddenGroup h = kv.Value;
                if (h.Group == null) continue;
                if (h.Added)
                {
                    Destroy(h.Group);
                }
                else
                {
                    h.Group.alpha = h.Alpha;
                    h.Group.interactable = h.Interactable;
                    h.Group.blocksRaycasts = h.BlocksRaycasts;
                }
            }
            _hiddenGroups.Clear();
        }
    }
}
