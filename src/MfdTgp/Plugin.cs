using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace MfdTgp
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class TgpMfdPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.yaeger.mfdtgp";
        public const string Name = "MFD Targeting Pod";
        public const string Version = "0.1.0";

        internal static TgpMfdPlugin Instance { get; private set; }

        private TgpConfig _config;
        private AssetBundle _bundle;
        private Shader _compositeShader;
        private Shader _maskShader;
        private Shader _meterShader;
        private Shader _depthCopyShader;
        private Shader _depthPrefillShader;
        private Shader _plumeShader;
        private Shader _uvProbeShader;
        private Shader _thermalBlurShader;
        private TgpHost _host;
        private float _nextDiscovery;
        private bool _hooksInstalled;

        public Shader CompositeShader => _compositeShader;
        public Shader MaskShader => _maskShader;
        public Shader MeterShader => _meterShader;
        public Shader DepthCopyShader => _depthCopyShader;
        public Shader DepthPrefillShader => _depthPrefillShader;
        public Shader PlumeShader => _plumeShader;
        public Shader UvProbeShader => _uvProbeShader;
        public Shader ThermalBlurShader => _thermalBlurShader;
        internal TgpHost CurrentHost => _host;

        private void Awake()
        {
            Instance = this;
            _config = new TgpConfig(Config);
            LoadShaderBundle();
            if (_compositeShader == null || _maskShader == null)
            {
                Logger.LogError("MFD TGP shaders are missing. Expected mfdtgp.bundle next to MfdTgp.dll.");
                return;
            }

            try
            {
                Harmony harmony = new Harmony(Guid);
                harmony.PatchAll(typeof(TacScreenInitPatch));
                harmony.PatchAll(typeof(TargetCamSetTargetCamPatch));
                harmony.PatchAll(typeof(TargetCamSetLandingCamPatch));
                _hooksInstalled = true;
            }
            catch (Exception exception)
            {
                Logger.LogError("MFD TGP Harmony setup failed: " + exception);
                return;
            }

            Logger.LogInfo(Name + " " + Version + " loaded. Toggle key: " + _config.ToggleKey.Value);
        }

        private void LoadShaderBundle()
        {
            try
            {
                string directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(directory))
                {
                    directory = Path.Combine(Paths.PluginPath, "MfdTgp");
                }

                string bundlePath = Path.Combine(directory, "mfdtgp.bundle");
                if (!File.Exists(bundlePath))
                {
                    bundlePath = Path.Combine(directory, "mfdtgp");
                }
                if (!File.Exists(bundlePath))
                {
                    Logger.LogError("Shader bundle not found. Expected mfdtgp.bundle next to MfdTgp.dll.");
                    return;
                }

                _bundle = AssetBundle.LoadFromFile(bundlePath);
                if (_bundle == null)
                {
                    Logger.LogError("Could not load shader bundle: " + bundlePath);
                    return;
                }

                Shader[] shaders = _bundle.LoadAllAssets<Shader>();
                for (int i = 0; i < shaders.Length; i++)
                {
                    Shader shader = shaders[i];
                    if (shader == null)
                    {
                        continue;
                    }
                    if (shader.name == "MfdTgp/FlirComposite")
                    {
                        _compositeShader = shader;
                    }
                    else if (shader.name == "MfdTgp/ThermalMask")
                    {
                        _maskShader = shader;
                    }
                    else if (shader.name == "MfdTgp/Meter")
                    {
                        _meterShader = shader;
                    }
                    else if (shader.name == "MfdTgp/DepthCopy")
                    {
                        _depthCopyShader = shader;
                    }
                    else if (shader.name == "MfdTgp/DepthPrefill")
                    {
                        _depthPrefillShader = shader;
                    }
                    else if (shader.name == "MfdTgp/ThermalPlume")
                    {
                        _plumeShader = shader;
                    }
                    else if (shader.name == "MfdTgp/UvIslandProbe")
                    {
                        _uvProbeShader = shader;
                    }
                    else if (shader.name == "MfdTgp/ThermalMaskBlur")
                    {
                        _thermalBlurShader = shader;
                    }
                }

                Logger.LogInfo("Shader bundle loaded: " + bundlePath +
                               " composite=" + (_compositeShader != null) +
                               " mask=" + (_maskShader != null) +
                               " meter=" + (_meterShader != null) +
                               " depthCopy=" + (_depthCopyShader != null) +
                               " depthPrefill=" + (_depthPrefillShader != null) +
                               " plume=" + (_plumeShader != null) +
                               " uvProbe=" + (_uvProbeShader != null) +
                               " thermalBlur=" + (_thermalBlurShader != null));
            }
            catch (Exception exception)
            {
                Logger.LogError("Shader bundle load failed: " + exception.Message);
            }
        }

        private void Update()
        {
            if (!_hooksInstalled || _config == null)
            {
                return;
            }

            if (_host != null)
            {
                if (_host.IsAlive)
                {
                    try
                    {
                        _host.Tick(Time.unscaledDeltaTime);
                    }
                    catch (Exception exception)
                    {
                        Logger.LogError("TGP host tick failed: " + exception);
                        DisposeHost();
                    }
                }
                else
                {
                    DisposeHost();
                }
            }

            if (_host == null && Time.unscaledTime >= _nextDiscovery)
            {
                _nextDiscovery = Time.unscaledTime + 1f;
                TryDiscoverHost();
            }
        }

        private void TryDiscoverHost()
        {
            if (!_config.Enabled.Value)
            {
                return;
            }

            Aircraft aircraft = null;
            try
            {
                if (SceneSingleton<CombatHUD>.i != null)
                {
                    aircraft = SceneSingleton<CombatHUD>.i.aircraft;
                }
            }
            catch
            {
            }

            if (aircraft == null)
            {
                return;
            }

            TacScreen tacScreen = aircraft.GetComponentInChildren<TacScreen>(true);
            if (tacScreen == null)
            {
                return;
            }

            Cockpit cockpit = aircraft.cockpit != null
                ? aircraft.cockpit.GetComponent<Cockpit>()
                : null;
            if (cockpit == null)
            {
                cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
            }
            OnTacScreenInitialized(tacScreen, aircraft, cockpit);
        }

        internal void OnTacScreenInitialized(TacScreen tacScreen, Aircraft aircraft, Cockpit cockpit)
        {
            if (tacScreen == null || aircraft == null || _config == null || !_config.Enabled.Value)
            {
                return;
            }

            if (_host != null)
            {
                if (_host.IsAlive && _host.Aircraft == aircraft)
                {
                    return;
                }
                DisposeHost();
            }

            if (!AircraftFilter.IsSupported(aircraft, tacScreen, _config))
            {
                Logger.LogInfo("Skipping non-fixed-wing/unsupported aircraft for MFD TGP: " + tacScreen.name);
                return;
            }

            try
            {
                _host = new TgpHost(this, tacScreen, aircraft, cockpit, _config, Logger.LogInfo);
            }
            catch (Exception exception)
            {
                Logger.LogError("Could not create TGP MFD host: " + exception);
                _host = null;
            }
        }

        private void DisposeHost()
        {
            TgpHost host = _host;
            _host = null;
            if (host != null)
            {
                try
                {
                    host.Dispose();
                }
                catch (Exception exception)
                {
                    Logger.LogWarning("TGP host dispose warning: " + exception.Message);
                }
            }
        }

        internal bool ShouldSuppressTargetCam(TargetCam targetCam)
        {
            if (targetCam == null || _host == null || !_host.IsActive || _host.Aircraft == null)
            {
                return false;
            }
            return _host.Aircraft.targetCam == targetCam;
        }

        internal void NotifyTargetCamStateChanged()
        {
            // TargetCam suppression is read live from ShouldSuppressTargetCam.
        }

        private void OnDestroy()
        {
            if (!_hooksInstalled)
            {
                return;
            }
            DisposeHost();
            ScreenUvProbe.ClearCache();
            _hooksInstalled = false;
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }
        }

        private void OnApplicationQuit()
        {
            DisposeHost();
        }
    }

    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class TacScreenInitPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TacScreen __instance, Aircraft aircraft, Cockpit cockpit)
        {
            TgpMfdPlugin plugin = TgpMfdPlugin.Instance;
            if (plugin != null)
            {
                plugin.OnTacScreenInitialized(__instance, aircraft, cockpit);
            }
        }
    }

    [HarmonyPatch(typeof(TargetCam), "SetTargetCam")]
    internal static class TargetCamSetTargetCamPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(TargetCam __instance)
        {
            TgpMfdPlugin plugin = TgpMfdPlugin.Instance;
            return plugin == null || !plugin.ShouldSuppressTargetCam(__instance);
        }
    }

    [HarmonyPatch(typeof(TargetCam), "SetLandingCam")]
    internal static class TargetCamSetLandingCamPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(TargetCam __instance)
        {
            TgpMfdPlugin plugin = TgpMfdPlugin.Instance;
            return plugin == null || !plugin.ShouldSuppressTargetCam(__instance);
        }
    }
}
