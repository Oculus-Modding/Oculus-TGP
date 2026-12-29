using System;
using UnityEngine;

namespace MfdTgp
{
    internal enum TgpMeteringRegion
    {
        FullFrame = 0,
        Center50 = 1,
        Spot25 = 2
    }

    internal enum TgpBlackSkyMode
    {
        Trim = 0,
        Include = 1
    }

    /// <summary>
    /// FLIR auto-exposure EV solver adapted from Oculus Optical System's
    /// Plugin.UpdateExposureEstimate / ComputeFeedExposureEv. It solves an EV
    /// against the shared WHOT-domain tone curve from linear 32x32 meter
    /// samples, trims black sky, caps highlight EV with the p98 sample, and
    /// smoothly tracks the target. WHOT and BHOT share the exact same solve.
    /// </summary>
    internal sealed class TgpAutoExposure
    {
        private const int MeterSize = 32;
        private const int MeterSamples = MeterSize * MeterSize;

        private readonly Action<string> _log;
        private readonly TgpConfig _config;
        private readonly float[] _meterLumaScratch = new float[MeterSamples];
        private readonly float[] _meterWeightScratch = new float[MeterSamples];

        private float _nextExposureUpdate;
        private float _runtimeEv;
        private float _desiredEv;
        private float _measuredSignal;
        private float _measuredPrePolarity;
        private float _trimmedLuma;
        private float _toneKnee;
        private float _exposure = 1f;
        private float _manualGain = 1f;
        private float _resume;
        private float _sceneLumaEstimate;
        private float _manualContrastMultiplier = 1f;
        private float _manualEvTrim;
        private float _meterAge;
        private bool _meterSamplesValid;
        private int _meterStart;
        private int _meterEnd;
        private int _includedSamples;
        private float _blackCutoff;
        private bool _auto = true;
        private bool _hasUpdate;

        public TgpAutoExposure(Action<string> log, TgpConfig config)
        {
            _log = log;
            _config = config;
        }

        public float Exposure => _exposure;
        public float RuntimeEv => _runtimeEv;
        public float DesiredEv => _desiredEv;
        public float MeasuredSignal => _measuredSignal;
        public float MeasuredPrePolarity => _measuredPrePolarity;
        public float TrimmedLuma => _trimmedLuma;
        public float ToneKnee => _toneKnee;
        public float ErrorEv => _desiredEv - _runtimeEv;
        public float MeterAge => _meterAge;
        public bool Auto => _auto;
        public bool HasUpdate => _hasUpdate;

        public float ManualContrastMultiplier
        {
            get { return _manualContrastMultiplier; }
            set { _manualContrastMultiplier = Mathf.Clamp(value, 0.25f, 4f); }
        }

        public void AdjustManualExposure(float deltaEv)
        {
            _manualEvTrim = Mathf.Clamp(_manualEvTrim + deltaEv, -12f, 12f);
        }

        public void AdjustManualContrast(float factor)
        {
            _manualContrastMultiplier = Mathf.Clamp(_manualContrastMultiplier * factor, 0.25f, 4f);
        }

        public void Reset()
        {
            _nextExposureUpdate = 0f;
            _runtimeEv = 0f;
            _desiredEv = 0f;
            _measuredSignal = 0.5f;
            _measuredPrePolarity = 0.5f;
            _trimmedLuma = 0f;
            _toneKnee = 0.5f;
            _exposure = 1f;
            _manualGain = 1f;
            _resume = 0f;
            _sceneLumaEstimate = 0.25f;
            _manualContrastMultiplier = 1f;
            _manualEvTrim = 0f;
            _meterAge = 0f;
            _meterSamplesValid = false;
            _meterStart = 0;
            _meterEnd = 0;
            _includedSamples = 0;
            _blackCutoff = 0f;
            _hasUpdate = false;
            _auto = true;
        }

