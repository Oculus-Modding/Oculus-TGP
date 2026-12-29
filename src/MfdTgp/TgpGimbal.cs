using UnityEngine;

namespace MfdTgp
{
    internal struct TgpGimbalSettings
    {
        public float SlewRate;
        public float TrackRate;
        public float AzimuthLimit;
        public float ElevationMin;
        public float ElevationMax;
        public float FovSmoothing;
        public float TrackLead;
        public float TrackSmoothing;
        public Vector3 MountOffset;
    }

    /// <summary>
    /// Inertially stabilised pod line-of-sight and gimbal envelope. The pod
    /// keeps its world-space line of sight when the aircraft moves; only
    /// slew input or a live target changes it. Gimbal azimuth/elevation are
    /// derived relative to the aircraft and clamped to the configured limits.
    /// </summary>
    internal sealed class TgpGimbal
    {
        public Vector3 Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public float FieldOfView { get; private set; } = 12f;
        public float FovTarget { get; private set; } = 12f;
        public float AzimuthDeg { get; private set; }
        public float ElevationDeg { get; private set; }
        public bool AtLimit { get; private set; }
        public float AimErrorDeg { get; private set; }
        public string PositionSource { get; private set; } = "aircraft";

        private bool _initialized;
        private Unit _velocityUnit;
        private Vector3 _smoothedTargetVelocity;

        public void Reset(Aircraft aircraft, float fov)
        {
            _initialized = false;
            FovTarget = Mathf.Clamp(fov, 0.3f, 60f);
            FieldOfView = FovTarget;
            Position = aircraft != null ? aircraft.transform.position : Vector3.zero;
            Rotation = aircraft != null ? aircraft.transform.rotation : Quaternion.identity;
            AzimuthDeg = 0f;
            ElevationDeg = 0f;
            AtLimit = false;
            AimErrorDeg = 0f;
            PositionSource = "aircraft";
        }

        public void SetFovTarget(float fov)
        {
            FovTarget = fov;
        }

        public void SetBoresight(Aircraft aircraft, float fov)
        {
            if (aircraft == null)
            {
                return;
            }

            Rotation = aircraft.transform.rotation;
            FovTarget = Mathf.Clamp(fov, 0.3f, 60f);
            AtLimit = false;
            AimErrorDeg = 0f;
            _initialized = true;
        }

