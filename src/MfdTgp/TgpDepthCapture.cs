using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MfdTgp
{
    /// <summary>
    /// Copies the TGP camera depth to an RFloat texture and verifies it with
    /// async readback. Under URP 17 RenderGraph the legacy _CameraDepthTexture
    /// global is cleared after graph execution, so RawDepthHistory is the
    /// primary source. The cloud-cooling shader and mask depth prefill both
    /// fail closed when depth is unavailable or constant/default.
    /// </summary>
    internal sealed class TgpDepthCapture
    {
        private readonly Action<string> _log;
        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        private RenderTexture _depthTexture;
        private Material _copyMaterial;
        private Shader _copyShader;
        private CommandBuffer _commandBuffer;
        private ICameraHistoryReadAccess _historyAccess;
        private ICameraHistoryReadAccess.HistoryRequestDelegate _historyRequestHandler;
        private bool _historySubscribed;
        private int _depthWidth;
        private int _depthHeight;

        private Vector4 _sceneZBufferParams = new Vector4(0f, 0f, 0f, 0f);
        private bool _active;
        private bool _copySucceeded;
        private bool _depthVerified;
        private bool _depthValid;
        private bool _depthReadbackWarningLogged;
        private bool _depthReadbackPending;
        private bool _depthReadbackInvalid;
        private int _depthInvalidReadbackStreak;
        private float _depthReadbackPendingSince;
        private float _depthReadbackRequestedTime;
        private float _depthReadbackTime;
        private int _depthReadbackWidth;
        private int _depthReadbackHeight;
        private int _depthReadbackTextureInstanceAtRequest;
        private int _depthReadbackGeneration;
        private int _depthReadbackGenerationAtRequest;
        private int _depthReadbackErrorCount;
        private float _depthReadbackCenter;
        private float _depthReadbackMin;
        private float _depthReadbackMax;
        private float _depthReadbackMean;
        private float _depthReadbackStdDev;
        private string _depthCopySource = "none";
        private string _depthCopySourceFormat = "none";
        private string _depthCopyFailureReason = "none";
        private bool _depthCopyWarned;
        private int _depthSourceCacheId;
        private string _depthSourceCacheTag = string.Empty;
        private string _depthSourceIdentity = string.Empty;

        public TgpDepthCapture(Action<string> log)
        {
            _log = log;
            _commandBuffer = new CommandBuffer { name = "MfdTgpDepthCopy" };
        }

        public bool IsValid => _depthValid && _depthTexture != null && _depthTexture.IsCreated();
        public bool CopySucceeded => _copySucceeded;
        public bool DepthVerified => _depthVerified;
        public bool ReadbackPending => _depthReadbackPending;
        public RenderTexture DepthTexture => _depthTexture;
        public string Status => _depthCopyFailureReason + " src=" + _depthCopySource + " fmt=" + _depthCopySourceFormat;

        public void Initialize(
            Camera camera,
            UniversalAdditionalCameraData cameraData,
            Shader copyShader,
            Shader prefillShader)
        {
            _camera = camera;
            _cameraData = cameraData;
            _copyShader = copyShader;
            _active = camera != null;
            if (prefillShader != null)
            {
                MaskDepthPrefill.SetShader(prefillShader);
            }

            if (_copyMaterial == null && _copyShader != null)
            {
                _copyMaterial = new Material(_copyShader)
                {
                    name = "MfdTgpDepthCopyMaterial",
                    hideFlags = HideFlags.DontSave
                };
            }

            AttachHistory();
            ResetDepthVerification("initial");
            ApplyGlobals();
        }

        public void EnsureSize(int width, int height)
        {
            width = Mathf.Max(8, width);
            height = Mathf.Max(8, height);
            if (_depthTexture != null && _depthWidth == width && _depthHeight == height)
            {
                return;
            }

            ReleaseDepthTexture();
            _depthWidth = width;
            _depthHeight = height;
            _depthTexture = new RenderTexture(
                width,
                height,
                0,
                RenderTextureFormat.RFloat,
                RenderTextureReadWrite.Linear)
            {
                name = "MfdTgpDepth",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            _depthTexture.Create();
            ResetDepthVerification("depth target resized");
            ApplyGlobals();
        }

        public void Activate()
        {
            _active = _camera != null && _cameraData != null;
            if (_active)
            {
                AttachHistory();
                ApplyGlobals();
            }
        }

        public void Deactivate()
        {
            _active = false;
            _depthValid = false;
            _copySucceeded = false;
            ApplyGlobals();
        }

        public void Capture()
        {
            _copySucceeded = false;
            _depthCopySource = "none";
            _depthCopySourceFormat = "none";
            if (!_active || _camera == null || _copyMaterial == null ||
                _depthTexture == null || !_depthTexture.IsCreated())
            {
                FailClosed("missing depth resources");
                return;
            }

            string historyDiagnostic = "not queried";
            RenderTexture depthSource = GetHistoryDepthTexture(out historyDiagnostic);
            string sourceTag = "RawDepthHistory";

            if (depthSource == null || depthSource.width < 8 || depthSource.height < 8 ||
                !depthSource.IsCreated())
            {
                depthSource = null;
                try
                {
                    depthSource = Shader.GetGlobalTexture("_CameraDepthTexture") as RenderTexture;
                }
                catch
                {
                    depthSource = null;
                }

                if (depthSource != null &&
                    (depthSource.width < 8 || depthSource.height < 8 ||
                     !depthSource.IsCreated() ||
                     string.Equals(depthSource.name, "UnityBlack", StringComparison.Ordinal)))
                {
                    depthSource = null;
                }

                if (depthSource != null)
                {
                    sourceTag = "GlobalDepth";
                }
            }

            if (depthSource == null)
            {
                _depthCopySource = "RawDepthHistory unavailable (" + historyDiagnostic + ")";
                FailClosed("camera depth unavailable: " + historyDiagnostic);
                return;
            }

            int depthSourceId = depthSource.GetInstanceID();
            if (_depthSourceIdentity.Length == 0 ||
                depthSourceId != _depthSourceCacheId ||
                !string.Equals(_depthSourceCacheTag, sourceTag, StringComparison.Ordinal))
            {
                _depthSourceCacheId = depthSourceId;
                _depthSourceCacheTag = sourceTag;
                _depthCopySource = sourceTag + ":" +
                    (string.IsNullOrEmpty(depthSource.name) ? "(unnamed)" : depthSource.name);
                _depthCopySourceFormat =
                    depthSource.format + " gfx=" + depthSource.graphicsFormat +
                    " depth=" + depthSource.depth +
                    " depthStencil=" + depthSource.depthStencilFormat +
                    " " + depthSource.width + "x" + depthSource.height;
                string sourceIdentity =
                    sourceTag + "|" + depthSource.name + "|" + depthSource.format + "|" +
                    depthSource.graphicsFormat + "|" + depthSource.depthStencilFormat + "|" +
                    depthSource.width + "x" + depthSource.height;
                if (!string.Equals(_depthSourceIdentity, sourceIdentity, StringComparison.Ordinal))
                {
                    _depthSourceIdentity = sourceIdentity;
                    ResetDepthVerification("depth source changed");
                }
            }

            RenderTexture previousActive = RenderTexture.active;
            try
            {
                _commandBuffer.Clear();
                bool hasDepthPlane = depthSource.depth > 0 || depthSource.format == RenderTextureFormat.Depth;
                if (hasDepthPlane)
                {
                    _commandBuffer.SetGlobalTexture(
                        TgpGlobals.SourceDepth,
                        new RenderTargetIdentifier(depthSource.depthBuffer));
                }
                else
                {
                    _commandBuffer.SetGlobalTexture(
                        TgpGlobals.SourceDepth,
                        new RenderTargetIdentifier(depthSource));
                }

                FilterMode previousFilter = depthSource.filterMode;
                if (previousFilter != FilterMode.Point)
                {
                    depthSource.filterMode = FilterMode.Point;
                }

                try
                {
                    _commandBuffer.Blit(Texture2D.whiteTexture, _depthTexture, _copyMaterial);
                    Graphics.ExecuteCommandBuffer(_commandBuffer);
                }
                finally
                {
                    if (depthSource.filterMode != previousFilter)
                    {
                        depthSource.filterMode = previousFilter;
                    }
                }

                _commandBuffer.Clear();
                _copySucceeded = true;
                _depthValid = _depthVerified && !_depthReadbackInvalid;
                _depthCopyFailureReason = _depthValid
                    ? "none"
                    : (_depthVerified ? "constant depth readback" : "depth not verified");
                ApplyGlobals();
            }
            catch (Exception exception)
            {
                _commandBuffer.Clear();
                FailClosed(exception.Message);
            }
            finally
            {
                _commandBuffer.Clear();
                try
                {
                    if (RenderTexture.active != previousActive)
                    {
                        RenderTexture.active = previousActive;
                    }
                }
                catch
                {
                }
            }

            float near = _camera != null ? Mathf.Max(0.01f, _camera.nearClipPlane) : 0.1f;
            float far = _camera != null ? Mathf.Max(near + 1f, _camera.farClipPlane) : 10000f;
            bool reversed = SystemInfo.usesReversedZBuffer;
            float z = reversed ? 1f / near - 1f / far : 1f / far - 1f / near;
            float w = reversed ? 1f / far : 1f / near;
            _sceneZBufferParams = new Vector4(0f, 0f, z, w);
            RequestDepthReadback();
        }

        public void ApplyGlobals()
        {
            if (IsValid)
            {
                MaskDepthPrefill.SetSceneDepth(_depthTexture);
                Shader.SetGlobalTexture(TgpGlobals.SceneDepth, _depthTexture);
                Shader.SetGlobalFloat(TgpGlobals.SceneDepthValid, 1f);
                Shader.SetGlobalVector(TgpGlobals.SceneZBufferParams, _sceneZBufferParams);
                Shader.SetGlobalVector(
                    TgpGlobals.SceneDepthTexelSize,
                    new Vector4(
                        1f / Mathf.Max(1, _depthTexture.width),
                        1f / Mathf.Max(1, _depthTexture.height),
                        _depthTexture.width,
                        _depthTexture.height));
            }
            else
            {
                MaskDepthPrefill.SetSceneDepth(null);
                Shader.SetGlobalTexture(TgpGlobals.SceneDepth, Texture2D.blackTexture);
                Shader.SetGlobalFloat(TgpGlobals.SceneDepthValid, 0f);
                Shader.SetGlobalVector(TgpGlobals.SceneZBufferParams, Vector4.zero);
                Shader.SetGlobalVector(TgpGlobals.SceneDepthTexelSize, Vector4.zero);
            }
        }

        private void ResetDepthVerification(string reason)
        {
            _depthVerified = false;
            _depthReadbackInvalid = false;
            _depthInvalidReadbackStreak = 0;
            _depthReadbackPending = false;
            _depthReadbackRequestedTime = 0f;
            _depthReadbackTime = 0f;
            _depthReadbackCenter = 0f;
            _depthReadbackMin = 0f;
            _depthReadbackMax = 0f;
            _depthReadbackMean = 0f;
            _depthReadbackStdDev = 0f;
            _depthReadbackWidth = 0;
            _depthReadbackHeight = 0;
            _depthReadbackTextureInstanceAtRequest = 0;
            _depthReadbackGeneration++;
            _depthReadbackGenerationAtRequest = 0;
            _depthCopyWarned = false;
            _depthValid = false;
            _depthCopyFailureReason = reason;
        }

        private void FailClosed(string reason)
        {
            _copySucceeded = false;
            _depthVerified = false;
            _depthValid = false;
            _depthCopyFailureReason = reason;
            ApplyGlobals();
            if (!_depthCopyWarned)
            {
                _depthCopyWarned = true;
                _log?.Invoke("TGP depth is invalid; cloud cooling/mask prefill fail-closed: " +
                             reason + " source=" + _depthCopySource + " format=" + _depthCopySourceFormat);
            }
        }

        private void RequestDepthReadback()
        {
            if (_depthTexture == null)
            {
                return;
            }

            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                if (!_depthReadbackWarningLogged)
                {
                    _depthReadbackWarningLogged = true;
                    FailClosed("async GPU readback unsupported");
                }

                return;
            }

            if (_depthReadbackPending)
            {
                if (Time.unscaledTime - _depthReadbackPendingSince <= 3f)
                {
                    return;
                }

                _depthReadbackPending = false;
                _depthReadbackErrorCount++;
                _depthReadbackGeneration++;
                FailClosed("depth readback timeout");
                return;
            }

            if (Time.unscaledTime - _depthReadbackRequestedTime < 10f)
            {
                return;
            }

            int width = _depthTexture.width;
            int height = _depthTexture.height;
            if (width < 8 || height < 8)
            {
                return;
            }

            _depthReadbackWidth = width;
            _depthReadbackHeight = height;
            _depthReadbackTextureInstanceAtRequest = _depthTexture.GetInstanceID();
            _depthReadbackPending = true;
            _depthReadbackPendingSince = Time.unscaledTime;
            _depthReadbackRequestedTime = Time.unscaledTime;
            _depthReadbackGenerationAtRequest = _depthReadbackGeneration;
            try
            {
                AsyncGPUReadback.Request(_depthTexture, 0, TextureFormat.RFloat, OnDepthReadback);
            }
            catch (Exception exception)
            {
                _depthReadbackPending = false;
                _depthReadbackErrorCount++;
                _depthReadbackGeneration++;
                FailClosed("depth readback request failed: " + exception.Message);
            }
        }

        private void OnDepthReadback(AsyncGPUReadbackRequest request)
        {
            if (_depthReadbackGenerationAtRequest != _depthReadbackGeneration)
            {
                return;
            }

            _depthReadbackPending = false;
            if (!_active || _depthTexture == null ||
                _depthTexture.GetInstanceID() != _depthReadbackTextureInstanceAtRequest)
            {
                return;
            }

            try
            {
                HandleDepthReadback(request);
            }
            catch (Exception exception)
            {
                _depthReadbackErrorCount++;
                _depthReadbackGeneration++;
                FailClosed("depth readback exception: " + exception.Message);
            }
        }

        private float SceneEyeDepthFromRaw(float raw)
        {
            float denominator = _sceneZBufferParams.z * raw + _sceneZBufferParams.w;
            if (Mathf.Abs(denominator) < 1e-12f)
            {
                return float.PositiveInfinity;
            }

            return 1f / denominator;
        }

        private void HandleDepthReadback(AsyncGPUReadbackRequest request)
        {
            if (request.hasError)
            {
                _depthReadbackErrorCount++;
                _depthReadbackGeneration++;
                FailClosed("depth readback request error");
                return;
            }

            Unity.Collections.NativeArray<float> data = request.GetData<float>();
            int width = _depthReadbackWidth;
            int height = _depthReadbackHeight;
            if (width < 1 || height < 1 || data.Length < width * height)
            {
                _depthReadbackErrorCount++;
                _depthReadbackGeneration++;
                FailClosed("depth readback size mismatch");
                return;
            }

            int stride = Mathf.Max(1, data.Length / 60000);
            int count = 0;
            float min = float.PositiveInfinity;
            float max = float.NegativeInfinity;
            double sum = 0.0;
            double sumSquares = 0.0;
            bool nonFinite = false;
            bool outOfRange = false;
            for (int i = 0; i < data.Length; i += stride)
            {
                float value = data[i];
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    nonFinite = true;
                    continue;
                }

                if (value < -0.001f || value > 1.001f)
                {
                    outOfRange = true;
                }

                min = Mathf.Min(min, value);
                max = Mathf.Max(max, value);
                sum += value;
                sumSquares += (double)value * value;
                count++;
            }

            float center = data[(height / 2) * width + (width / 2)];
            if (float.IsNaN(center) || float.IsInfinity(center))
            {
                nonFinite = true;
            }
            else if (center < -0.001f || center > 1.001f)
            {
                outOfRange = true;
            }

            _depthReadbackCenter = center;
            _depthReadbackMin = count > 0 ? min : 0f;
            _depthReadbackMax = count > 0 ? max : 0f;
            _depthReadbackMean = count > 0 ? (float)(sum / count) : 0f;
            float variance = count > 0
                ? Mathf.Max(0f, (float)(sumSquares / count) - _depthReadbackMean * _depthReadbackMean)
                : 0f;
            _depthReadbackStdDev = Mathf.Sqrt(variance);
            float range = count > 0 ? max - min : 0f;
            float eyeMin = count > 0 ? SceneEyeDepthFromRaw(min) : float.PositiveInfinity;
            float eyeMax = count > 0 ? SceneEyeDepthFromRaw(max) : float.NegativeInfinity;
            float eyeRange = count > 0 ? Mathf.Abs(eyeMax - eyeMin) : 0f;
            bool allSky = count > 0 && max <= 0.0005f && min >= -0.0001f;
            bool defaultGray =
                Mathf.Abs(_depthReadbackMean - 0.2158203f) < 0.0005f && range < 0.00001f;
            bool constant =
                count == 0 ||
                (!allSky &&
                 (range <= 1e-12f || float.IsNaN(eyeRange) || float.IsInfinity(eyeRange) ||
                  eyeRange < 0.01f));
            bool invalidNow = nonFinite || outOfRange || defaultGray || constant;
            _depthInvalidReadbackStreak = invalidNow ? _depthInvalidReadbackStreak + 1 : 0;
            _depthReadbackInvalid = invalidNow &&
                (_depthInvalidReadbackStreak >= 2 || !_depthVerified);
            _depthReadbackTime = Time.unscaledTime;

            if (_depthReadbackInvalid)
            {
                _depthVerified = false;
                _depthValid = false;
                _depthCopyFailureReason = "constant/invalid depth readback";
                ApplyGlobals();
                if (!_depthCopyWarned)
                {
                    _depthCopyWarned = true;
                    _log?.Invoke(
                        "TGP depth readback is invalid (constant/default gray/out-of-range); " +
                        "cloud cooling/mask prefill are fail-closed. source=" + _depthCopySource +
                        " format=" + _depthCopySourceFormat +
                        " center=" + _depthReadbackCenter.ToString("0.000000") +
                        " min=" + _depthReadbackMin.ToString("0.000000") +
                        " max=" + _depthReadbackMax.ToString("0.000000") +
                        " mean=" + _depthReadbackMean.ToString("0.000000") +
                        " std=" + _depthReadbackStdDev.ToString("0.000000"));
                }
            }
            else
            {
                _depthVerified = true;
                _depthValid = true;
                _depthCopyFailureReason = "none";
                ApplyGlobals();
                if (_depthCopyWarned)
                {
                    _depthCopyWarned = false;
                    _log?.Invoke(
                        "TGP depth readback recovered; cloud cooling/mask prefill re-enabled. source=" +
                        _depthCopySource + " format=" + _depthCopySourceFormat +
                        " center=" + _depthReadbackCenter.ToString("0.000000") +
                        " min=" + _depthReadbackMin.ToString("0.000000") +
                        " max=" + _depthReadbackMax.ToString("0.000000") +
                        " mean=" + _depthReadbackMean.ToString("0.000000") +
                        " std=" + _depthReadbackStdDev.ToString("0.000000"));
                }
            }
        }

        private RenderTexture GetHistoryDepthTexture(out string diagnostic)
        {
            diagnostic = "none";
            if (_cameraData == null)
            {
                diagnostic = "camera data missing";
                return null;
            }

            ICameraHistoryReadAccess history;
            try
            {
                history = _cameraData.history;
            }
            catch (Exception exception)
            {
                diagnostic = "history accessor error: " + exception.Message;
                return null;
            }

            if (history == null)
            {
                diagnostic = "history accessor null";
                return null;
            }

            RawDepthHistory rawHistory;
            try
            {
                rawHistory = history.GetHistoryForRead<RawDepthHistory>();
            }
            catch (Exception exception)
            {
                diagnostic = "GetHistoryForRead error: " + exception.Message;
                return null;
            }

            if (rawHistory == null)
            {
                diagnostic = "RawDepthHistory not available";
                return null;
            }

            RTHandle handle;
            try
            {
                handle = rawHistory.GetCurrentTexture(0);
            }
            catch (Exception exception)
            {
                diagnostic = "GetCurrentTexture error: " + exception.Message;
                return null;
            }

            if (handle == null)
            {
                diagnostic = "RawDepthHistory RTHandle null";
                return null;
            }

            RenderTexture depthTexture;
            try
            {
                depthTexture = handle.rt;
            }
            catch (Exception exception)
            {
                diagnostic = "RTHandle.rt error: " + exception.Message;
                return null;
            }

            if (depthTexture == null)
            {
                diagnostic = "RawDepthHistory RenderTexture null";
                return null;
            }

            return depthTexture;
        }

        private void AttachHistory()
        {
            if (_cameraData == null)
            {
                return;
            }

            ICameraHistoryReadAccess access;
            try
            {
                access = _cameraData.history;
            }
            catch
            {
                return;
            }

            if (access == null)
            {
                return;
            }

            if (_historySubscribed && ReferenceEquals(access, _historyAccess))
            {
                return;
            }

            DetachHistory();
            if (_historyRequestHandler == null)
            {
                _historyRequestHandler = new ICameraHistoryReadAccess.HistoryRequestDelegate(OnGatherHistoryRequests);
            }

            try
            {
                access.OnGatherHistoryRequests += _historyRequestHandler;
                _historyAccess = access;
                _historySubscribed = true;
            }
            catch
            {
                _historyAccess = null;
                _historySubscribed = false;
            }
        }

        private void DetachHistory()
        {
            if (_historySubscribed && _historyAccess != null && _historyRequestHandler != null)
            {
                try
                {
                    _historyAccess.OnGatherHistoryRequests -= _historyRequestHandler;
                }
                catch
                {
                }
            }

            _historyAccess = null;
            _historySubscribed = false;
        }

        private void OnGatherHistoryRequests(IPerFrameHistoryAccessTracker tracker)
        {
            if (tracker != null)
            {
                tracker.RequestAccess<RawDepthHistory>();
            }
        }

        private void ReleaseDepthTexture()
        {
            if (_depthTexture == null)
            {
                return;
            }

            _depthTexture.Release();
            UnityEngine.Object.Destroy(_depthTexture);
            _depthTexture = null;
        }

        public void Dispose()
        {
            _active = false;
            _depthValid = false;
            DetachHistory();
            ReleaseDepthTexture();
            if (_copyMaterial != null)
            {
                UnityEngine.Object.Destroy(_copyMaterial);
                _copyMaterial = null;
            }

            if (_commandBuffer != null)
            {
                try
                {
                    _commandBuffer.Release();
                }
                catch
                {
                }

                _commandBuffer = null;
            }

            MaskDepthPrefill.SetSceneDepth(null);
            MaskDepthPrefill.SetShader(null);
            _camera = null;
            _cameraData = null;
        }
    }
}
