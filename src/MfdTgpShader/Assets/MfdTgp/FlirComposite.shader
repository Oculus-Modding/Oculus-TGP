Shader "MfdTgp/FlirComposite"
{
    Properties
    {
        _MainTex ("Scene", 2D) = "black" {}
        _EnvMap ("Surface Class Map", 2D) = "white" {}
        _MfdAspect ("Aspect", Float) = 1.7777
        _Polarity ("Polarity", Float) = 0
        _Gain ("Gain", Float) = 0.6378453
        _Contrast ("Contrast", Float) = 1.382
        _Brightness ("Brightness", Float) = 0
        _Gamma ("Gamma", Float) = 0.404
        _ToneKnee ("Tone Knee", Float) = 0.5
        _WhiteClipKnee ("White Clip Knee", Float) = 0.85
        _Exposure ("Exposure", Float) = 1
        _ManualGain ("Manual Gain", Float) = 1
        _Noise ("Noise", Float) = 0.035
        _Scanlines ("Scanlines", Float) = 0.02
        _Flicker ("Flicker", Float) = 0.012
        _NoiseReduction ("Noise Reduction", Float) = 0.3
        _DigitalBlur ("Digital Blur", Float) = 0.25
        _Halation ("Halation", Float) = 0.25
        _Vignette ("Vignette", Float) = 0.2
        _BlackLevel ("Black Level", Float) = 0
        _Zoom ("Zoom", Float) = 1
        _FeedSize ("Feed Size", Vector) = (768,512,0,0)
        _StartupProgress ("Startup Progress", Float) = 1
        _Tint ("Tint", Color) = (1,1,1,1)
        _SkyLevelBHot ("Black Hot Sky Level", Float) = 0.86
        _EnvStrength ("Environment Strength", Float) = 0
        _ThermalMask ("Thermal Mask", 2D) = "black" {}
        _ThermalMaskActive ("Thermal Mask Active", Float) = 0
        _ThermalMaskFlipY ("Thermal Mask Flip Y", Float) = 0
        _ThermalMaskGlow ("Thermal Mask Glow", Float) = 0.35
        _ThermalHeatOpacity ("Thermal Heat Opacity", Float) = 0.85
        _ThermalMaskFeather ("Thermal Mask Feather", Float) = 2
        _ThermalGlowMask ("Thermal Glow Mask", 2D) = "black" {}
        _ThermalGlowActive ("Thermal Glow Active", Float) = 0
        _ThermalGlowStrength ("Thermal Glow Strength", Float) = 0.9
        _ThermalPlumeMask ("Thermal Plume Mask", 2D) = "black" {}
        _ThermalPlumeActive ("Thermal Plume Active", Float) = 0
        _ThermalPlumeOpacity ("Thermal Plume Opacity", Float) = 0.85
    }

    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Opaque" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"
            #include "MfdTgpCloud.hlsl"

            #define MFD_TGP_THERMAL_LIMIT 32

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _EnvMap;
            float _MfdAspect;
            float _Polarity;
            float _Gain;
            float _Contrast;
            float _Brightness;
            float _Gamma;
            float _ToneKnee;
            float _WhiteClipKnee;
            float _Exposure;
            float _ManualGain;
            float _Noise;
            float _Scanlines;
            float _Flicker;
            float _NoiseReduction;
            float _DigitalBlur;
            float _Halation;
            float _Vignette;
            float _BlackLevel;
            float _Zoom;
            float4 _FeedSize;
            float _StartupProgress;
            float4 _Tint;
            float _SkyLevelBHot;
            float _EnvStrength;

            sampler2D _ThermalMask;
            float _ThermalMaskActive;
            float _ThermalMaskFlipY;
            float _ThermalMaskGlow;
            float _ThermalHeatOpacity;
            float _ThermalMaskFeather;
            sampler2D _ThermalGlowMask;
            float _ThermalGlowActive;
            float _ThermalGlowStrength;

            sampler2D _ThermalPlumeMask;
            float _ThermalPlumeActive;
            float _ThermalPlumeOpacity;

            // Written by ThermalGlowTracker through Shader.SetGlobal*.
            float _MfdTgpThermalCount;
            float4 _MfdTgpThermalSources[MFD_TGP_THERMAL_LIMIT];
            float4 _MfdTgpThermalSourceMeta[MFD_TGP_THERMAL_LIMIT];
            float _MfdTgpThermalIntensity;
            float _MfdTgpThermalSoftness;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            float Luma(float3 c)
            {
                return dot(c, float3(0.299, 0.587, 0.114));
            }

            float SrgbToLinear1(float c)
            {
                c = max(c, 0.0);
                return c <= 0.04045
                    ? c / 12.92
                    : pow((c + 0.055) / 1.055, 2.4);
            }

            float LinearToSrgb1(float c)
            {
                c = max(c, 0.0);
                return c <= 0.0031308
                    ? c * 12.92
                    : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
            }

            float3 LinearToSrgb3(float3 c)
            {
                return float3(
                    saturate(LinearToSrgb1(c.r)),
                    saturate(LinearToSrgb1(c.g)),
                    saturate(LinearToSrgb1(c.b)));
            }

            float3 SrgbToLinear3(float3 c)
            {
                return float3(
                    SrgbToLinear1(c.r),
                    SrgbToLinear1(c.g),
                    SrgbToLinear1(c.b));
            }

            float ToneShoulder(float x, float knee)
            {
                x = max(x, 0.0);
                if (knee <= 0.001)
                {
                    return saturate(x);
                }

                knee = min(knee, 0.95);
                if (x <= knee)
                {
                    return x;
                }

                float width = max(1.0 - knee, 0.001);
                return knee + (1.0 - knee) * (1.0 - exp(-(x - knee) / width));
            }

            float3 SoftClipColor(float3 color, float knee)
            {
                return float3(
                    ToneShoulder(color.r, knee),
                    ToneShoulder(color.g, knee),
                    ToneShoulder(color.b, knee));
            }

            float ThermalFireball(float2 uv, float luma)
            {
                int count = (int)_MfdTgpThermalCount;
                if (count <= 0 || _ThermalHeatOpacity <= 0.0001)
                {
                    return 0.0;
                }

                float threshold = 0.62;
                float feather = 0.12;
                float hot = smoothstep(threshold, threshold + feather, luma);
                if (hot <= 0.0001)
                {
                    return 0.0;
                }

                float aspect = max(_MfdAspect, 0.1);
                float fireball = 0.0;
                for (int i = 0; i < MFD_TGP_THERMAL_LIMIT; i++)
                {
                    if (i >= count)
                    {
                        break;
                    }
                    if (_MfdTgpThermalSourceMeta[i].x < 0.5)
                    {
                        continue;
                    }
                    float4 source = _MfdTgpThermalSources[i];
                    float2 delta = (uv - source.xy) * float2(aspect, 1.0);
                    float dist = length(delta);
                    float radius = max(source.z, 0.0005);
                    float region = 1.0 - smoothstep(radius * 0.72, radius, dist);
                    fireball = max(fireball, region * hot * saturate(source.w));
                }
                return saturate(fireball);
            }

            float ThermalGlow(float2 uv)
            {
                int count = (int)_MfdTgpThermalCount;
                if (count <= 0 || _MfdTgpThermalIntensity <= 0.0001)
                {
                    return 0.0;
                }

                float aspect = max(_MfdAspect, 0.1);
                float softness = saturate(_MfdTgpThermalSoftness);
                float glow = 0.0;
                for (int i = 0; i < MFD_TGP_THERMAL_LIMIT; i++)
                {
                    if (i >= count)
                    {
                        break;
                    }
                    float4 source = _MfdTgpThermalSources[i];
                    float2 delta = (uv - source.xy) * float2(aspect, 1.0);
                    float dist = length(delta);
                    float radius = max(source.z, 0.0005);
                    float inner = radius * lerp(0.18, 0.62, softness);
                    float outer = radius * lerp(1.55, 3.2, softness);
                    float core = 1.0 - smoothstep(inner, radius, dist);
                    float halo = 1.0 - smoothstep(radius, outer, dist);
                    glow += (core + halo * 0.42) * max(source.w, 0.0);
                }
                return saturate(glow);
            }

            void ThermalSilhouette(
                float2 uv,
                out float coverage,
                out float heat)
            {
                coverage = 0.0;
                heat = 0.0;
                if (_ThermalMaskActive < 0.5)
                {
                    return;
                }

                float2 maskUV = uv;
                if (_ThermalMaskFlipY > 0.5)
                {
                    maskUV.y = 1.0 - maskUV.y;
                }

                float2 center = tex2D(_ThermalMask, maskUV).rg;
                coverage = saturate(center.r);
                heat = saturate(center.g);
            }

            fixed4 Frag(v2f i) : SV_Target
            {
                float2 uv = saturate(i.uv);
                float2 pixel = uv * max(_FeedSize.xy, float2(1.0, 1.0));

                float4 sceneSample = tex2D(_MainTex, uv);
                float3 scene = sceneSample.rgb;
                float visualLuma = Luma(scene);

                // Digital-zoom softness and spatial noise reduction share one
                // cheap 5-tap kernel. This runs on the TGP-only scene render.
                float blurWeight = max(
                    saturate(_DigitalBlur) * 0.65,
                    saturate(_NoiseReduction) * 0.72);
                if (blurWeight > 0.001)
                {
                    float2 texel = 1.0 / max(_FeedSize.xy, float2(1.0, 1.0));
                    float2 stepUV = texel * lerp(1.2, 2.2, saturate(_DigitalBlur));
                    float3 blurred = scene * 0.40;
                    blurred += tex2D(_MainTex, uv + float2(stepUV.x, 0.0)).rgb * 0.15;
                    blurred += tex2D(_MainTex, uv - float2(stepUV.x, 0.0)).rgb * 0.15;
                    blurred += tex2D(_MainTex, uv + float2(0.0, stepUV.y)).rgb * 0.15;
                    blurred += tex2D(_MainTex, uv - float2(0.0, stepUV.y)).rgb * 0.15;
                    scene = lerp(scene, blurred, blurWeight);
                }

                // Scene exposure first; cloud cooling and surface-class gain
                // then drive the shared WHOT-domain thermal tone.
                float3 rawScene = scene;
                scene *= max(_Exposure, 0.0001);
                float luma = Luma(scene);
                float thermalLuma = luma;

                if (_EnvStrength > 0.001)
                {
                    float4 env = tex2D(_EnvMap, uv);
                    float classGain = saturate(env.g * 2.0);
                    thermalLuma *= lerp(1.0, classGain, saturate(_EnvStrength));
                }

                float groundCold = MfdTgpGroundColdWeight(i.uv);
                thermalLuma *= (1.0 - groundCold);

                // Halation from bright raw scene neighbours, evaluated in
                // display tone space before palette generation.
                float halationDisplay = 0.0;
                if (_Halation > 0.00111)
                {
                    float2 htexel = 1.0 / max(_FeedSize.xy, float2(1.0, 1.0));
                    float2 hoff = htexel * 3.0;
                    float b = Luma(tex2D(_MainTex, uv + float2(hoff.x, 0.0)).rgb);
                    b += Luma(tex2D(_MainTex, uv - float2(hoff.x, 0.0)).rgb);
                    b += Luma(tex2D(_MainTex, uv + float2(0.0, hoff.y)).rgb);
                    b += Luma(tex2D(_MainTex, uv - float2(0.0, hoff.y)).rgb);
                    b *= 0.25;
                    halationDisplay = saturate((b - 0.62) * 2.2) * _Halation;
                }

                float drive = max(thermalLuma, 0.0) *
                              max(_Contrast, 0.01) *
                              max(_Gain, 0.01);
                float shapedDrive = ToneShoulder(drive, _ToneKnee);
                float displaySignal = saturate(
                    pow(saturate(shapedDrive), max(_Gamma, 0.01)) +
                    _Brightness);
                displaySignal = max(displaySignal, halationDisplay);
                float signal = SrgbToLinear1(displaySignal);

                float3 tint = max(_Tint.rgb, float3(0.0, 0.0, 0.0));
                float3 palette = lerp(
                    tint * max(_BlackLevel, 0.0),
                    tint,
                    signal);
                palette *= max(_ManualGain, 0.0001);

                // Thermal signatures: heated mesh silhouettes of units/vehicles,
                // hot engine/exhaust/muzzle points, flares and explosions.
                float silhouetteCoverage;
                float silhouetteHeat;
                ThermalSilhouette(
                    i.uv,
                    silhouetteCoverage,
                    silhouetteHeat);

                float bodyGlow = _ThermalMaskActive < 0.5
                    ? ThermalGlow(i.uv)
                    : 0.0;
                float effectHeat = ThermalFireball(i.uv, visualLuma);
                float2 blurredMask = _ThermalGlowActive > 0.5
                    ? tex2D(_ThermalGlowMask, i.uv).rg
                    : float2(0.0, 0.0);

                float bodyFillCoverage = saturate(max(silhouetteCoverage, bodyGlow));
                float bodyFillHeat = saturate(max(silhouetteHeat, bodyGlow));
                float bodyFillAlpha = saturate(_ThermalHeatOpacity);
                float thermalHeat = 0.0;

                float heatPeak = max(1.0, _MfdTgpThermalIntensity);
                float3 heatColor = float3(heatPeak, heatPeak, heatPeak);

                if (bodyFillCoverage > 0.0001 && bodyFillAlpha > 0.0001)
                {
                    float heat = saturate(bodyFillHeat);
                    float heatPresence = smoothstep(0.015, 0.28, heat);
                    float3 fillColor = tint *
                        SrgbToLinear1(lerp(0.88, 1.0, heat));
                    float fillAlpha = saturate(
                        bodyFillCoverage *
                        bodyFillAlpha *
                        heatPresence * 1.15);
                    if (fillAlpha > 0.0001)
                    {
                        palette = lerp(palette, fillColor, fillAlpha);
                        thermalHeat = max(thermalHeat, fillAlpha);
                    }
                }

                // Smooth bloom around the mesh silhouette and hot bodies.
                // Composited in the shared WHOT domain, so BHOT is an exact
                // inversion of the same glow image.
                if (_ThermalGlowActive > 0.5 && _ThermalGlowStrength > 0.001)
                {
                    float haloCoverage = saturate(blurredMask.r * 1.45);
                    float haloHeat = saturate(blurredMask.g * 1.25);
                    float halo = saturate(max(haloCoverage, haloHeat * 0.85));
                    if (halo > 0.0001)
                    {
                        float3 haloColor = tint *
                            SrgbToLinear1(lerp(0.80, 1.0, haloHeat));
                        float haloAlpha = saturate(
                            halo * _ThermalGlowStrength *
                            (0.55 + 0.45 * saturate(_ThermalGlowStrength)));
                        palette = saturate(palette + haloColor * haloAlpha * 0.9);
                        thermalHeat = max(thermalHeat, haloAlpha);
                    }
                }

                if (effectHeat > 0.0001)
                {
                    float effectAlpha = saturate(effectHeat * _ThermalHeatOpacity);
                    palette = lerp(palette, heatColor, effectAlpha);
                    thermalHeat = max(thermalHeat, effectAlpha);
                }

                if (_ThermalPlumeActive > 0.5)
                {
                    float2 puv = i.uv;
                    float plume = tex2D(_ThermalPlumeMask, puv).r;
                    float plumeGlow =
                        tex2D(_ThermalPlumeMask, puv + float2(0.003, 0.0)).r +
                        tex2D(_ThermalPlumeMask, puv - float2(0.003, 0.0)).r +
                        tex2D(_ThermalPlumeMask, puv + float2(0.0, 0.004)).r +
                        tex2D(_ThermalPlumeMask, puv - float2(0.0, 0.004)).r;
                    plume = saturate(plume + plumeGlow * 0.15);
                    if (plume > 0.0001)
                    {
                        float plumeAlpha = saturate(plume * _ThermalPlumeOpacity);
                        palette = lerp(palette, heatColor, plumeAlpha);
                        thermalHeat = max(thermalHeat, plumeAlpha);
                    }
                }

                // Soft per-channel white clip in display space before polarity,
                // so BHOT is an exact inversion of the same clipped thermal image.
                if (_WhiteClipKnee > 0.001)
                {
                    float3 clippedDisplay = LinearToSrgb3(palette);
                    clippedDisplay = SoftClipColor(
                        max(clippedDisplay, float3(0.0, 0.0, 0.0)),
                        _WhiteClipKnee);
                    palette = SrgbToLinear3(clippedDisplay);
                }

                // BHOT is one exact display-space polarity inversion of the
                // finished WHOT image. Exposure, tone, overlays and white clip
                // are already shared here.
                if (_Polarity > 0.5)
                {
                    float3 whotDisplay = LinearToSrgb3(palette);
                    float3 lumaWeights = float3(0.299, 0.587, 0.114);
                    float whotLuma = dot(whotDisplay, lumaWeights);
                    float bhotLuma = saturate(1.0 - whotLuma);
                    float3 chroma;
                    if (whotLuma > 0.001)
                    {
                        chroma = whotDisplay / whotLuma;
                    }
                    else
                    {
                        float tintLuma = dot(tint, lumaWeights);
                        chroma = tintLuma > 0.0001
                            ? tint / tintLuma
                            : float3(1.0, 1.0, 1.0);
                    }

                    float3 bhotDisplay = chroma * bhotLuma;
                    float maxC = max(bhotDisplay.r, max(bhotDisplay.g, bhotDisplay.b));
                    if (maxC > 1.0)
                    {
                        float3 whitePoint = float3(bhotLuma, bhotLuma, bhotLuma);
                        float desat = saturate(
                            (maxC - 1.0) / max(maxC - bhotLuma, 0.0001));
                        bhotDisplay = lerp(bhotDisplay, whitePoint, desat);
                    }

                    bhotDisplay = saturate(bhotDisplay);
                    palette = SrgbToLinear3(bhotDisplay);
                }

                // Display-space finishing: cold clear sky compression in BHOT,
                // startup static, sensor noise, scanlines, flicker and vignette.
                float3 display = LinearToSrgb3(palette);

                if (_Polarity > 0.5)
                {
                    float skyWeight = (1.0 - smoothstep(0.002, 0.03, visualLuma)) *
                                      (1.0 - smoothstep(0.08, 0.35, thermalHeat));
                    float skyLevel = max(_SkyLevelBHot, 0.3);
                    float displayLuma = Luma(display);
                    float targetLuma = min(displayLuma, skyLevel);
                    float scale = displayLuma > 0.0001
                        ? targetLuma / displayLuma
                        : 1.0;
                    display = lerp(display, display * scale, skyWeight);
                }

                float startup = saturate(_StartupProgress);
                if (startup < 0.999)
                {
                    float frame = floor(_Time.y * 28.0);
                    float snow = Hash(floor(pixel * 0.5) + float2(frame * 13.0, frame * 7.0));
                    float snow2 = Hash(floor(pixel * 0.25) + float2(frame * 3.0, 19.0));
                    float3 boot = float3(
                        snow * 0.55 + snow2 * 0.25,
                        snow * 0.6 + snow2 * 0.25,
                        snow * 0.55 + snow2 * 0.25);
                    float barPos = 1.0 - frac(_Time.y * 0.9);
                    float bar = 1.0 - smoothstep(0.0, 0.045, abs(uv.y - barPos));
                    boot += bar * 0.45;
                    float reveal = smoothstep(0.12, 0.96, startup + (1.0 - uv.y) * 0.10 - 0.04);
                    display = lerp(boot, display, reveal);
                }

                float n = Hash(pixel + floor(_Time.y * 37.0) * float2(3.1, 7.7));
                float noiseAmount = _Noise * (1.0 - saturate(_NoiseReduction) * 0.72);
                display += (n - 0.5) * max(noiseAmount, 0.0);
                display = max(display, 0.0);

                float scan = 0.5 + 0.5 * sin(pixel.y * 1.55);
                display *= 1.0 - saturate(_Scanlines) * scan;
                float flicker = Hash(float2(floor(_Time.y * 17.0), 5.0));
                display *= 1.0 - saturate(_Flicker) * flicker;

                float2 vd = (uv - 0.5) * float2(min(_MfdAspect, 2.4), 1.0);
                float vig = saturate(dot(vd, vd) * 1.45);
                display *= 1.0 - saturate(_Vignette) * vig;

                return fixed4(SrgbToLinear3(saturate(display)), 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