        public void Update(
            Aircraft aircraft,
            PodTargetState target,
            Vector2 slewInput,
            float deltaTime,
            TgpGimbalSettings settings)
        {
            if (aircraft == null)
            {
                return;
            }

            deltaTime = Mathf.Clamp(deltaTime, 0.0001f, 0.1f);
            Position = ResolvePosition(aircraft, settings.MountOffset);

            float requestedFov = FovTarget > 0.01f ? FovTarget : 12f;
            if (!_initialized)
            {
                _initialized = true;
                Rotation = aircraft.transform.rotation;
                FieldOfView = requestedFov;
            }

            float minFov = 0.3f;
            float maxFov = 60f;
            FieldOfView = Mathf.Lerp(
                FieldOfView,
                Mathf.Clamp(requestedFov, minFov, maxFov),
                1f - Mathf.Exp(-Mathf.Max(settings.FovSmoothing, 0.1f) * deltaTime));

            bool tracking = target != null && target.HasTarget && target.Live && target.Target != null;
            if (tracking)
            {
                if (!ReferenceEquals(_velocityUnit, target.Target))
                {
                    _velocityUnit = target.Target;
                    _smoothedTargetVelocity = target.Velocity;
                }
                float velocityAlpha = 1f - Mathf.Exp(-Mathf.Max(settings.TrackSmoothing, 1f) * 0.5f * deltaTime);
                _smoothedTargetVelocity = Vector3.Lerp(
                    _smoothedTargetVelocity,
                    target.Velocity,
                    velocityAlpha);
                Vector3 predictedPoint = target.Position +
                    _smoothedTargetVelocity * Mathf.Clamp(settings.TrackLead, 0f, 0.5f);
                Vector3 toTarget = predictedPoint - Position;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    Vector3 look = toTarget.normalized;
                    Vector3 up = Mathf.Abs(Vector3.Dot(look, Vector3.up)) > 0.998f
                        ? aircraft.transform.forward
                        : Vector3.up;
                    Quaternion desired = Quaternion.LookRotation(look, up);
                    float angle = Quaternion.Angle(Rotation, desired);
                    if (angle > 0.001f)
                    {
                        float maxStep = Mathf.Max(settings.TrackRate, 1f) * deltaTime;
                        float response = Mathf.Max(settings.TrackSmoothing, 1f);
                        float alpha = 1f - Mathf.Exp(-response * deltaTime);
                        float step = Mathf.Min(maxStep, angle * Mathf.Max(alpha, 0.05f));
                        step = Mathf.Max(step, Mathf.Min(maxStep, angle * 0.15f));
                        Rotation = Quaternion.RotateTowards(Rotation, desired, step);
                    }
                    AimErrorDeg = Quaternion.Angle(Rotation, desired);
                }
            }
            else if (target == null || !target.Lost)
            {
                _velocityUnit = null;
                _smoothedTargetVelocity = Vector3.zero;
                // Manual slew only when not holding a lost-target last LOS.
                Vector2 input = Vector2.ClampMagnitude(slewInput, 1f);
                if (input.sqrMagnitude > 0.0001f)
                {
                    float yawDeg = input.x * Mathf.Max(settings.SlewRate, 1f) * deltaTime;
                    float pitchDeg = input.y * Mathf.Max(settings.SlewRate, 1f) * deltaTime;
                    Rotation = Quaternion.AngleAxis(yawDeg, aircraft.transform.up) * Rotation;
                    Rotation = Quaternion.AngleAxis(-pitchDeg, Rotation * Vector3.right) * Rotation;
                }
                AimErrorDeg = 0f;
            }
            else
            {
                _velocityUnit = null;
                _smoothedTargetVelocity = Vector3.zero;
                // Lost target: hold last world line of sight until the player
                // breaks lock or boresights the pod.
                AimErrorDeg = 0f;
            }

            ApplyGimbalLimits(aircraft, settings);
            FieldOfView = Mathf.Clamp(FieldOfView, minFov, maxFov);
        }

        private void ApplyGimbalLimits(Aircraft aircraft, TgpGimbalSettings settings)
        {
            Vector3 local = Quaternion.Inverse(aircraft.transform.rotation) * (Rotation * Vector3.forward);
            float az = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            float el = Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg;
            float azLimit = Mathf.Clamp(settings.AzimuthLimit, 1f, 180f);
            float elMin = Mathf.Clamp(settings.ElevationMin, -90f, 89f);
            float elMax = Mathf.Clamp(settings.ElevationMax, elMin, 90f);

            float clampedAz = Mathf.Clamp(az, -azLimit, azLimit);
            float clampedEl = Mathf.Clamp(el, elMin, elMax);
            bool limited = Mathf.Abs(clampedAz - az) > 0.01f || Mathf.Abs(clampedEl - el) > 0.01f;
            AtLimit = limited;

            if (limited)
            {
                Rotation = aircraft.transform.rotation * Quaternion.Euler(-clampedEl, clampedAz, 0f);
                az = clampedAz;
                el = clampedEl;
            }

            AzimuthDeg = az;
            ElevationDeg = el;
        }

        private Vector3 ResolvePosition(Aircraft aircraft, Vector3 mountOffset)
        {
            if (aircraft.targetCam != null)
            {
                try
                {
                    Transform mount = aircraft.targetCam.GetCamMount();
                    if (mount != null)
                    {
                        Vector3 pos = mount.position;
                        if (pos.sqrMagnitude > 0.01f &&
                            Vector3.Distance(pos, aircraft.transform.position) < 40f)
                        {
                            PositionSource = "targetCam mount";
                            return pos;
                        }
                    }
                }
                catch
                {
                }
            }

            PositionSource = "configured offset";
            return aircraft.transform.TransformPoint(mountOffset);
        }
    }
}
