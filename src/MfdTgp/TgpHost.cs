using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MfdTgp
{
    /// <summary>
    /// One host per local aircraft cockpit MFD. Owns the injected page, pod
    /// camera state, target state and laser bridge, and is driven by the
    /// plugin's Update loop.
    /// </summary>
    internal sealed class TgpHost
    {
        private static readonly FieldInfo TacCanvasField =
            typeof(TacScreen).GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo TacRenderTextureField =
            typeof(TacScreen).GetField("renderTexture", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo LaserRangeField =
            typeof(LaserDesignator).GetField("range", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo LaserTargetListField =
            typeof(LaserDesignator).GetField("targetList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly TgpMfdPlugin _plugin;
        private readonly TgpConfig _config;
        private readonly Action<string> _log;
        private readonly TacScreen _tacScreen;
        private readonly Aircraft _aircraft;
        private readonly Cockpit _cockpit;
        private readonly Canvas _canvas;
        private Vector4 _mainRegion;
        private MfdScreenResolution _screenResolution;
        private int _candidateIndex;
        private float _nextScreenCheck;
        private readonly TgpMfdPage _page;
        private readonly TgpRenderStack _renderStack;
        private readonly TgpGimbal _gimbal = new TgpGimbal();
        private readonly PodTargetState _targetState = new PodTargetState();
        private readonly MfdTgpInput _input;

        private bool _active;
        private bool _disposed;
        private float _startupStart;
        private float _nextFeedTime;
        private float _nextTextUpdate;
        private TgpPolarity _polarity;
        private bool _autoLevel = true;
        private int _declutter;
        private bool _laserOverrideActive;
        private Unit _laserOverrideTarget;
        private LaserDesignator _laserOverrideDesignator;
        private List<Unit> _laserOriginalTargetList;
        private List<Unit> _laserOverrideList;
        private float _laserOverrideStartTime;
        private bool _laserValid;
        private bool _currentTargetLased;
        private bool _lasedTargetValid;
        private Unit _lasedTargetUnit;
        private bool _lasedTargetIsCurrent;
        private bool _lasedTargetFromOverride;
        private string _laserReason = "SAFE";
        private bool _themeInitialized;
        private Color _themeColor;
        private Color _themeWarn;
        private float _themeScale = -1f;
        private int _themeDeclutter = -1;
        private int _lastFeedHeight;
        private float _lastAspect = -1f;
        private RenderTexture _lastFeedTexture;

        private readonly StringBuilder _sb = new StringBuilder(192);

        public bool IsActive => _active && !_disposed && IsAlive;
        public Aircraft Aircraft => _aircraft;
        public bool IsAlive =>
            !_disposed &&
            _aircraft != null &&
            _tacScreen != null &&
            _page != null &&
            _page.IsValid;

        public TgpHost(TgpMfdPlugin plugin, TacScreen tacScreen, Aircraft aircraft, Cockpit cockpit, TgpConfig config, Action<string> log)
        {
            _plugin = plugin;
            _tacScreen = tacScreen;
            _aircraft = aircraft;
            _cockpit = cockpit;
            _config = config;
            _log = log;
            _input = new MfdTgpInput(config);

            _canvas = ResolveCanvas(tacScreen);
            if (_canvas == null)
            {
                throw new InvalidOperationException("TacScreen has no Canvas to host the TGP page.");
            }

            _screenResolution = MfdScreenRegions.Resolve(
                _aircraft,
                _tacScreen,
                _canvas,
                _cockpit,
                config,
                plugin.UvProbeShader,
                log);
            _mainRegion = _screenResolution.Region;
            _page = TgpMfdPage.Create(_canvas, log);
            if (_page == null)
            {
                throw new InvalidOperationException("Could not create the MFD TGP page.");
            }
            _page.SetRegion(_mainRegion);

            _renderStack = new TgpRenderStack(log, config);
            if (!_renderStack.Initialize(
                    plugin.CompositeShader,
                    plugin.MaskShader,
                    plugin.MeterShader,
                    plugin.DepthCopyShader,
                    plugin.DepthPrefillShader,
                    plugin.PlumeShader,
                    plugin.ThermalBlurShader))
            {
                _page.Destroy();
                throw new InvalidOperationException("Could not initialise TGP shaders/camera.");
            }

            _polarity = config.DefaultPolarity.Value;
            _autoLevel = config.AutoLevel.Value;
            log?.Invoke("Hosting MFD TGP on " + _aircraft.unitName + " (" + tacScreen.name + ").");
        }

        private static Canvas ResolveCanvas(TacScreen tacScreen)
        {
            try
            {
                Canvas c = TacCanvasField != null ? TacCanvasField.GetValue(tacScreen) as Canvas : null;
                if (c != null)
                {
                    return c;
                }
            }
            catch
            {
            }

            Canvas[] canvases = tacScreen.GetComponentsInChildren<Canvas>(true);
            Canvas fallback = null;
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null || c.renderMode == RenderMode.WorldSpace)
                {
                    continue;
                }
                if (c.isRootCanvas || fallback == null)
                {
                    fallback = c;
                    if (c.isRootCanvas)
                    {
                        break;
                    }
                }
            }
            return fallback != null ? fallback : tacScreen.GetComponentInChildren<Canvas>(true);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed || !IsAlive)
            {
                return;
            }

            bool inputAllowed = InputAllowed();
            bool cockpit = IsCockpitState();
            bool canToggle = inputAllowed && cockpit;
            if (canToggle && _input.TogglePressed)
            {
                if (_active)
                {
                    Deactivate();
                }
                else
                {
                    Activate();
                }
            }

            if (!_active)
            {
                return;
            }

            bool visible = cockpit && inputAllowed;
            if (!visible)
            {
                // Keep the page state and last frame, but stop rendering and
                // ignore controls while the player is in an external view or
                // a text field.
                if (_renderStack != null)
                {
                    _renderStack.Deactivate();
                }
                return;
            }

            if (_page == null || !_page.IsValid)
            {
                return;
            }

            Step(deltaTime);
        }

        private bool InputAllowed()
        {
            if (BootHandler.IsBooting)
            {
                return false;
            }
            if (InputFieldChecker.InsideInputField)
            {
                return false;
            }
            if (DynamicMap.mapMaximized)
            {
                return false;
            }
            return true;
        }

        private static bool IsCockpitState()
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || csm.currentState == null || csm.cockpitState == null)
            {
                return true;
            }
            return csm.currentState == csm.cockpitState;
        }

        private void Activate()
        {
            _active = true;
            _startupStart = Time.unscaledTime;
            _nextFeedTime = 0f;
            _nextTextUpdate = 0f;
            _polarity = _config.DefaultPolarity.Value;
            _autoLevel = _config.AutoLevel.Value;
            _declutter = 0;
            _laserOverrideActive = false;
            _laserValid = false;
            _laserReason = "SAFE";
            _lasedTargetValid = false;
            _lasedTargetUnit = null;
            _currentTargetLased = false;
            _lasedTargetIsCurrent = false;
            _lasedTargetFromOverride = false;
            RestoreLaserOverride();
            _targetState.Reset();
            if (_renderStack != null)
            {
                _renderStack.ResetExposure();
            }

            float defaultFov = ResolveDefaultFov();
            _gimbal.Reset(_aircraft, defaultFov);
            _gimbal.SetBoresight(_aircraft, defaultFov);
            _page.SetActive(true);
            _themeInitialized = false;
            ApplyPageThemeIfNeeded();
            _page.SetStatus("STANDBY", _config.PrimaryColor());

            if (_aircraft != null && _aircraft.targetCam != null)
            {
                try
                {
                    _aircraft.targetCam.CancelTarget();
                }
                catch
                {
                }
            }

            _plugin.NotifyTargetCamStateChanged();
            _log?.Invoke("TGP page ON (" + _aircraft.unitName + ").");
        }

        private void Deactivate()
        {
            if (!_active)
            {
                return;
            }

            _active = false;
            RestoreLaserOverride();
            _targetState.Reset();
            _gimbal.SetBoresight(_aircraft, ResolveDefaultFov());
            if (_renderStack != null)
            {
                _renderStack.Deactivate();
            }
            if (_page != null)
            {
                _page.SetActive(false);
                _page.SetFeed(null);
            }
            _lastFeedTexture = null;
            _plugin.NotifyTargetCamStateChanged();
            _log?.Invoke("TGP page OFF.");
        }

        private float ResolveDefaultFov()
        {
            float min = _config.MinFov.Value;
            float max = _config.MaxFov.Value;
            return Mathf.Clamp(_config.DefaultFov.Value, min, max);
        }

        private void HandleCalibrationInput()
        {
            if (_input.CalibrateResetPressed)
            {
                ResetScreenCalibration();
                return;
            }
            if (_input.CalibrateCyclePressed)
            {
                CycleScreenCandidate();
            }
        }

        private void CycleScreenCandidate()
        {
            if (_screenResolution == null || _page == null)
            {
                return;
            }
            int count = _screenResolution.Candidates.Count;
            if (count <= 1)
            {
                _log?.Invoke("MFD calibration: no alternate screen islands detected" +
                             (string.IsNullOrEmpty(_screenResolution.OverrideKey)
                                 ? " (clear Main Screen Region to allow automatic detection)."
                                 : " for " + _screenResolution.OverrideKey + "."));
                return;
            }
            _candidateIndex = (_candidateIndex + 1) % count;
            Vector4 region = MfdScreenRegions.CycleCandidate(_screenResolution, _candidateIndex, _log);
            _screenResolution.Region = region;
            _mainRegion = region;
            _page.SetRegion(region);
            string label = _candidateIndex < _screenResolution.CandidateLabels.Count
                ? _screenResolution.CandidateLabels[_candidateIndex]
                : "candidate " + (_candidateIndex + 1);
            if (!string.IsNullOrEmpty(_screenResolution.OverrideKey))
            {
                MfdScreenRegionStore.Save(_screenResolution.OverrideKey, region, _log);
            }
            _log?.Invoke("MFD calibration: selected " + label + " [" +
                         region.x.ToString("0.0000") + "," + region.y.ToString("0.0000") + "," +
                         region.z.ToString("0.0000") + "," + region.w.ToString("0.0000") + "]" +
                         (_screenResolution.OverrideKey.Length > 0
                             ? " saved for " + _screenResolution.OverrideKey
                             : " (global config override active)"));
        }

        private void ResetScreenCalibration()
        {
            if (_screenResolution != null && !string.IsNullOrEmpty(_screenResolution.OverrideKey))
            {
                MfdScreenRegionStore.Remove(_screenResolution.OverrideKey, _log);
            }
            _screenResolution = MfdScreenRegions.Resolve(
                _aircraft,
                _tacScreen,
                _canvas,
                _cockpit,
                _config,
                _plugin != null ? _plugin.UvProbeShader : null,
                _log);
            _mainRegion = _screenResolution.Region;
            _candidateIndex = 0;
            _page.SetRegion(_mainRegion);
            _nextScreenCheck = Time.unscaledTime + 3f;
            _log?.Invoke("MFD calibration reset: using automatic region " +
                         _mainRegion.x.ToString("0.0000") + "," + _mainRegion.y.ToString("0.0000") + "," +
                         _mainRegion.z.ToString("0.0000") + "," + _mainRegion.w.ToString("0.0000") +
                         " (" + _screenResolution.Method + ").");
        }

        private void RefreshScreenRegionIfNeeded()
        {
            if (Time.unscaledTime < _nextScreenCheck || _screenResolution == null)
            {
                return;
            }
            _nextScreenCheck = Time.unscaledTime + 3f;
            MfdScreenResolution refreshed = MfdScreenRegions.Resolve(
                _aircraft,
                _tacScreen,
                _canvas,
                _cockpit,
                _config,
                _plugin != null ? _plugin.UvProbeShader : null,
                null);
            bool sameKey = string.Equals(
                refreshed.OverrideKey,
                _screenResolution.OverrideKey,
                StringComparison.OrdinalIgnoreCase);
            if (sameKey && NearlySame(refreshed.Region, _mainRegion))
            {
                return;
            }
            _screenResolution = refreshed;
            _mainRegion = refreshed.Region;
            _candidateIndex = 0;
            _page.SetRegion(_mainRegion);
            _log?.Invoke("MFD screen region changed: using [" +
                         _mainRegion.x.ToString("0.0000") + "," + _mainRegion.y.ToString("0.0000") + "," +
                         _mainRegion.z.ToString("0.0000") + "," + _mainRegion.w.ToString("0.0000") +
                         "] (" + refreshed.Method + ", mesh='" + refreshed.MeshName + "').");
        }

        private static bool NearlySame(Vector4 a, Vector4 b)
        {
            return Mathf.Abs(a.x - b.x) < 0.001f &&
                   Mathf.Abs(a.y - b.y) < 0.001f &&
                   Mathf.Abs(a.z - b.z) < 0.001f &&
                   Mathf.Abs(a.w - b.w) < 0.001f;
        }

        private void Step(float deltaTime)
        {
            deltaTime = Mathf.Clamp(deltaTime, 0.0001f, 0.1f);

            HandleCalibrationInput();
            RefreshScreenRegionIfNeeded();
            if (_page != null)
            {
                _page.EnsureTopMost();
            }

            // Controls are edge-triggered so one tap is one step.
            if (_input.FovInPressed)
            {
                float f = Mathf.Clamp(_config.FovStepFactor.Value, 0.5f, 0.95f);
                _gimbal.SetFovTarget(Mathf.Clamp(_gimbal.FovTarget * f, _config.MinFov.Value, _config.MaxFov.Value));
            }
            if (_input.FovOutPressed)
            {
                float f = Mathf.Clamp(_config.FovStepFactor.Value, 0.5f, 0.95f);
                _gimbal.SetFovTarget(Mathf.Clamp(_gimbal.FovTarget / f, _config.MinFov.Value, _config.MaxFov.Value));
            }
            if (_input.PolarityPressed)
            {
                _polarity = _polarity == TgpPolarity.WhiteHot ? TgpPolarity.BlackHot : TgpPolarity.WhiteHot;
            }
            if (_input.AgcPressed)
            {
                _autoLevel = !_autoLevel;
            }
            if (!_autoLevel && _renderStack != null)
            {
                // Manual mode: level keys trim exposure in EV; span keys trim
                // contrast around the configured FLIR contrast.
                if (_input.LevelDownPressed) _renderStack.AdjustManualExposure(-0.25f);
                if (_input.LevelUpPressed) _renderStack.AdjustManualExposure(0.25f);
                if (_input.SpanNarrowPressed) _renderStack.AdjustManualContrast(0.92f);
                if (_input.SpanWidePressed) _renderStack.AdjustManualContrast(1.08f);
            }
            if (_input.AcquirePressed)
            {
                if (_targetState.TargetCount > 0)
                {
                    _targetState.CyclePrimary();
                }
            }
            if (_input.BreakLockPressed)
            {
                _targetState.ReleaseLock();
                RestoreLaserOverride();
            }
            if (_input.BoresightPressed)
            {
                _targetState.ReleaseLock();
                RestoreLaserOverride();
                float defaultFov = ResolveDefaultFov();
                _gimbal.SetBoresight(_aircraft, defaultFov);
                _gimbal.SetFovTarget(defaultFov);
            }
            if (_input.DeclutterPressed)
            {
                _declutter = (_declutter + 1) % 3;
            }
            if (_input.LaserPressed)
            {
                HandleLaserKey();
            }

            Vector2 slew = _input.GetSlew();

            // Explicit target-list/manual state only; the gimbal then tracks
            // the selected target or follows manual slew.
            _targetState.Update(_aircraft, _gimbal.Position);

            TgpGimbalSettings gimbalSettings = new TgpGimbalSettings
            {
                SlewRate = _config.SlewRate.Value,
                TrackRate = _config.TrackRate.Value,
                TrackLead = _config.TrackLead.Value,
                TrackSmoothing = _config.TrackSmoothing.Value,
                AzimuthLimit = _config.GimbalAzimuthLimit.Value,
                ElevationMin = _config.GimbalElevationMin.Value,
                ElevationMax = _config.GimbalElevationMax.Value,
                FovSmoothing = _config.FovSmoothing.Value,
                MountOffset = _config.MountOffset.Value
            };
            _gimbal.Update(_aircraft, _targetState, slew, deltaTime, gimbalSettings);

            UpdateLaserDesignation();

            float startupDuration = Mathf.Max(_config.StartupDuration.Value, 0.001f);
            float startupProgress = Mathf.Clamp01((Time.unscaledTime - _startupStart) / startupDuration);
            bool starting = startupProgress < 0.999f;
            float feedRate = Mathf.Clamp(_config.FeedRate.Value, 5f, 60f);
            bool refresh = Time.unscaledTime >= _nextFeedTime;
            if (refresh)
            {
                _nextFeedTime = Time.unscaledTime + 1f / feedRate;
            }

            float aspect = ResolveAspect();
            int feedHeight = Mathf.Clamp(_config.FeedHeight.Value, 192, 1024);
            TgpFlirParams flir = BuildFlirParams(startupProgress);
            ThermalGlowSettings thermal = BuildThermalSettings();

            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            Camera mainCamera = csm != null ? csm.mainCamera : null;
            _renderStack.Prepare(
                _aircraft,
                mainCamera,
                true,
                refresh,
                deltaTime,
                flir,
                _gimbal.Position,
                _gimbal.Rotation,
                _gimbal.FieldOfView,
                feedHeight,
                aspect,
                thermal);

            if (_renderStack.DisplayTexture != null && !ReferenceEquals(_lastFeedTexture, _renderStack.DisplayTexture))
            {
                _lastFeedTexture = _renderStack.DisplayTexture;
                _page.SetFeed(_lastFeedTexture);
            }
            if (_lastFeedHeight != feedHeight || Mathf.Abs(_lastAspect - aspect) > 0.001f)
            {
                _lastFeedHeight = feedHeight;
                _lastAspect = aspect;
            }

            // Page theme/layout can change if the settings file is edited.
            ApplyPageThemeIfNeeded();
            _page.UpdateLayout();

            UpdateHud(starting, startupProgress);
        }

        private void ApplyPageThemeIfNeeded()
        {
            if (_page == null || !_page.IsValid)
            {
                return;
            }
            Color color = _config.PrimaryColor();
            Color warn = _config.WarnColor.Value;
            warn.a = 1f;
            float scale = Mathf.Clamp(_config.HudScale.Value, 0.6f, 1.6f);
            if (_themeInitialized &&
                _themeColor == color &&
                _themeWarn == warn &&
                Mathf.Abs(_themeScale - scale) < 0.001f &&
                _themeDeclutter == _declutter)
            {
                return;
            }
            _themeInitialized = true;
            _themeColor = color;
            _themeWarn = warn;
            _themeScale = scale;
            _themeDeclutter = _declutter;
            _page.ApplyTheme(color, warn, scale, _declutter);
        }

        private float ResolveAspect()
        {
            try
            {
                RenderTexture rt = TacRenderTextureField != null
                    ? TacRenderTextureField.GetValue(_tacScreen) as RenderTexture
                    : null;
                if (rt != null && rt.height > 0)
                {
                    float uSpan = Mathf.Max(Mathf.Abs(_mainRegion.y - _mainRegion.x), 0.05f);
                    float vSpan = Mathf.Max(Mathf.Abs(_mainRegion.w - _mainRegion.z), 0.05f);
                    return (rt.width * uSpan) / (rt.height * vSpan);
                }
            }
            catch
            {
            }
            if (_page != null && _page.IsValid)
            {
                Rect r = _page.Rect.rect;
                if (r.height > 8f)
                {
                    return r.width / r.height;
                }
            }
            return 16f / 9f;
        }

        private TgpFlirParams BuildFlirParams(float startupProgress)
        {
            return new TgpFlirParams
            {
                AutoLevel = _autoLevel,
                Polarity = _polarity == TgpPolarity.BlackHot ? 1f : 0f,
                Gain = _config.Gain.Value,
                Contrast = _config.Contrast.Value,
                Brightness = _config.Brightness.Value,
                Gamma = _config.Gamma.Value,
                HighlightHeadroom = _config.HighlightHeadroom.Value,
                WhiteClipKnee = _config.WhiteClipKnee.Value,
                Noise = _config.Noise.Value,
                Scanlines = _config.Scanlines.Value,
                Flicker = _config.Flicker.Value,
                NoiseReduction = _config.NoiseReduction.Value,
                DigitalBlur = _config.DigitalBlur.Value,
                Halation = _config.Halation.Value,
                Vignette = _config.Vignette.Value,
                BlackLevel = _config.BlackLevel.Value,
                StartupProgress = startupProgress,
                Zoom = Mathf.Max(1f, _config.MaxFov.Value / Mathf.Max(_gimbal.FieldOfView, 0.2f)),
                ThermalEnabled = _config.ThermalGlow.Value,
                ThermalIntensity = _config.ThermalIntensity.Value,
                ThermalMaskGlow = _config.ThermalMaskGlow.Value,
                ThermalGlowStrength = _config.ThermalGlowStrength.Value,
                ThermalHeatOpacity = _config.ThermalHeatOpacity.Value,
                ThermalRadiusScale = _config.ThermalRadiusScale.Value,
                ThermalSoftness = _config.ThermalSoftness.Value,
                ThermalMaskFeather = _config.ThermalMaskFeather.Value,
                ThermalMaskFlipY = _config.ThermalMaskFlipY.Value,
                SkyLevelBHot = _config.SkyLevelBHot.Value,
                EnvironmentEnabled = _config.EnvironmentModel.Value,
                CloudShadows = _config.CloudShadows.Value,
                CloudCooling = _config.CloudCooling.Value,
                EnvironmentStrength = _config.EnvironmentStrength.Value,
                PlumeEnabled = _config.PlumeEnabled.Value,
                PlumeOpacity = _config.PlumeOpacity.Value,
                PlumeLength = _config.PlumeLength.Value,
                PlumeWidth = _config.PlumeWidth.Value,
                MissilePlumeLength = _config.MissilePlumeLength.Value,
                MissilePlumeWidth = _config.MissilePlumeWidth.Value,
                PlumeTurbulence = _config.PlumeTurbulence.Value,
                PlumeMaxRange = _config.PlumeMaxRange.Value,
                ThermalBodyResolutionScale = _config.ThermalBodyResolutionScale.Value,
                GroundMinimumIntensity = _config.GroundMinimumIntensity.Value
            };
        }

        private ThermalGlowSettings BuildThermalSettings()
        {
            return new ThermalGlowSettings
            {
                Enabled = _config.ThermalGlow.Value,
                Intensity = _config.ThermalIntensity.Value,
                Color = Color.white,
                RadiusScale = _config.ThermalRadiusScale.Value,
                Softness = _config.ThermalSoftness.Value,
                MaxSources = 24,
                MaxRange = 30000f,
                UpdateRate = 4f,
                RequireLineOfSight = true,
                Aircraft = true,
                GroundVehicles = true,
                Ships = true,
                IncludeFlares = true,
                IncludeExplosions = true,
                AircraftBodyGlow = 0.15f,
                GroundBodyGlow = 0.6f,
                ShipBodyGlow = 0.8f,
                GroundStrength = 1f,
                ShipStrength = 1f,
                GroundIdleHeat = 1f,
                GroundMovingHeat = 7f,
                GroundFiringHeat = 2.5f,
                ShipIdleHeat = 1.2f,
                ShipThrottleHeat = 5f,
                MuzzleHeat = 2f,
                BurningHeat = 10f,
                FlareHeat = 12f,
                FlareRadius = 3f,
                FiringHeatBuildRate = 4f,
                FiringHeatCoolRate = 1.5f,
                ExplosionHeat = 12f,
                ExplosionRadiusScale = 0.35f,
                ExplosionDuration = 2.5f,
                ThermalContours = false,
                ThermalContourColor = Color.white,
                ThermalContourOpacity = 0f,
                ThermalContourBands = 1,
                ThermalContourThickness = 0.05f
            };
        }

        private void HandleLaserKey()
        {
            LaserDesignator designator = _aircraft != null ? _aircraft.GetLaserDesignator() : null;
            if (designator == null)
            {
                RestoreLaserOverride();
                _laserReason = "NO DESIGNATOR";
                return;
            }

            Unit selected = _targetState.HasTarget && _targetState.Live
                ? _targetState.Target
                : null;
            if (selected == null)
            {
                if (_laserOverrideActive)
                {
                    RestoreLaserOverride();
                    _laserReason = "SAFE";
                }
                else
                {
                    _laserReason = "NO TARGET";
                }
                return;
            }

            if (_laserOverrideActive &&
                ReferenceEquals(_laserOverrideDesignator, designator) &&
                ReferenceEquals(_laserOverrideTarget, selected))
            {
                // Toggle the TGP target override off and let the aircraft's
                // own designator return to its normal target-list lasing.
                RestoreLaserOverride();
                _laserReason = "SAFE";
                return;
            }

            if (IsDesignatorLasing(designator, selected))
            {
                if (_laserOverrideActive &&
                    !ReferenceEquals(_laserOverrideTarget, selected))
                {
                    ApplyLaserOverride(designator, selected);
                }
                _laserReason = "LASING";
                return;
            }

            string reason;
            if (!ValidateDesignatorTarget(designator, selected, out reason))
            {
                _laserReason = reason;
                return;
            }

            ApplyLaserOverride(designator, selected);
        }

        private void UpdateLaserDesignation()
        {
            LaserDesignator designator = _aircraft != null
                ? _aircraft.GetLaserDesignator()
                : null;
            if (designator == null)
            {
                if (_laserOverrideActive)
                {
                    RestoreLaserOverride();
                }
                _laserValid = false;
                _currentTargetLased = false;
                _lasedTargetValid = false;
                _lasedTargetUnit = null;
                _lasedTargetIsCurrent = false;
                _lasedTargetFromOverride = false;
                _laserReason = "NO DESIGNATOR";
                return;
            }

            if (_laserOverrideActive)
            {
                if (!ReferenceEquals(_laserOverrideDesignator, designator))
                {
                    RestoreLaserOverride();
                }
                else if (_laserOverrideTarget == null ||
                         _laserOverrideTarget.disabled ||
                         !_laserOverrideTarget.gameObject.activeInHierarchy)
                {
                    RestoreLaserOverride();
                    _laserReason = "NO TARGET";
                }
            }

            Unit current = _targetState.HasTarget && _targetState.Live
                ? _targetState.Target
                : null;
            List<Unit> lased = null;
            try
            {
                lased = designator.GetLasedTargets();
            }
            catch
            {
                lased = null;
            }

            Unit chosen = null;
            bool currentLased = false;
            if (lased != null)
            {
                for (int i = 0; i < lased.Count; i++)
                {
                    Unit unit = lased[i];
                    if (unit == null || unit.disabled || !unit.gameObject.activeInHierarchy)
                    {
                        continue;
                    }
                    if (current != null && ReferenceEquals(unit, current))
                    {
                        currentLased = true;
                        chosen = unit;
                        break;
                    }
                    if (chosen == null)
                    {
                        chosen = unit;
                    }
                }
            }

            if (currentLased && chosen == null)
            {
                chosen = current;
            }
            _currentTargetLased = currentLased;
            _laserValid = currentLased;
            _lasedTargetValid = chosen != null;
            _lasedTargetUnit = chosen;
            _lasedTargetIsCurrent = chosen != null && current != null &&
                                    ReferenceEquals(chosen, current);
            _lasedTargetFromOverride = chosen != null && _laserOverrideActive &&
                                       ReferenceEquals(chosen, _laserOverrideTarget);

            if (currentLased)
            {
                _laserReason = _lasedTargetFromOverride ? "LASING TGP" : "LASING";
            }
            else if (_laserOverrideActive)
            {
                _laserReason = Time.unscaledTime - _laserOverrideStartTime < 0.65f
                    ? "SWITCHING"
                    : "NO LOCK";
            }
            else if (chosen != null)
            {
                _laserReason = "GAME LASE";
            }
            else
            {
                _laserReason = "SAFE";
            }
        }

        private static bool IsDesignatorLasing(LaserDesignator designator, Unit unit)
        {
            if (designator == null || unit == null)
            {
                return false;
            }
            try
            {
                List<Unit> lased = designator.GetLasedTargets();
                if (lased == null)
                {
                    return false;
                }
                for (int i = 0; i < lased.Count; i++)
                {
                    if (ReferenceEquals(lased[i], unit))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private bool ValidateDesignatorTarget(
            LaserDesignator designator,
            Unit target,
            out string reason)
        {
            reason = "SAFE";
            if (designator == null || target == null || target.disabled ||
                !target.gameObject.activeInHierarchy)
            {
                reason = "NO TARGET";
                return false;
            }

            float range = 8000f;
            try
            {
                if (LaserRangeField != null)
                {
                    float r = (float)LaserRangeField.GetValue(designator);
                    if (r > 1f)
                    {
                        range = r;
                    }
                }
            }
            catch
            {
            }

            Vector3 origin = designator.transform != null
                ? designator.transform.position
                : _gimbal.Position;
            if (Vector3.Distance(origin, target.transform.position) > range)
            {
                reason = "OUT OF RANGE";
                return false;
            }

            bool los;
            try
            {
                los = target.LineOfSight(origin, 1000f);
            }
            catch
            {
                los = false;
            }
            if (!los)
            {
                reason = "NO LOS";
                return false;
            }

            FactionHQ hq = _aircraft != null ? _aircraft.NetworkHQ : null;
            if (hq == null)
            {
                reason = "NO HQ";
                return false;
            }
            try
            {
                if (!hq.IsTargetPositionAccurate(target, 100f))
                {
                    reason = "NO TRACK";
                    return false;
                }
            }
            catch
            {
            }
            return true;
        }

        private void ApplyLaserOverride(LaserDesignator designator, Unit target)
        {
            if (designator == null || target == null || LaserTargetListField == null)
            {
                _laserReason = "NO BRIDGE";
                return;
            }

            if (_laserOverrideActive &&
                !ReferenceEquals(_laserOverrideDesignator, designator))
            {
                RestoreLaserOverride();
            }

            if (!_laserOverrideActive || _laserOriginalTargetList == null)
            {
                try
                {
                    _laserOriginalTargetList =
                        LaserTargetListField.GetValue(designator) as List<Unit>;
                }
                catch
                {
                    _laserOriginalTargetList = null;
                }
                if (_laserOriginalTargetList == null)
                {
                    _laserReason = "NO BRIDGE";
                    return;
                }
            }

            _laserOverrideList = new List<Unit>(1) { target };
            try
            {
                LaserTargetListField.SetValue(designator, _laserOverrideList);
            }
            catch
            {
                _laserReason = "NO BRIDGE";
                _laserOverrideActive = false;
                _laserOverrideTarget = null;
                _laserOverrideDesignator = null;
                _laserOverrideList = null;
                return;
            }

            _laserOverrideDesignator = designator;
            _laserOverrideTarget = target;
            _laserOverrideActive = true;
            _laserOverrideStartTime = Time.unscaledTime;
            _laserReason = "DESIGNATING";
            _log?.Invoke("TGP laser: redirecting base designator to '" +
                         (!string.IsNullOrEmpty(target.unitName) ? target.unitName : target.name) +
                         "' (previous target released by the game's designator loop).");
        }

        private void RestoreLaserOverride()
        {
            if (_laserOverrideActive && _laserOverrideDesignator != null &&
                _laserOriginalTargetList != null && LaserTargetListField != null)
            {
                try
                {
                    object current = LaserTargetListField.GetValue(_laserOverrideDesignator);
                    if (ReferenceEquals(current, _laserOverrideList) || current == null)
                    {
                        LaserTargetListField.SetValue(_laserOverrideDesignator, _laserOriginalTargetList);
                    }
                }
                catch
                {
                }
            }
            _laserOverrideActive = false;
            _laserOverrideTarget = null;
            _laserOverrideDesignator = null;
            _laserOriginalTargetList = null;
            _laserOverrideList = null;
            _laserOverrideStartTime = 0f;
        }
        private void UpdateHud(bool starting, float startupProgress)
        {
            if (_page == null || !_page.IsValid)
            {
                return;
            }

            float fov = _gimbal.FieldOfView;
            float heading = _gimbal.Rotation.eulerAngles.y;
            bool hasTarget = _targetState.HasTarget;
            bool live = _targetState.Live;
            bool lost = _targetState.Lost;

            Vector2 gateVp = new Vector2(0.5f, 0.5f);
            float gateRadius = 0.035f;
            Camera cam = _renderStack.Camera;
            if (hasTarget && cam != null)
            {
                Vector3 vp = cam.WorldToViewportPoint(_targetState.Position);
                gateVp = new Vector2(
                    Mathf.Clamp(vp.x, 0.04f, 0.96f),
                    Mathf.Clamp(vp.y, 0.06f, 0.94f));
                float range = Mathf.Max(Vector3.Distance(_gimbal.Position, _targetState.Position), 1f);
                float halfTan = Mathf.Tan(Mathf.Clamp(fov, 0.3f, 80f) * 0.5f * Mathf.Deg2Rad);
                gateRadius = Mathf.Clamp((_targetState.Radius / range) / (2f * Mathf.Max(halfTan, 0.0001f)), 0.012f, 0.30f);
            }

            Vector2 lasedVp = gateVp;
            bool showLased = false;
            if (_lasedTargetValid && _lasedTargetUnit != null && cam != null)
            {
                Vector3 sourcePos = _lasedTargetIsCurrent && hasTarget
                    ? _targetState.Position
                    : _lasedTargetUnit.transform.position;
                Vector3 vp = cam.WorldToViewportPoint(sourcePos);
                if (vp.z > 0f && vp.x >= -0.1f && vp.x <= 1.1f &&
                    vp.y >= -0.1f && vp.y <= 1.1f)
                {
                    lasedVp = new Vector2(
                        Mathf.Clamp(vp.x, 0.04f, 0.96f),
                        Mathf.Clamp(vp.y, 0.06f, 0.94f));
                    showLased = true;
                }
            }

            _page.SetHud(
                !starting,
                heading,
                hasTarget,
                gateVp,
                gateRadius,
                live,
                lost,
                _currentTargetLased,
                starting,
                showLased,
                lasedVp,
                _lasedTargetIsCurrent);

            // Readouts at 10 Hz; glyph meshes can be relatively expensive.
            if (Time.unscaledTime < _nextTextUpdate)
            {
                UpdateStatus(starting, live, lost);
                return;
            }
            _nextTextUpdate = Time.unscaledTime + 0.1f;

            string polarity = _polarity == TgpPolarity.BlackHot ? "BHOT" : "WHOT";
            string agc = _autoLevel ? "AGC" : "MAN";
            string declutter = _declutter == 0 ? "FULL" : (_declutter == 1 ? "MED" : "MIN");
            string modeLine = polarity + "  " + agc + "  " + declutter;

            TgpAutoExposure ae = _renderStack.AutoExposure;
            float ev = ae != null
                ? Mathf.Log(Mathf.Max(ae.Exposure, 0.0001f), 2f)
                : 0f;
            float contrast = _config.Contrast.Value;
            if (!_autoLevel)
            {
                contrast *= _renderStack.ManualContrastMultiplier;
            }
            float mag = Mathf.Max(1f, _config.MaxFov.Value / Mathf.Max(fov, 0.2f));
            _sb.Length = 0;
            _sb.Append("FOV ").Append(fov.ToString("0.0")).Append("  MAG ").Append(mag.ToString("0.0")).Append("x\n");
            _sb.Append("EV ").Append(ev.ToString("+0.0;-0.0;0.0")).Append("  CON ").Append(contrast.ToString("0.00"));
            string topRight = _sb.ToString();

            string headingText = "HDG " + Mathf.RoundToInt(Mathf.Repeat(heading, 360f)).ToString("000");

            string targetBlock;
            if (hasTarget)
            {
                float range = Vector3.Distance(_gimbal.Position, _targetState.Position);
                string name = Shorten(_targetState.Name, 16);
                string targetClass = Shorten(_targetState.ClassName, 12);
                _sb.Length = 0;
                _sb.Append("TGT  ").Append(name).Append('\n');
                _sb.Append("RNG  ").Append(UnitConverter.DistanceReading(range));
                if (!string.IsNullOrEmpty(targetClass))
                {
                    _sb.Append("  [").Append(targetClass).Append(']');
                }
                _sb.Append('\n');
                _sb.Append(live ? "TRK  LOCKED" : "TRK  LOST");
                targetBlock = _sb.ToString();
            }
            else
            {
                targetBlock = "TGT  NO TARGET\nRNG  ----\nTRK  ----";
            }

            string systemBlock;
            _sb.Length = 0;
            LaserDesignator designator = _aircraft != null
                ? _aircraft.GetLaserDesignator()
                : null;
            if (designator == null)
            {
                _sb.Append("LASER  NO DESIGNATOR\n");
            }
            else if (_currentTargetLased)
            {
                _sb.Append("LASER  LASING");
                if (_lasedTargetFromOverride)
                {
                    _sb.Append(" TGP");
                }
                _sb.Append('\n');
            }
            else if (_lasedTargetValid && _lasedTargetUnit != null)
            {
                string lasedName = !string.IsNullOrEmpty(_lasedTargetUnit.unitName)
                    ? _lasedTargetUnit.unitName
                    : _lasedTargetUnit.name;
                _sb.Append("LASER  ").Append(Shorten(lasedName, 12)).Append('\n');
            }
            else if (_laserOverrideActive)
            {
                _sb.Append("LASER  ").Append(_laserReason).Append('\n');
            }
            else
            {
                _sb.Append("LASER  SAFE\n");
            }
            _sb.Append("AZ ").Append(Mathf.RoundToInt(_gimbal.AzimuthDeg).ToString("+000;-000;+000"));
            _sb.Append("  EL ").Append(Mathf.RoundToInt(_gimbal.ElevationDeg).ToString("+00;-00;+00")).Append('\n');
            _sb.Append("CODE 1688");
            systemBlock = _sb.ToString();

            string footer = _declutter == 0 ? "Z EXIT  O DECLUTTER" : string.Empty;
            _page.SetReadouts(modeLine, topRight, headingText, targetBlock, systemBlock, footer);
            UpdateStatus(starting, live, lost);
        }

        private void UpdateStatus(bool starting, bool live, bool lost)
        {
            Color primary = _config.PrimaryColor();
            Color warn = _config.WarnColor.Value;
            warn.a = 1f;
            Color alert = _config.AlertColor.Value;
            alert.a = 1f;

            if (starting)
            {
                _page.SetStatus("COOLER", warn);
            }
            else if (_gimbal.AtLimit)
            {
                _page.SetStatus("SLEW LIMIT", warn);
            }
            else if (lost)
            {
                _page.SetStatus("TRACK LOST", warn);
            }
            else if (live && _currentTargetLased)
            {
                _page.SetStatus("TRACK + LASING", warn);
            }
            else if (live)
            {
                _page.SetStatus("TRACK", primary);
            }
            else
            {
                _page.SetStatus("READY", primary);
            }
        }

        private static string Shorten(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "UNKNOWN";
            }
            value = value.Trim().ToUpperInvariant();
            if (value.Length <= max)
            {
                return value;
            }
            return value.Substring(0, Mathf.Max(1, max - 2)) + "..";
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _active = false;
            RestoreLaserOverride();
            try
            {
                _targetState.Reset();
            }
            catch
            {
            }
            if (_renderStack != null)
            {
                _renderStack.Dispose();
            }
            if (_page != null)
            {
                _page.Destroy();
            }
            _plugin.NotifyTargetCamStateChanged();
        }
    }
}
