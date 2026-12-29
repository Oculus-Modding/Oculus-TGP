using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace MfdTgp
{
    internal enum TgpPolarity
    {
        WhiteHot = 0,
        BlackHot = 1
    }

    internal sealed class TgpConfig
    {
        private readonly ConfigFile _file;

        // General
        public readonly ConfigEntry<bool> Enabled;
        public readonly ConfigEntry<KeyboardShortcut> ToggleKey;
        public readonly ConfigEntry<string> AircraftWhitelist;
        public readonly ConfigEntry<string> AircraftBlacklist;
        public readonly ConfigEntry<string> MainScreenRegion;
        public readonly ConfigEntry<Vector3> MountOffset;
        public readonly ConfigEntry<float> FeedRate;
        public readonly ConfigEntry<int> FeedHeight;
        public readonly ConfigEntry<Color> HudColor;
        public readonly ConfigEntry<Color> AlertColor;
        public readonly ConfigEntry<Color> WarnColor;
        public readonly ConfigEntry<float> HudScale;

        // Controls
        public readonly ConfigEntry<KeyboardShortcut> SlewUp;
        public readonly ConfigEntry<KeyboardShortcut> SlewDown;
        public readonly ConfigEntry<KeyboardShortcut> SlewLeft;
        public readonly ConfigEntry<KeyboardShortcut> SlewRight;
        public readonly ConfigEntry<KeyboardShortcut> FovIn;
        public readonly ConfigEntry<KeyboardShortcut> FovOut;
        public readonly ConfigEntry<KeyboardShortcut> PolarityKey;
        public readonly ConfigEntry<KeyboardShortcut> AgcKey;
        public readonly ConfigEntry<KeyboardShortcut> LevelDown;
        public readonly ConfigEntry<KeyboardShortcut> LevelUp;
        public readonly ConfigEntry<KeyboardShortcut> SpanNarrow;
        public readonly ConfigEntry<KeyboardShortcut> SpanWide;
        public readonly ConfigEntry<KeyboardShortcut> AcquireKey;
        public readonly ConfigEntry<KeyboardShortcut> BreakLockKey;
        public readonly ConfigEntry<KeyboardShortcut> LaserKey;
        public readonly ConfigEntry<KeyboardShortcut> DeclutterKey;
        public readonly ConfigEntry<KeyboardShortcut> BoresightKey;
        public readonly ConfigEntry<KeyboardShortcut> CalibrateCycleKey;
        public readonly ConfigEntry<KeyboardShortcut> CalibrateResetKey;
        public readonly ConfigEntry<float> SlewRate;
        public readonly ConfigEntry<float> TrackRate;
        public readonly ConfigEntry<float> TrackLead;
        public readonly ConfigEntry<float> TrackSmoothing;
        public readonly ConfigEntry<float> GimbalAzimuthLimit;
        public readonly ConfigEntry<float> GimbalElevationMin;
        public readonly ConfigEntry<float> GimbalElevationMax;
        public readonly ConfigEntry<bool> UseHotasHat;

        // FLIR
        public readonly ConfigEntry<TgpPolarity> DefaultPolarity;
        public readonly ConfigEntry<float> DefaultFov;
        public readonly ConfigEntry<float> MinFov;
        public readonly ConfigEntry<float> MaxFov;
        public readonly ConfigEntry<float> FovStepFactor;
        public readonly ConfigEntry<float> FovSmoothing;
        public readonly ConfigEntry<bool> AutoLevel;
        public readonly ConfigEntry<float> MeteringRate;
        public readonly ConfigEntry<float> AutoExposureSpeed;
        public readonly ConfigEntry<float> AutoExposureDeadband;
        public readonly ConfigEntry<float> AutoExposureGain;
        public readonly ConfigEntry<float> AutoExposureBrightnessTarget;
        public readonly ConfigEntry<TgpMeteringRegion> AutoExposureMeteringRegion;
        public readonly ConfigEntry<float> AutoExposureBlackSkyTrim;
        public readonly ConfigEntry<TgpBlackSkyMode> AutoExposureBlackSkyMode;
        public readonly ConfigEntry<float> AutoExposureUpdateRate;
        public readonly ConfigEntry<float> ExposureCompensation;
        public readonly ConfigEntry<float> ManualExposureEv;
        public readonly ConfigEntry<float> Gain;
        public readonly ConfigEntry<float> Contrast;
        public readonly ConfigEntry<float> Brightness;
        public readonly ConfigEntry<float> Gamma;
        public readonly ConfigEntry<float> HighlightHeadroom;
        public readonly ConfigEntry<float> WhiteClipKnee;
        public readonly ConfigEntry<float> Noise;
        public readonly ConfigEntry<float> Scanlines;
        public readonly ConfigEntry<float> Flicker;
        public readonly ConfigEntry<float> NoiseReduction;
        public readonly ConfigEntry<float> DigitalBlur;
        public readonly ConfigEntry<float> Halation;
        public readonly ConfigEntry<float> Vignette;
        public readonly ConfigEntry<float> BlackLevel;
        public readonly ConfigEntry<float> StartupDuration;
        public readonly ConfigEntry<bool> ThermalGlow;
        public readonly ConfigEntry<float> ThermalIntensity;
        public readonly ConfigEntry<float> ThermalMaskGlow;
        public readonly ConfigEntry<float> ThermalGlowStrength;
        public readonly ConfigEntry<float> ThermalHeatOpacity;
        public readonly ConfigEntry<float> ThermalRadiusScale;
        public readonly ConfigEntry<float> ThermalSoftness;
        public readonly ConfigEntry<bool> ThermalMaskFlipY;
        public readonly ConfigEntry<float> ThermalMaskFeather;
        public readonly ConfigEntry<float> ThermalBodyResolutionScale;
        public readonly ConfigEntry<float> GroundMinimumIntensity;
        public readonly ConfigEntry<bool> PlumeEnabled;
        public readonly ConfigEntry<float> PlumeOpacity;
        public readonly ConfigEntry<float> PlumeLength;
        public readonly ConfigEntry<float> PlumeWidth;
        public readonly ConfigEntry<float> MissilePlumeLength;
        public readonly ConfigEntry<float> MissilePlumeWidth;
        public readonly ConfigEntry<float> PlumeTurbulence;
        public readonly ConfigEntry<float> PlumeMaxRange;
        public readonly ConfigEntry<bool> AutoAcquire;
        public readonly ConfigEntry<float> AutoAcquireRange;
        public readonly ConfigEntry<bool> AutoAcquireRequiresContact;
        public readonly ConfigEntry<float> SkyLevelBHot;
        public readonly ConfigEntry<bool> LogMetering;

        // Thermals
        public readonly ConfigEntry<bool> EnvironmentModel;
        public readonly ConfigEntry<bool> CloudShadows;
        public readonly ConfigEntry<float> CloudCooling;
        public readonly ConfigEntry<float> CloudScale;
        public readonly ConfigEntry<float> CloudCoverage;
        public readonly ConfigEntry<float> EnvironmentStrength;
        public readonly ConfigEntry<string> HotObjects;
        public readonly ConfigEntry<string> ColdObjects;
        public readonly ConfigEntry<bool> ThermalDebugLog;

        public Color PrimaryColor()
        {
            Color c = HudColor.Value;
            c.a = 1f;
            return c;
        }

        /// <summary>
        /// Earlier test builds shipped defaults that collided with stock keys
        /// (F3, T, H, G, L, Backspace, comma, PageUp/PageDown, arrows). Move
        /// only untouched old defaults to the conflict-free scheme; customised
        /// bindings are preserved. Runs once per config.
        /// </summary>
        private void MigrateKeybinds(ConfigFile file)
        {
            ConfigEntry<int> scheme = file.Bind("Internal", "Keybind Scheme", 0,
                "Internal migration marker for TGP control defaults. Do not edit.");
            if (scheme.Value >= 2)
            {
                return;
            }

            MigrateShortcut(ToggleKey, KeyCode.F3, KeyCode.Z);
            MigrateShortcut(SlewUp, KeyCode.UpArrow, KeyCode.I);
            MigrateShortcut(SlewDown, KeyCode.DownArrow, KeyCode.K);
            MigrateShortcut(SlewLeft, KeyCode.LeftArrow, KeyCode.J);
            MigrateShortcut(SlewRight, KeyCode.RightArrow, KeyCode.Semicolon);
            MigrateShortcut(FovIn, KeyCode.PageUp, KeyCode.RightArrow);
            MigrateShortcut(FovOut, KeyCode.PageDown, KeyCode.LeftArrow);
            MigrateShortcut(PolarityKey, KeyCode.H, KeyCode.C);
            MigrateShortcut(AgcKey, KeyCode.G, KeyCode.Y);
            MigrateShortcut(LevelDown, KeyCode.Comma, KeyCode.Minus);
            MigrateShortcut(LevelUp, KeyCode.Period, KeyCode.Equals);
            MigrateShortcut(SpanNarrow, KeyCode.Semicolon, KeyCode.RightBracket);
            MigrateShortcut(SpanWide, KeyCode.Quote, KeyCode.LeftBracket);
            MigrateShortcut(AcquireKey, KeyCode.T, KeyCode.U);
            MigrateShortcut(BreakLockKey, KeyCode.Backspace, KeyCode.End);
            MigrateShortcut(LaserKey, KeyCode.L, KeyCode.P);
            MigrateShortcut(BoresightKey, KeyCode.U, KeyCode.Home);

            // DeclutterKey was O and stays O. If an old config had Boresight
            // on U and Acquire on T, the two migrations above have already
            // moved them to the new conflict-free positions.
            scheme.Value = 2;
            file.Save();
        }

        private static void MigrateShortcut(ConfigEntry<KeyboardShortcut> entry, KeyCode oldKey, KeyCode newKey)
        {
            KeyboardShortcut current = entry.Value;
            bool noModifiers = current.Modifiers == null || !current.Modifiers.Any();
            if (current.MainKey == oldKey && noModifiers)
            {
                entry.Value = new KeyboardShortcut(newKey);
            }
        }

        /// <summary>
        /// The first thermal overview used a provisional level/span tone curve.
        /// Move untouched old tone defaults to the Oculus-derived exposure/tone
        /// defaults once; customised values are left alone.
        /// </summary>
        private void MigrateFlirToneDefaults(ConfigFile file)
        {
            ConfigEntry<int> scheme = file.Bind("Internal", "FLIR Tone Scheme", 0,
                "Internal migration marker for FLIR exposure/tone defaults. Do not edit.");
            if (scheme.Value >= 1)
            {
                return;
            }

            if (Nearly(Gain.Value, 1f)) Gain.Value = 0.6378453f;
            if (Nearly(Contrast.Value, 1.15f)) Contrast.Value = 1.382f;
            if (Nearly(Gamma.Value, 0.9f)) Gamma.Value = 0.404f;
            if (Nearly(BlackLevel.Value, 0.018f)) BlackLevel.Value = 0f;
            if (Nearly(Noise.Value, 0.035f)) Noise.Value = 0.08f;
            if (Nearly(Scanlines.Value, 0.02f)) Scanlines.Value = 0.067f;
            if (Nearly(NoiseReduction.Value, 0.3f)) NoiseReduction.Value = 0.35f;
            scheme.Value = 1;
            file.Save();
        }

        private void MigrateThermalDefaults(ConfigFile file)
        {
            ConfigEntry<int> scheme = file.Bind("Internal", "Thermal Visual Scheme", 0,
                "Internal migration marker for thermal silhouette rendering defaults. Do not edit.");
            if (scheme.Value >= 2)
            {
                return;
            }
            if (scheme.Value < 1 && Nearly(ThermalBodyResolutionScale.Value, 0.75f))
            {
                ThermalBodyResolutionScale.Value = 1.0f;
            }
            if (scheme.Value < 2)
            {
                if (Nearly(Noise.Value, 0.08f)) Noise.Value = 0.045f;
                if (Nearly(Scanlines.Value, 0.067f)) Scanlines.Value = 0.035f;
            }
            scheme.Value = 2;
            file.Save();
        }

        private static bool Nearly(float a, float b)
        {
            return Mathf.Abs(a - b) <= 0.0005f;
        }

        public TgpConfig(ConfigFile file)
        {
            _file = file;

            Enabled = file.Bind("1. General", "Enabled", true,
                "Enable the standalone MFD TGP feature.");
            ToggleKey = file.Bind("1. General", "Toggle TGP Page", new KeyboardShortcut(KeyCode.Z),
                "Enter or leave TGP mode in the local aircraft's cockpit MFD. " +
                "Defaults avoid all stock Nuclear Option keyboard bindings.");
            AircraftWhitelist = file.Bind("1. General", "Aircraft Whitelist", string.Empty,
                "Optional comma-separated aircraft unit names. Empty means all fixed-wing aircraft that have a tacScreen MFD.");
            AircraftBlacklist = file.Bind("1. General", "Aircraft Blacklist", string.Empty,
                "Comma-separated aircraft unit names to exclude.");
            MainScreenRegion = file.Bind("1. General", "Main Screen Region", string.Empty,
                "Optional UV region override [uMin,uMax,vMin,vMax] for modded cockpits with an unrecognised screen mesh. " +
                "Leave empty for the built-in per-aircraft main-MFD regions.");
            MountOffset = file.Bind("1. General", "Mount Offset", new Vector3(0f, -0.9f, 1.2f),
                "Fallback pod camera offset in aircraft local space when the game's target-cam mount is unavailable.");
            FeedRate = file.Bind("1. General", "Feed Update Rate", 30f,
                new ConfigDescription("TGP scene render rate in Hz. The HUD still updates every frame.", new AcceptableValueRange<float>(10f, 60f)));
            FeedHeight = file.Bind("1. General", "Feed Height", 512,
                new ConfigDescription("Height of the TGP render target in pixels. Width follows the MFD aspect.", new AcceptableValueRange<int>(192, 1024)));
            HudColor = file.Bind("1. General", "HUD Color", new Color(0.86f, 0.96f, 0.84f, 1f),
                "Primary TGP HUD color. Keep it bright for readability over white-hot or black-hot video.");
            AlertColor = file.Bind("1. General", "Alert Color", new Color(1f, 0.40f, 0.20f, 1f));
            WarnColor = file.Bind("1. General", "Warning Color", new Color(1f, 0.82f, 0.32f, 1f));
            HudScale = file.Bind("1. General", "HUD Scale", 1f,
                new ConfigDescription("Scale of TGP text and symbology inside the MFD.", new AcceptableValueRange<float>(0.7f, 1.4f)));

            // Keyboard defaults deliberately use only keys that are unbound in
            // Nuclear Option's stock Rewired keyboard map. The mod never
            // consumes input, so unbound keys cannot clash with chat, view,
            // gear, countermeasures, FOV, map or any other stock action.
            const string controls = "2. Controls";
            SlewUp = file.Bind(controls, "Slew Up", new KeyboardShortcut(KeyCode.I));
            SlewDown = file.Bind(controls, "Slew Down", new KeyboardShortcut(KeyCode.K));
            SlewLeft = file.Bind(controls, "Slew Left", new KeyboardShortcut(KeyCode.J));
            SlewRight = file.Bind(controls, "Slew Right", new KeyboardShortcut(KeyCode.Semicolon));
            FovIn = file.Bind(controls, "FOV Narrower", new KeyboardShortcut(KeyCode.RightArrow));
            FovOut = file.Bind(controls, "FOV Wider", new KeyboardShortcut(KeyCode.LeftArrow));
            PolarityKey = file.Bind(controls, "Toggle White/Black Hot", new KeyboardShortcut(KeyCode.C));
            AgcKey = file.Bind(controls, "Toggle AGC/Manual", new KeyboardShortcut(KeyCode.Y));
            LevelDown = file.Bind(controls, "Level Down", new KeyboardShortcut(KeyCode.Minus));
            LevelUp = file.Bind(controls, "Level Up", new KeyboardShortcut(KeyCode.Equals));
            SpanNarrow = file.Bind(controls, "Narrow Span", new KeyboardShortcut(KeyCode.RightBracket));
            SpanWide = file.Bind(controls, "Widen Span", new KeyboardShortcut(KeyCode.LeftBracket));
            AcquireKey = file.Bind(controls, "Cycle / Acquire Target", new KeyboardShortcut(KeyCode.U));
            BreakLockKey = file.Bind(controls, "Break Lock", new KeyboardShortcut(KeyCode.End));
            LaserKey = file.Bind(controls, "Toggle Laser", new KeyboardShortcut(KeyCode.P));
            DeclutterKey = file.Bind(controls, "Cycle Declutter", new KeyboardShortcut(KeyCode.O));
            BoresightKey = file.Bind(controls, "Boresight / Reset LOS", new KeyboardShortcut(KeyCode.Home));
            CalibrateCycleKey = file.Bind(controls, "Calibrate MFD Region", new KeyboardShortcut(KeyCode.F6),
                "Cycle detected MFD screen UV islands for modded cockpits and save the chosen region for this aircraft. Unbound in the stock game.");
            CalibrateResetKey = file.Bind(controls, "Reset MFD Region Calibration", new KeyboardShortcut(KeyCode.F7),
                "Delete the saved per-aircraft MFD region and return to automatic detection. Unbound in the stock game.");
            SlewRate = file.Bind(controls, "Slew Rate", 45f,
                new ConfigDescription("Manual pod slew rate in degrees per second.", new AcceptableValueRange<float>(5f, 180f)));
            TrackRate = file.Bind(controls, "Track Rate", 85f,
                new ConfigDescription("Maximum tracking slew rate in degrees per second.", new AcceptableValueRange<float>(10f, 360f)));
            TrackLead = file.Bind(controls, "Track Lead Time", 0.08f,
                new ConfigDescription("Target motion look-ahead in seconds to keep moving targets centred.", new AcceptableValueRange<float>(0f, 0.5f)));
            TrackSmoothing = file.Bind(controls, "Track Smoothing", 28f,
                new ConfigDescription("Responsiveness of the tracking servo. Higher is tighter; lower is smoother.", new AcceptableValueRange<float>(4f, 60f)));
            GimbalAzimuthLimit = file.Bind(controls, "Gimbal Azimuth Limit", 150f,
                new ConfigDescription("Symmetric azimuth gimbal limit in degrees.", new AcceptableValueRange<float>(10f, 180f)));
            GimbalElevationMin = file.Bind(controls, "Gimbal Elevation Min", -90f,
                new ConfigDescription("Lower elevation gimbal limit in degrees.", new AcceptableValueRange<float>(-90f, 0f)));
            GimbalElevationMax = file.Bind(controls, "Gimbal Elevation Max", 60f,
                new ConfigDescription("Upper elevation gimbal limit in degrees.", new AcceptableValueRange<float>(0f, 90f)));
            UseHotasHat = file.Bind(controls, "Use First HOTAS Hat", true,
                "Use the first hat on the first detected joystick for TGP slew.");

            const string flir = "3. FLIR";
            DefaultPolarity = file.Bind(flir, "Default Polarity", TgpPolarity.WhiteHot);
            DefaultFov = file.Bind(flir, "Default FOV", 12f,
                new ConfigDescription("Field of view in degrees when TGP mode is entered or reset.", new AcceptableValueRange<float>(0.8f, 28f)));
            MinFov = file.Bind(flir, "Minimum FOV", 0.8f,
                new ConfigDescription("Narrowest field of view in degrees.", new AcceptableValueRange<float>(0.3f, 5f)));
            MaxFov = file.Bind(flir, "Maximum FOV", 28f,
                new ConfigDescription("Widest field of view in degrees.", new AcceptableValueRange<float>(8f, 60f)));
            FovStepFactor = file.Bind(flir, "FOV Step Factor", 0.76f,
                new ConfigDescription("Each FOV key press multiplies the current FOV by this factor.", new AcceptableValueRange<float>(0.5f, 0.95f)));
            FovSmoothing = file.Bind(flir, "FOV Smoothing", 12f,
                new ConfigDescription("Zoom transition response.", new AcceptableValueRange<float>(1f, 40f)));
            AutoLevel = file.Bind(flir, "Auto Level/Span (AGC)", true,
                "Automatically solve scene exposure from the linear FLIR meter (AGC). Manual mode uses Manual Exposure EV plus level/span trim.");
            MeteringRate = file.Bind(flir, "Metering Rate", 8f,
                new ConfigDescription("Linear meter readback rate in Hz.", new AcceptableValueRange<float>(2f, 30f)));
            AutoExposureSpeed = file.Bind(flir, "Auto Exposure Speed", 1.3f,
                new ConfigDescription("Base auto-exposure response speed in EV per second.", new AcceptableValueRange<float>(0.2f, 20f)));
            AutoExposureDeadband = file.Bind(flir, "Auto Exposure Deadband", 0.07f,
                new ConfigDescription("Exposure error in EV ignored to prevent hunting.", new AcceptableValueRange<float>(0f, 0.5f)));
            AutoExposureGain = file.Bind(flir, "Auto Exposure Gain", 1f,
                new ConfigDescription("Exposure multiplier applied before the thermal tone curve.", new AcceptableValueRange<float>(0.25f, 4f)));
            AutoExposureBrightnessTarget = file.Bind(flir, "Auto Exposure Brightness Target", 0.5f,
                new ConfigDescription("Shared WHOT-domain thermal tone target; BHOT is the exact display inverse at the same exposure.",
                    new AcceptableValueRange<float>(0.05f, 0.95f)));
            AutoExposureMeteringRegion = file.Bind(flir, "Auto Exposure Metering Region", TgpMeteringRegion.FullFrame,
                "Full Frame meters the whole image; Center50 uses the central half; Spot25 uses the central quarter.");
            AutoExposureBlackSkyTrim = file.Bind(flir, "Auto Exposure Black Sky Trim", 0.3f,
                new ConfigDescription("Fraction of darkest black-sky samples ignored by feed metering.",
                    new AcceptableValueRange<float>(0f, 0.8f)));
            AutoExposureBlackSkyMode = file.Bind(flir, "Auto Exposure Black Sky Mode", TgpBlackSkyMode.Trim,
                "Trim ignores black sky samples; Include keeps them in the exposure solve.");
            AutoExposureUpdateRate = file.Bind(flir, "Auto Exposure Update Rate", 0.25f,
                new ConfigDescription("How often the exposure solver updates in seconds.", new AcceptableValueRange<float>(0.1f, 2f)));
            ExposureCompensation = file.Bind(flir, "Exposure Compensation", 0f,
                new ConfigDescription("Scene exposure trim in EV applied before the shared thermal tone curve.",
                    new AcceptableValueRange<float>(-3f, 3f)));
            ManualExposureEv = file.Bind(flir, "Manual Exposure EV", 0f,
                new ConfigDescription("Scene exposure in EV when AGC is off. Level keys trim this in manual mode.",
                    new AcceptableValueRange<float>(-12f, 12f)));
            Gain = file.Bind(flir, "FLIR Gain", 0.6378453f,
                new ConfigDescription("FLIR luminance gain, applied identically to WHOT and BHOT.", new AcceptableValueRange<float>(0.1f, 6f)));
            Contrast = file.Bind(flir, "FLIR Contrast", 1.382f,
                new ConfigDescription("FLIR luminance contrast.", new AcceptableValueRange<float>(0.1f, 4f)));
            Brightness = file.Bind(flir, "FLIR Brightness", 0f,
                new ConfigDescription("FLIR display brightness offset.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            Gamma = file.Bind(flir, "FLIR Gamma", 0.404f,
                new ConfigDescription("FLIR gamma curve, applied identically to WHOT and BHOT.", new AcceptableValueRange<float>(0.2f, 3f)));
            HighlightHeadroom = file.Bind(flir, "FLIR Highlight Headroom", 1.25f,
                new ConfigDescription("Highlight headroom in stops above the WHOT target before the tone shoulder.",
                    new AcceptableValueRange<float>(0f, 4f)));
            WhiteClipKnee = file.Bind(flir, "FLIR White Clip Knee", 0.85f,
                new ConfigDescription("Soft display-space white clip knee applied before BHOT inversion.",
                    new AcceptableValueRange<float>(0f, 0.98f)));
            Noise = file.Bind(flir, "Sensor Noise", 0.045f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 0.5f)));
            Scanlines = file.Bind(flir, "Scanlines", 0.035f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            Flicker = file.Bind(flir, "Gain Flicker", 0.012f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 0.15f)));
            NoiseReduction = file.Bind(flir, "Noise Reduction", 0.35f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            DigitalBlur = file.Bind(flir, "Digital Zoom Softness", 0.25f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            Halation = file.Bind(flir, "Scene Halation", 0.25f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            Vignette = file.Bind(flir, "Vignette", 0.20f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 0.8f)));
            BlackLevel = file.Bind(flir, "Black Level", 0f,
                new ConfigDescription("Shared black lift in linear palette space; 0 keeps true black.",
                    new AcceptableValueRange<float>(0f, 0.5f)));
            StartupDuration = file.Bind(flir, "Cooler Startup Duration", 0.8f,
                new ConfigDescription("Seconds for the sensor power-on/static transition.", new AcceptableValueRange<float>(0f, 3f)));
            ThermalGlow = file.Bind(flir, "Thermal Signatures", true,
                "Render synthetic heat sources (engines, flares, explosions, vehicles/ships) into the FLIR image.");
            ThermalIntensity = file.Bind(flir, "Thermal Intensity", 1f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 2f)));
            ThermalMaskGlow = file.Bind(flir, "Thermal Mask Edge Glow", 0.35f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            ThermalGlowStrength = file.Bind(flir, "Thermal Glow Strength", 0.9f,
                new ConfigDescription("Bloom/glow intensity around hot mesh silhouettes and thermal sources.", new AcceptableValueRange<float>(0f, 2f)));
            ThermalHeatOpacity = file.Bind(flir, "Thermal Heat Opacity", 0.92f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            ThermalRadiusScale = file.Bind(flir, "Thermal Radius Scale", 1f, new ConfigDescription("", new AcceptableValueRange<float>(0.4f, 2.5f)));
            ThermalSoftness = file.Bind(flir, "Thermal Softness", 0.55f, new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));
            ThermalMaskFlipY = file.Bind(flir, "Thermal Mask Flip Y", false,
                "Flip the projected thermal silhouette mask vertically if unit heat fills appear upside down on your graphics API.");
            ThermalMaskFeather = file.Bind(flir, "Thermal Mask Feather", 2f,
                new ConfigDescription("Soft halo width around the filled thermal silhouette.", new AcceptableValueRange<float>(0.5f, 12f)));
            ThermalBodyResolutionScale = file.Bind(flir, "Thermal Body Resolution Scale", 1.0f,
                new ConfigDescription("Heat silhouette resolution relative to the TGP feed. 1.0 gives full-resolution smooth silhouettes.", new AcceptableValueRange<float>(0.5f, 1f)));
            GroundMinimumIntensity = file.Bind(flir, "Ground Vehicle Minimum Heat", 0.25f,
                new ConfigDescription("Minimum silhouette heat for ground vehicles so idle vehicles stay visible.",
                    new AcceptableValueRange<float>(0f, 1f)));
            PlumeEnabled = file.Bind(flir, "Afterburner Plume", true,
                "Draw procedural turbulent exhaust plumes for aircraft in afterburner and active missiles.");
            PlumeOpacity = file.Bind(flir, "Plume Opacity", 0.85f,
                new ConfigDescription("Opacity of the procedural exhaust plume.", new AcceptableValueRange<float>(0f, 1f)));
            PlumeLength = file.Bind(flir, "Plume Length", 6f,
                new ConfigDescription("Base afterburner plume length in metres.", new AcceptableValueRange<float>(2f, 20f)));
            PlumeWidth = file.Bind(flir, "Plume Width", 1.2f,
                new ConfigDescription("Base afterburner plume width in metres.", new AcceptableValueRange<float>(0.2f, 4f)));
            MissilePlumeLength = file.Bind(flir, "Missile Plume Length", 2.5f,
                new ConfigDescription("Base missile motor plume length in metres.", new AcceptableValueRange<float>(0.5f, 20f)));
            MissilePlumeWidth = file.Bind(flir, "Missile Plume Width", 0.4f,
                new ConfigDescription("Base missile motor plume width in metres.", new AcceptableValueRange<float>(0.05f, 3f)));
            PlumeTurbulence = file.Bind(flir, "Plume Turbulence", 0.65f,
                new ConfigDescription("Procedural breakup in the exhaust plume.", new AcceptableValueRange<float>(0f, 1f)));
            PlumeMaxRange = file.Bind(flir, "Plume Range", 15000f,
                new ConfigDescription("Maximum distance for procedural plumes in metres.", new AcceptableValueRange<float>(500f, 15000f)));
            AutoAcquire = file.Bind(flir, "Acquire Revealed Contacts", true,
                "Allow the pod to softly acquire already revealed/tracked contacts near the reticle when the target list is empty.");
            AutoAcquireRange = file.Bind(flir, "Auto Acquire Range", 10000f,
                new ConfigDescription("Maximum auto-acquire range in meters.", new AcceptableValueRange<float>(500f, 40000f)));
            AutoAcquireRequiresContact = file.Bind(flir, "Auto Acquire Requires Map Contact", true,
                "Never acquire units that are not in the faction tracking database.");
            SkyLevelBHot = file.Bind(flir, "Black Hot Sky Level", 0.86f,
                new ConfigDescription("Display level for cold clear sky in Black Hot mode. Lower values keep a white-hot sky from washing out the HUD; hot objects still go dark.",
                    new AcceptableValueRange<float>(0.3f, 1f)));
            LogMetering = file.Bind(flir, "Log Metering", false,
                "Log FLIR auto-exposure EV, meter samples and cloud-cooling status once per second for calibration.");

            const string thermals = "4. Thermals";
            EnvironmentModel = file.Bind(thermals, "Environment Thermal Model", false,
                "Deprecated: the low-resolution terrain class grid caused blocky terrain patches and is no longer applied. Unit hot/cold classification remains active.");
            CloudShadows = file.Bind(thermals, "Cloud Shadows", true,
                "Cool ground and structures shaded by the game's active-light cloud-shadow cookie; requires valid TGP depth.");
            CloudCooling = file.Bind(thermals, "Cloud Cooling", 0.55f,
                new ConfigDescription("How much colder terrain under a cloud becomes relative to sunlit terrain (0 = no difference).",
                    new AcceptableValueRange<float>(0f, 1f)));
            CloudScale = file.Bind(thermals, "Cloud Field Scale", 650f,
                new ConfigDescription("Deprecated: cloud shadows now come from the game's cloud-shadow cookie. Kept for config compatibility.",
                    new AcceptableValueRange<float>(150f, 3000f)));
            CloudCoverage = file.Bind(thermals, "Cloud Coverage Override", -1f,
                new ConfigDescription("Deprecated: cloud shadows now come from the game's cloud-shadow cookie. Kept for config compatibility.",
                    new AcceptableValueRange<float>(-1f, 1f)));
            EnvironmentStrength = file.Bind(thermals, "Environment Class Strength", 0f,
                new ConfigDescription("Deprecated: terrain class modulation is no longer applied.",
                    new AcceptableValueRange<float>(0f, 1f)));
            HotObjects = file.Bind(thermals, "Hot Object Overrides", string.Empty,
                "Comma-separated unit/object/material name fragments forced to the HOT thermal class.");
            ColdObjects = file.Bind(thermals, "Cold Object Overrides", string.Empty,
                "Comma-separated unit/object/material name fragments forced to the COLD thermal class.");
            ThermalDebugLog = file.Bind(thermals, "Log Thermal Model", false,
                "Log cloud-cooling status, depth status, thermal environment grid stats and thermal mesh mask counts.");

            // Run after every section is bound so file.Save() cannot drop
            // entries that have not been touched yet in this constructor.
            MigrateKeybinds(file);
            MigrateFlirToneDefaults(file);
            MigrateThermalDefaults(file);
        }
    }
}
