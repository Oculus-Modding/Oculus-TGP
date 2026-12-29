#ifndef MFDTGP_CLOUD_INCLUDED
#define MFDTGP_CLOUD_INCLUDED

// Cloud-shaded ground cooling, adapted from Oculus Optical System.
// Samples the game's active-light cloud shadow cookie at the world position
// reconstructed from the TGP capture depth. Sampling is softened with a small
// 9-tap kernel and faded at depth discontinuities to avoid hard squares and
// edge speckles.

sampler2D _MfdTgpCloudShadow;
float _MfdTgpCloudActive;
float _MfdTgpCloudStrength;
float _MfdTgpCloudCookieAlpha;
float4x4 _MfdTgpCloudWorldToLight;
float4 _MfdTgpCloudCookieOffsetSize;
float4 _MfdTgpCloudTexelSize;

sampler2D _MfdTgpSceneDepth;
float4 _MfdTgpSceneZBufferParams;
float _MfdTgpSceneDepthValid;
float4 _MfdTgpSceneDepthTexelSize;

float4 _MfdTgpFeedCamPos;
float4 _MfdTgpFeedCamRight;
float4 _MfdTgpFeedCamUp;
float4 _MfdTgpFeedCamForward;
float _MfdTgpFeedTanHalfFov;
float _MfdTgpFeedAspect;
float _MfdTgpFeedFarClip;

float MfdTgpSceneEyeDepth(float raw)
{
    return 1.0 /
        (_MfdTgpSceneZBufferParams.z * raw +
         _MfdTgpSceneZBufferParams.w);
}

float4 MfdTgpSampleCloudCookie(float2 uv)
{
    float2 ts = max(_MfdTgpCloudTexelSize.xy, float2(0.00001, 0.00001));
    float4 c = tex2Dlod(_MfdTgpCloudShadow, float4(uv, 0.0, 0.0)) * 0.25;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv + float2(ts.x, 0.0), 0.0, 0.0)) * 0.125;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv - float2(ts.x, 0.0), 0.0, 0.0)) * 0.125;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv + float2(0.0, ts.y), 0.0, 0.0)) * 0.125;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv - float2(0.0, ts.y), 0.0, 0.0)) * 0.125;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv + ts, 0.0, 0.0)) * 0.0625;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv - ts, 0.0, 0.0)) * 0.0625;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv + float2(ts.x, -ts.y), 0.0, 0.0)) * 0.0625;
    c += tex2Dlod(_MfdTgpCloudShadow, float4(uv + float2(-ts.x, ts.y), 0.0, 0.0)) * 0.0625;
    return c;
}

float MfdTgpCloudColdWeightFromWorld(float3 worldPos)
{
    if (_MfdTgpCloudActive <= 0.001 ||
        _MfdTgpCloudStrength <= 0.0001)
    {
        return 0.0;
    }

    float3 lightPos = mul(
        _MfdTgpCloudWorldToLight,
        float4(worldPos, 1.0)).xyz;
    float2 cookieSize = max(
        _MfdTgpCloudCookieOffsetSize.zw,
        float2(0.001, 0.001));
    float2 cookieUV =
        (lightPos.xy - _MfdTgpCloudCookieOffsetSize.xy) /
        cookieSize + 0.5;
    if (cookieUV.x < 0.0 || cookieUV.x > 1.0 ||
        cookieUV.y < 0.0 || cookieUV.y > 1.0)
    {
        return 0.0;
    }

    float4 cookieSample = MfdTgpSampleCloudCookie(cookieUV);
    float transmittance = saturate(
        lerp(cookieSample.r, cookieSample.a, _MfdTgpCloudCookieAlpha));
    float shade = saturate(1.0 - transmittance);
    return saturate(shade * max(_MfdTgpCloudStrength, 0.0));
}

float MfdTgpGroundColdWeight(float2 sceneUV)
{
    if (_MfdTgpSceneDepthValid < 0.5)
    {
        return 0.0;
    }

    if (_MfdTgpCloudActive <= 0.001 ||
        _MfdTgpCloudStrength <= 0.0001)
    {
        return 0.0;
    }

    float raw = tex2Dlod(
        _MfdTgpSceneDepth,
        float4(sceneUV, 0.0, 0.0)).r;
    float eyeDepth = MfdTgpSceneEyeDepth(raw);
    float farClip = max(_MfdTgpFeedFarClip, 1.0);
    if (!(eyeDepth > 0.0) ||
        eyeDepth >= farClip * 0.999 ||
        eyeDepth > 500000.0)
    {
        return 0.0;
    }

    // Fade cooling near depth discontinuities (terrain/building/sky edges)
    // where single-pixel world reconstruction would otherwise sparkle.
    float edgeSoft = 1.0;
    float2 dts = _MfdTgpSceneDepthTexelSize.xy;
    if (dts.x > 0.0 && dts.y > 0.0)
    {
        float eL = MfdTgpSceneEyeDepth(tex2Dlod(
            _MfdTgpSceneDepth, float4(sceneUV - float2(dts.x, 0.0), 0.0, 0.0)).r);
        float eR = MfdTgpSceneEyeDepth(tex2Dlod(
            _MfdTgpSceneDepth, float4(sceneUV + float2(dts.x, 0.0), 0.0, 0.0)).r);
        float eD = MfdTgpSceneEyeDepth(tex2Dlod(
            _MfdTgpSceneDepth, float4(sceneUV - float2(0.0, dts.y), 0.0, 0.0)).r);
        float eU = MfdTgpSceneEyeDepth(tex2Dlod(
            _MfdTgpSceneDepth, float4(sceneUV + float2(0.0, dts.y), 0.0, 0.0)).r);
        float maxDiff = max(
            max(abs(eyeDepth - eL), abs(eyeDepth - eR)),
            max(abs(eyeDepth - eD), abs(eyeDepth - eU)));
        float relative = maxDiff / max(eyeDepth, 1.0);
        edgeSoft = 1.0 - smoothstep(0.08, 0.35, relative);
    }

    float2 ndc = sceneUV * 2.0 - 1.0;
    float2 viewXY = float2(
        ndc.x * _MfdTgpFeedTanHalfFov * _MfdTgpFeedAspect,
        ndc.y * _MfdTgpFeedTanHalfFov);
    float3 viewDir =
        _MfdTgpFeedCamForward.xyz +
        _MfdTgpFeedCamRight.xyz * viewXY.x +
        _MfdTgpFeedCamUp.xyz * viewXY.y;
    float3 worldPos =
        _MfdTgpFeedCamPos.xyz + viewDir * eyeDepth;
    return saturate(MfdTgpCloudColdWeightFromWorld(worldPos) * edgeSoft);
}

#endif