        public void Update(TgpMetering meter, bool auto, float deltaTime)
        {
            float interval = Mathf.Clamp(
                _config != null ? _config.AutoExposureUpdateRate.Value : 0.25f,
                0.1f,
                2f);
            float now = Time.unscaledTime;
            _auto = auto;
            if (_hasUpdate && now < _nextExposureUpdate)
            {
                return;
            }

            _nextExposureUpdate = now + interval;
            _hasUpdate = true;

            float target = ClampExposureTarget(Mathf.Clamp(
                _config != null ? _config.AutoExposureBrightnessTarget.Value : 0.5f,
                0.05f,
                0.95f));
            float whotTarget = Mathf.Clamp(target, 0.02f, 0.98f);
            _toneKnee = ComputeToneKnee(whotTarget);

            float desiredEv;
            float measuredSignal = _measuredSignal;
            bool meterHasResult = meter != null && meter.HasResult;
            bool meterFresh = meterHasResult &&
                              now - meter.LastUpdateTime <= Mathf.Max(0.5f, interval * 3f);
            _meterAge = meterHasResult ? Mathf.Max(0f, now - meter.LastUpdateTime) : 0f;

            bool haveFeedSamples = false;
            if (meterFresh)
            {
                desiredEv = ComputeFeedExposureEv(meter, whotTarget, out measuredSignal);
                _sceneLumaEstimate = Mathf.Max(meter.LastLuma, 0.0001f);
                haveFeedSamples = _meterSamplesValid;
                if (haveFeedSamples)
                {
                    _resume = Mathf.Min(1f, _resume + interval / 0.75f);
                }
                else
                {
                    _resume = 0f;
                    desiredEv = _runtimeEv;
                }
            }
            else if (meter != null && !meter.IsUnsupported)
            {
                // Feed metering exists but has no fresh readback yet (startup,
                // black feed). Hold the last EV and re-arm the resume ramp.
                _resume = 0f;
                desiredEv = _runtimeEv;
            }
            else
            {
                // Ambient fallback is only used when feed metering is
                // unavailable on the platform.
                _resume = 1f;
                float ambient = Mathf.Max(EstimateAmbientLuma(), 0.0001f);
                float smoothing = 1f - Mathf.Exp(
                    -Mathf.Max(_config != null ? _config.AutoExposureSpeed.Value : 1.3f, 0.1f) * interval);
                _sceneLumaEstimate = Mathf.Lerp(_sceneLumaEstimate, ambient, smoothing);
                desiredEv = ComputeAmbientExposureEv(_sceneLumaEstimate, whotTarget, out measuredSignal);
            }

            _desiredEv = desiredEv;
            _measuredSignal = measuredSignal;

            float currentEv = _runtimeEv;
            if (!auto)
            {
                currentEv = 0f;
                _resume = 1f;
            }
            else
            {
                float error = desiredEv - currentEv;
                float deadband = _config != null ? _config.AutoExposureDeadband.Value : 0.07f;
                if (Mathf.Abs(error) > deadband)
                {
                    float speed = Mathf.Max(_config != null ? _config.AutoExposureSpeed.Value : 1.3f, 0.1f);
                    // Darken/attack faster to protect highlights; brighten
                    // slightly slower for stable night recovery.
                    float response = error < 0f ? speed * 1.35f : speed * 0.9f;
                    float ramp = Mathf.Clamp01(0.15f + 0.85f * _resume);
                    float step = error * (1f - Mathf.Exp(-response * interval)) * ramp;
                    float maxStep = Mathf.Max(0.2f, speed * interval * 1.15f);
                    step = Mathf.Clamp(step, -maxStep, maxStep);
                    currentEv = Mathf.Clamp(currentEv + step, -14f, 14f);
                }
            }

            _runtimeEv = currentEv;
            float autoGain = auto ? Mathf.Pow(2f, currentEv) : 1f;
            float manualGain = Mathf.Clamp(
                _config != null ? _config.AutoExposureGain.Value : 1f,
                0.25f,
                4f);
            float manualEv;
            if (auto)
            {
                manualEv = Mathf.Clamp(
                    _config != null ? _config.ExposureCompensation.Value : 0f,
                    -3f,
                    3f);
            }
            else
            {
                float baseEv = _config != null ? _config.ManualExposureEv.Value : 0f;
                float comp = _config != null ? _config.ExposureCompensation.Value : 0f;
                manualEv = Mathf.Clamp(baseEv + comp + _manualEvTrim, -12f, 12f);
            }

            float compensation = Mathf.Pow(2f, manualEv);
            _manualGain = manualGain * compensation;
            _exposure = Mathf.Clamp(autoGain * _manualGain, 0.0001f, 65536f);
        }

