using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace MfdTgp
{
    internal struct TgpFlirParams
    {
        public bool AutoLevel;
        public float Polarity;
        public float Gain;
        public float Contrast;
        public float Brightness;
        public float Gamma;
        public float HighlightHeadroom;
        public float WhiteClipKnee;
        public float Noise;
        public float Scanlines;
        public float Flicker;
        public float NoiseReduction;
        public float DigitalBlur;
        public float Halation;
        public float Vignette;
        public float BlackLevel;
        public float StartupProgress;
        public float Zoom;
        public bool ThermalEnabled;
        public float ThermalIntensity;
        public float ThermalMaskGlow;
        public float ThermalHeatOpacity;
        public float ThermalRadiusScale;
        public float ThermalSoftness;
        public float ThermalMaskFeather;
        public bool ThermalMaskFlipY;
        public float ThermalGlowStrength;
        public float SkyLevelBHot;
        public bool EnvironmentEnabled;
        public bool CloudShadows;
        public float CloudCooling;
        public float EnvironmentStrength;
        public bool PlumeEnabled;
        public float PlumeOpacity;
        public float PlumeLength;
        public float PlumeWidth;
        public float MissilePlumeLength;
        public float MissilePlumeWidth;
        public float PlumeTurbulence;
        public float PlumeMaxRange;
        public float ThermalBodyResolutionScale;
        public float GroundMinimumIntensity;
    }

    /// <summary>
    /// Creates and drives the TGP-only scene camera, offscreen FLIR composite
    /// and thermal source/mask passes. The scene RT is rendered by URP on
    /// refresh frames; the composite happens at the start of the next update,
    /// which keeps the pipeline simple and avoids touching URP render passes.
    /// </summary>
    internal sealed class TgpRenderStack : IDisposable
    {
        private const int ThermalMaxSources = 24;

        private readonly Action<string> _log;
        private readonly TgpConfig _config;
        private GameObject _root;
        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        private Material _compositeMaterial;
        private Material _meterMaterial;
        private Material _thermalBlurMaterial;
        private RenderTexture _thermalGlowTexture;
        private RenderTexture _thermalGlowTemp;
        private int _thermalGlowWidth;
        private int _thermalGlowHeight;
        private Shader _maskShader;
        private RenderTexture _sceneTexture;
        private RenderTexture _displayTexture;
        private int _textureWidth;
        private int _textureHeight;
        private float _aspect = 1.7777f;

        private readonly ThermalGlowTracker _thermalTracker = new ThermalGlowTracker();
        private ThermalMaskRenderer _thermalMaskRenderer;
        private ThermalPlumeRenderer _plumeRenderer;
        private readonly List<Unit> _thermalMaskUnits = new List<Unit>(64);
        private readonly List<float> _thermalMaskHeat = new List<float>(64);
        private readonly List<float> _thermalMaskIntensity = new List<float>(64);
        private readonly HashSet<Unit> _thermalMaskUnitSet = new HashSet<Unit>();
        private TgpThermalEnvironment _thermalEnvironment;
        private TgpMetering _metering;
        private TgpAutoExposure _autoExposure;
        private TgpCloudCooling _cloudCooling;
        private TgpDepthCapture _depthCapture;
        private bool _depthCopyShaderMissingLogged;
        private float _nextMaskLog;
        private int _lastMaskCount = -1;
        private ThermalGlowSettings _renderThermalSettings;
        private Vector3 _sceneCamPos;
        private Vector3 _sceneCamRight = Vector3.right;
        private Vector3 _sceneCamUp = Vector3.up;
        private Vector3 _sceneCamForward = Vector3.forward;
        private float _sceneTanHalfFov = 0.5f;
        private float _sceneAspect = 1.7777f;
        private float _sceneFarClip = 60000f;

        private sealed class CallbackHiddenRenderer
        {
            public Renderer Renderer;
            public bool WasEnabled;
        }

        private Aircraft _ownAircraft;
        private Camera _mainCamera;
        private Camera _cockpitCamera;
        private readonly Dictionary<GameObject, int> _ownshipOriginalLayers = new Dictionary<GameObject, int>();
        private readonly HashSet<GameObject> _ownshipScannedObjects = new HashSet<GameObject>();
        private readonly List<Renderer> _ownshipRenderers = new List<Renderer>();
        private readonly HashSet<Renderer> _ownshipRendererSet = new HashSet<Renderer>();
        private readonly List<Renderer> _ownshipCallbackRenderers = new List<Renderer>();
        private readonly List<CallbackHiddenRenderer> _callbackHidden = new List<CallbackHiddenRenderer>();
        private readonly List<KeyValuePair<GameObject, int>> _staleOwnshipEntries =
            new List<KeyValuePair<GameObject, int>>();
        private bool _mainMaskCaptured;
        private bool _cockpitMaskCaptured;
        private int _savedMainMask;
        private int _savedCockpitMask;
        private int _mainMaskAdded;
        private int _cockpitMaskAdded;
        private float _nextOwnshipScan;
        private float _nextOwnshipSceneScan;
        private bool _ownshipActive;
        private bool _ownshipScanLogged;
        private string _lastOwnshipSummary = string.Empty;
        private bool _feedHideLogged;
        private int _feedHideCalls;
        private int _feedHidePeak;

        private static readonly int[] ProtectedLayers =
        {
            3, 5, 7, 8, 9, 12, 13, 17
        };

        private bool _sceneDirty;
        private TgpFlirParams _renderParams;
        private float _nextMeterRequest;
        private float _lastRenderErrorLog;
        private float _nextMeterLogTime;
        private bool _meterUnavailableLogged;

        private bool _callbacksHooked;

        public TgpRenderStack(Action<string> log, TgpConfig config)
        {
            _log = log;
            _config = config;
        }

        public RenderTexture DisplayTexture => _displayTexture;
        public Texture SceneTexture => _sceneTexture;
        public Camera Camera => _camera;
        public TgpAutoExposure AutoExposure => _autoExposure;
        public TgpCloudCooling CloudCooling => _cloudCooling;
        public TgpDepthCapture DepthCapture => _depthCapture;
        public TgpMetering Metering => _metering;
        public bool MeteringAvailable => _metering != null && _metering.HasResult && !_metering.IsUnsupported;
        public bool IsCloudCoolingActive => _cloudCooling != null && _cloudCooling.IsActive;
        public bool IsDepthValid => _depthCapture != null && _depthCapture.IsValid;
        public float ManualContrastMultiplier => _autoExposure != null ? _autoExposure.ManualContrastMultiplier : 1f;

        public void ResetExposure()
        {
            _autoExposure?.Reset();
            _metering?.Reset();
            _nextMeterRequest = 0f;
        }

        public void AdjustManualExposure(float deltaEv)
        {
            _autoExposure?.AdjustManualExposure(deltaEv);
        }

        public void AdjustManualContrast(float factor)
        {
            _autoExposure?.AdjustManualContrast(factor);
        }

        public bool Initialize(
            Shader compositeShader,
            Shader maskShader,
            Shader meterShader,
            Shader depthCopyShader,
            Shader depthPrefillShader,
            Shader plumeShader,
            Shader thermalBlurShader)
        {
            if (compositeShader == null || maskShader == null)
            {
                return false;
            }

            ShutdownCamera();
            _root = new GameObject("MfdTgp_Camera");
            _root.hideFlags = HideFlags.DontSave;

            _camera = _root.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.depth = 100f;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.forceIntoRenderTexture = true;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _camera.nearClipPlane = 0.5f;
            _camera.farClipPlane = 60000f;
            _camera.useOcclusionCulling = true;

            _cameraData = _root.AddComponent<UniversalAdditionalCameraData>();
            if (_cameraData == null)
            {
                _cameraData = _camera.GetUniversalAdditionalCameraData();
            }
            if (_cameraData != null)
            {
                SetPrivateField(_cameraData, "m_RenderShadows", false);
                SetPrivateField(_cameraData, "m_RenderPostProcessing", false);
                SetPrivateField(_cameraData, "m_RequiresDepthTexture", true);
                SetPrivateField(_cameraData, "m_RequiresColorTexture", false);
                _cameraData.renderPostProcessing = false;
                _cameraData.renderShadows = false;
                _cameraData.antialiasing = AntialiasingMode.None;
                _cameraData.requiresDepthTexture = true;
                _cameraData.requiresColorTexture = false;
            }

            _compositeMaterial = new Material(compositeShader)
            {
                name = "MfdTgpFlirCompositeMaterial",
                hideFlags = HideFlags.DontSave
            };
            if (meterShader != null)
            {
                _meterMaterial = new Material(meterShader)
                {
                    name = "MfdTgpMeterMaterial",
                    hideFlags = HideFlags.DontSave
                };
            }
            if (thermalBlurShader != null)
            {
                _thermalBlurMaterial = new Material(thermalBlurShader)
                {
                    name = "MfdTgpThermalBlurMaterial",
                    hideFlags = HideFlags.DontSave
                };
            }
            _maskShader = maskShader;
            if (_thermalMaskRenderer == null)
            {
                _thermalMaskRenderer = new ThermalMaskRenderer();
            }
            _thermalEnvironment?.Dispose();
            _thermalEnvironment = null;
            _thermalMaskRenderer.Ensure(_maskShader);
            if (_metering == null)
            {
                _metering = new TgpMetering(_log);
            }
            _metering.MeterMaterial = _meterMaterial;
            _metering.Reset();
            if (_autoExposure == null)
            {
                _autoExposure = new TgpAutoExposure(_log, _config);
            }
            _autoExposure.Reset();
            if (_cloudCooling == null)
            {
                _cloudCooling = new TgpCloudCooling(_log);
            }
            if (_depthCapture == null)
            {
                _depthCapture = new TgpDepthCapture(_log);
            }
            if (depthCopyShader == null && !_depthCopyShaderMissingLogged)
            {
                _depthCopyShaderMissingLogged = true;
                _log?.Invoke("DepthCopy shader missing; cloud cooling and mask prefill will stay disabled.");
            }
            MaskDepthPrefill.ResetSessionFailures();
            _depthCapture.Initialize(_camera, _cameraData, depthCopyShader, depthPrefillShader);
            if (_plumeRenderer == null)
            {
                _plumeRenderer = new ThermalPlumeRenderer(_log);
                _plumeRenderer.UnitHeatResolver = unit =>
                    unit != null ? TgpThermalClassifier.ClassifyUnit(unit, _config).HullHeat : 0f;
                _plumeRenderer.BodyMaskUnitFilter = unit => unit != null;
            }
            if (plumeShader != null)
            {
                _plumeRenderer.Ensure(plumeShader);
            }

            if (!_callbacksHooked)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
                _callbacksHooked = true;
            }

            return true;
        }

        private void ShutdownCamera()
        {
            RestoreOwnship();
            _depthCapture?.Deactivate();
            if (_camera != null)
            {
                _camera.enabled = false;
            }
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
                _camera = null;
                _cameraData = null;
            }
        }

        public void EnsureTextures(int feedHeight, float aspect, float resolutionScale = 1f)
        {
            aspect = Mathf.Clamp(aspect, 0.5f, 3.2f);
            int height = Mathf.Clamp(Mathf.RoundToInt(feedHeight * Mathf.Clamp(resolutionScale, 0.25f, 1f)), 128, 1024);
            int width = Mathf.Clamp(Mathf.RoundToInt(height * aspect), 128, 2048);
            if (_sceneTexture != null && _textureWidth == width && _textureHeight == height)
            {
                _aspect = aspect;
                return;
            }

            ReleaseTextures();
            _aspect = aspect;
            _textureWidth = width;
            _textureHeight = height;

            _sceneTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "MfdTgp_Scene",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            _sceneTexture.Create();

            _displayTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "MfdTgp_Display",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            _displayTexture.Create();

            _sceneDirty = false;
            _nextMeterRequest = 0f;
            if (_metering != null)
            {
                _metering.Reset();
            }
            if (_autoExposure != null)
            {
                _autoExposure.Reset();
            }
            if (_depthCapture != null)
            {
                _depthCapture.EnsureSize(width, height);
            }
        }

        public void Prepare(
            Aircraft aircraft,
            Camera mainCamera,
            bool active,
            bool refreshThisFrame,
            float deltaTime,
            TgpFlirParams parameters,
            Vector3 podPosition,
            Quaternion podRotation,
            float fieldOfView,
            int feedHeight,
            float aspect,
            ThermalGlowSettings thermalSettings)
        {
            if (_camera == null)
            {
                return;
            }

            if (!active)
            {
                _camera.enabled = false;
                _sceneDirty = false;
                RestoreOwnship();
                _cloudCooling?.Deactivate();
                _depthCapture?.Deactivate();
                return;
            }

            EnsureTextures(feedHeight, aspect);
            if (_sceneTexture == null || _displayTexture == null)
            {
                _camera.enabled = false;
                return;
            }

            // Keep the ownship hidden for the whole time the TGP page is
            // active: render-only parts are moved to isolated layers (with
            // the main/cockpit cameras compensated) and physics-bearing
            // parts are disabled only around the TGP camera render callback.
            EnsureOwnshipIsolation(aircraft, mainCamera);

            deltaTime = Mathf.Clamp(deltaTime, 0.0001f, 0.1f);

            // Cloud cookie lookup and depth globals must be current before the
            // previous scene is composited and metered.
            _cloudCooling?.Update(aircraft, parameters.CloudShadows, parameters.CloudCooling);
            _depthCapture?.Activate();
            _depthCapture?.ApplyGlobals();

            if (_autoExposure != null)
            {
                _autoExposure.Update(_metering, parameters.AutoLevel, deltaTime);
                LogMeteringIfDue(parameters.AutoLevel);
            }

            // Composite the scene rendered on the previous refresh. The stored
            // scene camera basis matches that capture, and metering of the same
            // scene is requested before the camera pose advances.
            if (_sceneDirty)
            {
                UploadSceneCameraGlobals();
                CompositeNow();
                _sceneDirty = false;
                RequestMeteringIfDue();
            }

            if (!refreshThisFrame)
            {
                _camera.enabled = false;
                return;
            }

            UpdateCameraPose(mainCamera, podPosition, podRotation, fieldOfView);
            _renderParams = parameters;

            bool thermalEnabled = thermalSettings.Enabled && parameters.ThermalEnabled;
            thermalSettings.Enabled = thermalEnabled;
            thermalSettings.Intensity = parameters.ThermalIntensity;
            thermalSettings.RadiusScale = parameters.ThermalRadiusScale;
            thermalSettings.Softness = parameters.ThermalSoftness;
            _renderThermalSettings = thermalSettings;

            // The old 40x24 surface-class ray grid caused visible blocky
            // terrain patches. Terrain contrast now comes from the rendered
            // scene and the smooth cloud-shadow cookie only.
            _thermalTracker.UpdateGlobals(aircraft, _camera, thermalEnabled ? 1f : 0f, thermalSettings);
            UpdateThermalMask(aircraft, parameters, thermalEnabled);

            _camera.enabled = true;
            _sceneDirty = true;
        }

        private void UpdateCameraPose(Camera mainCamera, Vector3 position, Quaternion rotation, float fov)
        {
            _camera.transform.position = position;
            _camera.transform.rotation = rotation;
            _camera.fieldOfView = Mathf.Clamp(fov, 0.3f, 80f);
            _camera.aspect = _aspect;
            _camera.targetTexture = _sceneTexture;
            _sceneCamPos = _camera.transform.position;
            _sceneCamRight = _camera.transform.right;
            _sceneCamUp = _camera.transform.up;
            _sceneCamForward = _camera.transform.forward;
            _sceneTanHalfFov = Mathf.Tan(Mathf.Max(0.01f, _camera.fieldOfView) * 0.5f * Mathf.Deg2Rad);
            _sceneAspect = Mathf.Max(0.01f, _aspect);
            _sceneFarClip = Mathf.Max(_camera.nearClipPlane + 1f, _camera.farClipPlane);
            if (mainCamera != null)
            {
                // Exclude UI and reserved overlay layers (including the
                // SeeThroughAirframe feed layers) from the TGP camera.
                int excluded = (1 << 5) |
                               (1 << OwnAircraftIsolation.PanelLayer) |
                               (1 << OwnAircraftIsolation.CockpitExternalLayer) |
                               (1 << OwnAircraftIsolation.FeedLayer) |
                               (1 << OwnAircraftIsolation.WorldOnlyLayer);
                int mask = mainCamera.cullingMask & ~excluded;
                if (mask != 0)
                {
                    _camera.cullingMask = mask;
                }
                _camera.useOcclusionCulling = mainCamera.useOcclusionCulling;
            }
        }

        private void UploadSceneCameraGlobals()
        {
            Shader.SetGlobalVector(TgpGlobals.FeedCamPos, new Vector4(_sceneCamPos.x, _sceneCamPos.y, _sceneCamPos.z, 0f));
            Shader.SetGlobalVector(TgpGlobals.FeedCamRight, new Vector4(_sceneCamRight.x, _sceneCamRight.y, _sceneCamRight.z, 0f));
            Shader.SetGlobalVector(TgpGlobals.FeedCamUp, new Vector4(_sceneCamUp.x, _sceneCamUp.y, _sceneCamUp.z, 0f));
            Shader.SetGlobalVector(TgpGlobals.FeedCamForward, new Vector4(_sceneCamForward.x, _sceneCamForward.y, _sceneCamForward.z, 0f));
            Shader.SetGlobalFloat(TgpGlobals.FeedTanHalfFov, Mathf.Max(_sceneTanHalfFov, 0.001f));
            Shader.SetGlobalFloat(TgpGlobals.FeedAspect, Mathf.Max(_sceneAspect, 0.01f));
            Shader.SetGlobalFloat(TgpGlobals.FeedFarClip, Mathf.Max(_sceneFarClip, 1f));
        }

        private void LogMeteringIfDue(bool auto)
        {
            if (_config == null || _config.LogMetering == null || !_config.LogMetering.Value)
            {
                if (auto && _metering != null && !_metering.HasResult && !_meterUnavailableLogged && Time.unscaledTime > 2f)
                {
                    _meterUnavailableLogged = true;
                    _log?.Invoke("AGC meter has not produced a readback; holding exposure (" +
                                 (_metering.LastError ?? "pending") + ").");
                }
                return;
            }

            if (Time.unscaledTime < _nextMeterLogTime)
            {
                return;
            }
            _nextMeterLogTime = Time.unscaledTime + 1f;
            if (_autoExposure != null)
            {
                _log?.Invoke("Auto exposure: " + _autoExposure.Describe(_metering) +
                             " cloud=" + (_cloudCooling != null ? _cloudCooling.Status : "none") +
                             " depth=" + (_depthCapture != null ? _depthCapture.Status : "none"));
            }
            else
            {
                _log?.Invoke("Auto exposure: solver unavailable");
            }
        }

        private void UpdateThermalMask(Aircraft aircraft, TgpFlirParams parameters, bool thermalEnabled)
        {
            if (_thermalMaskRenderer == null || _maskShader == null)
            {
                return;
            }

            _thermalMaskUnits.Clear();
            _thermalMaskHeat.Clear();
            _thermalMaskIntensity.Clear();
            _thermalMaskUnitSet.Clear();

            if (!thermalEnabled)
            {
                _plumeRenderer?.SetActive(false);
                _thermalMaskRenderer.SetActive(false);
                return;
            }

            _thermalTracker.CopyVisibleUnits(_thermalMaskUnits, _thermalMaskHeat);
            while (_thermalMaskHeat.Count < _thermalMaskUnits.Count)
            {
                _thermalMaskHeat.Add(0.45f);
            }
            for (int i = 0; i < _thermalMaskUnits.Count; i++)
            {
                if (_thermalMaskUnits[i] != null)
                {
                    _thermalMaskUnitSet.Add(_thermalMaskUnits[i]);
                }
            }

            // Ensure target-list/tracked aircraft, ground vehicles and ships
            // still receive a mesh silhouette even without an active heat
            // candidate.
            float maxRange = 15000f;
            AddThermalMaskTargets(aircraft, maxRange);
            FactionHQ hq = aircraft != null ? aircraft.NetworkHQ : null;
            if (hq != null && hq.trackingDatabase != null)
            {
                foreach (KeyValuePair<PersistentID, TrackingInfo> entry in hq.trackingDatabase)
                {
                    TrackingInfo info = entry.Value;
                    Unit tracked;
                    if (info != null && info.Observed() && info.TryGetUnit(out tracked))
                    {
                        TryAddThermalMaskTarget(tracked, maxRange);
                    }
                }
            }

            for (int i = 0; i < _thermalMaskUnits.Count; i++)
            {
                Unit unit = _thermalMaskUnits[i];
                if (unit == null)
                {
                    _thermalMaskIntensity.Add(0f);
                    continue;
                }

                TgpThermalProfile profile = TgpThermalClassifier.ClassifyUnit(unit, _config);
                float heat = i < _thermalMaskHeat.Count ? Mathf.Clamp01(_thermalMaskHeat[i]) : profile.HullHeat;
                if (profile.IsCold)
                {
                    heat *= 0.12f;
                }
                else if (profile.IsHot)
                {
                    heat = Mathf.Max(heat, profile.HullHeat * 0.85f);
                }

                float intensity = heat;
                if (profile.IsCold)
                {
                    intensity = Mathf.Min(intensity, 0.16f);
                }
                else if (unit is Aircraft)
                {
                    intensity = Mathf.Max(intensity, 0.18f);
                }
                else if (unit is Ship)
                {
                    intensity = Mathf.Max(intensity, 0.12f);
                }
                else if (unit is GroundVehicle)
                {
                    intensity = Mathf.Max(intensity, _config.GroundMinimumIntensity.Value);
                }

                _thermalMaskIntensity.Add(Mathf.Clamp01(intensity));
            }

            if (_plumeRenderer != null)
            {
                _plumeRenderer.LocalAircraft = aircraft;
                _plumeRenderer.PlumeOpacity = Mathf.Clamp01(parameters.PlumeOpacity);
                _plumeRenderer.PlumeLength = Mathf.Max(0.5f, parameters.PlumeLength);
                _plumeRenderer.PlumeWidth = Mathf.Max(0.05f, parameters.PlumeWidth);
                _plumeRenderer.MissilePlumeLength = Mathf.Max(0.2f, parameters.MissilePlumeLength);
                _plumeRenderer.MissilePlumeWidth = Mathf.Max(0.02f, parameters.MissilePlumeWidth);
                _plumeRenderer.PlumeTurbulence = Mathf.Clamp01(parameters.PlumeTurbulence);
                _plumeRenderer.Update(
                    _camera,
                    _sceneTexture,
                    0.65f,
                    parameters.PlumeMaxRange,
                    aircraft,
                    parameters.PlumeEnabled);
                if (_plumeRenderer.IsActive)
                {
                    _plumeRenderer.Render();
                }
            }

            _thermalMaskRenderer.Ensure(_maskShader);
            _thermalMaskRenderer.AfterburnerPlumeMesh =
                parameters.PlumeEnabled && _plumeRenderer != null && _plumeRenderer.MaskReady
                    ? _plumeRenderer.MaskMesh
                    : null;
            _thermalMaskRenderer.DiagnosticLog = _config.ThermalDebugLog.Value;
            _thermalMaskRenderer.Log = _log;
            _thermalMaskRenderer.BodyPartGradient = 0f;
            _thermalMaskRenderer.GroundMinimumIntensity = Mathf.Clamp01(_config.GroundMinimumIntensity.Value);
            Matrix4x4 feedVp = GL.GetGPUProjectionMatrix(_camera.projectionMatrix, true) * _camera.worldToCameraMatrix;
            _thermalMaskRenderer.SetBuildProjection(feedVp);
            _thermalMaskRenderer.Update(
                _camera,
                _sceneTexture,
                Mathf.Clamp(_config.ThermalBodyResolutionScale.Value, 0.5f, 1f) * 2f,
                _thermalMaskUnits,
                _thermalMaskIntensity,
                true);
            _thermalMaskRenderer.Render();

            if (_thermalMaskRenderer.RendererCount != _lastMaskCount ||
                (Time.unscaledTime >= _nextMaskLog && _config.ThermalDebugLog.Value))
            {
                _lastMaskCount = _thermalMaskRenderer.RendererCount;
                _nextMaskLog = Time.unscaledTime + 2f;
                _log?.Invoke("Thermal mesh mask: units=" + _thermalMaskUnits.Count +
                             " renderers=" + _thermalMaskRenderer.RendererCount +
                             " active=" + _thermalMaskRenderer.IsActive +
                             " heat=" + DescribeHeatList());
            }
        }

        private void AddThermalMaskTargets(Aircraft aircraft, float maxRange)
        {
            // Placeholder for any future aircraft-specific target sources; the
            // target-list and tracking-database sweeps in UpdateThermalMask
            // cover the stock game.
            if (aircraft == null || aircraft.weaponManager == null)
            {
                return;
            }
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    TryAddThermalMaskTarget(targets[i], maxRange);
                }
            }
        }

        private void TryAddThermalMaskTarget(Unit unit, float maxRange)
        {
            if (unit == null || unit == _ownAircraft || unit.disabled ||
                unit.transform == null || _camera == null ||
                !(unit is Aircraft) && !(unit is GroundVehicle) && !(unit is Ship) ||
                _thermalMaskUnitSet.Contains(unit) ||
                _thermalMaskUnits.Count >= 64)
            {
                return;
            }

            Vector3 viewport = _camera.WorldToViewportPoint(unit.transform.position);
            if (viewport.z <= 0f || viewport.x < -0.2f || viewport.x > 1.2f ||
                viewport.y < -0.2f || viewport.y > 1.2f)
            {
                return;
            }

            float distance = Vector3.Distance(_camera.transform.position, unit.transform.position);
            if (distance > maxRange)
            {
                return;
            }

            TgpThermalProfile profile = TgpThermalClassifier.ClassifyUnit(unit, _config);
            _thermalMaskUnits.Add(unit);
            _thermalMaskHeat.Add(Mathf.Clamp01(profile.HullHeat));
            _thermalMaskUnitSet.Add(unit);
        }
        private string DescribeHeatList()
        {
            if (_thermalMaskIntensity.Count == 0)
            {
                return "[]";
            }
            string result = "[";
            for (int i = 0; i < _thermalMaskIntensity.Count && i < 6; i++)
            {
                if (i > 0)
                {
                    result += ",";
                }
                result += _thermalMaskIntensity[i].ToString("0.00");
            }
            return result + "]";
        }

        private void RequestMeteringIfDue()
        {
            if (_metering == null || _sceneTexture == null)
            {
                return;
            }
            if (Time.unscaledTime < _nextMeterRequest)
            {
                return;
            }
            float rate = _config != null && _config.MeteringRate != null
                ? Mathf.Clamp(_config.MeteringRate.Value, 2f, 30f)
                : 8f;
            _nextMeterRequest = Time.unscaledTime + 1f / rate;
            _metering.MeterMaterial = _meterMaterial;
            _metering.Request(_sceneTexture);
        }

        private void CompositeNow()
        {
            if (_compositeMaterial == null || _sceneTexture == null || _displayTexture == null)
            {
                return;
            }

            try
            {
                TgpFlirParams p = _renderParams;
                Material m = _compositeMaterial;
                float contrast = Mathf.Max(p.Contrast, 0.01f);
                if (!p.AutoLevel && _autoExposure != null)
                {
                    contrast *= _autoExposure.ManualContrastMultiplier;
                }
                m.SetTexture("_MainTex", _sceneTexture);
                m.SetFloat("_MfdAspect", _aspect);
                m.SetFloat("_Polarity", Mathf.Clamp01(p.Polarity));
                m.SetFloat("_Gain", Mathf.Max(p.Gain, 0.01f));
                m.SetFloat("_Contrast", contrast);
                m.SetFloat("_Brightness", p.Brightness);
                m.SetFloat("_Gamma", Mathf.Max(p.Gamma, 0.01f));
                m.SetFloat("_ToneKnee", _autoExposure != null ? _autoExposure.ToneKnee : 0.5f);
                m.SetFloat("_WhiteClipKnee", Mathf.Clamp(p.WhiteClipKnee, 0f, 0.98f));
                m.SetFloat("_Exposure", _autoExposure != null ? _autoExposure.Exposure : 1f);
                m.SetFloat("_ManualGain", 1f);
                m.SetFloat("_Noise", Mathf.Max(p.Noise, 0f));
                m.SetFloat("_Scanlines", Mathf.Clamp01(p.Scanlines));
                m.SetFloat("_Flicker", Mathf.Clamp01(p.Flicker));
                m.SetFloat("_NoiseReduction", Mathf.Clamp01(p.NoiseReduction));
                m.SetFloat("_DigitalBlur", Mathf.Clamp01(p.DigitalBlur));
                m.SetFloat("_Halation", Mathf.Clamp01(p.Halation));
                m.SetFloat("_Vignette", Mathf.Clamp01(p.Vignette));
                m.SetFloat("_BlackLevel", Mathf.Clamp(p.BlackLevel, 0f, 0.5f));
                m.SetFloat("_StartupProgress", Mathf.Clamp01(p.StartupProgress));
                m.SetFloat("_Zoom", Mathf.Max(p.Zoom, 1f));
                m.SetVector("_FeedSize", new Vector4(_textureWidth, _textureHeight, 0f, 0f));
                m.SetColor("_Tint", Color.white);
                m.SetFloat("_SkyLevelBHot", Mathf.Clamp(p.SkyLevelBHot, 0.3f, 1f));
                m.SetTexture("_EnvMap", Texture2D.whiteTexture);
                m.SetFloat("_EnvStrength", 0f);

                bool maskActive = p.ThermalEnabled &&
                                  _thermalMaskRenderer != null &&
                                  _thermalMaskRenderer.IsActive &&
                                  _thermalMaskRenderer.Texture != null;
                m.SetTexture("_ThermalMask", maskActive ? (Texture)_thermalMaskRenderer.Texture : Texture2D.blackTexture);
                m.SetFloat("_ThermalMaskActive", maskActive ? 1f : 0f);
                m.SetFloat("_ThermalMaskFlipY", p.ThermalMaskFlipY ? 1f : 0f);
                m.SetFloat("_ThermalMaskGlow", Mathf.Clamp01(p.ThermalMaskGlow));
                m.SetFloat("_ThermalGlowStrength", Mathf.Clamp(p.ThermalGlowStrength, 0f, 2f));
                m.SetFloat("_ThermalHeatOpacity", Mathf.Clamp01(p.ThermalHeatOpacity));
                m.SetFloat("_ThermalMaskFeather", Mathf.Max(p.ThermalMaskFeather, 0.5f));
                m.SetFloat("_MfdTgpThermalIntensity", Mathf.Max(p.ThermalIntensity, 0f));
                m.SetFloat("_MfdTgpThermalSoftness", Mathf.Clamp01(p.ThermalSoftness));

                bool glowActive = maskActive && UpdateThermalGlow(
                    _thermalMaskRenderer.Texture,
                    p.ThermalMaskFeather);
                m.SetTexture("_ThermalGlowMask", glowActive ? (Texture)_thermalGlowTexture : Texture2D.blackTexture);
                m.SetFloat("_ThermalGlowActive", glowActive ? 1f : 0f);

                bool plumeActive = p.ThermalEnabled &&
                                   p.PlumeEnabled &&
                                   _plumeRenderer != null &&
                                   _plumeRenderer.IsActive &&
                                   _plumeRenderer.Texture != null;
                m.SetTexture("_ThermalPlumeMask", plumeActive ? (Texture)_plumeRenderer.Texture : Texture2D.blackTexture);
                m.SetFloat("_ThermalPlumeActive", plumeActive ? 1f : 0f);
                m.SetFloat("_ThermalPlumeOpacity", Mathf.Clamp01(p.PlumeOpacity));

                Graphics.Blit(_sceneTexture, _displayTexture, m);
            }
            catch (Exception exception)
            {
                if (Time.unscaledTime - _lastRenderErrorLog > 10f)
                {
                    _lastRenderErrorLog = Time.unscaledTime;
                    _log?.Invoke("FLIR composite error: " + exception.Message);
                }
            }
        }

        private bool UpdateThermalGlow(Texture mask, float feather)
        {
            if (mask == null || _thermalBlurMaterial == null)
            {
                return false;
            }
            int width = Mathf.Clamp(mask.width / 4, 32, 512);
            int height = Mathf.Clamp(mask.height / 4, 32, 512);
            EnsureThermalGlowTextures(width, height);
            if (_thermalGlowTexture == null || _thermalGlowTemp == null)
            {
                return false;
            }
            _thermalBlurMaterial.SetFloat("_Spread", Mathf.Clamp(feather * 0.6f, 0.5f, 4f));
            RenderTexture previous = RenderTexture.active;
            try
            {
                // Box downsample, then two separable Gaussian iterations at
                // quarter resolution. This creates a smooth bloom halo with no
                // point-sampled blocks.
                Graphics.Blit(mask, _thermalGlowTemp, _thermalBlurMaterial, 2);
                Graphics.Blit(_thermalGlowTemp, _thermalGlowTexture, _thermalBlurMaterial, 0);
                Graphics.Blit(_thermalGlowTexture, _thermalGlowTemp, _thermalBlurMaterial, 1);
                Graphics.Blit(_thermalGlowTemp, _thermalGlowTexture, _thermalBlurMaterial, 0);
                Graphics.Blit(_thermalGlowTexture, _thermalGlowTemp, _thermalBlurMaterial, 1);
                RenderTexture swap = _thermalGlowTexture;
                _thermalGlowTexture = _thermalGlowTemp;
                _thermalGlowTemp = swap;
            }
            finally
            {
                RenderTexture.active = previous;
            }
            return true;
        }

        private void EnsureThermalGlowTextures(int width, int height)
        {
            if (_thermalGlowTexture != null && _thermalGlowTemp != null &&
                _thermalGlowWidth == width && _thermalGlowHeight == height)
            {
                return;
            }
            ReleaseThermalGlowTextures();
            _thermalGlowWidth = width;
            _thermalGlowHeight = height;
            _thermalGlowTexture = CreateThermalGlowTexture(width, height, "MfdTgp_ThermalGlow");
            _thermalGlowTemp = CreateThermalGlowTexture(width, height, "MfdTgp_ThermalGlowTemp");
        }

        private static RenderTexture CreateThermalGlowTexture(int width, int height, string name)
        {
            RenderTexture rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();
            return rt;
        }

        private void ReleaseThermalGlowTextures()
        {
            if (_thermalGlowTexture != null)
            {
                _thermalGlowTexture.Release();
                UnityEngine.Object.Destroy(_thermalGlowTexture);
                _thermalGlowTexture = null;
            }
            if (_thermalGlowTemp != null)
            {
                _thermalGlowTemp.Release();
                UnityEngine.Object.Destroy(_thermalGlowTemp);
                _thermalGlowTemp = null;
            }
            _thermalGlowWidth = 0;
            _thermalGlowHeight = 0;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera == _camera)
            {
                HideOwnshipForFeed();
            }
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera == _camera)
            {
                _depthCapture?.Capture();
                RestoreOwnshipForFeed();
            }
        }
        private void EnsureOwnshipIsolation(Aircraft aircraft, Camera mainCamera)
        {
            if (aircraft == null)
            {
                RestoreOwnship();
                return;
            }

            if (_ownshipActive && _ownAircraft != aircraft)
            {
                RestoreOwnship();
            }

            if (!_ownshipActive)
            {
                _ownshipActive = true;
                _ownAircraft = aircraft;
                _nextOwnshipScan = 0f;
                _nextOwnshipSceneScan = 0f;
                _ownshipScanLogged = false;
                _lastOwnshipSummary = string.Empty;
                _feedHideLogged = false;
                _feedHideCalls = 0;
                _feedHidePeak = 0;
            }

            _ownAircraft = aircraft;
            _mainCamera = mainCamera;
            _cockpitCamera = null;
            try
            {
                CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
                if (csm != null)
                {
                    _cockpitCamera = csm.cockpitCamRender;
                }
            }
            catch
            {
            }

            ApplyOwnshipCameraMasks();

            float now = Time.unscaledTime;
            if (!_ownshipScanLogged || now >= _nextOwnshipScan)
            {
                bool sceneScan = now >= _nextOwnshipSceneScan;
                if (sceneScan)
                {
                    _nextOwnshipSceneScan = now + 30f;
                }
                ScanOwnship(sceneScan);
                _nextOwnshipScan = now + 1.5f;
            }
        }

        private void ApplyOwnshipCameraMasks()
        {
            const int cockpitLayerBit = 1 << OwnAircraftIsolation.CockpitExternalLayer;
            const int worldLayerBit = 1 << OwnAircraftIsolation.WorldOnlyLayer;

            if (_mainCamera != null)
            {
                if (!_mainMaskCaptured)
                {
                    _savedMainMask = _mainCamera.cullingMask;
                    _mainMaskAdded = cockpitLayerBit | worldLayerBit;
                    _mainMaskCaptured = true;
                }

                int mask = _mainCamera.cullingMask;
                int wanted = mask | _mainMaskAdded;
                if (wanted != mask)
                {
                    _mainCamera.cullingMask = wanted;
                }
            }

            if (_cockpitCamera != null)
            {
                if (!_cockpitMaskCaptured)
                {
                    _savedCockpitMask = _cockpitCamera.cullingMask;
                    _cockpitMaskAdded = cockpitLayerBit;
                    _cockpitMaskCaptured = true;
                }

                int mask = _cockpitCamera.cullingMask;
                int wanted = mask | _cockpitMaskAdded;
                if (wanted != mask)
                {
                    _cockpitCamera.cullingMask = wanted;
                }
            }
        }

        private void RestoreOwnshipCameraMasks()
        {
            if (_mainCamera != null && _mainMaskCaptured)
            {
                int addedByUs = _mainMaskAdded & ~_savedMainMask;
                if (addedByUs != 0)
                {
                    _mainCamera.cullingMask &= ~addedByUs;
                }
            }
            if (_cockpitCamera != null && _cockpitMaskCaptured)
            {
                int addedByUs = _cockpitMaskAdded & ~_savedCockpitMask;
                if (addedByUs != 0)
                {
                    _cockpitCamera.cullingMask &= ~addedByUs;
                }
            }

            _mainMaskCaptured = false;
            _cockpitMaskCaptured = false;
            _savedMainMask = 0;
            _savedCockpitMask = 0;
            _mainMaskAdded = 0;
            _cockpitMaskAdded = 0;
            _mainCamera = null;
            _cockpitCamera = null;
        }

        private void ScanOwnship(bool includeSceneScan)
        {
            _ownshipRenderers.Clear();
            _ownshipRendererSet.Clear();

            if (_ownAircraft == null)
            {
                return;
            }

            AddOwnshipRenderersUnder(_ownAircraft.transform);

            UnitPart cockpitPart = _ownAircraft.cockpit;
            if (cockpitPart != null)
            {
                AddOwnshipRenderersUnder(cockpitPart.transform);
            }

            Cockpit cockpitComponent = cockpitPart != null
                ? cockpitPart.GetComponentInChildren<Cockpit>(true)
                : null;
            if (cockpitComponent == null)
            {
                cockpitComponent = _ownAircraft.GetComponentInChildren<Cockpit>(true);
            }
            if (cockpitComponent != null)
            {
                AddOwnshipRenderersUnder(cockpitComponent.transform);
            }

            List<UnitPart> parts = _ownAircraft.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart part = parts[i];
                    if (part == null || part.parentUnit != _ownAircraft)
                    {
                        continue;
                    }
                    AddOwnshipRenderersUnder(part.transform);
                }
            }

            // Parts can be parented outside the aircraft hierarchy (or be
            // streaming in). Sweep the scene occasionally for renderers that
            // belong to one of our UnitParts but not our child chain.
            if (includeSceneScan)
            {
                Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Exclude,
                    FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                {
                    Renderer renderer = all[i];
                    if (renderer == null || _ownshipRendererSet.Contains(renderer))
                    {
                        continue;
                    }
                    if (!IsOwnshipRenderer(renderer))
                    {
                        continue;
                    }
                    _ownshipRendererSet.Add(renderer);
                    _ownshipRenderers.Add(renderer);
                }
            }

            ApplyOwnshipSplit();
        }

        private void AddOwnshipRenderersUnder(Transform root)
        {
            if (root == null)
            {
                return;
            }

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !IsOwnshipRenderer(renderer))
                {
                    continue;
                }
                if (_ownshipRendererSet.Add(renderer))
                {
                    _ownshipRenderers.Add(renderer);
                }
            }
        }

        private bool IsOwnshipRenderer(Renderer renderer)
        {
            if (renderer == null || _ownAircraft == null)
            {
                return false;
            }

            GameObject go = renderer.gameObject;
            if (go == null)
            {
                return false;
            }

            if (_root != null && (go == _root || go.transform.IsChildOf(_root.transform)))
            {
                return false;
            }

            if (go.layer == 5)
            {
                return false;
            }

            Transform transform = renderer.transform;
            bool underOwnAircraft = transform == _ownAircraft.transform ||
                                    transform.IsChildOf(_ownAircraft.transform);
            if (!underOwnAircraft)
            {
                UnitPart part = transform.GetComponentInParent<UnitPart>(true);
                if (part == null || part.parentUnit != _ownAircraft)
                {
                    return false;
                }
            }

            // Reject anything owned by another aircraft (for example a part
            // whose parentUnit points at a different unit).
            Aircraft owner = transform.GetComponentInParent<Aircraft>(true);
            if (owner != null && owner != _ownAircraft)
            {
                return false;
            }

            // Never touch UI canvases: the injected MFD page, the cockpit
            // TacScreen canvas and any other screen-space graphics.
            if (go.GetComponentInParent<Canvas>(true) != null)
            {
                return false;
            }
            if (go.GetComponent<Graphic>() != null)
            {
                return false;
            }

            return true;
        }

        private void ApplyOwnshipSplit()
        {
            _ownshipCallbackRenderers.Clear();
            if (_ownAircraft == null)
            {
                return;
            }

            _ownshipScannedObjects.Clear();
            for (int i = 0; i < _ownshipRenderers.Count; i++)
            {
                Renderer renderer = _ownshipRenderers[i];
                if (renderer != null)
                {
                    GameObject go = renderer.gameObject;
                    if (go != null)
                    {
                        _ownshipScannedObjects.Add(go);
                    }
                }
            }

            // Restore layer-moved objects that left the ownship renderer
            // set (detached/destroyed parts or aircraft change).
            if (_ownshipOriginalLayers.Count > 0)
            {
                _staleOwnshipEntries.Clear();
                foreach (KeyValuePair<GameObject, int> entry in _ownshipOriginalLayers)
                {
                    GameObject go = entry.Key;
                    if (ReferenceEquals(go, null) || go == null ||
                        !_ownshipScannedObjects.Contains(go))
                    {
                        if (go != null)
                        {
                            go.layer = entry.Value;
                        }
                        if (!ReferenceEquals(go, null))
                        {
                            _staleOwnshipEntries.Add(entry);
                        }
                    }
                }
                for (int i = 0; i < _staleOwnshipEntries.Count; i++)
                {
                    _ownshipOriginalLayers.Remove(_staleOwnshipEntries[i].Key);
                }
                _staleOwnshipEntries.Clear();
            }

            int cockpitMask = _cockpitCamera != null ? _cockpitCamera.cullingMask : 0;
            int physicsCount = 0;
            int protectedCount = 0;

            for (int i = 0; i < _ownshipRenderers.Count; i++)
            {
                Renderer renderer = _ownshipRenderers[i];
                if (renderer == null)
                {
                    continue;
                }

                GameObject go = renderer.gameObject;
                if (go == null)
                {
                    continue;
                }

                int originalLayer;
                if (_ownshipOriginalLayers.TryGetValue(go, out originalLayer))
                {
                    // Already layer-isolated. Re-apply if the game reset the
                    // layer to its original value while the page is active.
                    int wanted = (cockpitMask & (1 << originalLayer)) != 0
                        ? OwnAircraftIsolation.CockpitExternalLayer
                        : OwnAircraftIsolation.WorldOnlyLayer;
                    if (go.layer == originalLayer)
                    {
                        go.layer = wanted;
                    }
                    continue;
                }

                int currentLayer = go.layer;
                if (currentLayer == 5 ||
                    currentLayer == OwnAircraftIsolation.PanelLayer ||
                    currentLayer == OwnAircraftIsolation.CockpitExternalLayer ||
                    currentLayer == OwnAircraftIsolation.FeedLayer ||
                    currentLayer == OwnAircraftIsolation.WorldOnlyLayer)
                {
                    // Already isolated by another system (for example
                    // SeeThroughAirframe) or on a reserved/UI layer.
                    continue;
                }

                bool hasPhysics = HasPhysics(go);
                bool protectedLayer = IsProtectedLayer(currentLayer);

                if (!hasPhysics && !protectedLayer)
                {
                    int target = (cockpitMask & (1 << currentLayer)) != 0
                        ? OwnAircraftIsolation.CockpitExternalLayer
                        : OwnAircraftIsolation.WorldOnlyLayer;
                    _ownshipOriginalLayers.Add(go, currentLayer);
                    go.layer = target;
                    continue;
                }

                // Physics-bearing objects keep their layer (collider/RB
                // behaviour stays untouched) and are disabled only around
                // the TGP camera render callback. Protected layers likewise
                // stay untouched.
                _ownshipCallbackRenderers.Add(renderer);
                if (hasPhysics)
                {
                    physicsCount++;
                }
                else
                {
                    protectedCount++;
                }
            }

            int movedCockpit = 0;
            int movedWorld = 0;
            foreach (KeyValuePair<GameObject, int> entry in _ownshipOriginalLayers)
            {
                GameObject go = entry.Key;
                if (go == null)
                {
                    continue;
                }
                if (go.layer == OwnAircraftIsolation.CockpitExternalLayer)
                {
                    movedCockpit++;
                }
                else if (go.layer == OwnAircraftIsolation.WorldOnlyLayer)
                {
                    movedWorld++;
                }
            }

            string summary =
                "aircraft='" + (_ownAircraft != null ? _ownAircraft.unitName : "?") + "'" +
                " renderers=" + _ownshipRenderers.Count +
                " moved=" + _ownshipOriginalLayers.Count +
                " [layer29=" + movedCockpit + " layer31=" + movedWorld + "]" +
                " callbackHidden=" + _ownshipCallbackRenderers.Count +
                " [physics=" + physicsCount + " protected=" + protectedCount + "]" +
                " mainMask29=" + HasLayerInMask(_mainCamera, OwnAircraftIsolation.CockpitExternalLayer) +
                " mainMask31=" + HasLayerInMask(_mainCamera, OwnAircraftIsolation.WorldOnlyLayer) +
                " cockpitCam=" + (_cockpitCamera != null) +
                " cockpitMask29=" + HasLayerInMask(_cockpitCamera, OwnAircraftIsolation.CockpitExternalLayer) +
                " movedSamples=[" + SampleMovedNames(5) + "]" +
                " callbackSamples=[" + SampleRendererNames(6) + "]";

            if (!_ownshipScanLogged || summary != _lastOwnshipSummary)
            {
                _ownshipScanLogged = true;
                _lastOwnshipSummary = summary;
                _log?.Invoke("Ownship isolation: " + summary);
            }
        }

        private string SampleMovedNames(int max)
        {
            if (_ownshipOriginalLayers.Count == 0)
            {
                return string.Empty;
            }
            string result = string.Empty;
            int count = 0;
            foreach (KeyValuePair<GameObject, int> entry in _ownshipOriginalLayers)
            {
                GameObject go = entry.Key;
                if (go == null)
                {
                    continue;
                }
                if (count > 0)
                {
                    result += ", ";
                }
                result += go.name + "(was" + entry.Value + ")";
                count++;
                if (count >= max)
                {
                    break;
                }
            }
            return result;
        }

        private string SampleRendererNames(int max)
        {
            if (_ownshipCallbackRenderers.Count == 0)
            {
                return string.Empty;
            }
            string result = string.Empty;
            int count = 0;
            for (int i = 0; i < _ownshipCallbackRenderers.Count && count < max; i++)
            {
                Renderer renderer = _ownshipCallbackRenderers[i];
                if (renderer == null)
                {
                    continue;
                }
                if (count > 0)
                {
                    result += ", ";
                }
                result += renderer.gameObject.name;
                count++;
            }
            return result;
        }

        private static bool HasLayerInMask(Camera camera, int layer)
        {
            return camera != null && (camera.cullingMask & (1 << layer)) != 0;
        }

        private static bool HasPhysics(GameObject go)
        {
            return go != null &&
                   (go.GetComponent<Collider>() != null ||
                    go.GetComponent<Rigidbody>() != null);
        }

        private static bool IsProtectedLayer(int layer)
        {
            for (int i = 0; i < ProtectedLayers.Length; i++)
            {
                if (ProtectedLayers[i] == layer)
                {
                    return true;
                }
            }
            return false;
        }

        private void HideOwnshipForFeed()
        {
            if (_callbackHidden.Count > 0)
            {
                RestoreOwnshipForFeed();
            }

            _feedHideCalls++;
            try
            {
                for (int i = 0; i < _ownshipCallbackRenderers.Count; i++)
                {
                    Renderer renderer = _ownshipCallbackRenderers[i];
                    if (renderer == null || !renderer.enabled)
                    {
                        continue;
                    }

                    _callbackHidden.Add(new CallbackHiddenRenderer
                    {
                        Renderer = renderer,
                        WasEnabled = true
                    });
                    renderer.enabled = false;
                }

                if (_callbackHidden.Count > _feedHidePeak)
                {
                    _feedHidePeak = _callbackHidden.Count;
                }
            }
            catch (Exception exception)
            {
                if (Time.unscaledTime - _lastRenderErrorLog > 10f)
                {
                    _lastRenderErrorLog = Time.unscaledTime;
                    _log?.Invoke("Ownship isolation error: " + exception.Message);
                }
                RestoreOwnshipForFeed();
            }
        }

        private void RestoreOwnshipForFeed()
        {
            if (_callbackHidden.Count > 0)
            {
                for (int i = 0; i < _callbackHidden.Count; i++)
                {
                    CallbackHiddenRenderer entry = _callbackHidden[i];
                    if (entry.Renderer != null && entry.WasEnabled)
                    {
                        entry.Renderer.enabled = true;
                    }
                }
                _callbackHidden.Clear();
            }

            if (_ownshipActive && !_feedHideLogged && _feedHideCalls > 0)
            {
                _feedHideLogged = true;
                _log?.Invoke("Ownship isolation: TGP camera render callbacks fired=" +
                             _feedHideCalls + ", peak callback-hidden=" + _feedHidePeak + ".");
            }
        }

        private void RestoreOwnship()
        {
            RestoreOwnshipForFeed();

            if (_ownshipOriginalLayers.Count > 0)
            {
                foreach (KeyValuePair<GameObject, int> entry in _ownshipOriginalLayers)
                {
                    if (entry.Key != null)
                    {
                        entry.Key.layer = entry.Value;
                    }
                }
                _ownshipOriginalLayers.Clear();
            }

            RestoreOwnshipCameraMasks();

            _ownshipRenderers.Clear();
            _ownshipRendererSet.Clear();
            _ownshipScannedObjects.Clear();
            _ownshipCallbackRenderers.Clear();
            _ownAircraft = null;
            _ownshipActive = false;
            _ownshipScanLogged = false;
            _lastOwnshipSummary = string.Empty;
            _nextOwnshipScan = 0f;
            _nextOwnshipSceneScan = 0f;
            _feedHideLogged = false;
            _feedHideCalls = 0;
            _feedHidePeak = 0;
        }

        public void SetOwnshipForRefresh(Aircraft aircraft)
        {
            if (_ownAircraft != aircraft)
            {
                RestoreOwnship();
            }
            _ownAircraft = aircraft;
        }

        public void Deactivate()
        {
            if (_camera != null)
            {
                _camera.enabled = false;
            }
            _sceneDirty = false;
            RestoreOwnship();
            _cloudCooling?.Deactivate();
            _depthCapture?.Deactivate();
            _plumeRenderer?.SetActive(false);
            _thermalMaskRenderer?.SetActive(false);
        }

        public void Dispose()
        {
            if (_callbacksHooked)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
                _callbacksHooked = false;
            }
            RestoreOwnship();
            ShutdownCamera();
            ReleaseTextures();

            if (_compositeMaterial != null)
            {
                UnityEngine.Object.Destroy(_compositeMaterial);
                _compositeMaterial = null;
            }
            if (_meterMaterial != null)
            {
                UnityEngine.Object.Destroy(_meterMaterial);
                _meterMaterial = null;
            }
            if (_thermalBlurMaterial != null)
            {
                UnityEngine.Object.Destroy(_thermalBlurMaterial);
                _thermalBlurMaterial = null;
            }
            ReleaseThermalGlowTextures();
            if (_thermalMaskRenderer != null)
            {
                _thermalMaskRenderer.Dispose();
                _thermalMaskRenderer = null;
            }
            if (_plumeRenderer != null)
            {
                _plumeRenderer.Dispose();
                _plumeRenderer = null;
            }
            if (_metering != null)
            {
                _metering.Dispose();
                _metering = null;
            }
            if (_thermalEnvironment != null)
            {
                _thermalEnvironment.Dispose();
                _thermalEnvironment = null;
            }
            if (_autoExposure != null)
            {
                _autoExposure.Reset();
                _autoExposure = null;
            }
            if (_depthCapture != null)
            {
                _depthCapture.Dispose();
                _depthCapture = null;
            }
            MaskDepthPrefill.DisposeStatic();
            _cloudCooling?.Deactivate();
            _cloudCooling = null;
            _thermalMaskUnits.Clear();
            _thermalMaskHeat.Clear();
            _thermalMaskIntensity.Clear();
            _thermalMaskUnitSet.Clear();
            _maskShader = null;
        }

        private void ReleaseTextures()
        {
            if (_sceneTexture != null)
            {
                _sceneTexture.Release();
                UnityEngine.Object.Destroy(_sceneTexture);
                _sceneTexture = null;
            }
            if (_displayTexture != null)
            {
                _displayTexture.Release();
                UnityEngine.Object.Destroy(_displayTexture);
                _displayTexture = null;
            }
            _textureWidth = 0;
            _textureHeight = 0;
            _sceneDirty = false;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            if (target == null)
            {
                return;
            }
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field != null)
            {
                field.SetValue(target, value);
            }
        }
    }
}
