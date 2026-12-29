using System.Collections.Generic;
using UnityEngine;

namespace MfdTgp
{
    internal enum PodTrackMode
    {
        None = 0,
        Point = 1,
        Area = 2,
        Inertial = 3
    }

    internal struct PodTargetInfo
    {
        public int Index;
        public Unit Unit;
        public PersistentID Id;
        public string Name;
        public string ClassName;
        public Vector3 Position;
        public Vector3 Velocity;
        public float Radius;
        public float Range;
        public float Bearing;
        public float Elevation;
        public bool Live;
        public bool IsGround;
        public bool IsPrimary;
    }

    /// <summary>
    /// Explicit-only pod target state. Targets come from the aircraft's target
    /// list plus a primary lock explicitly selected by the player; there is no
    /// automatic acquisition. Aim points use a cached geometric bounds centre
    /// so moving/fuel-changing units stay centred in the pod image.
    /// </summary>
    internal sealed class PodTargetState
    {
        private sealed class AimCache
        {
            public Vector3 LocalCenter;
            public float LocalRadius = 8f;
            public float NextRefresh;
            public bool Valid;
        }

        public Unit Target;
        public PersistentID Id;
        public string Name = string.Empty;
        public string ClassName = "UNK";
        public Vector3 Position;
        public Vector3 Velocity;
        public float Radius = 8f;
        public float Range;
        public float Bearing;
        public float Elevation;
        public bool HasTarget;
        public bool Live;
        public bool Lost;
        public bool IsGround;
        public PodTrackMode Mode = PodTrackMode.None;
        public float LastSeenTime;

        public readonly List<PodTargetInfo> Targets =
            new List<PodTargetInfo>();

        public int PrimaryIndex { get; private set; } = -1;
        public int TargetCount => Targets.Count;
        public Unit PrimaryUnit { get; private set; }
        public bool HasPrimaryLock => _hasPrimaryLock;
        public PersistentID PrimaryId => _primaryId;
        public string TargetSource =>
            _hasPrimaryLock
                ? "manual"
                : (HasTarget && !Lost ? "list" : "none");

        private PersistentID _primaryId;
        private bool _hasPrimaryLock;
        private PersistentID _lastId;
        private string _lastName = string.Empty;
        private string _lastClass = "UNK";
        private Vector3 _lastPosition;
        private Vector3 _lastVelocity;
        private float _lastRadius = 8f;
        private bool _lastIsGround;
        private bool _hadLiveTarget;

        private readonly Dictionary<int, AimCache> _aimCache =
            new Dictionary<int, AimCache>();

        public void Reset()
        {
            Target = null;
            Id = default;
            Name = string.Empty;
            ClassName = "UNK";
            Position = Vector3.zero;
            Velocity = Vector3.zero;
            Radius = 8f;
            Range = 0f;
            Bearing = 0f;
            Elevation = 0f;
            HasTarget = false;
            Live = false;
            Lost = false;
            IsGround = false;
            Mode = PodTrackMode.None;
            LastSeenTime = 0f;
            Targets.Clear();
            PrimaryIndex = -1;
            PrimaryUnit = null;
            _primaryId = default;
            _hasPrimaryLock = false;
            _lastId = default;
            _lastName = string.Empty;
            _lastClass = "UNK";
            _lastPosition = Vector3.zero;
            _lastVelocity = Vector3.zero;
            _lastRadius = 8f;
            _lastIsGround = false;
            _hadLiveTarget = false;
            _aimCache.Clear();
        }

        public void ReleaseLock()
        {
            _hasPrimaryLock = false;
            _primaryId = default;
            PrimaryUnit = null;
            _hadLiveTarget = false;
            PrimaryIndex = -1;
            ClearLive();
        }

        public bool CyclePrimary()
        {
            if (Targets.Count == 0)
            {
                return false;
            }

            int next = _hasPrimaryLock && PrimaryIndex >= 0
                ? (PrimaryIndex + 1) % Targets.Count
                : 0;
            return SelectPrimary(next);
        }

        public bool SelectPrimary(int index)
        {
            if (index < 0 || index >= Targets.Count)
            {
                return false;
            }

            PrimaryIndex = index;
            for (int i = 0; i < Targets.Count; i++)
            {
                PodTargetInfo entry = Targets[i];
                entry.IsPrimary = i == index;
                Targets[i] = entry;
            }

            ApplyPrimaryFromInfo(Targets[index], true);
            _hadLiveTarget = true;
            LastSeenTime = Time.unscaledTime;
            return true;
        }

        public void Update(Aircraft localAircraft, Vector3 sensorPosition)
        {
            Targets.Clear();
            if (localAircraft == null)
            {
                ClearLive();
                return;
            }

            List<Unit> selected = localAircraft.weaponManager != null
                ? localAircraft.weaponManager.GetTargetList()
                : null;
            if (selected != null)
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    Unit unit = selected[i];
                    if (!IsUsableUnit(unit, localAircraft))
                    {
                        continue;
                    }

                    Targets.Add(BuildInfo(
                        localAircraft,
                        sensorPosition,
                        unit,
                        Targets.Count));
                }
            }