        public string Describe(TgpMetering meter)
        {
            string source = meter != null && meter.HasResult
                ? (meter.IsUnsupported ? "AMBIENT" : "FEED")
                : (meter != null && meter.IsUnsupported ? "AMBIENT" : "FEED WAIT");
            return source +
                   " luma=" + _sceneLumaEstimate.ToString("0.0000") +
                   " trim=" + _trimmedLuma.ToString("0.0000") +
                   " pre=" + _measuredPrePolarity.ToString("0.000") +
                   " target=" + (_config != null ? _config.AutoExposureBrightnessTarget.Value : 0.5f).ToString("0.000") +
                   " knee=" + _toneKnee.ToString("0.000") +
                   " cut=" + _blackCutoff.ToString("0.0000") +
                   " samples=" + _includedSamples +
                   " EV=" + _runtimeEv.ToString("+0.00;-0.00;0.00") +
                   " desiredEV=" + _desiredEv.ToString("+0.00;-0.00;0.00") +
                   " errEV=" + ErrorEv.ToString("+0.00;-0.00;0.00") +
                   " exp=" + _exposure.ToString("0.00") +
                   " auto=" + (_auto ? "ON" : "OFF");
        }

        private float GetFlirToneFloor()
        {
            return Mathf.Clamp01(_config != null ? _config.Brightness.Value : 0f);
        }

        private float ClampExposureTarget(float target)
        {
            float floor = Mathf.Clamp(GetFlirToneFloor() + 0.10f, 0.02f, 0.95f);
            return Mathf.Clamp(target, floor, 0.98f);
        }

        private float ComputeFeedExposureEv(TgpMetering meter, float target, out float measuredSignal)
        {
            measuredSignal = target;
            _includedSamples = 0;
            _blackCutoff = 0f;
            _measuredPrePolarity = 0f;
            _trimmedLuma = 0f;
            _meterSamplesValid = false;
            _meterStart = 0;
            _meterEnd = 0;

            if (meter == null || !meter.HasResult || meter.SampleSize <= 0)
            {
                return 0f;
            }

            float[] samples = meter.LumaSamples;
            int size = meter.SampleSize;
            int available = size * size;
            if (samples == null || samples.Length < available)
            {
                return 0f;
            }

            float blackCutoff = DisplayToSceneLinear(0.0015f);
            bool includeBlackSky = _config != null &&
                                   _config.AutoExposureBlackSkyMode.Value == TgpBlackSkyMode.Include;
            TgpMeteringRegion region = _config != null
                ? _config.AutoExposureMeteringRegion.Value
                : TgpMeteringRegion.FullFrame;
            int count = 0;
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float raw = samples[y * size + x];
                    if (!includeBlackSky && raw <= blackCutoff)
                    {
                        continue;
                    }

                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float weight = GetMeteringRegionWeight(region, nx, ny);
                    if (weight <= 0.0001f)
                    {
                        continue;
                    }

                    _meterLumaScratch[count] = raw;
                    _meterWeightScratch[count] = weight;
                    count++;
                }
            }

            if (count == 0)
            {
                measuredSignal = target;
                return _runtimeEv;
            }

            Array.Sort(_meterLumaScratch, _meterWeightScratch, 0, count);

            int trimCount = 0;
            if (!includeBlackSky)
            {
                float trimFraction = Mathf.Clamp01(
                    _config != null ? _config.AutoExposureBlackSkyTrim.Value : 0.3f);
                float lumaThreshold = DisplayToSceneLinear(Mathf.Lerp(0.0015f, 0.08f, trimFraction));
                int darkCount = 0;
                for (int i = 0; i < count; i++)
                {
                    if (_meterLumaScratch[i] <= lumaThreshold)
                    {
                        darkCount++;
                    }
                }

                int maxTrim = Mathf.FloorToInt(count * trimFraction);
                trimCount = Mathf.Clamp(darkCount, 0, Mathf.Max(0, maxTrim));
                if (count - trimCount < Mathf.Max(8, count / 4))
                {
                    trimCount = 0;
                }
            }

