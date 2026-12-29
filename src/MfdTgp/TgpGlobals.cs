using UnityEngine;

namespace MfdTgp
{
    /// <summary>
    /// Shader property names for the standalone MFD TGP pipeline. These are
    /// deliberately distinct from SeeThroughAirframe/OculusOpticalSystem globals
    /// so both plugins can be installed at the same time without overwriting
    /// each other.
    /// </summary>
    internal static class TgpGlobals
    {
        public static readonly int TargetMaskVP = Shader.PropertyToID("_MfdTgpTargetMaskVP");
        public static readonly int MaskValue = Shader.PropertyToID("_MfdTgpMaskValue");

        public static readonly int ThermalInstancingVersion = Shader.PropertyToID("_MfdTgpThermalInstancingVersion");
        public static readonly int ThermalMaskIntensity = Shader.PropertyToID("_MfdTgpThermalMaskIntensity");
        public static readonly int ThermalMaskHeatOnly = Shader.PropertyToID("_MfdTgpThermalMaskHeatOnly");
        public static readonly int ThermalMaskSize = Shader.PropertyToID("_MfdTgpThermalMaskSize");
        public static readonly int MaskSize = Shader.PropertyToID("_MfdTgpMaskSize");

        public static readonly int ThermalCount = Shader.PropertyToID("_MfdTgpThermalCount");
        public static readonly int ThermalSources = Shader.PropertyToID("_MfdTgpThermalSources");
        public static readonly int ThermalSourceMeta = Shader.PropertyToID("_MfdTgpThermalSourceMeta");
        public static readonly int ThermalColor = Shader.PropertyToID("_MfdTgpThermalColor");
        public static readonly int ThermalIntensity = Shader.PropertyToID("_MfdTgpThermalIntensity");
        public static readonly int ThermalSoftness = Shader.PropertyToID("_MfdTgpThermalSoftness");
        public static readonly int ThermalContourEnabled = Shader.PropertyToID("_MfdTgpThermalContourEnabled");
        public static readonly int ThermalContourColor = Shader.PropertyToID("_MfdTgpThermalContourColor");
        public static readonly int ThermalContourOpacity = Shader.PropertyToID("_MfdTgpThermalContourOpacity");
        public static readonly int ThermalContourBands = Shader.PropertyToID("_MfdTgpThermalContourBands");
        public static readonly int ThermalContourThickness = Shader.PropertyToID("_MfdTgpThermalContourThickness");

        public static readonly int ThermalPlumeVP = Shader.PropertyToID("_MfdTgpThermalPlumeVP");
        public static readonly int ThermalPlumeOpacity = Shader.PropertyToID("_MfdTgpThermalPlumeOpacity");
        public static readonly int ThermalPlumeTurbulence = Shader.PropertyToID("_MfdTgpThermalPlumeTurbulence");

        public static readonly int SourceDepth = Shader.PropertyToID("_MfdTgpSourceDepth");
        public static readonly int SceneDepth = Shader.PropertyToID("_MfdTgpSceneDepth");
        public static readonly int SceneDepthValid = Shader.PropertyToID("_MfdTgpSceneDepthValid");
        public static readonly int SceneZBufferParams = Shader.PropertyToID("_MfdTgpSceneZBufferParams");
        public static readonly int SceneDepthTexelSize = Shader.PropertyToID("_MfdTgpSceneDepthTexelSize");

        public static readonly int FeedCamPos = Shader.PropertyToID("_MfdTgpFeedCamPos");
        public static readonly int FeedCamRight = Shader.PropertyToID("_MfdTgpFeedCamRight");
        public static readonly int FeedCamUp = Shader.PropertyToID("_MfdTgpFeedCamUp");
        public static readonly int FeedCamForward = Shader.PropertyToID("_MfdTgpFeedCamForward");
        public static readonly int FeedTanHalfFov = Shader.PropertyToID("_MfdTgpFeedTanHalfFov");
        public static readonly int FeedAspect = Shader.PropertyToID("_MfdTgpFeedAspect");
        public static readonly int FeedFarClip = Shader.PropertyToID("_MfdTgpFeedFarClip");

        public static readonly int CloudActive = Shader.PropertyToID("_MfdTgpCloudActive");
        public static readonly int CloudStrength = Shader.PropertyToID("_MfdTgpCloudStrength");
        public static readonly int CloudCookieAlpha = Shader.PropertyToID("_MfdTgpCloudCookieAlpha");
        public static readonly int CloudShadow = Shader.PropertyToID("_MfdTgpCloudShadow");
        public static readonly int CloudWorldToLight = Shader.PropertyToID("_MfdTgpCloudWorldToLight");
        public static readonly int CloudCookieOffsetSize = Shader.PropertyToID("_MfdTgpCloudCookieOffsetSize");
        public static readonly int CloudTexelSize = Shader.PropertyToID("_MfdTgpCloudTexelSize");
    }

    /// <summary>
    /// Layer constants used only for thermal line-of-sight masks. These match
    /// the existing SeeThroughAirframe reserved layers so any objects moved
    /// there are ignored while checking heat-source occlusion.
    /// </summary>
    internal static class OwnAircraftIsolation
    {
        public const int PanelLayer = 27;
        public const int CockpitExternalLayer = 29;
        public const int FeedLayer = 30;
        public const int WorldOnlyLayer = 31;
    }
}