            AddManualPrimary(localAircraft, sensorPosition);

            if (_hasPrimaryLock)
            {
                int primaryIndex = -1;
                for (int i = 0; i < Targets.Count; i++)
                {
                    if (IsSameTarget(Targets[i].Unit, PrimaryUnit) ||
                        Targets[i].Id.Equals(_primaryId))
                    {
                        primaryIndex = i;
                        break;
                    }
                }

                if (primaryIndex >= 0)
                {
                    PodTargetInfo primary = Targets[primaryIndex];
                    primary.IsPrimary = true;
                    Targets[primaryIndex] = primary;
                    PrimaryIndex = primaryIndex;
                    ApplyPrimaryFromInfo(primary, true);
                    _hadLiveTarget = true;
                    LastSeenTime = Time.unscaledTime;
                    return;
                }

                // The locked target is no longer alive/usable. Keep the last
                // known point briefly as an inertial/lost track.
                ClearLive();
                ShowLostFallback(localAircraft, sensorPosition);
                return;
            }

            // No explicit primary lock: do not acquire anything automatically.
            ClearLive();
        }

        private void AddManualPrimary(
            Aircraft localAircraft,
            Vector3 sensorPosition)
        {
            if (!_hasPrimaryLock ||
                !IsUsableUnit(PrimaryUnit, localAircraft))
            {
                return;
            }

            for (int i = 0; i < Targets.Count; i++)
            {
                if (IsSameTarget(Targets[i].Unit, PrimaryUnit) ||
                    Targets[i].Id.Equals(_primaryId))
                {
                    return;
                }
            }

            PodTargetInfo info = BuildInfo(
                localAircraft,
                sensorPosition,
                PrimaryUnit,
                Targets.Count);
            info.IsPrimary = true;
            Targets.Add(info);
        }

        private static bool IsUsableUnit(Unit unit, Aircraft localAircraft)
        {
            return unit != null &&
                   unit != localAircraft &&
                   !unit.disabled &&
                   unit.gameObject.activeInHierarchy;
        }

        private void ShowLostFallback(
            Aircraft localAircraft,
            Vector3 sensorPosition)
        {
            if (!_hadLiveTarget)
            {
                return;
            }

            Id = _lastId;
            Name = _lastName;
            ClassName = _lastClass;
            Position = _lastPosition;
            Velocity = _lastVelocity;
            Radius = _lastRadius;
            IsGround = _lastIsGround;
            Lost = true;
            HasTarget = true;
            Mode = _lastIsGround
                ? PodTrackMode.Area
                : PodTrackMode.Inertial;
            UpdateGeometry(localAircraft, sensorPosition);
        }

        private void ClearLive()
        {
            Target = null;
            Live = false;
            HasTarget = false;
            Lost = false;
            Mode = PodTrackMode.None;
            PrimaryIndex = -1;
            Range = 0f;
            Bearing = 0f;
            Elevation = 0f;
        }

        private static bool IsSameTarget(Unit a, Unit b)
        {
            return a != null && b != null && ReferenceEquals(a, b);
        }

        public Vector3 GetAimPointForUnit(Unit unit, out float radius)
        {
            radius = 8f;
            if (unit == null || unit.transform == null)
            {
                return Vector3.zero;
            }

            int key = unit.GetInstanceID();
            AimCache cache;
            float now = Time.unscaledTime;
            if (!_aimCache.TryGetValue(key, out cache) ||
                !cache.Valid ||
                now >= cache.NextRefresh)
            {
                cache = BuildAimCache(unit, now);
                _aimCache[key] = cache;
            }
            radius = cache.LocalRadius;
            return unit.transform.TransformPoint(cache.LocalCenter);
        }

        private static AimCache BuildAimCache(Unit unit, float now)
        {
            AimCache cache = new AimCache
            {
                LocalCenter = Vector3.zero,
                LocalRadius = unit.maxRadius > 0.01f ? unit.maxRadius : 8f,
                NextRefresh = now + 0.75f,
                Valid = true
            };

            bool hasBounds = false;
            Bounds combined = new Bounds();
            try
            {
                Renderer[] renderers = unit.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (renderer == null || !renderer.enabled ||
                        !renderer.gameObject.activeInHierarchy)
                    {
                        continue;
                    }
                    if (!(renderer is MeshRenderer) &&
                        !(renderer is SkinnedMeshRenderer))
                    {
                        continue;
                    }
                    if (IsExcludedAimRenderer(renderer))
                    {
                        continue;
                    }
                    Bounds b = renderer.bounds;
                    if (b.size.sqrMagnitude < 0.0001f)
                    {
                        continue;
                    }
                    if (!hasBounds)
                    {
                        combined = b;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(b);
                    }
                }
            }
            catch
            {
                hasBounds = false;
            }

            if (hasBounds)
            {
                Vector3 worldCenter = combined.center;
                cache.LocalCenter = unit.transform.InverseTransformPoint(worldCenter);
                cache.LocalRadius = Mathf.Max(1f, combined.extents.magnitude);
            }
            else
            {
                try
                {
                    Vector3 center = unit.GetCenterOfMass();
                    if (center.sqrMagnitude > 0.01f)
                    {
                        cache.LocalCenter = unit.transform.InverseTransformPoint(center);
                    }
                }
                catch
                {
                }
            }
            return cache;
        }

        private static bool IsExcludedAimRenderer(Renderer renderer)
        {
            string name = renderer.gameObject != null ? renderer.gameObject.name : string.Empty;
            if (ContainsTerm(name, "targetcam") ||
                ContainsTerm(name, "screen") ||
                ContainsTerm(name, "mfd") ||
                ContainsTerm(name, "cockpit") ||
                ContainsTerm(name, "interior") ||
                ContainsTerm(name, "pilot") ||
                ContainsTerm(name, "seat") ||
                ContainsTerm(name, "vapor") ||
                ContainsTerm(name, "flare") ||
                ContainsTerm(name, "smoke") ||
                ContainsTerm(name, "trail"))
            {
                return true;
            }
            Material[] mats = renderer.sharedMaterials;
            if (mats != null)
            {
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null)
                    {
                        continue;
                    }
                    string mn = m.name ?? string.Empty;
                    if (ContainsTerm(mn, "glass") ||
                        ContainsTerm(mn, "canopy") ||
                        ContainsTerm(mn, "pilot") ||
                        ContainsTerm(mn, "seat") ||
                        ContainsTerm(mn, "interior") ||
                        ContainsTerm(mn, "screen") ||
                        ContainsTerm(mn, "afterburner") ||
                        ContainsTerm(mn, "flame"))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool ContainsTerm(string value, string term)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf(term, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private PodTargetInfo BuildInfo(
            Aircraft localAircraft,
            Vector3 sensorPosition,
            Unit unit)
        {
            return BuildInfo(localAircraft, sensorPosition, unit, Targets.Count);
        }

        private PodTargetInfo BuildInfo(
            Aircraft localAircraft,
            Vector3 sensorPosition,
            Unit unit,
            int index)
        {
            bool isGround;
            string className = Classify(unit, out isGround);
            float aimRadius;
            Vector3 aimPoint = GetAimPointForUnit(unit, out aimRadius);
            PodTargetInfo info = new PodTargetInfo
            {
                Index = index,
                Unit = unit,
                Id = unit.persistentID,
                Name = !string.IsNullOrEmpty(unit.unitName)
                    ? unit.unitName
                    : unit.name,
                ClassName = className,
                Position = aimPoint,
                Velocity = unit.rb != null
                    ? unit.rb.linearVelocity
                    : Vector3.zero,
                Radius = aimRadius > 0.01f ? aimRadius : 8f,
                Live = true,
                IsGround = isGround,
                IsPrimary = false
            };
            UpdateGeometry(localAircraft, sensorPosition, ref info);
            return info;
        }

        private void ApplyPrimaryFromInfo(PodTargetInfo info, bool live)
        {
            Target = info.Unit;
            PrimaryUnit = info.Unit;
            Id = info.Id;
            _primaryId = info.Id;
            _hasPrimaryLock = true;
            PrimaryIndex = info.Index;
            Name = info.Name;
            ClassName = info.ClassName;
            Position = info.Position;
            Velocity = info.Velocity;
            Radius = info.Radius;
            Range = info.Range;
            Bearing = info.Bearing;
            Elevation = info.Elevation;
            Live = live;
            Lost = !live;
            HasTarget = true;
            IsGround = info.IsGround;
            Mode = PodTrackMode.Point;
            _lastId = info.Id;
            _lastName = info.Name;
            _lastClass = info.ClassName;
            _lastPosition = info.Position;
            _lastVelocity = info.Velocity;
            _lastRadius = info.Radius;
            _lastIsGround = info.IsGround;
        }

        private static string Classify(Unit unit, out bool ground)
        {
            if (unit is Aircraft)
            {
                ground = false;
                return "AIR";
            }

            if (unit is Ship)
            {
                ground = false;
                return "SEA";
            }

            if (unit is Building)
            {
                ground = true;
                return "BLDG";
            }

            ground = true;
            return "GND";
        }

        private void UpdateGeometry(
            Aircraft localAircraft,
            Vector3 sensorPosition)
        {
            Vector3 delta = Position - sensorPosition;
            Range = delta.magnitude;
            if (localAircraft != null && delta.sqrMagnitude > 0.0001f)
            {
                Vector3 local = Quaternion.Inverse(
                    localAircraft.transform.rotation) * delta.normalized;
                Bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                Elevation = Mathf.Asin(
                    Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg;
            }
            else
            {
                Bearing = 0f;
                Elevation = 0f;
            }
        }

        private static void UpdateGeometry(
            Aircraft localAircraft,
            Vector3 sensorPosition,
            ref PodTargetInfo info)
        {
            Vector3 delta = info.Position - sensorPosition;
            info.Range = delta.magnitude;
            if (localAircraft != null && delta.sqrMagnitude > 0.0001f)
            {
                Vector3 local = Quaternion.Inverse(
                    localAircraft.transform.rotation) * delta.normalized;
                info.Bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                info.Elevation = Mathf.Asin(
                    Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg;
            }
        }
    }
}