            int highlightTrim = Mathf.Clamp(Mathf.RoundToInt(count * 0.02f), 0, Mathf.Max(0, count / 4));
            int start = trimCount;
            int end = Mathf.Clamp(count - highlightTrim, start + 1, count);
            int included = end - start;
            int minSamples = Mathf.Max(16, Mathf.CeilToInt(available * 0.01f));
            if (included < minSamples && trimCount > 0)
            {
                trimCount = 0;
                start = 0;
                end = Mathf.Clamp(count - highlightTrim, 1, count);
                included = end - start;
            }

            if (included < minSamples || _meterLumaScratch[count - 1] < DisplayToSceneLinear(0.002f))
            {
                _includedSamples = 0;
                _blackCutoff = 0f;
                _trimmedLuma = 0f;
                _measuredPrePolarity = 0f;
                measuredSignal = target;
                return _runtimeEv;
            }

            _includedSamples = included;
            _blackCutoff = start > 0 ? _meterLumaScratch[start] : 0f;
            _trimmedLuma = WeightedLumaAverage(start, end);
            _meterStart = start;
            _meterEnd = end;
            _meterSamplesValid = true;

            float ev = FindExposureEvForSamples(target, start, end);
            float p98Luma = WeightedPercentileLuma(start, end, 0.98f);
            float evCap = FindExposureEvForSingleLuma(p98Luma, 0.95f);
            if (ev > evCap)
            {
                ev = evCap;
            }

