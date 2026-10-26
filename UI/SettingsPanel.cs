using System;
using System.Collections.Generic;
using System.Globalization;
using Il2Cpp;
using Il2CppTMPro;
using MelonLoader;
using DoeQol.Content;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    internal sealed class SettingsPanel
    {
        private sealed class Row
        {
            public VrPanelInput.Area Target;
            public ModSettings.ToggleOption Entry;
            public bool? DisplayedValue;
            public TextMeshProUGUI Label;
            public Image Track;
            public RectTransform Knob;
            public Image Hover;
        }
        private readonly List<Row> _buttons = new();
        private readonly ModSettings _settings;
        private readonly MelonLogger.Instance _logger;
        private Component _host;
        private Transform _mainFrame;
        private InteractableButton _template;
        private VrPanelInput.Area _calibrateTarget;
        private Image _calibrateBackground;
        private TextMeshProUGUI _calibrateCaption;
        private const float LayoutWidth = 1200, LayoutHeight = 880;
        private readonly List<(TextMeshProUGUI Label, string Key)> _captions = new();
        private float _width, _height, _nextLayout;
        private Transform _canvas;
        private MainMenu.Mode _mainMode = MainMenu.Mode.Undefined;
        private bool _mainPositioned;
        private GameObject _root;
        private TMP_FontAsset _font;
        private VrPanelInput _input;
        private float _retryAfter;
        private float _nextErrorLog;
        private bool _lastRussian;
        private string _diagnosticState;
        private UIQuickSettings _menu;
        private float _nextMenuSearch;
        private bool _menuInMainScene;

        private void Diagnose(string state)
        {
            if (state == _diagnosticState) return;
            _diagnosticState = state;
            var menu = _menu;
            var singleton = UIQuickSettings.Instance;
            var main = MainMenu.theMainMenu;
            _logger.Msg("Settings diagnostic: " + state +
                "; quick=" + (menu ? menu.IsVisible.ToString() : "missing") +
                "; menuId=" + (menu ? menu.GetInstanceID().ToString(CultureInfo.InvariantCulture) : "none") +
                "; singleton=" + (singleton ? singleton.GetInstanceID().ToString(CultureInfo.InvariantCulture) : "missing") +
                "; main=" + (main ? main.currentMode + ", active=" + main.isActiveAndEnabled + ", loading=" + main.loadingLobby : "missing") +
                "; buttons=" + _buttons.Count.ToString(CultureInfo.InvariantCulture) +
                (_root ? FormattableString.Invariant($"; active={_root.activeInHierarchy}; position={_root.transform.position}; scale={_root.transform.lossyScale}; layer={_root.layer}") : "; root=missing"));
        }

        public SettingsPanel(ModSettings settings, MelonLogger.Instance logger)
        {
            _settings = settings;
            _logger = logger;
        }

        public void Update()
        {
            if (Time.unscaledTime < _retryAfter) return;
            try
            {
                Refresh();
            }
            catch (Exception exception) { Recover(exception); }
        }

        public void LateUpdate()
        {
            try { _input?.Refresh(); }
            catch (Exception exception) { Recover(exception); }
        }

        private void Recover(Exception exception)
        {
            // A UI failure must not permanently remove access to the mod's settings.
            Reset();
            _retryAfter = Time.unscaledTime + 2;
            if (Time.unscaledTime >= _nextErrorLog)
            {
                _logger.Error("Settings panel (retrying): " + exception);
                _nextErrorLog = Time.unscaledTime + 30;
            }
        }

        private void Refresh()
        {
            if (PanelReadiness.Alive(_host) && (!PanelReadiness.Alive(_root) ||
                _input == null || !_input.IsAlive)) Reset();
            var main = MainMenu.theMainMenu;
            var menu = FindMenu(main);
            bool optionsVisible = MainMenuVisible(main);
            if (menu && menu.isActiveAndEnabled &&
                (GameManager.IsMainMenuScene ? optionsVisible : menu.IsVisible))
            {
                if (_host != menu) Reset();
                if (!_root)
                {
                    var template = menu.testHapticsButton;
                    if (!template || template.GetIl2CppType().Name != "InteractableButton" || !menu.background)
                    { Diagnose("quick settings: template/background unavailable"); return; }
                    _host = menu;
                    var box = menu.background;
                    Create(box.transform, template, box.size.x);
                    if (GameManager.IsMainMenuScene)
                    {
                        _root.transform.localScale = Vector3.one * 1.5f;
                        var tilt = Quaternion.Euler(0, 30, 0);
                        var left = box.center + new Vector3(box.size.x / 2 + box.size.x * 0.04f, 0, -0.015f);
                        _root.transform.localRotation = tilt;
                        _root.transform.localPosition = left + tilt * new Vector3(_width * 1.5f / 2, 0, 0);
                    }
                    else
                    {
                        var tilt = Quaternion.Euler(20, 0, 0);
                        var top = box.center + new Vector3(0, -box.size.y / 2 - box.size.y * 0.04f, -0.015f);
                        _root.transform.localRotation = tilt;
                        _root.transform.localPosition = top + tilt * new Vector3(0, -_height / 2, 0);
                    }
                }
            }
            else if (MainMenuVisible(main))
            {
                if (_host != main) Reset();
                if (!_root)
                {
                    var template = FindMainButton(main);
                    if (!template || !main.mainMenuParent)
                    { Diagnose("main menu: suitable template/parent unavailable"); return; }
                    _host = main;
                    _mainFrame = main.mainMenuParent.transform;
                    var box = template.GetComponentInChildren<BoxCollider>(true);
                    var buttonBounds = BoundsInFrame(box.transform, new Bounds(box.center, box.size), _mainFrame);
                    // Match the main-menu button size; two columns keep the switches at a usable height.
                    Create(_mainFrame.parent, template, buttonBounds.size.x * 2 / 0.9f);
                    _root.transform.localScale = _mainFrame.localScale * 1.5f;
                }
                if (main.currentMode != _mainMode || Time.unscaledTime >= _nextLayout)
                {
                    _mainPositioned = PositionBesideMainMenu(main);
                    _mainMode = main.currentMode;
                    _nextLayout = Time.unscaledTime + 0.5f;
                }
                if (!_mainPositioned) { _root.SetActive(false); _input?.Hide(); Diagnose("main menu: no layout bounds"); return; }
            }
            else
            {
                _input?.Hide();
                Diagnose("no eligible visible menu");
                if (_root && !_host) Reset();
                if (_root && _root.activeSelf)
                {
                    _root.SetActive(false);
                    foreach (var row in _buttons) row.DisplayedValue = null;
                }
                return;
            }
            _root.SetActive(true);
            UiFonts.Refresh(_root, ref _font);
            bool canCalibrate = CanCalibrate();
            _calibrateTarget.Enabled = canCalibrate;
            _calibrateCaption.color = canCalibrate ? Color.white : Color.gray;
            _calibrateBackground.color = canCalibrate && _calibrateTarget.IsHovered
                ? new Color(0.16f, 0.24f, 0.32f, 1) : new Color(0.08f, 0.12f, 0.17f, 1);
            Diagnose(_host == menu ? "showing quick settings panel" : "showing main menu panel");
            if (_lastRussian != _settings.Russian)
            {
                foreach (var row in _buttons) row.DisplayedValue = null;
                foreach (var caption in _captions) caption.Label.text = TextCatalog.Ui(caption.Key);
                _lastRussian = _settings.Russian;
            }
            foreach (var row in _buttons)
            {
                row.Hover.color = row.Target.IsHovered
                    ? new Color(0.12f, 0.17f, 0.22f, 1) : new Color(0, 0, 0, 0);
                if (row.DisplayedValue == row.Entry.Value) continue;
                row.Label.text = row.Entry.Label;
                var color = row.Entry.Value ? new Color(0.12f, 0.85f, 0.25f) : new Color(0.85f, 0.12f, 0.12f);
                row.Track.color = color;
                row.Knob.anchoredPosition = new Vector2((row.Entry.Value ? 1 : -1) * row.Track.rectTransform.sizeDelta.x * 0.25f, 0);
                row.DisplayedValue = row.Entry.Value;
            }
        }

        private UIQuickSettings FindMenu(MainMenu main)
        {
            bool inMain = GameManager.IsMainMenuScene;
            if (Time.unscaledTime < _nextMenuSearch && inMain == _menuInMainScene) return _menu;
            _nextMenuSearch = Time.unscaledTime + 1;
            _menuInMainScene = inMain;
            _menu = null;
            // The stationary main-menu copy overwrites Instance in Awake. Its destruction
            // does not restore the persistent rig's copy. Discover the actual owner instead.
            if (inMain)
            {
                if (main && main.optionsMenuParent)
                    _menu = main.optionsMenuParent.GetComponentInChildren<UIQuickSettings>(true);
            }
            else
            {
                var rig = XRRig.Instance;
                if (rig) SelectGameMenu(rig.GetComponentsInChildren<UIQuickSettings>(true));
                if (!_menu) SelectGameMenu(Object.FindObjectsOfType<UIQuickSettings>(true));
            }
            return _menu;
        }

        private void SelectGameMenu(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<UIQuickSettings> menus)
        {
            foreach (var candidate in menus)
            {
                if (!candidate || !candidate.isActiveAndEnabled || candidate.displayMode != UIQuickSettings.DisplayMode.Dynamic) continue;
                if (!_menu) _menu = candidate;
                if (candidate.IsVisible) { _menu = candidate; break; }
            }
        }

        private static bool MainMenuVisible(MainMenu menu) => menu && menu.isActiveAndEnabled && !menu.loadingLobby &&
            menu.currentMode == MainMenu.Mode.OptionsMenu && menu.optionsMenuParent && menu.optionsMenuParent.activeInHierarchy;

        private static InteractableButton FindMainButton(MainMenu menu)
        {
            if (!menu.mainMenuParent) return null;
            foreach (var button in menu.mainMenuParent.GetComponentsInChildren<InteractableButton>(true))
            {
                if (button.GetIl2CppType().Name != "InteractableButton") continue;
                var box = button.GetComponentInChildren<BoxCollider>(true);
                if (box && box.size.x > 0 && box.size.y > 0 && button.GetComponentInChildren<TextMeshPro>(true)) return button;
            }
            return null;
        }

        private static Bounds BoundsInFrame(Transform source, Bounds local, Transform frame)
        {
            var result = new Bounds(frame.InverseTransformPoint(source.TransformPoint(local.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                result.Encapsulate(frame.InverseTransformPoint(source.TransformPoint(corner)));
            }
            return result;
        }

        private bool PositionBesideMainMenu(MainMenu menu)
        {
            Bounds bounds = default;
            bool found = false;
            // Only foreground UI roots, never the environment, avatar hologram, or our own panel.
            foreach (var group in new[] { menu.mainMenuParent, menu.optionsMenuParent, menu.languageMenuParent,
                menu.multiplayerMenuParent, menu.roomCodeMenuParent, menu.withFriendsMenuParent, menu.offlineParent,
                menu.keyboardParent, menu.friendsList, menu.offlineButton, menu.rateTheGameButton, menu.ratingThankYou })
            {
                if (!group || !group.activeInHierarchy) continue;
                foreach (var renderer in group.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!renderer.enabled) continue;
                    var projected = BoundsInFrame(renderer.transform, renderer.localBounds, _mainFrame);
                    if (!found) { bounds = projected; found = true; }
                    else bounds.Encapsulate(projected);
                }
                foreach (var box in group.GetComponentsInChildren<BoxCollider>())
                {
                    if (!box.enabled || !box.GetComponentInParent<InteractableButton>()) continue;
                    var projected = BoundsInFrame(box.transform, new Bounds(box.center, box.size), _mainFrame);
                    if (!found) { bounds = projected; found = true; }
                    else bounds.Encapsulate(projected);
                }
            }
            if (!found) return false;
            float gap = _width * 0.08f;
            var edge = new Vector3(bounds.max.x + gap, bounds.center.y,
                _mainFrame.InverseTransformPoint(_template.transform.position).z);
            var tilt = Quaternion.Euler(0, 30, 0);
            _root.transform.SetPositionAndRotation(
                _mainFrame.TransformPoint(edge + tilt * new Vector3(_width * 1.5f / 2, 0, 0)),
                _mainFrame.rotation * tilt);
            return true;
        }

        private void Create(Transform parent, InteractableButton template, float width)
        {
            _font = UiFonts.Get();
            _template = template;
            _width = width;
            _height = width * LayoutHeight / LayoutWidth;
            _root = new GameObject("DOE-QOL Settings");
            _input = new VrPanelInput(_root.transform, _width, _height);
            // Awake runs before hiding/parenting; no inherited TMP margins or native label materials.
            var canvas = new GameObject("Settings canvas");
            canvas.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            canvas.transform.SetParent(_root.transform, false);
            canvas.transform.localScale = Vector3.one * (width / LayoutWidth);
            _canvas = canvas.transform;
            var background = canvas.AddComponent<Image>();
            background.rectTransform.sizeDelta = new Vector2(LayoutWidth, LayoutHeight);
            background.color = new Color(0.018f, 0.022f, 0.03f, 1);
            background.raycastTarget = false;
            Label("DOE-QOL", new Vector2(0, 375), new Vector2(1100, 60), 38).alignment = TextAlignmentOptions.Center;
            Group("settings.group.allies", -290, 300, "settings.allies", "settings.allyNames");
            Group("settings.group.enemies", -290, 115, "settings.enemies", "settings.enemyNames", "settings.enemyTraits");
            Group("settings.group.weapons", -290, -130, "settings.ammo");
            Group("settings.group.info", 290, 300, "settings.items", "settings.exo", "settings.loot", "settings.crypt");
            Group("settings.group.controls", 290, -5, "settings.movement", "settings.noVibration");
            Caption("settings.hint.autorun", new Vector2(290, -176), new Vector2(520, 42), 20);
            Group("settings.group.language", 290, -235, "settings.russian");
            AddCalibrationButton();
            Caption("settings.hint.saved", new Vector2(0, -355), new Vector2(1100, 46), 22).alignment = TextAlignmentOptions.Center;
            _root.SetActive(false);
            _root.transform.SetParent(parent, false);
            _logger.Msg(FormattableString.Invariant($"Settings panel created: {_buttons.Count} switches; layout 1200 x 880; size={_width} x {_height}"));
        }

        private static bool CanCalibrate()
        {
            var manager = BattleManager.Instance;
            var controller = BattleManager.Controller;
            var rig = XRRig.Instance;
            return manager && manager.XRInitiated && BattleManager.Player && controller &&
                controller.propRootLeft && controller.propRootRight && rig && rig.centerEyeAnchor;
        }

        private void CalibrateHeight()
        {
            if (!CanCalibrate()) return;
            try
            {
                // Native recenter also moves held props to their updated hand targets.
                // Call directly: RecenterDelayed uses scaled time and can wait while paused.
                BattleManager.Instance.Recenter();
                _logger.Msg("Height calibration: native BattleManager.Recenter completed.");
            }
            catch (Exception exception) { _logger.Error("Height calibration failed: " + exception); }
        }

        private void AddCalibrationButton()
        {
            var position = new Vector2(-290, -270);
            _calibrateBackground = Image("Calibrate height", _canvas, position, new Vector2(536, 56));
            _calibrateCaption = Caption("settings.calibrateHeight", position, new Vector2(520, 56), 28);
            _calibrateCaption.alignment = TextAlignmentOptions.Center;
            float unit = _width / LayoutWidth;
            _calibrateTarget = _input.Add(_calibrateBackground.gameObject, CalibrateHeight);
            _calibrateTarget.Bounds = new Rect((position.x - 268) * unit, (position.y - 28) * unit, 536 * unit, 56 * unit);
        }

        private void Group(string heading, float x, float y, params string[] keys)
        {
            Caption(heading, new Vector2(x, y), new Vector2(520, 34), 23);
            for (int i = 0; i < keys.Length; i++)
            {
                ModSettings.ToggleOption entry = null;
                foreach (var option in _settings.Toggles) if (option.LabelKey == keys[i]) { entry = option; break; }
                if (entry == null) throw new InvalidOperationException("Unknown settings row: " + keys[i]);
                Add(entry, x, y - 53 - i * 60);
            }
        }

        private void Add(ModSettings.ToggleOption entry, float x, float y)
        {
            var hover = Image("Hover", _canvas, new Vector2(x, y), new Vector2(536, 56));
            hover.color = Color.clear;
            var label = Label(entry.Label, new Vector2(x - 52, y), new Vector2(400, 56), 28);
            var track = Image("Switch", _canvas, new Vector2(x + 218, y), new Vector2(64, 30));
            var knob = Image("Knob", track.transform, Vector2.zero, new Vector2(23, 22));
            knob.color = Color.white;
            float unit = _width / LayoutWidth;
            var target = _input.Add(hover.gameObject, () => _settings.Toggle(entry));
            target.Bounds = new Rect((x - 268) * unit, (y - 28) * unit, 536 * unit, 56 * unit);
            _buttons.Add(new Row { Target = target, Entry = entry, Label = label, Track = track,
                Knob = knob.rectTransform, Hover = hover });
        }

        private static Image Image(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            var image = obj.AddComponent<Image>();
            image.raycastTarget = false;
            image.rectTransform.sizeDelta = size;
            image.rectTransform.anchoredPosition = position;
            return image;
        }

        private TextMeshProUGUI Caption(string key, Vector2 position, Vector2 size, float fontSize)
        {
            var label = Label(TextCatalog.Ui(key), position, size, fontSize);
            label.color = new Color(0.65f, 0.75f, 0.82f, 1);
            _captions.Add((label, key));
            return label;
        }

        private TextMeshProUGUI Label(string text, Vector2 position, Vector2 size, float fontSize)
        {
            var obj = new GameObject("Label");
            obj.transform.SetParent(_canvas, false);
            var label = obj.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.color = Color.white;
            label.fontSize = fontSize;
            label.margin = Vector4.zero;
            label.enableAutoSizing = false;
            label.enableWordWrapping = true;
            label.overflowMode = TextOverflowModes.Truncate;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            label.richText = false;
            label.rectTransform.sizeDelta = size;
            label.rectTransform.anchoredPosition = position;
            label.text = text;
            return label;
        }

        public void Reset()
        {
            _input?.Dispose(); _input = null;
            if (PanelReadiness.Alive(_root)) { _root.SetActive(false); Object.Destroy(_root); }
            _root = null;
            _font = null;
            _host = null;
            _mainFrame = null;
            _template = null;
            _calibrateTarget = null;
            _calibrateBackground = null;
            _calibrateCaption = null;
            _buttons.Clear();
            _captions.Clear();
            _canvas = null;
            _retryAfter = 0;
            _nextLayout = 0;
            _mainMode = MainMenu.Mode.Undefined;
            _mainPositioned = false;
        }
    }
}
