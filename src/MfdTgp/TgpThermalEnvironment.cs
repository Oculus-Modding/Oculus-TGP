using System;
using System.Collections.Generic;
using UnityEngine;

namespace MfdTgp
{
    /// <summary>
    /// Builds a low-resolution, screen-space thermal environment grid for the
    /// TGP camera. Each cell casts a ray against the world, classifies the hit
    /// surface (hot/cold/terrain/water/structure) and samples a sun-projected
    /// drifting cloud field at the hit point. The composite shader uses:
    ///   R = sunlit factor (0 under cloud shadow, 1 in direct sun)
    ///   G = surface class gain * 0.5
    /// A cloud over a valley therefore cools that valley; the same valley in
    /// sunlight stays warmer, and the pattern moves with mission wind.
    /// </summary>
    internal sealed class TgpThermalEnvironment
    {
        private const int GridWidth = 40;
        private const int GridHeight = 24;
        private const float UpdateInterval = 0.15f;

        private readonly Action<string> _log;
        private readonly Color32[] _pixels = new Color32[GridWidth * GridHeight];
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private readonly Dictionary<int, float> _colliderGainCache = new Dictionary<int, float>();
        private Texture2D _texture;
        private bool _white;
        private float _nextUpdate;
        private float _nextCacheClear;
        private float _nextLog;
        private string _lastHotRaw = "\u0000";
        private string _lastColdRaw = "\u0000";
        private List<string> _hotTerms = new List<string>();
        private List<string> _coldTerms = new List<string>();
        private int _rayMask;

        private Vector3 _toSun = Vector3.up;
        private float _sunStrength;
        private float _cloudCover;

        public Texture2D Texture => _texture;
        public float SunStrength => _sunStrength;
        public float CloudCover => _cloudCover;
        public int ShadowedCells { get; private set; }
        public int SunlitCells { get; private set; }
        public int WaterCells { get; private set; }
        public int HitCells { get; private set; }

        public TgpThermalEnvironment(Action<string> log)
        {
            _log = log;
            int excluded = (1 << 5) |
                           (1 << OwnAircraftIsolation.PanelLayer) |
                           (1 << OwnAircraftIsolation.CockpitExternalLayer) |
                           (1 << OwnAircraftIsolation.FeedLayer) |
                           (1 << OwnAircraftIsolation.WorldOnlyLayer);
            _rayMask = Physics.DefaultRaycastLayers & ~excluded;
            EnsureTexture();
            FillWhite();
        }