            float prePolarity = EvaluateMeterSamples(ev, start, end);
            _measuredPrePolarity = prePolarity;
            measuredSignal = prePolarity;
            return ev;
        }

        private float ComputeAmbientExposureEv(float luma, float target, out float measuredSignal)
        {
            _includedSamples = 0;
            _blackCutoff = 0f;
            _trimmedLuma = Mathf.Max(luma, 0f);
            float low = -16f;
            float high = 16f;
            for (int i = 0; i < 28; i++)
            {
                float mid = (low + high) * 0.5f;
                float signal = EvaluateToneSignal(luma, Mathf.Pow(2f, mid));
                if (signal < target)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            float ev = (low + high) * 0.5f;
            float prePolarity = EvaluateToneSignal(luma, Mathf.Pow(2f, ev));
            _measuredPrePolarity = prePolarity;
            measuredSignal = prePolarity;
            return ev;
        }

        private float WeightedLumaAverage(int start, int end)
        {
            float sum = 0f;
            float weightSum = 0f;
            for (int i = start; i < end; i++)
            {
                float weight = _meterWeightScratch[i];
                if (weight <= 0.0001f)
                {
                    continue;
                }

                sum += _meterLumaScratch[i] * weight;
                weightSum += weight;
            }

            return weightSum > 0.0001f ? sum / weightSum : 0f;
        }

        private float FindExposureEvForSamples(float target, int start, int end)
        {
            float low = -16f;
            float high = 16f;
            for (int i = 0; i < 28; i++)
            {
                float mid = (low + high) * 0.5f;
                float signal = EvaluateMeterSamples(mid, start, end);
                if (signal < target)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            return (low + high) * 0.5f;
        }

        private float FindExposureEvForSingleLuma(float luma, float target)
        {
            float low = -16f;
            float high = 16f;
            for (int i = 0; i < 28; i++)
            {
                float mid = (low + high) * 0.5f;
                float signal = EvaluateToneSignal(luma, Mathf.Pow(2f, mid));
                if (signal < target)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            return (low + high) * 0.5f;
        }

        private float WeightedPercentileLuma(int start, int end, float fraction)
        {
            float totalWeight = 0f;
            for (int i = start; i < end; i++)
            {
                totalWeight += Mathf.Max(_meterWeightScratch[i], 0f);
            }

            if (totalWeight <= 0.0001f)
            {
                return 0f;
            }

            float targetWeight = totalWeight * Mathf.Clamp01(fraction);
            float accumulated = 0f;
            for (int i = start; i < end; i++)
            {
                accumulated += Mathf.Max(_meterWeightScratch[i], 0f);
                if (accumulated >= targetWeight)
                {
                    return _meterLumaScratch[i];
                }
            }

            return _meterLumaScratch[end - 1];
        }

        private float EvaluateMeterSamples(float ev, int start, int end)
        {
            float gain = Mathf.Pow(2f, ev);
            float sum = 0f;
            float weightSum = 0f;
            for (int i = start; i < end; i++)
            {
                float weight = _meterWeightScratch[i];
                if (weight <= 0.0001f)
                {
                    continue;
                }

                sum += EvaluateToneSignal(_meterLumaScratch[i], gain) * weight;
                weightSum += weight;
            }

            return weightSum > 0.0001f ? sum / weightSum : 0f;
        }

        private float EvaluateToneSignal(float rawLuma, float gain)
        {
            float contrast = _config != null ? Mathf.Max(_config.Contrast.Value, 0.01f) : 1.382f;
            float flirGain = _config != null ? Mathf.Max(_config.Gain.Value, 0.01f) : 0.6378453f;
            float gamma = _config != null ? Mathf.Max(_config.Gamma.Value, 0.01f) : 0.404f;
            float brightness = _config != null ? _config.Brightness.Value : 0f;
            float blackLevel = _config != null ? Mathf.Clamp01(_config.BlackLevel.Value) : 0f;
            if (!_auto)
            {
                contrast *= _manualContrastMultiplier;
            }

            float exposed = Mathf.Max(rawLuma, 0f) * Mathf.Max(gain, 0.0001f);
            float drive = exposed * contrast * flirGain;
            float shaped = ApplyToneShoulder(drive, _toneKnee);
            float display = Mathf.Clamp01(
                Mathf.Pow(Mathf.Clamp01(shaped), gamma) + brightness);
            float linearTone = blackLevel + (1f - blackLevel) * SrgbToLinearExact(display);
            return LinearToSrgbExact(linearTone);
        }

        private float ComputeToneKnee(float whotTarget)
        {
            float headroom = _config != null ? Mathf.Clamp(_config.HighlightHeadroom.Value, 0f, 4f) : 1.25f;
            if (headroom <= 0.001f)
            {
                return 0f;
            }

            float gamma = _config != null ? Mathf.Max(_config.Gamma.Value, 0.01f) : 0.404f;
            return Mathf.Clamp(
                Mathf.Pow(Mathf.Max(whotTarget, 0.001f), 1f / gamma) * Mathf.Pow(2f, headroom),
                0.02f,
                0.95f);
        }

        private static float ApplyToneShoulder(float value, float knee)
        {
            value = Mathf.Max(value, 0f);
            if (knee <= 0.001f)
            {
                return Mathf.Clamp01(value);
            }

            knee = Mathf.Min(knee, 0.95f);
            if (value <= knee)
            {
                return value;
            }

            float width = Mathf.Max(1f - knee, 0.001f);
            return knee + (1f - knee) * (1f - Mathf.Exp(-(value - knee) / width));
        }

        private static float DisplayToSceneLinear(float value)
        {
            return QualitySettings.activeColorSpace == ColorSpace.Linear
                ? SrgbToLinearExact(Mathf.Max(value, 0f))
                : Mathf.Max(value, 0f);
        }

        private static float GetMeteringRegionWeight(TgpMeteringRegion region, float nx, float ny)
        {
            switch (region)
            {
                case TgpMeteringRegion.Center50:
                    return Mathf.Abs(nx) <= 0.5f && Mathf.Abs(ny) <= 0.5f ? 1f : 0f;
                case TgpMeteringRegion.Spot25:
                    return Mathf.Abs(nx) <= 0.25f && Mathf.Abs(ny) <= 0.25f ? 1f : 0f;
                default:
                    return 1f;
            }
        }

        private static float EstimateAmbientLuma()
        {
            Color ambient = RenderSettings.ambientLight;
            float ambientLuma = Mathf.Max(ambient.r, Mathf.Max(ambient.g, ambient.b)) *
                                Mathf.Max(RenderSettings.ambientIntensity, 0f);
            float sun = RenderSettings.sun != null
                ? Mathf.Clamp01(RenderSettings.sun.intensity / 2.5f)
                : 0f;
            return Mathf.Clamp01(ambientLuma * 1.6f + sun * 0.72f);
        }

        private static float SrgbToLinearExact(float c)
        {
            c = Mathf.Max(c, 0f);
            return c <= 0.04045f
                ? c / 12.92f
                : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        private static float LinearToSrgbExact(float c)
        {
            c = Mathf.Clamp01(c);
            return c <= 0.0031308f
                ? c * 12.92f
                : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f;
        }
    }
}
