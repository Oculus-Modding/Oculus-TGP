using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MfdTgp
{
    /// <summary>
    /// Cloud-shadow ground cooling adapted from Oculus Optical System.
    /// Reads the game's active direct light cloud-shadow cookie and exposes
    /// it through _MfdTgpCloud* shader globals. MfdTgpCloud.hlsl reconstructs
    /// ground world position from the TGP depth texture and samples the cookie,
    /// so valley/terrain pixels shaded by the game's clouds become colder
    /// while sunlit ground stays warm.
    /// </summary>
    internal sealed class TgpCloudCooling
    {
        private readonly Action<string> _log;
        private Light _cachedLight;
        private Texture _cachedCookie;
        private UniversalAdditionalLightData _cachedLightData;
        private Matrix4x4 _worldToLight = Matrix4x4.identity;
        private Vector4 _cookieOffsetSize = new Vector4(0f, 0f, 1f, 1f);
        private Vector4 _cookieTexelSize = new Vector4(1f, 1f, 1f, 1f);
        private bool _cookieAlpha;
        private bool _cacheValid;
        private float _nextQueryTime;
        private bool _warningLogged;
        private int _lightInstanceId;
        private int _cookieInstanceId;
        private string _cookieInfo = "none";
        private string _status = "disabled";
        private bool _active;
        private bool _cookieAvailable;

        public TgpCloudCooling(Action<string> log)
        {
            _log = log;
        }

        public bool IsActive => _active;
        public bool CookieAvailable => _cookieAvailable;
        public string Status => _status;
        public string CookieInfo => _cookieInfo;

        public void Update(Aircraft aircraft, bool enabled, float strength)
        {
            _active = false;
            _cookieAvailable = false;

            if (!enabled || strength <= 0.0001f)
            {
                _cacheValid = false;
                _nextQueryTime = 0f;
                _status = !enabled ? "disabled" : "strength zero";
                Shader.SetGlobalFloat(TgpGlobals.CloudActive, 0f);
                return;
            }

            if (aircraft == null)
            {
                _status = "no session";
                Shader.SetGlobalFloat(TgpGlobals.CloudActive, 0f);
                return;
            }

            float now = Time.unscaledTime;
            if (_cacheValid &&
                (_cachedLight == null || _cachedCookie == null || _cachedLightData == null))
            {
                _cacheValid = false;
                _nextQueryTime = 0f;
            }

            if (now >= _nextQueryTime)
            {
                _nextQueryTime = now + 0.25f;
                _cacheValid = Query();
            }

            if (!_cacheValid)
            {
                Shader.SetGlobalFloat(TgpGlobals.CloudActive, 0f);
                return;
            }

            _active = true;
            _cookieAvailable = true;
            _status = "active";
            Shader.SetGlobalTexture(TgpGlobals.CloudShadow, _cachedCookie);
            Shader.SetGlobalMatrix(TgpGlobals.CloudWorldToLight, _worldToLight);
            Shader.SetGlobalVector(TgpGlobals.CloudCookieOffsetSize, _cookieOffsetSize);
            Shader.SetGlobalVector(TgpGlobals.CloudTexelSize, _cookieTexelSize);
            Shader.SetGlobalFloat(TgpGlobals.CloudStrength, Mathf.Clamp01(strength));
            Shader.SetGlobalFloat(TgpGlobals.CloudCookieAlpha, _cookieAlpha ? 1f : 0f);
            Shader.SetGlobalFloat(TgpGlobals.CloudActive, 1f);
        }

        public void Deactivate()
        {
            _active = false;
            _cookieAvailable = false;
            _cacheValid = false;
            _nextQueryTime = 0f;
            _status = "inactive";
            Shader.SetGlobalFloat(TgpGlobals.CloudActive, 0f);
        }

        private bool Query()
        {
            try
            {
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level == null)
                {
                    _status = "no level";
                    return false;
                }

                Light light = level.GetActiveDirectLight();
                if (light == null)
                {
                    _status = "no active light";
                    return false;
                }

                if (_lightInstanceId != light.GetInstanceID())
                {
                    _lightInstanceId = light.GetInstanceID();
                }

                Texture cookie = light.cookie;
                if (cookie == null)
                {
                    _status = "no cloud cookie";
                    return false;
                }

                if (cookie is RenderTexture cookieRt &&
                    (!cookieRt.IsCreated() || cookieRt.width < 2 || cookieRt.height < 2))
                {
                    _status = "cookie not created";
                    return false;
                }

                if (cookie.width < 2 || cookie.height < 2)
                {
                    _status = "invalid cookie size";
                    return false;
                }

                UniversalAdditionalLightData lightData =
                    light.GetComponent<UniversalAdditionalLightData>();
                if (lightData == null)
                {
                    _status = "no light data";
                    return false;
                }

                Vector2 offset = lightData.lightCookieOffset;
                Vector2 size = lightData.lightCookieSize;
                if (!(size.x > 0.001f) || !(size.y > 0.001f) ||
                    float.IsNaN(offset.x) || float.IsNaN(offset.y) ||
                    float.IsNaN(size.x) || float.IsNaN(size.y) ||
                    float.IsInfinity(offset.x) || float.IsInfinity(offset.y) ||
                    float.IsInfinity(size.x) || float.IsInfinity(size.y))
                {
                    _status = "invalid cookie bounds";
                    return false;
                }

                int cookieId = cookie.GetInstanceID();
                if (cookieId != _cookieInstanceId)
                {
                    _cookieInstanceId = cookieId;
                    string format = cookie is RenderTexture rt
                        ? rt.format.ToString()
                        : (cookie is Texture2D tex ? tex.format.ToString() : "unknown");
                    _cookieInfo = cookie.name + " " + cookie.width + "x" + cookie.height + " " + format;
                }

                _cookieAlpha = cookie is Texture2D cookieTex &&
                               cookieTex.format == TextureFormat.Alpha8;
                _worldToLight = light.transform.worldToLocalMatrix;
                _cookieOffsetSize = new Vector4(offset.x, offset.y, size.x, size.y);
                _cookieTexelSize = new Vector4(
                    1f / Mathf.Max(1, cookie.width),
                    1f / Mathf.Max(1, cookie.height),
                    cookie.width,
                    cookie.height);
                _cachedLight = light;
                _cachedCookie = cookie;
                _cachedLightData = lightData;
                return true;
            }
            catch (Exception exception)
            {
                if (!_warningLogged)
                {
                    _warningLogged = true;
                    _log?.Invoke("Cloud ground cooling query failed: " + exception.Message);
                }

                _status = "error: " + exception.Message;
                return false;
            }
        }
    }
}