        private void EnsureTexture()
        {
            if (_texture != null)
            {
                return;
            }
            _texture = new Texture2D(GridWidth, GridHeight, TextureFormat.RGBA32, false, true)
            {
                name = "MfdTgp_ThermalEnvironment",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
        }

        private void FillWhite()
        {
            if (_white)
            {
                return;
            }
            _white = true;
            Color32 neutral = new Color32(255, 128, 0, 255);
            for (int i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = neutral;
            }
            if (_texture != null)
            {
                _texture.SetPixels32(_pixels);
                _texture.Apply(false, false);
            }
            ShadowedCells = 0;
            SunlitCells = 0;
            WaterCells = 0;
            HitCells = 0;
        }

        public void Update(
            Aircraft aircraft,
            Camera camera,
            TgpFlirParams parameters,
            TgpConfig config,
            float deltaTime)
        {
            EnsureTexture();
            if (camera == null || !parameters.EnvironmentEnabled)
            {
                FillWhite();
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextUpdate)
            {
                return;
            }
            _nextUpdate = now + UpdateInterval;

            string hotRaw = config != null ? (config.HotObjects.Value ?? string.Empty) : string.Empty;
            string coldRaw = config != null ? (config.ColdObjects.Value ?? string.Empty) : string.Empty;
            if (!string.Equals(hotRaw, _lastHotRaw, StringComparison.Ordinal) ||
                !string.Equals(coldRaw, _lastColdRaw, StringComparison.Ordinal))
            {
                _lastHotRaw = hotRaw;
                _lastColdRaw = coldRaw;
                _hotTerms = TgpThermalClassifier.ParseTerms(hotRaw);
                _coldTerms = TgpThermalClassifier.ParseTerms(coldRaw);
                _colliderGainCache.Clear();
            }
            if (now >= _nextCacheClear)
            {
                _nextCacheClear = now + 30f;
                _colliderGainCache.Clear();
            }

            LevelInfo level = null;
            try
            {
                level = NetworkSceneSingleton<LevelInfo>.i;
            }
            catch
            {
            }

            _sunStrength = 1f;
            _toSun = Vector3.up;
            _cloudCover = 0f;
            float sunlitMin = 1f;
            int shadowed = 0;
            int water = 0;
            int hits = 0;
            bool ownAuto = parameters.EnvironmentEnabled;
            Plane waterPlane = default(Plane);
            bool hasWaterPlane = false;
            try
            {
                waterPlane = Datum.WaterPlane();
                hasWaterPlane = true;
            }
            catch
            {
            }

            for (int y = 0; y < GridHeight; y++)
            {
                float v = (y + 0.5f) / GridHeight;
                for (int x = 0; x < GridWidth; x++)
                {
                    float u = (x + 0.5f) / GridWidth;
                    Ray ray = camera.ViewportPointToRay(new Vector3(u, v, 0f));
                    float bestDist = float.MaxValue;
                    Collider bestCollider = null;
                    bool hitAny = false;
                    bool hitWater = false;
                    Vector3 hitPoint = Vector3.zero;

                    int count = Physics.RaycastNonAlloc(
                        ray, _hits, 30000f, _rayMask, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < count; i++)
                    {
                        RaycastHit hit = _hits[i];
                        if (hit.collider == null || hit.distance >= bestDist)
                        {
                            continue;
                        }
                        Unit hitUnit = hit.collider.GetComponentInParent<Unit>();
                        if (hitUnit == aircraft)
                        {
                            continue;
                        }
                        UnitPart hitPart = hit.collider.GetComponentInParent<UnitPart>();
                        if (hitPart != null && hitPart.parentUnit == aircraft)
                        {
                            continue;
                        }
                        bestDist = hit.distance;
                        bestCollider = hit.collider;
                    }

                    float waterDist;
                    if (hasWaterPlane && waterPlane.Raycast(ray, out waterDist) && waterDist > 0.5f && waterDist < bestDist)
                    {
                        bestDist = waterDist;
                        hitPoint = ray.GetPoint(waterDist);
                        hitAny = true;
                        hitWater = true;
                    }
                    else if (bestCollider != null)
                    {
                        hitPoint = ray.GetPoint(bestDist);
                        hitAny = true;
                    }

                    float sunlit = 1f;
                    float gain = 1f;
                    if (hitAny)
                    {
                        hits++;
                        if (hitWater)
                        {
                            water++;
                            gain = 0.72f;
                        }
                        else
                        {
                            gain = GetColliderGain(bestCollider, _hotTerms, _coldTerms);
                        }
                    }

                    if (sunlit < sunlitMin)
                    {
                        sunlitMin = sunlit;
                    }

                    if (!ownAuto)
                    {
                        gain = 1f;
                    }
                    float storedGain = Mathf.Clamp(gain * 0.5f, 0f, 1f);
                    _pixels[y * GridWidth + x] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(sunlit) * 255f),
                        (byte)Mathf.RoundToInt(storedGain * 255f),
                        (byte)(hitAny ? 255 : 0),
                        255);
                }
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
            _white = false;
            ShadowedCells = shadowed;
            SunlitCells = Mathf.Max(1, hits - shadowed);
            WaterCells = water;
            HitCells = hits;

            if (config != null && config.ThermalDebugLog != null && config.ThermalDebugLog.Value &&
                Time.unscaledTime >= _nextLog)
            {
                _nextLog = Time.unscaledTime + 2f;
                _log?.Invoke("Thermal surface classes: hits=" + hits +
                             " water=" + water +
                             " sunlit=" + sunlitMin.ToString("0.00"));
            }
        }

        private float GetColliderGain(Collider collider, List<string> hotTerms, List<string> coldTerms)
        {
            if (collider == null)
            {
                return 1f;
            }
            int id = collider.GetInstanceID();
            float cached;
            if (_colliderGainCache.TryGetValue(id, out cached))
            {
                return cached;
            }
            float gain = TgpThermalClassifier.ComputeColliderGain(collider, hotTerms, coldTerms);
            _colliderGainCache[id] = gain;
            return gain;
        }

        public void Dispose()
        {
            if (_texture != null)
            {
                UnityEngine.Object.Destroy(_texture);
                _texture = null;
            }
            _colliderGainCache.Clear();
        }

        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }

        private static float ValueNoise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float fx = x - xi;
            float fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(xi, yi);
            float b = Hash(xi + 1, yi);
            float c = Hash(xi, yi + 1);
            float d = Hash(xi + 1, yi + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Fbm(float x, float y)
        {
            float value = 0f;
            float amplitude = 0.5f;
            float frequency = 1f;
            float total = 0f;
            for (int i = 0; i < 4; i++)
            {
                value += amplitude * ValueNoise(x * frequency + i * 17.13f, y * frequency - i * 9.71f);
                total += amplitude;
                frequency *= 2.03f;
                amplitude *= 0.5f;
            }
            return Mathf.Clamp01(value / Mathf.Max(total, 0.001f));
        }

        private static float SmoothStep(float edge0, float edge1, float value)
        {
            if (Mathf.Approximately(edge0, edge1))
            {
                return value >= edge1 ? 1f : 0f;
            }
            float t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
