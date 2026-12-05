using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.GameplaySetup;
using BeatSaberMarkupLanguage.Util;
using HarmonyLib;
using IPA;
using IPA.Utilities;
using SiraUtil.Submissions;
using SiraUtil.Tools.FPFC;
using SiraUtil.Zenject;
using TMPro;
using UnityEngine;
using UnityEngine.XR;
using Zenject;
using IPALogger = IPA.Logging.Logger;

namespace PcPlay
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        internal const string TabName = "PcPlay";
        internal static IPALogger Log;
        internal static PcPlayConfig Config;
        private Harmony _harmony;

        [Init]
        public Plugin(IPALogger logger, Zenjector zenjector)
        {
            Log = logger;
            Config = PcPlayConfig.Load();
            zenjector.Install<PcPlayInstaller>(Location.StandardPlayer | Location.CampaignPlayer, new object[0]);
            zenjector.Install<PcPlayMenuInstaller>(Location.Menu, new object[0]);
        }

        [OnStart]
        public void OnApplicationStart()
        {
            _harmony = new Harmony("local.pcplay");
            Patches.Apply(_harmony);
            MainMenuAwaiter.MainMenuInitializing += OnMainMenuInitializing;
            VSyncKeeper.Ensure();
            Config.ApplyVSync(false);
        }

        [OnExit]
        public void OnApplicationQuit()
        {
            MainMenuAwaiter.MainMenuInitializing -= OnMainMenuInitializing;
            if (_harmony != null) _harmony.UnpatchSelf();
        }

        private static void OnMainMenuInitializing()
        {
            VSyncKeeper.Ensure();
            Config.ApplyVSync(false);
            try
            {
                BeatSaberMarkupLanguage.Settings.BSMLSettings settings = BeatSaberMarkupLanguage.Settings.BSMLSettings.Instance;
                if (settings != null)
                {
                    try { settings.RemoveSettingsMenu(SettingsHost.Instance); }
                    catch (Exception) { }
                    settings.AddSettingsMenu(TabName, "PcPlay.settings.bsml", SettingsHost.Instance);
                }
                else
                {
                    Log.Warn("BSML settings are not available, so PcPlay has no Mod Settings page.");
                }
            }
            catch (Exception e)
            {
                Log.Error("Could not add the PcPlay Mod Settings page: " + e);
            }
            try
            {
                GameplaySetup setup = GameplaySetup.Instance;
                if (setup == null) return;
                try { setup.RemoveTab(TabName); }
                catch (Exception) { }
                setup.AddTab(TabName, "PcPlay.gameplay.bsml", SettingsHost.Instance, MenuType.Solo | MenuType.Campaign);
            }
            catch (Exception e)
            {
                Log.Error("Could not add the PcPlay Mods tab: " + e.Message);
            }
        }
    }

    internal class VSyncKeeper : MonoBehaviour
    {
        private static VSyncKeeper s_instance;
        private bool _reported;

        internal static void Ensure()
        {
            if (s_instance != null) return;
            try
            {
                GameObject go = new GameObject("PcPlay VSync");
                DontDestroyOnLoad(go);
                s_instance = go.AddComponent<VSyncKeeper>();
            }
            catch (Exception e) { Plugin.Log.Warn("Could not start the VSync keeper: " + e.Message); }
        }

        private void LateUpdate()
        {
            PcPlayConfig cfg = Plugin.Config;
            if (cfg == null || !cfg.VSync || QualitySettings.vSyncCount == 1) return;
            if (!_reported)
            {
                _reported = true;
                Plugin.Log.Info("Something switched VSync off (game settings or Camera2); PcPlay keeps turning it back on.");
            }
            QualitySettings.vSyncCount = 1;
        }
    }

    public class SettingsHost : System.ComponentModel.INotifyPropertyChanged
    {
        internal static readonly SettingsHost Instance = new SettingsHost();

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        private void RefreshAll()
        {
            System.ComponentModel.PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
        }

        [UIValue("enabled")]
        public bool Enabled
        {
            get { return Plugin.Config.Enabled; }
            set { Plugin.Config.Enabled = value; Plugin.Config.Save(); }
        }

        [UIValue("auto-switch")]
        public bool AutoSwitch
        {
            get { return Plugin.Config.AutoSwitch; }
            set { Plugin.Config.AutoSwitch = value; Plugin.Config.Save(); }
        }

        [UIValue("autoplay")]
        public bool Autoplay
        {
            get { return Plugin.Config.Autoplay; }
            set { Plugin.Config.Autoplay = value; Plugin.Config.Save(); }
        }

        [UIValue("hide-unused")]
        public bool HideUnused
        {
            get { return Plugin.Config.HideUnusedSaber; }
            set { Plugin.Config.HideUnusedSaber = value; Plugin.Config.Save(); }
        }

        [UIValue("vsync")]
        public bool VSync
        {
            get { return Plugin.Config.VSync; }
            set { Plugin.Config.VSync = value; Plugin.Config.ApplyVSync(true); Plugin.Config.Save(); }
        }

        [UIValue("esc-pause")]
        public bool EscPause
        {
            get { return Plugin.Config.EscOpensPauseMenu; }
            set { Plugin.Config.EscOpensPauseMenu = value; Plugin.Config.Save(); }
        }

        [UIValue("menu-2d")]
        public bool Menu2D
        {
            get { return Plugin.Config.Menu2D; }
            set { Plugin.Config.Menu2D = value; Plugin.Config.Save(); }
        }

        [UIValue("flat-mouse")]
        public bool FlatMouse
        {
            get { return Plugin.Config.FlatMouse; }
            set { Plugin.Config.FlatMouse = value; Plugin.Config.Save(); RefreshAll(); }
        }

        [UIValue("flat-styles")]
        public List<object> FlatStyles = new List<object> { "None", "Legacy", "Trail" };

        [UIValue("flat-style")]
        public string FlatStyle
        {
            get { return PcPlayConfig.NormalizeFlatStyle(Plugin.Config.FlatMouseStyle); }
            set { Plugin.Config.FlatMouseStyle = PcPlayConfig.NormalizeFlatStyle(value); Plugin.Config.Save(); }
        }

        [UIValue("sensitivity")]
        public float Sensitivity
        {
            get { return Plugin.Config.Sensitivity; }
            set { Plugin.Config.Sensitivity = value; Plugin.Config.Save(); }
        }
    }

    [Serializable]
    public class PcPlayConfig
    {
        public bool Enabled = true;
        public string ToggleKey = "Shift+M";
        public bool AutoSwitch = false;
        public bool Autoplay = false;
        public bool HideUnusedSaber = true;
        public bool VSync = false;
        public bool EscOpensPauseMenu = true;
        public bool Menu2D = true;
        public bool OnlyInFpfc = true;
        public bool DisableDuringReplays = true;

        public float Sensitivity = 0.08f;
        public bool InvertY = false;
        public bool FlatMouse = false;
        public string FlatMouseStyle = "None";
        public float FlatDepth = 0.4f;
        public float FlatBladeLift = 20f;

        internal static string NormalizeFlatStyle(string style)
        {
            if (style == "Legacy" || style == "Trail") return style;
            return "None";
        }
        public float FlatTrailWidth = 0.07f;
        public float FlatTrailTime = 0.16f;
        public string RedSaberKey = "Q";
        public string BlueSaberKey = "E";
        public string StartingSaber = "Blue";
        public bool RightClickSwitchesSabers = true;
        public bool SwitchKeepsPosition = true;

        public float MaxYawDegrees = 80f;
        public float MaxPitchDegrees = 80f;
        public Vector3 LeftHandPosition = new Vector3(-0.3f, 1.2f, 0f);
        public Vector3 RightHandPosition = new Vector3(0.3f, 1.2f, 0f);
        public Vector3 OneSaberHandPosition = new Vector3(0.1f, 1.2f, 0f);
        public float ArmReachSideways = 0.35f;
        public float ArmReachVertical = 0.25f;

        public bool LockCamera = true;
        public Vector3 CameraPosition = new Vector3(0f, 1.7f, -0.6f);
        public float CameraPitchDown = 10f;

        public bool DodgeKeys = true;
        public string LeanLeftKey = "LeftArrow, A";
        public string LeanRightKey = "RightArrow, D";
        public string DuckKey = "DownArrow, S";
        public float LeanDistance = 0.5f;
        public float DuckDistance = 0.55f;

        [NonSerialized] public KeyCode Toggle;
        [NonSerialized] public bool ToggleShift;
        [NonSerialized] public bool ToggleCtrl;
        [NonSerialized] public bool ToggleAlt;
        [NonSerialized] public KeyCode RedKey;
        [NonSerialized] public KeyCode BlueKey;
        [NonSerialized] public KeyCode[] LeanLeft;
        [NonSerialized] public KeyCode[] LeanRight;
        [NonSerialized] public KeyCode[] Duck;

        internal static string FilePath
        {
            get { return Path.Combine(UnityGame.UserDataPath, "PcPlay.json"); }
        }

        internal static string OldFilePath
        {
            get { return Path.Combine(UnityGame.UserDataPath, "MouseSaber.json"); }
        }

        internal static PcPlayConfig Load()
        {
            PcPlayConfig cfg = new PcPlayConfig();
            bool readOk = true;
            string source = File.Exists(FilePath) ? FilePath : (File.Exists(OldFilePath) ? OldFilePath : null);
            try
            {
                if (source != null) JsonUtility.FromJsonOverwrite(File.ReadAllText(source), cfg);
                if (source == OldFilePath) Plugin.Log.Info("Carried settings over from MouseSaber.json.");
            }
            catch (Exception e)
            {
                readOk = false;
                Plugin.Log.Error("Could not read " + source + " (using defaults, file left untouched): " + e.Message);
            }
            if (readOk) cfg.Save();
            cfg.ParseToggle();
            cfg.RedKey = ParseKey(cfg.RedSaberKey, KeyCode.Q);
            cfg.BlueKey = ParseKey(cfg.BlueSaberKey, KeyCode.E);
            cfg.LeanLeft = ParseKeyList(cfg.LeanLeftKey, KeyCode.LeftArrow);
            cfg.LeanRight = ParseKeyList(cfg.LeanRightKey, KeyCode.RightArrow);
            cfg.Duck = ParseKeyList(cfg.DuckKey, KeyCode.DownArrow);
            return cfg;
        }

        internal void Save()
        {
            try { File.WriteAllText(FilePath, JsonUtility.ToJson(this, true)); }
            catch (Exception e) { Plugin.Log.Warn("Could not write " + FilePath + ": " + e.Message); }
        }

        internal void ApplyVSync(bool fromToggle)
        {
            if (VSync) QualitySettings.vSyncCount = 1;
            else if (fromToggle) QualitySettings.vSyncCount = 0;
            if (fromToggle) Plugin.Log.Info("VSync " + (VSync ? "on" : "off") + ".");
        }

        private void ParseToggle()
        {
            ToggleShift = false;
            ToggleCtrl = false;
            ToggleAlt = false;
            if (string.IsNullOrEmpty(ToggleKey) || ToggleKey.Trim().Length == 0)
            {
                ToggleShift = true;
                Toggle = KeyCode.M;
                return;
            }
            string[] parts = ToggleKey.Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string m = parts[i].Trim().ToLowerInvariant();
                if (m == "shift") ToggleShift = true;
                else if (m == "ctrl" || m == "control") ToggleCtrl = true;
                else if (m == "alt") ToggleAlt = true;
                else Plugin.Log.Warn("Unknown modifier '" + parts[i] + "' in ToggleKey, ignoring it");
            }
            Toggle = ParseKey(parts[parts.Length - 1], KeyCode.M);
        }

        internal bool ToggleModifiersHeld()
        {
            if (ToggleShift && !(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))) return false;
            if (ToggleCtrl && !(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) return false;
            if (ToggleAlt && !(Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))) return false;
            return true;
        }

        private static KeyCode[] ParseKeyList(string value, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(value)) return new KeyCode[] { fallback };
            List<KeyCode> keys = new List<KeyCode>();
            foreach (string part in value.Split(','))
            {
                if (part.Trim().Length == 0) continue;
                keys.Add(ParseKey(part, fallback));
            }
            if (keys.Count == 0) keys.Add(fallback);
            return keys.ToArray();
        }

        internal static bool AnyHeld(KeyCode[] keys)
        {
            if (keys == null) return false;
            for (int i = 0; i < keys.Length; i++)
            {
                if (Input.GetKey(keys[i])) return true;
            }
            return false;
        }

        private static KeyCode ParseKey(string value, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            try { return (KeyCode)Enum.Parse(typeof(KeyCode), value.Trim(), true); }
            catch (Exception)
            {
                Plugin.Log.Warn("Unknown key '" + value + "', using " + fallback);
                return fallback;
            }
        }
    }

    internal class PcPlayInstaller : Installer
    {
        public override void InstallBindings()
        {
            if (Plugin.Config == null || !Plugin.Config.Enabled) return;
            Container.BindInterfacesAndSelfTo<PcPlayController>().AsSingle();
        }
    }

    internal class PcPlayController : IInitializable, ITickable, ILateTickable, IDisposable
    {
        internal static PcPlayController Instance;
        internal static bool BlockCameraControl;
        internal static bool UserEnabled = true;

        private const float kCutZ = 0.9f;
        private const float kSwingLead = 1.6f;
        private const float kSwingFollow = 1.1f;
        private const float kArmFollow = 0.12f;
        private const float kFollowTime = 0.08f;
        private const float kHumanOffset = 0.12f;
        private const float kAutoSwitchMinZ = -0.3f;
        private const float kShoulderHeight = 1.45f;
        private const float kShoulderWidth = 0.2f;
        private const float kShoulderZ = -0.05f;

        private const float kWallMargin = 0.15f;
        private const float kWallLookahead = 3f;
        private static readonly float[] kDodgeX = { 0f, -0.3f, 0.3f, -0.55f, 0.55f, -0.8f, 0.8f, -1.05f, 1.05f };
        private static readonly float[] kDodgeY = { 0f, -0.35f, -0.6f, -0.85f };

        private const float kHideDelay = 1.5f;
        private const float kHideGiveUp = 5f;

        [InjectOptional] private SaberManager _saberManager = null;
        [InjectOptional] private IGamePause _gamePause = null;
        [InjectOptional] private GameplayCoreSceneSetupData _setupData = null;
        [InjectOptional] private PlayerTransforms _playerTransforms = null;
        [InjectOptional] private MainCamera _mainCamera = null;
        [InjectOptional] private Submission _submission = null;
        [InjectOptional] private IFPFCSettings _fpfcSettings = null;
        [InjectOptional] private BeatmapObjectManager _beatmapObjectManager = null;
        [InjectOptional] private ColorManager _colorManager = null;

        private GameObject _flatTrail;
        private TrailRenderer _trailOuter;
        private TrailRenderer _trailCore;
        private Hand _trailHand;
        private bool _trailFresh;

        private class Hand
        {
            public Saber Saber;
            public VRController Controller;
            public ColorType Color;
            public Quaternion BladeAlign = Quaternion.identity;
            public Vector3 Pivot;
            public float Yaw;
            public float Pitch;
            public Vector2 Flat;
            public bool FlatInit;
            public bool VisualsOff;
            public int VisualsScanFrame;
            public readonly List<Renderer> HiddenRenderers = new List<Renderer>();
            public readonly List<Behaviour> HiddenLights = new List<Behaviour>();
            public bool HiddenByUs;
            public bool TeleportPending;
            public int TeleportFrame = -1;

            public bool AutoInit;
            public Vector3 AutoPos;
            public Vector3 AutoDir = Vector3.forward;
            public Quaternion AutoRot = Quaternion.identity;
            public Vector3 LastDir = Vector3.up;
            public float Side;
            public float IdlePhase;
            public NoteData TargetData;
            public bool TargetSwinging;
            public float TargetTheta;
            public Vector3 TargetDir;
            public Vector3 TargetPos;
            public float TargetReach = 0.7f;
            public float TargetPre = 70f;
            public float TargetPost = 45f;
            public float TargetCutZ = kCutZ;
            public float FollowEnd = -1f;
            public float FollowTheta0;
            public Vector3 FollowDir;
            public Vector3 FollowPos;
            public float FollowReach = 0.7f;
            public float FollowPost = 45f;
        }

        private Hand _red;
        private Hand _blue;
        private Hand _selected;
        private bool _eligible;
        private bool _submissionDisabled;
        private bool _wasActive;
        private bool _oneSaber;
        private bool _autoSwitch;
        private bool _autoplay;
        private bool _hideUnused;
        private bool _hideReady;
        private float _hideWaitUntil;
        private float _hideGiveUpAt;
        private bool _skipNextDelta;
        private Transform _space;
        private Transform _camera;
        private Vector3 _dodge;
        private Vector3 _dodgeVel;
        private Vector3 _dodgeTarget;
        private int _lastInputFrame = -1;
        private readonly List<NoteController> _notes = new List<NoteController>();

        private bool Active
        {
            get { return _eligible && UserEnabled; }
        }

        public void Initialize()
        {
            try { Setup(); }
            catch (Exception e)
            {
                _eligible = false;
                BlockCameraControl = false;
                Plugin.Log.Error("Setup failed, PcPlay is off for this level.");
                Plugin.Log.Error(e);
            }
        }

        private void Setup()
        {
            PcPlayConfig cfg = Plugin.Config;
            cfg.ApplyVSync(false);
            if (_saberManager == null)
            {
                Plugin.Log.Warn("No SaberManager in this scene, PcPlay is off.");
                return;
            }

            BeatmapCharacteristicSO characteristic = _setupData != null ? _setupData.beatmapKey.beatmapCharacteristic : null;
            if (characteristic != null && (characteristic.containsRotationEvents || characteristic.requires360Movement))
            {
                Plugin.Log.Info("360/90 degree level, PcPlay is off for this level.");
                return;
            }
            if (cfg.OnlyInFpfc && !IsFpfcActive())
            {
                Plugin.Log.Info("FPFC is not active, PcPlay is off.");
                return;
            }
            if (cfg.DisableDuringReplays && IsReplayPlaying())
            {
                Plugin.Log.Info("A replay is playing, PcPlay is off.");
                return;
            }

            _oneSaber = characteristic != null && characteristic.numberOfColors == 1;
            _autoplay = cfg.Autoplay;
            _autoSwitch = cfg.AutoSwitch && !_oneSaber && !_autoplay;
            _hideUnused = cfg.HideUnusedSaber && !_oneSaber && !_autoplay;
            _hideReady = false;
            _hideWaitUntil = Time.time + kHideDelay;
            _hideGiveUpAt = Time.time + kHideGiveUp;
            _space = FindPlayerSpace();

            Vector3 oneSaber = cfg.OneSaberHandPosition;
            Vector3 oneSaberMirrored = new Vector3(-oneSaber.x, oneSaber.y, oneSaber.z);
            Vector3 redPivot = _oneSaber ? oneSaberMirrored : cfg.LeftHandPosition;
            Vector3 bluePivot = _oneSaber ? oneSaber : cfg.RightHandPosition;
            redPivot.x = 0f;
            bluePivot.x = 0f;
            _red = CreateHand(_saberManager.leftSaber, redPivot, ColorType.ColorA);
            _blue = CreateHand(_saberManager.rightSaber, bluePivot, ColorType.ColorB);
            if (_red == null && _blue == null)
            {
                Plugin.Log.Warn("No sabers found, PcPlay is off.");
                return;
            }
            bool startRed = !string.IsNullOrEmpty(cfg.StartingSaber) && char.ToUpperInvariant(cfg.StartingSaber[0]) == 'R';
            _selected = startRed ? (_red ?? _blue) : (_blue ?? _red);

            if (_mainCamera != null && _mainCamera.camera != null) _camera = _mainCamera.camera.transform;
            else if (Camera.main != null) _camera = Camera.main.transform;

            if (_gamePause != null)
            {
                _gamePause.didPauseEvent += HandlePause;
                _gamePause.didResumeEvent += HandleResume;
            }
            if (_beatmapObjectManager != null)
            {
                _beatmapObjectManager.noteWasSpawnedEvent += HandleNoteSpawned;
                _beatmapObjectManager.noteWasDespawnedEvent += HandleNoteGone;
                _beatmapObjectManager.noteWasMissedEvent += HandleNoteGone;
            }
            else if (_autoplay || _autoSwitch)
            {
                Plugin.Log.Warn("Note tracking unavailable, Auto Switch and Autoplay are off for this level.");
                _autoplay = false;
                _autoSwitch = false;
            }

            _eligible = true;
            Instance = this;
            ApplyState();
            Plugin.Log.Info("PcPlay ready (" + (_oneSaber ? "one saber" : "two sabers")
                + (_autoplay ? ", Autoplay" : "") + (_autoSwitch ? ", Auto Switch" : "")
                + (_hideUnused ? ", unused saber hidden" : "") + "), currently "
                + (UserEnabled ? "ON" : "OFF") + ". Press " + cfg.ToggleKey + " to toggle.");
        }

        public void Dispose()
        {
            if (_gamePause != null)
            {
                _gamePause.didPauseEvent -= HandlePause;
                _gamePause.didResumeEvent -= HandleResume;
            }
            if (_beatmapObjectManager != null)
            {
                _beatmapObjectManager.noteWasSpawnedEvent -= HandleNoteSpawned;
                _beatmapObjectManager.noteWasDespawnedEvent -= HandleNoteGone;
                _beatmapObjectManager.noteWasMissedEvent -= HandleNoteGone;
            }
            if (Instance == this)
            {
                Instance = null;
                BlockCameraControl = false;
            }
            ClearTrailMode();
            if (_flatTrail != null) UnityEngine.Object.Destroy(_flatTrail);
            _flatTrail = null;
            _eligible = false;
            _notes.Clear();
        }

        public void Tick()
        {
            if (!_eligible) return;
            if (_hideUnused && !_hideReady && Time.time >= _hideWaitUntil && (SaberModelsReady() || Time.time >= _hideGiveUpAt))
            {
                _hideReady = true;
                ApplyVisibility();
            }
            if (Input.GetKeyDown(Plugin.Config.Toggle) && Plugin.Config.ToggleModifiersHeld())
            {
                UserEnabled = !UserEnabled;
                Plugin.Log.Info("PcPlay toggled " + (UserEnabled ? "ON" : "OFF") + ".");
                ApplyState();
            }
        }

        private void ApplyState()
        {
            bool paused = _gamePause != null && _gamePause.isPaused;
            bool block = Active && !paused;
            if (BlockCameraControl && !block) SyncFpfcCameraState();
            BlockCameraControl = block;
            if (Active && !_submissionDisabled)
            {
                _submissionDisabled = true;
                DisableScoreSubmission();
            }
            if (block)
            {
                _skipNextDelta = true;
                LockCursor();
            }
            else if (Active && Plugin.Config.FlatMouse)
            {
                LockCursor();
            }
            if (Active && !_wasActive)
            {
                if (_red != null) { _red.TeleportPending = true; _red.AutoInit = false; }
                if (_blue != null) { _blue.TeleportPending = true; _blue.AutoInit = false; }
            }
            _wasActive = Active;
            ApplyVisibility();
            if (!TrailModeOn()) ClearTrailMode();
        }

        internal void ApplyVisibility()
        {
            bool hideMode = Active && _hideUnused && _hideReady;
            SetHidden(_red, hideMode && _selected != _red);
            SetHidden(_blue, hideMode && _selected != _blue);
        }

        private bool SaberModelsReady()
        {
            return ModelReady(_red) && ModelReady(_blue);
        }

        private static bool ModelReady(Hand h)
        {
            if (h == null || h.Saber == null) return true;
            if (!h.Saber.gameObject.activeInHierarchy) return true;
            return h.Saber.GetComponentInChildren<SaberModelController>() != null;
        }

        private void SetHidden(Hand h, bool hide)
        {
            if (h == null || h.Saber == null) return;
            GameObject go = h.Saber.gameObject;
            if (hide)
            {
                if (go.activeSelf) go.SetActive(false);
                h.HiddenByUs = true;
            }
            else if (h.HiddenByUs)
            {
                h.HiddenByUs = false;
                if (_saberManager != null && _saberManager.isActiveAndEnabled && !go.activeSelf)
                {
                    go.SetActive(true);
                    h.TeleportPending = true;
                }
            }
        }

        private void SyncFpfcCameraState()
        {
            FpfcHelper.SyncCameraState(_camera);
        }

        private void HandlePause()
        {
            ApplyState();
        }

        private void HandleResume()
        {
            ApplyState();
        }

        private void HandleNoteSpawned(NoteController note)
        {
            if (note != null && !_notes.Contains(note)) _notes.Add(note);
        }

        private void HandleNoteGone(NoteController note)
        {
            _notes.Remove(note);
        }

        internal void OnSaberManagerUpdate()
        {
            if (!Active) return;
            int frame = Time.frameCount;
            if (frame != _lastInputFrame)
            {
                _lastInputFrame = frame;
                bool paused = _gamePause != null && _gamePause.isPaused;
                if (!paused)
                {
                    if (_autoplay) UpdateAutoplay();
                    else ReadInput();
                }
            }
            ApplyHand(_red);
            ApplyHand(_blue);
            UpdateFlatTrail();
        }

        private bool TrailModeOn()
        {
            PcPlayConfig cfg = Plugin.Config;
            return Active && !_autoplay && cfg.FlatMouse && cfg.FlatMouseStyle == "Trail";
        }

        private void UpdateFlatTrail()
        {
            if (!TrailModeOn())
            {
                ClearTrailMode();
                return;
            }
            SetVisualsOff(_red, true);
            SetVisualsOff(_blue, true);
            Hand h = ControlledHand();
            if (!IsLive(h)) return;
            EnsureTrail();
            if (_flatTrail == null) return;
            if (!_flatTrail.activeSelf)
            {
                _flatTrail.SetActive(true);
                _trailFresh = true;
            }
            Vector3 at = FlatHandPosition(h);
            if ((at - _flatTrail.transform.position).sqrMagnitude > 0.5f * 0.5f) _trailFresh = true;
            _flatTrail.transform.position = at;
            if (_trailFresh)
            {
                _trailOuter.Clear();
                _trailCore.Clear();
                _trailFresh = false;
            }
            if (h != _trailHand)
            {
                _trailHand = h;
                Color c = SaberColor(h);
                SetTrailColor(_trailOuter, c);
                SetTrailColor(_trailCore, Color.Lerp(c, Color.white, 0.75f));
            }
        }

        private void ClearTrailMode()
        {
            SetVisualsOff(_red, false);
            SetVisualsOff(_blue, false);
            if (_flatTrail != null && _flatTrail.activeSelf) _flatTrail.SetActive(false);
            _trailHand = null;
        }

        private void EnsureTrail()
        {
            if (_flatTrail != null) return;
            Material mat = TrailMaterial();
            if (mat == null) return;
            PcPlayConfig cfg = Plugin.Config;
            _flatTrail = new GameObject("PcPlay Flat Trail");
            _trailOuter = _flatTrail.AddComponent<TrailRenderer>();
            GameObject core = new GameObject("Core");
            core.transform.SetParent(_flatTrail.transform, false);
            _trailCore = core.AddComponent<TrailRenderer>();
            SetupTrail(_trailOuter, mat, cfg.FlatTrailWidth, cfg.FlatTrailTime);
            SetupTrail(_trailCore, mat, cfg.FlatTrailWidth * 0.35f, cfg.FlatTrailTime * 0.75f);
            _flatTrail.SetActive(false);
        }

        private static Material TrailMaterial()
        {
            string[] names = { "UI/Default", "Sprites/Default", "Legacy Shaders/Particles/Alpha Blended", "Unlit/Color" };
            foreach (string n in names)
            {
                Shader s = Shader.Find(n);
                if (s == null) continue;
                Material m = new Material(s);
                m.renderQueue = 4000;
                m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                if (m.HasProperty("_ZTest")) m.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0);
                return m;
            }
            Plugin.Log.Warn("No shader found for the Flat Mouse trail.");
            return null;
        }

        private static void SetupTrail(TrailRenderer t, Material mat, float width, float time)
        {
            t.material = mat;
            t.time = time;
            t.minVertexDistance = 0.004f;
            t.widthMultiplier = width;
            t.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            t.numCapVertices = 4;
            t.numCornerVertices = 2;
            t.alignment = LineAlignment.View;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.receiveShadows = false;
            t.autodestruct = false;
            t.emitting = true;
        }

        private static void SetTrailColor(TrailRenderer t, Color c)
        {
            if (t == null) return;
            Gradient g = new Gradient();
            g.SetKeys(
                new GradientColorKey[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            t.colorGradient = g;
        }

        private Color SaberColor(Hand h)
        {
            try
            {
                if (_colorManager != null && h.Saber != null) return _colorManager.ColorForSaberType(h.Saber.saberType);
            }
            catch (Exception) { }
            return h.Color == ColorType.ColorA ? new Color(1f, 0.2f, 0.2f) : new Color(0.2f, 0.5f, 1f);
        }

        private void SetVisualsOff(Hand h, bool off)
        {
            if (h == null || h.Saber == null) return;
            if (off)
            {
                if (h.VisualsOff)
                {
                    foreach (Renderer r in h.HiddenRenderers)
                    {
                        if (r != null && r.enabled) r.enabled = false;
                    }
                    foreach (Behaviour b in h.HiddenLights)
                    {
                        if (b != null && b.enabled) b.enabled = false;
                    }
                    if (Time.frameCount < h.VisualsScanFrame) return;
                }
                h.VisualsOff = true;
                h.VisualsScanFrame = Time.frameCount + 30;
                foreach (Renderer r in h.Saber.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    h.HiddenRenderers.Add(r);
                }
                foreach (MonoBehaviour b in h.Saber.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (b == null) continue;
                    string n = b.GetType().Name;
                    if (n == "SaberTrail")
                    {
                        Component tr = GetPrivateField<Component>(b, "_trailRenderer");
                        Renderer rr = tr != null ? tr.GetComponent<Renderer>() : null;
                        if (rr != null && !h.HiddenRenderers.Contains(rr))
                        {
                            rr.enabled = false;
                            h.HiddenRenderers.Add(rr);
                        }
                        if (b.enabled)
                        {
                            b.enabled = false;
                            h.HiddenLights.Add(b);
                        }
                    }
                    else if (n.Contains("BloomPrePassLight") && b.enabled)
                    {
                        b.enabled = false;
                        h.HiddenLights.Add(b);
                    }
                }
                return;
            }
            if (!h.VisualsOff) return;
            foreach (Renderer r in h.HiddenRenderers)
            {
                if (r != null) r.enabled = true;
            }
            foreach (Behaviour b in h.HiddenLights)
            {
                if (b != null) b.enabled = true;
            }
            h.HiddenRenderers.Clear();
            h.HiddenLights.Clear();
            h.VisualsOff = false;
        }

        internal void AfterSaberManagerUpdate()
        {
            if (!Active) return;
            int frame = Time.frameCount;
            ResetTrailIfTeleported(_red, frame);
            ResetTrailIfTeleported(_blue, frame);
        }

        internal void OnVRControllerUpdate(VRController controller)
        {
            if (!Active || controller == null) return;
            if (_red != null && _red.Controller == controller) ApplyHand(_red);
            else if (_blue != null && _blue.Controller == controller) ApplyHand(_blue);
        }

        public void LateTick()
        {
            if (!Active || !BlockCameraControl || _camera == null || !Plugin.Config.LockCamera) return;
            PcPlayConfig cfg = Plugin.Config;
            if (_autoplay)
            {
                _dodge = Vector3.SmoothDamp(_dodge, SolveDodge(cfg), ref _dodgeVel, 0.1f);
            }
            else
            {
                Vector3 target = Vector3.zero;
                if (cfg.DodgeKeys)
                {
                    if (PcPlayConfig.AnyHeld(cfg.LeanLeft)) target.x -= cfg.LeanDistance;
                    if (PcPlayConfig.AnyHeld(cfg.LeanRight)) target.x += cfg.LeanDistance;
                    if (PcPlayConfig.AnyHeld(cfg.Duck)) target.y -= cfg.DuckDistance;
                }
                _dodge = Vector3.MoveTowards(_dodge, target, Time.deltaTime * 4f);
            }
            _camera.SetPositionAndRotation(
                ToWorldPoint(cfg.CameraPosition + _dodge),
                ToWorldRotation(Quaternion.Euler(cfg.CameraPitchDown, 0f, 0f)));
        }

        private Vector3 SolveDodge(PcPlayConfig cfg)
        {
            List<ObstacleController> walls = _beatmapObjectManager != null ? _beatmapObjectManager.activeObstacleControllers : null;
            if (walls == null || walls.Count == 0)
            {
                _dodgeTarget = Vector3.zero;
                return Vector3.zero;
            }
            Vector3 best = Vector3.zero;
            float bestCost = float.MaxValue;
            int bestHits = int.MaxValue;
            for (int yi = 0; yi < kDodgeY.Length; yi++)
            {
                for (int xi = 0; xi < kDodgeX.Length; xi++)
                {
                    Vector3 offset = new Vector3(kDodgeX[xi], kDodgeY[yi], 0f);
                    int hits = WallsHit(walls, cfg.CameraPosition + offset);
                    float cost = Mathf.Abs(offset.x) + 0.8f * Mathf.Abs(offset.y);
                    if ((offset - _dodgeTarget).sqrMagnitude < 0.01f) cost -= 0.1f;
                    if (hits < bestHits || (hits == bestHits && cost < bestCost))
                    {
                        best = offset;
                        bestHits = hits;
                        bestCost = cost;
                    }
                }
            }
            _dodgeTarget = best;
            return best;
        }

        private int WallsHit(List<ObstacleController> walls, Vector3 headPlayerSpace)
        {
            Vector3 world = ToWorldPoint(headPlayerSpace);
            int hits = 0;
            for (int i = 0; i < walls.Count; i++)
            {
                ObstacleController w = walls[i];
                if (w == null || !w.isActiveAndEnabled || w.hasPassedAvoidedMark) continue;
                Vector3 p = w.transform.InverseTransformPoint(world);
                Bounds b = w.bounds;
                if (p.x < b.min.x - kWallMargin || p.x > b.max.x + kWallMargin) continue;
                if (p.y < b.min.y - kWallMargin || p.y > b.max.y + kWallMargin) continue;
                if (p.z < b.min.z - kWallLookahead || p.z > b.max.z + 0.3f) continue;
                hits++;
            }
            return hits;
        }

        private void ReadInput()
        {
            PcPlayConfig cfg = Plugin.Config;
            if (!_oneSaber)
            {
                if (_autoSwitch)
                {
                    NoteController next = NextNote(ColorType.None, true, kAutoSwitchMinZ);
                    if (next != null) SwitchTo(HandFor(next.noteData.colorType));
                }
                else
                {
                    Hand target = null;
                    if (_red != null && Input.GetKeyDown(cfg.RedKey)) target = _red;
                    if (_blue != null && Input.GetKeyDown(cfg.BlueKey)) target = _blue;
                    if (cfg.RightClickSwitchesSabers && Input.GetMouseButtonDown(1))
                        target = _selected == _red ? _blue : _red;
                    if (target != null) SwitchTo(target);
                }
            }

            Vector2 delta = ReadMouseDelta();
            if (_skipNextDelta)
            {
                _skipNextDelta = false;
                delta = Vector2.zero;
            }

            Hand hand = ControlledHand();
            if (hand == null) return;
            float dy = cfg.InvertY ? -delta.y : delta.y;
            if (cfg.FlatMouse)
            {
                if (Cursor.lockState != CursorLockMode.Confined) Cursor.lockState = CursorLockMode.Confined;
                if (Cursor.visible) Cursor.visible = false;
                Vector2 at = ReadMousePosition();
                if (_red != null) SetFlat(_red, at);
                if (_blue != null) SetFlat(_blue, at);
                return;
            }
            hand.Yaw = Mathf.Clamp(hand.Yaw + delta.x * cfg.Sensitivity, -cfg.MaxYawDegrees, cfg.MaxYawDegrees);
            hand.Pitch = Mathf.Clamp(hand.Pitch + dy * cfg.Sensitivity, -cfg.MaxPitchDegrees, cfg.MaxPitchDegrees);
        }

        private const float kFlatEdge = 0.02f;

        private static void SetFlat(Hand h, Vector2 screenPos)
        {
            float w = Mathf.Max(1f, UnityEngine.Screen.width);
            float hgt = Mathf.Max(1f, UnityEngine.Screen.height);
            h.Flat = new Vector2(
                Mathf.Clamp(screenPos.x / w, kFlatEdge, 1f - kFlatEdge),
                Mathf.Clamp(screenPos.y / hgt, kFlatEdge, 1f - kFlatEdge));
            h.FlatInit = true;
        }

        private static Vector2 ReadMousePosition()
        {
            try
            {
                UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
                if (mouse != null) return mouse.position.ReadValue();
            }
            catch (Exception) { }
            return Input.mousePosition;
        }

        private Quaternion FlatLineOfSightRotation(Hand h, float liftDegrees)
        {
            Quaternion space = ToWorldRotation(Quaternion.identity);
            Camera cam = _mainCamera != null && _mainCamera.camera != null ? _mainCamera.camera : Camera.main;
            if (cam == null) return space;
            Vector3 sight = cam.ViewportPointToRay(new Vector3(h.Flat.x, h.Flat.y, 0f)).direction.normalized;
            Vector3 screenUp = Vector3.ProjectOnPlane(cam.transform.up, sight);
            if (screenUp.sqrMagnitude < 1e-6f) screenUp = cam.transform.up;
            screenUp.Normalize();
            float a = liftDegrees * Mathf.Deg2Rad;
            Vector3 dir = (sight * Mathf.Cos(a) + screenUp * Mathf.Sin(a)).normalized;
            Quaternion inv = Quaternion.Inverse(space);
            return space * Quaternion.LookRotation(inv * dir, inv * screenUp);
        }

        private Vector3 FlatHandPosition(Hand h)
        {
            PcPlayConfig cfg = Plugin.Config;
            Camera cam = _mainCamera != null && _mainCamera.camera != null ? _mainCamera.camera : Camera.main;
            Vector3 planePoint = ToWorldPoint(new Vector3(0f, 0f, cfg.FlatDepth));
            Vector3 planeNormal = ToWorldRotation(Quaternion.identity) * Vector3.forward;
            if (cam == null) return ToWorldPoint(new Vector3((h.Flat.x - 0.5f) * 2f, h.Flat.y * 2f, cfg.FlatDepth));
            Ray ray = cam.ViewportPointToRay(new Vector3(h.Flat.x, h.Flat.y, 0f));
            float dist;
            Plane plane = new Plane(planeNormal, planePoint);
            if (plane.Raycast(ray, out dist) && dist > 0.05f) return ray.GetPoint(dist);
            return ray.GetPoint(1f);
        }

        private void SwitchTo(Hand next)
        {
            Hand prev = _selected;
            if (next == null || next == prev) return;
            _selected = next;
            if (prev != null && Plugin.Config.SwitchKeepsPosition)
            {
                next.Pivot = prev.Pivot;
                next.Yaw = prev.Yaw;
                next.Pitch = prev.Pitch;
                next.Flat = prev.Flat;
                next.FlatInit = prev.FlatInit;
                next.TeleportPending = true;
            }
            ApplyVisibility();
        }

        private Hand ControlledHand()
        {
            if (_oneSaber)
            {
                if (IsLive(_blue)) return _blue;
                if (IsLive(_red)) return _red;
                return null;
            }
            return _selected;
        }

        private void UpdateAutoplay()
        {
            float dt = Time.deltaTime;
            AutoplayHand(_red, dt);
            AutoplayHand(_blue, dt);
        }

        private void AutoplayHand(Hand h, float dt)
        {
            if (!IsLive(h)) return;
            float now = Time.time;
            NoteController note = NextNote(h.Color, false, kCutZ - kSwingFollow - 0.3f);
            NoteData data = note != null ? note.noteData : null;

            if (data != h.TargetData)
            {
                if (h.TargetData != null && h.TargetSwinging)
                {
                    h.FollowEnd = now + kFollowTime;
                    h.FollowTheta0 = h.TargetTheta;
                    h.FollowDir = h.TargetDir;
                    h.FollowPos = h.TargetPos;
                    h.FollowReach = h.TargetReach;
                    h.FollowPost = h.TargetPost;
                    h.LastDir = h.TargetDir;
                }
                h.TargetData = data;
                h.TargetSwinging = false;
                if (note != null)
                {
                    h.TargetDir = CutDirection(note, h);
                    System.Random rng = new System.Random(NoteSeed(data));
                    h.TargetReach = 0.62f + 0.14f * (float)rng.NextDouble();
                    h.TargetPre = 60f + 20f * (float)rng.NextDouble();
                    h.TargetPost = 35f + 20f * (float)rng.NextDouble();
                    h.TargetCutZ = kCutZ + 0.2f * ((float)rng.NextDouble() - 0.5f);
                }
            }

            if (now < h.FollowEnd && note != null && NotePosition(note).z < h.TargetCutZ + kSwingLead) h.FollowEnd = now;

            Vector3 pos;
            Vector3 dir;
            bool fast;
            if (now < h.FollowEnd)
            {
                float k = 1f - (h.FollowEnd - now) / kFollowTime;
                k = 1f - (1f - k) * (1f - k);
                SwingPose(h, h.FollowPos, h.FollowDir, h.FollowReach, Mathf.Lerp(h.FollowTheta0, h.FollowPost, k), out pos, out dir);
                fast = true;
            }
            else if (note != null)
            {
                Vector3 p = NotePosition(note);
                float theta = SwingAngle(p.z, h.TargetCutZ, h.TargetPre, h.TargetPost, out fast);
                h.TargetSwinging = fast;
                h.TargetTheta = theta;
                h.TargetPos = new Vector3(p.x, p.y, h.TargetCutZ);
                SwingPose(h, h.TargetPos, h.TargetDir, h.TargetReach, theta, out pos, out dir);
            }
            else
            {
                RestPose(h, now, out pos, out dir);
                fast = false;
            }

            if (!h.AutoInit)
            {
                h.AutoPos = pos;
                h.AutoDir = dir;
                h.AutoRot = Quaternion.LookRotation(dir, Vector3.up);
                h.AutoInit = true;
                return;
            }
            float blend = 1f - Mathf.Exp(-dt / (fast ? 0.008f : 0.05f));
            h.AutoPos = Vector3.Lerp(h.AutoPos, pos, blend);
            Vector3 newDir = Vector3.Slerp(h.AutoDir, dir, blend);
            if (newDir.sqrMagnitude < 1e-6f) newDir = dir;
            newDir.Normalize();
            Quaternion carried = Quaternion.FromToRotation(h.AutoDir, newDir) * h.AutoRot;
            h.AutoRot = Quaternion.LookRotation(newDir, carried * Vector3.up);
            h.AutoDir = newDir;
        }

        private static float SwingAngle(float z, float cutZ, float pre, float post, out bool swinging)
        {
            float startZ = cutZ + kSwingLead;
            float endZ = cutZ - kSwingFollow;
            swinging = true;
            if (z >= startZ)
            {
                swinging = false;
                return -pre;
            }
            if (z >= cutZ)
            {
                float u = (startZ - z) / kSwingLead;
                return -pre * (1f - u * u);
            }
            if (z >= endZ)
            {
                float v = (cutZ - z) / kSwingFollow;
                return post * (1f - (1f - v) * (1f - v));
            }
            return post;
        }

        private void SwingPose(Hand h, Vector3 target, Vector3 cutDir, float reach, float thetaDeg, out Vector3 pos, out Vector3 dir)
        {
            Vector3 z = Vector3.forward;
            Vector3 d = cutDir - Vector3.Dot(cutDir, z) * z;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.down;
            Vector3 side = Vector3.ClampMagnitude(Vector3.Dot(Shoulder(h) - target, d) * d, kHumanOffset);
            Vector3 hand = target - z * reach + side;
            Vector3 b0 = (target - hand).normalized;
            Vector3 t = d - Vector3.Dot(d, b0) * b0;
            t = t.sqrMagnitude > 1e-6f ? t.normalized : d;
            float r = thetaDeg * Mathf.Deg2Rad;
            dir = (Mathf.Cos(r) * b0 + Mathf.Sin(r) * t).normalized;
            pos = hand + t * (thetaDeg / 90f) * kArmFollow;
        }

        private void RestPose(Hand h, float now, out Vector3 pos, out Vector3 dir)
        {
            float sway = Mathf.Sin(now * 1.1f + h.IdlePhase) * 0.02f;
            pos = Shoulder(h) + new Vector3(h.Side * 0.1f, -0.42f + sway, 0.3f);
            dir = new Vector3(h.Side * 0.15f, -0.55f + sway, 1f).normalized;
        }

        private Vector3 Shoulder(Hand h)
        {
            return new Vector3(h.Side * kShoulderWidth + _dodge.x, kShoulderHeight + _dodge.y, kShoulderZ);
        }

        private static int NoteSeed(NoteData d)
        {
            unchecked
            {
                return d.time.GetHashCode() * 397 ^ d.lineIndex * 31 ^ (int)d.noteLineLayer * 17 ^ (int)d.colorType;
            }
        }

        private static Vector3 CutDirection(NoteController note, Hand h)
        {
            NoteData d = note.noteData;
            if (d.gameplayType == NoteData.GameplayType.BurstSliderElement) return h.LastDir;
            if (d.cutDirection == NoteCutDirection.Any || d.cutDirection == NoteCutDirection.None) return -h.LastDir;
            Vector2 v = NoteCutDirectionExtensions.Direction(d.cutDirection);
            Vector3 dir = Quaternion.Euler(0f, 0f, d.cutDirectionAngleOffset) * new Vector3(v.x, v.y, 0f);
            return dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.down;
        }

        private NoteController NextNote(ColorType color, bool anyColor, float minZ)
        {
            NoteController best = null;
            float bestTime = float.MaxValue;
            ColorType preferred = _selected != null ? _selected.Color : ColorType.None;
            for (int i = _notes.Count - 1; i >= 0; i--)
            {
                NoteController n = _notes[i];
                if (n == null || !n.gameObject.activeInHierarchy)
                {
                    _notes.RemoveAt(i);
                    continue;
                }
                NoteData d = n.noteData;
                if (d == null || d.gameplayType == NoteData.GameplayType.Bomb) continue;
                if (d.colorType != ColorType.ColorA && d.colorType != ColorType.ColorB) continue;
                if (!anyColor && d.colorType != color) continue;
                if (NotePosition(n).z < minZ) continue;
                float t = d.time;
                if (t < bestTime || (t == bestTime && d.colorType == preferred))
                {
                    best = n;
                    bestTime = t;
                }
            }
            return best;
        }

        private Vector3 NotePosition(NoteController n)
        {
            Transform t = n.noteTransform != null ? n.noteTransform : n.transform;
            return ToLocalPoint(t.position);
        }

        private Hand HandFor(ColorType color)
        {
            if (color == ColorType.ColorA) return _red;
            if (color == ColorType.ColorB) return _blue;
            return null;
        }

        private Hand HandFor(Saber saber)
        {
            if (saber == null) return null;
            if (_red != null && _red.Saber == saber) return _red;
            if (_blue != null && _blue.Saber == saber) return _blue;
            return null;
        }

        private static bool IsLive(Hand h)
        {
            return h != null && h.Saber != null && h.Saber.gameObject.activeInHierarchy;
        }

        private void ApplyHand(Hand h)
        {
            if (!IsLive(h)) return;
            PcPlayConfig cfg = Plugin.Config;
            if (h.TeleportPending)
            {
                h.TeleportPending = false;
                h.TeleportFrame = Time.frameCount;
            }

            Vector3 saberPos;
            Quaternion saberRot;
            if (_autoplay)
            {
                if (!h.AutoInit) return;
                saberPos = ToWorldPoint(h.AutoPos);
                saberRot = ToWorldRotation(h.AutoRot) * h.BladeAlign;
            }
            else if (cfg.FlatMouse)
            {
                if (!h.FlatInit) SetFlat(h, new Vector2(UnityEngine.Screen.width * 0.5f, UnityEngine.Screen.height * 0.3f));
                saberPos = FlatHandPosition(h);
                string style = PcPlayConfig.NormalizeFlatStyle(cfg.FlatMouseStyle);
                if (style == "Legacy") saberRot = ToWorldRotation(Quaternion.identity) * h.BladeAlign;
                else saberRot = FlatLineOfSightRotation(h, style == "Trail" ? 0f : cfg.FlatBladeLift) * h.BladeAlign;
            }
            else
            {
                Vector3 localPos = h.Pivot + new Vector3(
                    Mathf.Sin(h.Yaw * Mathf.Deg2Rad) * cfg.ArmReachSideways,
                    Mathf.Sin(h.Pitch * Mathf.Deg2Rad) * cfg.ArmReachVertical,
                    0f);
                saberPos = ToWorldPoint(localPos);
                saberRot = ToWorldRotation(Quaternion.Euler(-h.Pitch, h.Yaw, 0f)) * h.BladeAlign;
            }

            Transform s = h.Saber.transform;
            Transform c = h.Controller != null ? h.Controller.transform : null;
            if (c != null && c != s && s.IsChildOf(c))
            {
                Quaternion relRot = Quaternion.Inverse(c.rotation) * s.rotation;
                Vector3 relPos = Quaternion.Inverse(c.rotation) * (s.position - c.position);
                Quaternion cRot = saberRot * Quaternion.Inverse(relRot);
                c.SetPositionAndRotation(saberPos - cRot * relPos, cRot);
            }
            else
            {
                h.Saber.OverridePositionAndRotation(saberPos, saberRot);
            }
        }

        internal bool ShouldSkipCut(Saber saber)
        {
            if (!Active) return false;
            Hand h = HandFor(saber);
            if (h == null) return false;
            return h.HiddenByUs || h.TeleportFrame == Time.frameCount;
        }

        internal bool AutoplayAllowsCut(NoteController note, Saber saber, Vector3 cutDirVec)
        {
            if (!Active || !_autoplay || note == null || saber == null) return true;
            NoteData d = note.noteData;
            if (d == null) return true;
            if (d.gameplayType == NoteData.GameplayType.Bomb) return false;
            ColorType saberColor = saber.saberType == SaberType.SaberA ? ColorType.ColorA : ColorType.ColorB;
            if (d.colorType != saberColor) return false;
            if (saber.bladeSpeedForLogic < 2.5f) return false;
            if (d.gameplayType == NoteData.GameplayType.BurstSliderElement) return true;
            if (d.cutDirection == NoteCutDirection.Any || d.cutDirection == NoteCutDirection.None) return true;
            Vector2 v = NoteCutDirectionExtensions.Direction(d.cutDirection);
            Vector3 required = Quaternion.Euler(0f, 0f, d.cutDirectionAngleOffset) * new Vector3(v.x, v.y, 0f);
            Vector3 moved = _space != null ? _space.InverseTransformDirection(cutDirVec) : cutDirVec;
            moved.z = 0f;
            if (moved.sqrMagnitude < 1e-8f || required.sqrMagnitude < 1e-8f) return false;
            return Vector3.Dot(moved.normalized, required.normalized) > 0.6f;
        }

        internal bool IsHiddenSaber(Saber saber)
        {
            Hand h = HandFor(saber);
            return h != null && h.HiddenByUs;
        }

        private static MethodInfo s_resetTrailData;
        private static FieldInfo s_trailInited;

        private static void ResetTrailIfTeleported(Hand h, int frame)
        {
            if (h == null || h.TeleportFrame != frame || !IsLive(h)) return;
            try
            {
                if (s_resetTrailData == null) s_resetTrailData = typeof(SaberTrail).GetMethod("ResetTrailData", BindingFlags.Instance | BindingFlags.NonPublic);
                if (s_trailInited == null) s_trailInited = typeof(SaberTrail).GetField("_inited", BindingFlags.Instance | BindingFlags.NonPublic);
                if (s_resetTrailData == null || s_trailInited == null) return;
                foreach (SaberTrail trail in h.Saber.GetComponentsInChildren<SaberTrail>(false))
                {
                    if ((bool)s_trailInited.GetValue(trail)) s_resetTrailData.Invoke(trail, null);
                }
            }
            catch (Exception) { }
        }

        private static Hand CreateHand(Saber saber, Vector3 pivot, ColorType color)
        {
            if (saber == null) return null;
            Hand h = new Hand();
            h.Saber = saber;
            h.Color = color;
            h.Side = color == ColorType.ColorA ? -1f : 1f;
            h.IdlePhase = color == ColorType.ColorA ? 0f : 2.1f;
            h.Controller = saber.GetComponentInParent<VRController>(true);
            h.Pivot = pivot;
            Transform top = GetPrivateField<Transform>(saber, "_saberBladeTopTransform");
            Transform bottom = GetPrivateField<Transform>(saber, "_saberBladeBottomTransform");
            if (top != null && bottom != null)
            {
                Vector3 bladeLocal = saber.transform.InverseTransformDirection(top.position - bottom.position);
                if (bladeLocal.sqrMagnitude > 1e-6f) h.BladeAlign = Quaternion.FromToRotation(bladeLocal.normalized, Vector3.forward);
            }
            return h;
        }

        private Transform FindPlayerSpace()
        {
            if (_playerTransforms == null) return null;
            return GetPrivateField<Transform>(_playerTransforms, "_originTransform");
        }

        private Vector3 ToWorldPoint(Vector3 p)
        {
            return _space != null ? _space.TransformPoint(p) : p;
        }

        private Vector3 ToLocalPoint(Vector3 p)
        {
            return _space != null ? _space.InverseTransformPoint(p) : p;
        }

        private Quaternion ToWorldRotation(Quaternion r)
        {
            return _space != null ? _space.rotation * r : r;
        }

        private bool IsFpfcActive()
        {
            return FpfcHelper.IsActive(_fpfcSettings);
        }

        private void DisableScoreSubmission()
        {
            try
            {
                if (_submission != null) _submission.DisableScoreSubmission("PcPlay", _autoplay ? "Autoplay" : "Sabers controlled by mouse");
            }
            catch (Exception e) { Plugin.Log.Warn("SiraUtil submission disable failed: " + e.Message); }
            try
            {
                Type t = FindType("BS_Utils.Gameplay.ScoreSubmission");
                if (t != null)
                {
                    MethodInfo m = t.GetMethod("DisableSubmission", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string) }, null);
                    if (m != null) m.Invoke(null, new object[] { "PcPlay" });
                }
            }
            catch (Exception e) { Plugin.Log.Warn("BS_Utils submission disable failed: " + e.Message); }
        }

        private static bool IsReplayPlaying()
        {
            try
            {
                Type t = FindType("ScoreSaber.Plugin");
                if (t == null) return false;
                PropertyInfo p = t.GetProperty("ReplayState", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object state = p != null ? p.GetValue(null, null) : null;
                if (state == null) return false;
                FieldInfo f = state.GetType().GetField("IsPlaybackEnabled", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return f != null && (bool)f.GetValue(state);
            }
            catch (Exception) { return false; }
        }

        private static void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private static Vector2 ReadMouseDelta()
        {
            try { return ReadInputSystemDelta(); }
            catch (Exception) { }
            try { return new Vector2(Input.GetAxisRaw("MouseX"), Input.GetAxisRaw("MouseY")) * 10f; }
            catch (Exception) { }
            return Vector2.zero;
        }

        private static Vector2 ReadInputSystemDelta()
        {
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) throw new InvalidOperationException("No mouse");
            return mouse.delta.ReadValue();
        }

        internal static T GetPrivateField<T>(object target, string name) where T : class
        {
            if (target == null) return null;
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f != null ? f.GetValue(target) as T : null;
        }

        internal static Type FindType(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = a.GetType(fullName, false); }
                catch (Exception) { }
                if (t != null) return t;
            }
            return null;
        }
    }

    internal static class FpfcHelper
    {
        internal static bool IsActive(IFPFCSettings settings)
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (arg != null && arg.TrimStart('-', '/').Equals("fpfc", StringComparison.OrdinalIgnoreCase)) return true;
            }
            try { if (settings != null && settings.Enabled) return true; }
            catch (Exception) { }
            return !XRSettings.isDeviceActive;
        }

        internal static void SyncCameraState(Transform camera)
        {
            if (camera == null) return;
            try
            {
                Type t = AccessTools.TypeByName("SiraUtil.Tools.FPFC.SimpleCameraController");
                Component fpfcCamera = t != null ? camera.GetComponent(t) : null;
                object state = PcPlayController.GetPrivateField<object>(fpfcCamera, "targetCameraState");
                if (state == null) return;
                PropertyInfo pos = state.GetType().GetProperty("Position");
                PropertyInfo rot = state.GetType().GetProperty("Rotation");
                if (pos != null) pos.SetValue(state, camera.localPosition, null);
                if (rot != null) rot.SetValue(state, camera.localRotation, null);
            }
            catch (Exception e) { Plugin.Log.Warn("Could not sync the FPFC camera: " + e.Message); }
        }
    }

    internal class PcPlayMenuInstaller : Installer
    {
        public override void InstallBindings()
        {
            Container.Bind<Menu2D>().FromNewComponentOnNewGameObject().AsSingle().NonLazy();
        }
    }

    internal static class Patches
    {
        internal static void Apply(Harmony harmony)
        {
            Patch(harmony, AccessTools.Method(typeof(SaberManager), "Update"), "SaberManagerUpdatePrefix", "SaberManagerUpdatePostfix");
            Patch(harmony, AccessTools.Method(typeof(SaberManager), "RefreshSabers"), null, "RefreshSabersPostfix");
            Patch(harmony, AccessTools.Method(typeof(VRController), "Update"), null, "VRControllerUpdatePostfix");
            Patch(harmony, AccessTools.Method(typeof(NoteCutter), "Cut"), "NoteCutterCutPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(GameNoteController), "HandleCut"), "NoteHandleCutPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(BurstSliderGameNoteController), "HandleCut"), "NoteHandleCutPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(BombNoteController), "HandleWasCutBySaber"), "NoteHandleCutPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(ObstacleSaberSparkleEffectManager), "IntersectSaberWithObstacles"), "SparklePrefix", null);
            Patch(harmony, AccessTools.Method(typeof(FirstPersonFlyingController), "Update"), "BlockCameraPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(VRUIControls.VRInputModule), "Process"), "VRInputModuleProcessPrefix", "VRInputModuleProcessPostfix");
            Patch(harmony, AccessTools.Method(typeof(AnnotatedBeatmapLevelCollectionsGridView), "OnPointerEnter"), "PackGridEnterPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(AnnotatedBeatmapLevelCollectionsGridView), "OnPointerExit"), "PackGridExitPrefix", null);
            Patch(harmony, AccessTools.Method(typeof(VRUIControls.VRGraphicRaycaster), "Raycast"), null, "UiRaycastPostfix");
            Patch(harmony, AccessTools.Method(typeof(AnnotatedBeatmapLevelCollectionsGridViewAnimator), "AnimateOpen"), "PackOpenPrefix", "PackOpenPostfix");
            Patch(harmony, AccessTools.Method(typeof(AnnotatedBeatmapLevelCollectionsGridViewAnimator), "AnimateClose"), null, "PackClosePostfix");
            Patch(harmony, AccessTools.Method(typeof(SelectLevelCategoryViewController), "Setup"), null, "CategorySetupPostfix");
            Patch(harmony, AccessTools.Method(typeof(SelectLevelCategoryViewController), "LevelFilterCategoryIconSegmentedControlDidSelectCell"), "CategorySelectPrefix", null);
            Patch(harmony, AccessTools.PropertyGetter(typeof(SelectLevelCategoryViewController), "selectedLevelCategory"), null, "SelectedCategoryPostfix");
            Type siraCamera = AccessTools.TypeByName("SiraUtil.Tools.FPFC.SimpleCameraController");
            Patch(harmony, siraCamera != null ? AccessTools.Method(siraCamera, "OnBeforeUpdate") : null, "BlockCameraPrefix", null);

            Type songControl = AccessTools.TypeByName("SiraUtil.Tools.SongControl.SongControlManager");
            Patch(harmony, songControl != null ? AccessTools.Method(songControl, "Tick") : null, "SongControlTickPrefix", null);

            PatchLast(harmony, AccessTools.Method(typeof(SettingsApplicatorSO), "ApplyGraphicSettings"), "VSyncPostfix");
            Type cam2FpsCap = AccessTools.TypeByName("Camera2.HarmonyPatches.GlobalFPSCap");
            if (cam2FpsCap != null)
                PatchLast(harmony, AccessTools.Method(cam2FpsCap, "ApplyFPSCap", new Type[] { typeof(bool) }), "VSyncPostfix");
        }

        private static void PatchLast(Harmony harmony, MethodBase original, string postfix)
        {
            if (original == null)
            {
                Plugin.Log.Warn("Patch target not found (" + postfix + "), skipping.");
                return;
            }
            try
            {
                HarmonyMethod post = new HarmonyMethod(typeof(Patches).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic));
                post.priority = Priority.Last;
                post.after = new string[] { "Kinsi55.BeatSaber.Cam2" };
                harmony.Patch(original, null, post);
            }
            catch (Exception e)
            {
                Plugin.Log.Error("Failed to patch " + original.DeclaringType + "." + original.Name);
                Plugin.Log.Error(e);
            }
        }

        private static FieldInfo s_songControlField;
        private static MethodInfo s_songIsPaused;
        private static MethodInfo s_songPause;
        private static MethodInfo s_songContinue;

        private static bool SongControlTickPrefix(object __instance)
        {
            if (Plugin.Config == null || !Plugin.Config.EscOpensPauseMenu || !Input.GetKeyDown(KeyCode.Escape)) return true;
            try
            {
                if (s_songControlField == null)
                {
                    s_songControlField = AccessTools.Field(__instance.GetType(), "_songControl");
                    Type songControl = AccessTools.TypeByName("SiraUtil.Tools.SongControl.ISongControl");
                    s_songIsPaused = AccessTools.PropertyGetter(songControl, "IsPaused");
                    s_songPause = AccessTools.Method(songControl, "Pause");
                    s_songContinue = AccessTools.Method(songControl, "Continue");
                }
                object control = s_songControlField.GetValue(__instance);
                if (control == null) return false;
                bool paused = (bool)s_songIsPaused.Invoke(control, null);
                (paused ? s_songContinue : s_songPause).Invoke(control, null);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("Esc pause failed: " + e.Message);
            }
            return false;
        }

        private static void VSyncPostfix()
        {
            if (Plugin.Config != null && Plugin.Config.VSync) QualitySettings.vSyncCount = 1;
        }

        private static void Patch(Harmony harmony, MethodBase original, string prefix, string postfix)
        {
            if (original == null)
            {
                Plugin.Log.Warn("Patch target not found (" + (prefix ?? postfix) + "), skipping.");
                return;
            }
            try
            {
                HarmonyMethod pre = prefix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic));
                HarmonyMethod post = postfix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic));
                harmony.Patch(original, pre, post);
            }
            catch (Exception e)
            {
                Plugin.Log.Error("Failed to patch " + original.DeclaringType + "." + original.Name);
                Plugin.Log.Error(e);
            }
        }

        private static void SaberManagerUpdatePrefix()
        {
            PcPlayController c = PcPlayController.Instance;
            if (c != null) c.OnSaberManagerUpdate();
        }

        private static void SaberManagerUpdatePostfix()
        {
            PcPlayController c = PcPlayController.Instance;
            if (c != null) c.AfterSaberManagerUpdate();
        }

        private static void RefreshSabersPostfix()
        {
            PcPlayController c = PcPlayController.Instance;
            if (c != null) c.ApplyVisibility();
        }

        private static void VRControllerUpdatePostfix(VRController __instance)
        {
            PcPlayController c = PcPlayController.Instance;
            if (c != null) c.OnVRControllerUpdate(__instance);
        }

        private static bool NoteCutterCutPrefix(Saber saber)
        {
            PcPlayController c = PcPlayController.Instance;
            return c == null || !c.ShouldSkipCut(saber);
        }

        private static bool NoteHandleCutPrefix(NoteController __instance, Saber saber, Vector3 cutDirVec)
        {
            PcPlayController c = PcPlayController.Instance;
            return c == null || c.AutoplayAllowsCut(__instance, saber, cutDirVec);
        }

        private static bool SparklePrefix(Saber saber, ref bool __result, ref bool intersectObstacleSurface)
        {
            PcPlayController c = PcPlayController.Instance;
            if (c == null || !c.IsHiddenSaber(saber)) return true;
            __result = false;
            intersectObstacleSurface = false;
            return false;
        }

        private static bool BlockCameraPrefix()
        {
            return !PcPlayController.BlockCameraControl && !Menu2D.LockCamera;
        }

        private static void VRInputModuleProcessPrefix(VRUIControls.VRInputModule __instance)
        {
            Menu2D m = Menu2D.Instance;
            if (m != null) m.AimPointer(__instance);
        }

        private static void VRInputModuleProcessPostfix(VRUIControls.VRInputModule __instance)
        {
            Menu2D m = Menu2D.Instance;
            if (m != null) m.AfterPointer(__instance);
        }

        private static bool PackGridEnterPrefix(AnnotatedBeatmapLevelCollectionsGridView __instance)
        {
            return Menu2D.PackGridEnter(__instance);
        }

        private static bool PackGridExitPrefix(AnnotatedBeatmapLevelCollectionsGridView __instance)
        {
            return Menu2D.PackGridExit(__instance);
        }

        private static void CategorySetupPostfix(SelectLevelCategoryViewController __instance)
        {
            Menu2D m = Menu2D.Instance;
            if (m != null) m.OnCategorySetup(__instance);
        }

        private static bool CategorySelectPrefix(SelectLevelCategoryViewController __instance, int index)
        {
            Menu2D m = Menu2D.Instance;
            return m == null || m.OnCategorySelected(__instance, index);
        }

        private static void SelectedCategoryPostfix(SelectLevelCategoryViewController __instance, ref SelectLevelCategoryViewController.LevelCategory __result)
        {
            Menu2D m = Menu2D.Instance;
            if (m == null || !m.IsOptionsTabOpen(__instance)) return;
            object prev = s_prevCategoryField != null ? s_prevCategoryField.GetValue(__instance) : null;
            if (prev is SelectLevelCategoryViewController.LevelCategory) __result = (SelectLevelCategoryViewController.LevelCategory)prev;
        }

        private static readonly FieldInfo s_prevCategoryField = AccessTools.Field(typeof(SelectLevelCategoryViewController), "_prevSelectedLevelCategory");

        private static void UiRaycastPostfix(List<UnityEngine.EventSystems.RaycastResult> resultAppendList)
        {
            Menu2D m = Menu2D.Instance;
            if (m != null) m.FilterRaycast(resultAppendList);
        }

        private static readonly FieldInfo s_packSelectedRow = AccessTools.Field(typeof(AnnotatedBeatmapLevelCollectionsGridViewAnimator), "_selectedRow");

        private static void PackOpenPrefix(AnnotatedBeatmapLevelCollectionsGridViewAnimator __instance, out int __state)
        {
            __state = -1;
            Menu2D m = Menu2D.Instance;
            if (m == null || !m.IsActive || s_packSelectedRow == null) return;
            __state = (int)s_packSelectedRow.GetValue(__instance);
            s_packSelectedRow.SetValue(__instance, 0);
        }

        private static void PackOpenPostfix(AnnotatedBeatmapLevelCollectionsGridViewAnimator __instance, int __state)
        {
            if (__state >= 0 && s_packSelectedRow != null) s_packSelectedRow.SetValue(__instance, __state);
            Menu2D m = Menu2D.Instance;
            if (m != null) m.OnPackOpened();
        }

        private static void PackClosePostfix()
        {
            Menu2D m = Menu2D.Instance;
            if (m != null) m.OnPackClosed();
        }
    }
}
