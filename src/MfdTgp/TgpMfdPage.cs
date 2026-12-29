using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MfdTgp
{
    /// <summary>
    /// UGUI page injected below the vanilla TacScreen canvas. When active it
    /// covers the whole MFD with an opaque black page: FLIR feed at the back,
    /// HUD mesh in the middle, TMP readouts on top. Keeping it as the last
    /// sibling means the vanilla MFD is untouched and simply shows again when
    /// this page is hidden.
    /// </summary>
    internal sealed class TgpMfdPage
    {
        private sealed class HudText
        {
            public TMP_Text Main;
            public TMP_Text ShadowA;
            public TMP_Text ShadowB;
        }

        private readonly Action<string> _log;
        private GameObject _root;
        private RectTransform _rootRect;
        private Canvas _overrideCanvas;
        private RawImage _feed;
        private TgpHudGraphic _hud;
        private HudText _titleText;
        private HudText _modeText;
        private HudText _topRightText;
        private HudText _headingText;
        private HudText _statusText;
        private HudText _targetText;
        private HudText _systemText;
        private HudText _footerText;

        private float _layoutScale = 1f;
        private float _hudScale = 1f;
        private float _lastWidth;
        private float _lastHeight;
        private int _declutter;
        private bool _footerFitsWidth = true;
        private Color _primaryColor = Color.white;
        private Color _warnColor = Color.yellow;

        private static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.72f);

        public bool IsValid => _root != null && _rootRect != null && _feed != null && _hud != null;
        public GameObject Root => _root;
        public RectTransform Rect => _rootRect;
        public RawImage Feed => _feed;

        private TgpMfdPage(Action<string> log)
        {
            _log = log;
        }

        public static TgpMfdPage Create(Canvas canvas, Action<string> log)
        {
            if (canvas == null)
            {
                return null;
            }

            TgpMfdPage page = new TgpMfdPage(log);
            if (!page.Build(canvas))
            {
                return null;
            }
            return page;
        }

        private bool Build(Canvas canvas)
        {
            Transform parent = canvas.transform;
            _root = new GameObject("MfdTgpPage", typeof(RectTransform));
            _root.layer = parent.gameObject.layer;
            _rootRect = _root.GetComponent<RectTransform>();
            _rootRect.SetParent(parent, false);
            _rootRect.anchorMin = Vector2.zero;
            _rootRect.anchorMax = Vector2.one;
            _rootRect.offsetMin = Vector2.zero;
            _rootRect.offsetMax = Vector2.zero;
            _rootRect.pivot = new Vector2(0.5f, 0.5f);
            _rootRect.localScale = Vector3.one;
            _rootRect.localRotation = Quaternion.identity;
            _rootRect.localPosition = Vector3.zero;
            _rootRect.SetAsLastSibling();

            // Modded TacScreen prefabs may place menu buttons or other
            // elements on a nested Canvas with its own sorting order. Give
            // the TGP page its own top-most override canvas so it always
            // replaces the entire MFD instead of having vanilla controls
            // drawn over it.
            _overrideCanvas = _root.AddComponent<Canvas>();
            _overrideCanvas.overrideSorting = true;
            _overrideCanvas.sortingOrder = 30000;
            _overrideCanvas.pixelPerfect = false;

            // Opaque black backdrop covers the vanilla MFD page.
            GameObject backdropGo = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            backdropGo.layer = _root.layer;
            RectTransform backdropRect = backdropGo.GetComponent<RectTransform>();
            backdropRect.SetParent(_rootRect, false);
            Stretch(backdropRect);
            Image backdrop = backdropGo.GetComponent<Image>();
            backdrop.color = Color.black;
            backdrop.raycastTarget = false;

            // FLIR feed.
            GameObject feedGo = new GameObject("Feed", typeof(RectTransform), typeof(RawImage));
            feedGo.layer = _root.layer;
            RectTransform feedRect = feedGo.GetComponent<RectTransform>();
            feedRect.SetParent(_rootRect, false);
            Stretch(feedRect);
            _feed = feedGo.GetComponent<RawImage>();
            _feed.color = Color.white;
            _feed.raycastTarget = false;
            _feed.uvRect = new Rect(0f, 0f, 1f, 1f);

            // HUD mesh (reticle, tape, gate).
            GameObject hudGo = new GameObject("Hud", typeof(RectTransform));
            hudGo.layer = _root.layer;
            RectTransform hudRect = hudGo.GetComponent<RectTransform>();
            hudRect.SetParent(_rootRect, false);
            Stretch(hudRect);
            _hud = hudGo.AddComponent<TgpHudGraphic>();
            _hud.raycastTarget = false;
            _hud.color = Color.white;

            TMP_FontAsset font = ResolveFont(canvas);
            if (font == null)
            {
                _log?.Invoke("No TMP font asset found in the MFD canvas; TGP readouts may not render.");
            }

            _titleText = CreateText("Title", font, TextAlignmentOptions.TopLeft, 17.5f);
            _modeText = CreateText("Mode", font, TextAlignmentOptions.TopLeft, 13.5f);
            _topRightText = CreateText("TopRight", font, TextAlignmentOptions.TopRight, 12.5f);
            _headingText = CreateText("Heading", font, TextAlignmentOptions.Top, 12.5f);
            _statusText = CreateText("Status", font, TextAlignmentOptions.Top, 16f);
            _targetText = CreateText("Target", font, TextAlignmentOptions.BottomLeft, 13.5f);
            _systemText = CreateText("System", font, TextAlignmentOptions.BottomRight, 13.5f);
            _footerText = CreateText("Footer", font, TextAlignmentOptions.Bottom, 10f);

            SetHudTextText(_titleText, "TGP  FLIR");
            SetHudTextText(_modeText, "WHOT  AGC  FULL");
            SetHudTextText(_topRightText, "FOV 12.0  MAG 2.0x\nLVL --  SPN --");
            SetHudTextText(_headingText, "HDG 000");
            SetHudTextText(_statusText, "STANDBY");
            SetHudTextText(_targetText, "TGT  NO TARGET\nRNG  ----\nTRK  ----");
            SetHudTextText(_systemText, "LASER SAFE\nAZ 000  EL +00\nCODE 1688");
            SetHudTextText(_footerText, "Z EXIT  O DECLUTTER");

            ApplyLayout(true);
            _root.SetActive(false);
            return true;
        }

        private static TMP_FontAsset ResolveFont(Canvas canvas)
        {
            TextMeshProUGUI[] texts = canvas.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].font != null)
                {
                    return texts[i].font;
                }
            }
            if (TMP_Settings.defaultFontAsset != null)
            {
                return TMP_Settings.defaultFontAsset;
            }
            return Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
        }

        private HudText CreateText(string name, TMP_FontAsset font, TextAlignmentOptions alignment, float baseSize)
        {
            HudText pair = new HudText();
            // Two offset dark copies give the light HUD colour a readable
            // halo over both dark (white-hot) and bright (black-hot) video.
            pair.ShadowA = CreateTextObject(name + "ShadowA", font, alignment, baseSize, ShadowColor);
            pair.ShadowB = CreateTextObject(name + "ShadowB", font, alignment, baseSize, ShadowColor);
            pair.Main = CreateTextObject(name, font, alignment, baseSize, _primaryColor);
            return pair;
        }

        private TMP_Text CreateTextObject(
            string name,
            TMP_FontAsset font,
            TextAlignmentOptions alignment,
            float baseSize,
            Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = _root.layer;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(_rootRect, false);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
            {
                text.font = font;
            }
            text.fontSize = baseSize;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.richText = false;
            text.raycastTarget = false;
            text.color = color;
            // The MFD pixel font generally ships a single weight. Larger font
            // size is used for hierarchy instead of requesting a missing bold
            // style asset.
            text.fontStyle = FontStyles.Normal;
            text.characterSpacing = 0f;
            text.paragraphSpacing = 0f;
            text.lineSpacing = 4f;
            text.gameObject.SetActive(true);
            return text;
        }

        private static void SetHudTextText(HudText pair, string value)
        {
            if (pair == null)
            {
                return;
            }
            if (pair.Main != null && pair.Main.text != value)
            {
                pair.Main.text = value;
            }
            if (pair.ShadowA != null && pair.ShadowA.text != value)
            {
                pair.ShadowA.text = value;
            }
            if (pair.ShadowB != null && pair.ShadowB.text != value)
            {
                pair.ShadowB.text = value;
            }
        }

        private static void SetHudTextColor(HudText pair, Color value)
        {
            if (pair != null && pair.Main != null && pair.Main.color != value)
            {
                pair.Main.color = value;
            }
        }

        private static void SetHudTextActive(HudText pair, bool active)
        {
            if (pair == null)
            {
                return;
            }
            if (pair.Main != null && pair.Main.gameObject.activeSelf != active)
            {
                pair.Main.gameObject.SetActive(active);
            }
            if (pair.ShadowA != null && pair.ShadowA.gameObject.activeSelf != active)
            {
                pair.ShadowA.gameObject.SetActive(active);
            }
            if (pair.ShadowB != null && pair.ShadowB.gameObject.activeSelf != active)
            {
                pair.ShadowB.gameObject.SetActive(active);
            }
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            rt.localPosition = Vector3.zero;
        }

        /// <summary>
        /// Anchors the page to a UV island of the shared TacScreen RenderTexture.
        /// Anchors are normalised Canvas coordinates: (0,0) bottom-left, (1,1)
        /// top-right. The main MFD is only one island when a cockpit has extra
        /// physical displays sharing the same texture.
        /// </summary>
        /// <summary>
        /// Keeps the TGP page above runtime-created TacScreen/MFDAppManager
        /// elements that may be appended or re-sorted after page creation.
        /// </summary>
        public void EnsureTopMost()
        {
            if (_root == null || _rootRect == null)
            {
                return;
            }
            if (_rootRect.GetSiblingIndex() != _rootRect.parent.childCount - 1)
            {
                _rootRect.SetAsLastSibling();
            }
            if (_overrideCanvas != null &&
                (!_overrideCanvas.overrideSorting || _overrideCanvas.sortingOrder < 30000))
            {
                _overrideCanvas.overrideSorting = true;
                _overrideCanvas.sortingOrder = 30000;
            }
        }

        public void SetRegion(Vector4 region)
        {
            if (_rootRect == null)
            {
                return;
            }
            float uMin = Mathf.Clamp01(Mathf.Min(region.x, region.y));
            float uMax = Mathf.Clamp01(Mathf.Max(region.x, region.y));
            float vMin = Mathf.Clamp01(Mathf.Min(region.z, region.w));
            float vMax = Mathf.Clamp01(Mathf.Max(region.z, region.w));
            if (uMax - uMin < 0.05f || vMax - vMin < 0.05f)
            {
                uMin = 0f;
                uMax = 0.78f;
                vMin = 0f;
                vMax = 1f;
            }
            _rootRect.anchorMin = new Vector2(uMin, vMin);
            _rootRect.anchorMax = new Vector2(uMax, vMax);
            _rootRect.offsetMin = Vector2.zero;
            _rootRect.offsetMax = Vector2.zero;
            _rootRect.pivot = new Vector2(0.5f, 0.5f);
            _rootRect.localScale = Vector3.one;
            _rootRect.localRotation = Quaternion.identity;
            ApplyLayout(true);
        }

        public void SetActive(bool active)
        {
            if (_root == null)
            {
                return;
            }
            if (_root.activeSelf != active)
            {
                _root.SetActive(active);
            }
        }

        public bool IsActive => _root != null && _root.activeSelf;

        public void SetFeed(RenderTexture texture)
        {
            if (_feed != null && _feed.texture != texture)
            {
                _feed.texture = texture;
            }
        }

        public void ApplyTheme(Color primary, Color warn, float hudScale, int declutter)
        {
            _primaryColor = primary;
            _primaryColor.a = 1f;
            _warnColor = warn;
            _warnColor.a = 1f;
            _hudScale = Mathf.Clamp(hudScale, 0.6f, 1.6f);
            _declutter = Mathf.Clamp(declutter, 0, 2);
            if (_hud != null)
            {
                _hud.PrimaryColor = _primaryColor;
                _hud.MarkerColor = _primaryColor;
                _hud.WarnColor = _warnColor;
                _hud.DimColor = new Color(_primaryColor.r, _primaryColor.g, _primaryColor.b, 0.55f);
                _hud.Declutter = _declutter;
            }
            ApplyTextColors();
            ApplyDeclutterVisibility();
            ApplyLayout(false);
        }

        private void ApplyTextColors()
        {
            SetHudTextColor(_titleText, _primaryColor);
            SetHudTextColor(_modeText, Dim(_primaryColor, 0.86f));
            SetHudTextColor(_topRightText, _primaryColor);
            SetHudTextColor(_headingText, _primaryColor);
            SetHudTextColor(_targetText, _primaryColor);
            SetHudTextColor(_systemText, _primaryColor);
            SetHudTextColor(_statusText, _primaryColor);
            SetHudTextColor(_footerText, Dim(_primaryColor, 0.62f));
        }

        private static Color Dim(Color c, float alpha)
        {
            return new Color(c.r, c.g, c.b, c.a * alpha);
        }

        private void ApplyDeclutterVisibility()
        {
            if (_titleText == null)
            {
                return;
            }
            SetHudTextActive(_titleText, true);
            SetHudTextActive(_modeText, _declutter <= 0);
            SetHudTextActive(_topRightText, _declutter <= 1);
            SetHudTextActive(_headingText, _declutter <= 0);
            SetHudTextActive(_statusText, true);
            SetHudTextActive(_targetText, _declutter <= 1);
            SetHudTextActive(_systemText, _declutter <= 1);
            SetHudTextActive(_footerText, _declutter <= 0 && _footerFitsWidth);
        }

        private void ApplyLayout(bool force)
        {
            if (_rootRect == null)
            {
                return;
            }
            Rect rect = _rootRect.rect;
            if (rect.width < 8f || rect.height < 8f)
            {
                return;
            }

            // Reference height is 384 px rather than 512 so the smaller
            // SFB-81 main-MFD island (~588x368) keeps large, legible text.
            float baseScale = Mathf.Clamp(rect.height / 384f, 0.85f, 2.0f);
            float s = baseScale * Mathf.Clamp(_hudScale, 0.6f, 1.6f);
            if (!force && Mathf.Abs(rect.width - _lastWidth) < 0.5f &&
                Mathf.Abs(rect.height - _lastHeight) < 0.5f &&
                Mathf.Abs(s - _layoutScale) < 0.002f)
            {
                return;
            }
            _lastWidth = rect.width;
            _lastHeight = rect.height;
            _layoutScale = s;

            if (_hud != null)
            {
                _hud.LayoutScale = s;
                _hud.Refresh();
            }

            float w = rect.width;
            float h = rect.height;
            float designW = w / Mathf.Max(s, 0.001f);

            bool footerFits = designW >= 520f;
            if (footerFits != _footerFitsWidth)
            {
                _footerFitsWidth = footerFits;
                ApplyDeclutterVisibility();
            }

            // Design-pixel layout at 384 high; both the Darkreach and CI-22
            // islands are about 600 design px wide. Corner blocks are
            // width-capped so the centre heading/tape, status line and
            // compact bottom footer stay clear of each other.
            float topLeftW = Mathf.Clamp(designW * 0.27f, 120f, 165f);
            float topRightW = Mathf.Clamp(designW * 0.30f, 140f, 190f);
            float headingW = Mathf.Clamp(designW * 0.30f, 120f, 190f);
            float statusW = Mathf.Clamp(designW * 0.44f, 180f, 290f);
            float bottomLeftW = Mathf.Clamp(designW * 0.34f, 160f, 214f);
            float bottomRightW = Mathf.Clamp(designW * 0.31f, 140f, 188f);
            float footerW = Mathf.Clamp(designW * 0.42f, 140f, 240f);

            PlaceTopLeft(_titleText, 14f * s, 12f * s, topLeftW * s, 24f * s, 17.5f * s, s);
            PlaceTopLeft(_modeText, 14f * s, 38f * s, topLeftW * s, 18f * s, 13.5f * s, s);
            PlaceTopRight(_topRightText, 14f * s, 12f * s, topRightW * s, 40f * s, 12.5f * s, s);
            PlaceTopCenter(_headingText, 0f, 9f * s, headingW * s, 18f * s, 12.5f * s, s);
            PlaceTopCenter(_statusText, 0f, 60f * s, statusW * s, 24f * s, 16f * s, s);
            PlaceBottomLeft(_targetText, 14f * s, 10f * s, bottomLeftW * s, 64f * s, 13.5f * s, s);
            PlaceBottomRight(_systemText, 14f * s, 10f * s, bottomRightW * s, 64f * s, 13.5f * s, s);
            PlaceBottomCenter(_footerText, 0f, 7f * s, footerW * s, 15f * s, 10f * s, s);
        }

        private static void SyncShadowPair(HudText pair, TMP_Text main, float offset)
        {
            if (pair == null || main == null)
            {
                return;
            }
            SyncShadow(pair.ShadowA, main, offset, -offset);
            SyncShadow(pair.ShadowB, main, -offset, offset);
        }

        private static void SyncShadow(TMP_Text shadow, TMP_Text main, float dx, float dy)
        {
            if (shadow == null || main == null)
            {
                return;
            }
            RectTransform src = main.rectTransform;
            RectTransform dst = shadow.rectTransform;
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.sizeDelta = src.sizeDelta;
            dst.anchoredPosition = src.anchoredPosition + new Vector2(dx, dy);
            shadow.fontSize = main.fontSize;
        }

        private static void PlaceTopLeft(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        private static void PlaceTopRight(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-x, -y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        private static void PlaceTopCenter(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        private static void PlaceBottomLeft(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        private static void PlaceBottomRight(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-x, y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        private static void PlaceBottomCenter(HudText pair, float x, float y, float width, float height, float fontSize, float scale)
        {
            if (pair == null || pair.Main == null) return;
            TMP_Text text = pair.Main;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(width, height);
            text.fontSize = Mathf.Max(fontSize, 6f);
            SyncShadowPair(pair, text, 1.3f * scale);
        }

        public void UpdateLayout()
        {
            ApplyLayout(false);
        }

        public void SetReadouts(string modeLine, string topRight, string heading,
            string targetBlock, string systemBlock, string footer)
        {
            SetHudTextText(_modeText, modeLine);
            SetHudTextText(_topRightText, topRight);
            SetHudTextText(_headingText, heading);
            SetHudTextText(_targetText, targetBlock);
            SetHudTextText(_systemText, systemBlock);
            SetHudTextText(_footerText, footer ?? string.Empty);
        }

        public void SetStatus(string text, Color color)
        {
            if (_statusText == null || _statusText.Main == null)
            {
                return;
            }
            SetHudTextText(_statusText, text);
            color.a = 1f;
            SetHudTextColor(_statusText, color);
        }

        public void SetHud(
            bool showReticle,
            float headingDeg,
            bool hasGate,
            Vector2 gateViewport,
            float gateRadiusNorm,
            bool trackLive,
            bool trackLost,
            bool lasing,
            bool startup,
            bool hasLasedMarker,
            Vector2 lasedViewport,
            bool lasedIsCurrent)
        {
            if (_hud == null)
            {
                return;
            }
            _hud.ShowReticle = showReticle;
            _hud.HeadingDeg = headingDeg;
            _hud.HasTrackGate = hasGate;
            _hud.TrackGateViewport = gateViewport;
            _hud.TrackGateRadiusNorm = gateRadiusNorm;
            _hud.TrackLive = trackLive;
            _hud.TrackLost = trackLost;
            _hud.Lasing = lasing;
            _hud.Startup = startup;
            _hud.HasLasedMarker = hasLasedMarker;
            _hud.LasedViewport = lasedViewport;
            _hud.LasedIsCurrent = lasedIsCurrent;
            _hud.Refresh();
        }

        public void Destroy()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
                _rootRect = null;
                _feed = null;
                _hud = null;
            }
        }
    }
}
