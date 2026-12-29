using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using UnityEngine;

namespace MfdTgp
{
    internal enum ThermalUnitClass
    {
        Aircraft = 0,
        Ground = 1,
        Ship = 2,
        Effect = 3
    }

    internal enum ThermalSourceKind
    {
        Engine = 0,
        Body = 1,
        Flare = 2,
        Muzzle = 3,
        Explosion = 4
    }

    internal struct ThermalGlowSettings
    {
        public bool Enabled;
        public float Intensity;
        public Color Color;
        public float RadiusScale;
        public float Softness;
        public int MaxSources;
        public float MaxRange;
        public float UpdateRate;
        public bool RequireLineOfSight;
        public bool Aircraft;
        public bool GroundVehicles;
        public bool Ships;
        public bool IncludeFlares;
        public bool IncludeExplosions;
        public float AircraftBodyGlow;
        public float GroundBodyGlow;
        public float ShipBodyGlow;
        public float GroundStrength;
        public float ShipStrength;
        public float GroundIdleHeat;
        public float GroundMovingHeat;
        public float GroundFiringHeat;
        public float ShipIdleHeat;
        public float ShipThrottleHeat;
        public float MuzzleHeat;
        public float BurningHeat;
        public float FlareHeat;
        public float FlareRadius;
        public float FiringHeatBuildRate;
        public float FiringHeatCoolRate;
        public float ExplosionHeat;
        public float ExplosionRadiusScale;
        public float ExplosionDuration;
        public bool ThermalContours;
        public Color ThermalContourColor;
        public float ThermalContourOpacity;
        public int ThermalContourBands;
        public float ThermalContourThickness;
    }

    internal sealed class ThermalSourceSnapshot
    {
        public string UnitName;
        public string UnitClass;
        public string Kind;
        public float Intensity;
        public float Distance;
        public float ScreenX;
        public float ScreenY;
        public float ScreenRadius;
        public bool Occluded;
        public bool Selected;

        public void Reset()
        {
            UnitName = string.Empty;
            UnitClass = string.Empty;
            Kind = string.Empty;
            Intensity = 0f;
            Distance = 0f;
            ScreenX = 0f;
            ScreenY = 0f;
            ScreenRadius = 0f;
            Occluded = false;
            Selected = false;
        }
    }

    internal sealed class ThermalGlowSnapshot
    {
        public const int MaxReportSources = 64;

        public int CandidateCount;
        public int SourceCount;
        public int VisibleCount;
        public int OccludedCount;
        public int ShownCount;
        public int AircraftUnits;
        public int GroundUnits;
        public int ShipUnits;
        public int EffectUnits;
        public int UnitRegistryCount;
        public int LoadedUnitCount;
        public int TargetListCount;
        public int EffectCacheCount;
        public int AircraftSources;
        public int GroundSources;
        public int ShipSources;
        public int EffectSources;
        public float RebuildMs;
        public float VisibleMs;
        public int LosQueries;

        public readonly ThermalSourceSnapshot[] Sources =
            new ThermalSourceSnapshot[MaxReportSources];

        public ThermalGlowSnapshot()
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                Sources[i] = new ThermalSourceSnapshot();
            }
        }

        public void Clear()
        {
            CandidateCount = 0;
            SourceCount = 0;
            VisibleCount = 0;
            OccludedCount = 0;
            ShownCount = 0;
            AircraftUnits = 0;
            GroundUnits = 0;
            ShipUnits = 0;
            EffectUnits = 0;
            UnitRegistryCount = 0;
            LoadedUnitCount = 0;
            TargetListCount = 0;
            EffectCacheCount = 0;
            AircraftSources = 0;
            GroundSources = 0;
            ShipSources = 0;
            EffectSources = 0;
            RebuildMs = 0f;
            VisibleMs = 0f;
            LosQueries = 0;
            for (int i = 0; i < Sources.Length; i++)
            {
                Sources[i].Reset();
            }
        }
    }

    internal sealed class ThermalGlowTracker
    {
        private const int MaxShaderSources = 32;
        private const int MaxCandidates = 96;
        private const float MaxHeat = 12f;

        private static readonly string[] UnitClassNames =
        {
            "Aircraft",
            "Ground",
            "Ship",
            "Effect"
        };

        private static readonly string[] SourceKindNames =
        {
            "Engine",
            "Body",
            "Flare",
            "Muzzle",
            "Explosion"
        };

        private static readonly FieldInfo UnitIRSourcesField =
            typeof(Unit).GetField(
                "IRSources",
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic);
        private static readonly FieldInfo FuelTankOnFireField =
            typeof(FuelTank).GetField(
                "onFire",
                BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ShockwaveYieldField =
            typeof(Shockwave).GetField(
                "yieldKilotons",
                BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ShockwaveBlastRadiusField =
            typeof(Shockwave).GetField(
                "blastRadius",
                BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ExplosionSoundsField =
            typeof(ExplosionAudio).GetField(
                "explosionSounds",
                BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ExplosionSoundYieldField =
            typeof(ExplosionAudio)
                .GetNestedType(
                    "ExplosionSound",
                    BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetField("yield");

        private sealed class Candidate
        {
            public Unit Unit;
            public string Label;
            public Transform Anchor;
            public Vector3 LocalOffset;
            public ThermalUnitClass Class;
            public ThermalSourceKind Kind;
            public bool Flare;
            public bool Burning;
            public float Intensity;
            public float WorldRadius;
            public Vector3 Position;
            public Vector3 Viewport;
            public float Distance;
            public float ScreenRadius;
            public float Priority;
            public bool Occluded;
            public bool Selected;

            public void Reset()
            {
                Unit = null;
                Label = string.Empty;
                Anchor = null;
                LocalOffset = Vector3.zero;
                Class = ThermalUnitClass.Aircraft;
                Kind = ThermalSourceKind.Engine;
                Flare = false;
                Burning = false;
                Intensity = 0f;
                WorldRadius = 1f;
                Position = Vector3.zero;
                Viewport = Vector3.zero;
                Distance = 0f;
                ScreenRadius = 0f;
                Priority = 0f;
                Occluded = false;
                Selected = false;
            }
        }

        private sealed class ThermalAnchor
        {
            public Transform Transform;
            public Vector3 LocalOffset;
        }

        private sealed class LineOfSightCache
        {
            public bool Visible;
            public float NextCheck;
        }

        private sealed class FiringHeatState
        {
            public float Heat;
            public float LastTime;
        }

        private sealed class ExplosionState
        {
            public Transform Anchor;
            public float StartTime;
            public float Duration;
            public float Intensity;
            public float WorldRadius;
            public string Label;
        }

        private readonly List<Candidate> _candidatePool =
            new List<Candidate>(MaxCandidates);
        private readonly List<Candidate> _candidates =
            new List<Candidate>(MaxCandidates);
        private readonly List<Candidate> _pendingCandidates =
            new List<Candidate>(MaxCandidates);
        private readonly List<Candidate> _visibleCandidates =
            new List<Candidate>(MaxCandidates);
        private readonly List<Candidate> _reportCandidates =
            new List<Candidate>(MaxCandidates);
        private readonly Dictionary<int, ThermalAnchor> _engineAnchors =
            new Dictionary<int, ThermalAnchor>();
        private readonly Dictionary<int, FuelTank[]> _fuelTanks =
            new Dictionary<int, FuelTank[]>();
        private readonly Dictionary<int, List<IRSource>> _irSources =
            new Dictionary<int, List<IRSource>>();
        private readonly Dictionary<int, LineOfSightCache> _lineOfSight =
            new Dictionary<int, LineOfSightCache>();
        private readonly Dictionary<int, FiringHeatState> _firingHeat =
            new Dictionary<int, FiringHeatState>();
        private readonly Dictionary<int, ExplosionState> _explosions =
            new Dictionary<int, ExplosionState>();
        private IRFlare[] _flareCache;
        private Shockwave[] _shockwaveCache;
        private ExplosionAudio[] _explosionAudioCache;
        private bool _cleared;
        private int _effectScanStep;
        private float _nextEffectScan;
        private float _nextIrSourceRefresh;
        private readonly HashSet<int> _aircraftUnits = new HashSet<int>();
        private readonly HashSet<int> _groundUnits = new HashSet<int>();
        private readonly HashSet<int> _shipUnits = new HashSet<int>();
        private readonly HashSet<int> _effectUnits = new HashSet<int>();
        private readonly HashSet<int> _activeExplosionIds = new HashSet<int>();
        private readonly List<int> _staleExplosionIds = new List<int>();
        private readonly List<int> _staleFiringIds = new List<int>();
        private List<Unit> _rebuildUnits;
        private List<Unit> _rebuildTargets;
        private readonly List<Unit> _loadedUnitsCache = new List<Unit>();
        private readonly List<int> _staleUnitIds = new List<int>();
        private float _nextLoadedUnitsScan;
        private float _nextCachePruneTime;
        private readonly HashSet<int> _unitIds = new HashSet<int>();
        private readonly Vector4[] _sourceData = new Vector4[MaxShaderSources];
        private readonly Vector4[] _sourceMetaData = new Vector4[MaxShaderSources];

        private List<Candidate> _candidateWriteTarget;
        private int _rebuildCursor;
        private int _rebuildTargetCursor;
        private bool _rebuildInProgress;
        private Aircraft _localAircraft;
        private float _nextRebuildTime;
        private int _candidateCursor;
        private int _losBudget;
        private int _losQueries;

        public ThermalGlowSnapshot Snapshot { get; } =
            new ThermalGlowSnapshot();

        public void CopyVisibleUnits(List<Unit> units)
        {
            CopyVisibleUnits(units, null);
        }

        public void CopyVisibleUnits(List<Unit> units, List<float> heat01)
        {
            if (units == null)
            {
                return;
            }

            units.Clear();
            if (heat01 != null)
            {
                heat01.Clear();
            }
            for (int i = 0; i < _visibleCandidates.Count; i++)
            {
                Candidate candidate = _visibleCandidates[i];
                if (candidate == null || candidate.Unit == null)
                {
                    continue;
                }

                float heat = Mathf.Clamp01(candidate.Intensity / MaxHeat);
                int index = -1;
                for (int j = 0; j < units.Count; j++)
                {
                    if (ReferenceEquals(units[j], candidate.Unit))
                    {
                        index = j;
                        break;
                    }
                }

                if (index < 0)
                {
                    units.Add(candidate.Unit);
                    if (heat01 != null)
                    {
                        heat01.Add(heat);
                    }
                }
                else if (heat01 != null)
                {
                    heat01[index] = Mathf.Max(heat01[index], heat);
                }
            }
        }

        public void Reset()
        {
            Clear();
            _localAircraft = null;
            _engineAnchors.Clear();
            _fuelTanks.Clear();
            _irSources.Clear();
            _loadedUnitsCache.Clear();
            _nextLoadedUnitsScan = 0f;
            _nextCachePruneTime = 0f;
            _flareCache = null;
            _shockwaveCache = null;
            _explosionAudioCache = null;
            _effectScanStep = 0;
            _nextEffectScan = 0f;
            _nextIrSourceRefresh = 0f;
            _lineOfSight.Clear();
            _firingHeat.Clear();
            _explosions.Clear();
            _effectUnits.Clear();
            _activeExplosionIds.Clear();
            _staleExplosionIds.Clear();
            _staleFiringIds.Clear();
            _nextRebuildTime = 0f;
            _candidateCursor = 0;
        }

        public void Clear()
        {
            if (_cleared)
            {
                return;
            }

            _cleared = true;
            _rebuildInProgress = false;
            _candidateWriteTarget = null;
            _pendingCandidates.Clear();
            _rebuildUnits = null;
            _rebuildTargets = null;
            _rebuildCursor = 0;
            _rebuildTargetCursor = 0;
            _candidates.Clear();
            _visibleCandidates.Clear();
            _reportCandidates.Clear();
            Snapshot.Clear();
            Shader.SetGlobalFloat(TgpGlobals.ThermalCount, 0f);
        }

        public void UpdateGlobals(
            Aircraft localAircraft,
            Camera camera,
            float blend,
            ThermalGlowSettings settings)
        {
            if (!settings.Enabled ||
                blend <= 0.001f ||
                camera == null)
            {
                Clear();
                return;
            }

            if (_localAircraft != localAircraft)
            {
                _localAircraft = localAircraft;
                _candidates.Clear();
                _pendingCandidates.Clear();
                _rebuildInProgress = false;
                _candidateWriteTarget = null;
                _rebuildUnits = null;
                _rebuildTargets = null;
                _rebuildCursor = 0;
                _rebuildTargetCursor = 0;
                _engineAnchors.Clear();
                _fuelTanks.Clear();
                _irSources.Clear();
                _flareCache = null;
                _shockwaveCache = null;
                _explosionAudioCache = null;
                _effectScanStep = 0;
                _nextEffectScan = 0f;
                _nextIrSourceRefresh = 0f;
                _lineOfSight.Clear();
                _firingHeat.Clear();
                _explosions.Clear();
                _effectUnits.Clear();
                _activeExplosionIds.Clear();
                _staleExplosionIds.Clear();
                _staleFiringIds.Clear();
                _nextRebuildTime = 0f;
            }

            _cleared = false;
            float now = Time.unscaledTime;
            if (now >= _nextIrSourceRefresh)
            {
                _nextIrSourceRefresh = now + 30f;
                _irSources.Clear();
            }

            if (settings.IncludeFlares || settings.IncludeExplosions)
            {
                RefreshEffectCaches(now, settings);
            }

            Snapshot.EffectCacheCount =
                (_flareCache != null ? _flareCache.Length : 0) +
                (_shockwaveCache != null ? _shockwaveCache.Length : 0) +
                (_explosionAudioCache != null
                    ? _explosionAudioCache.Length
                    : 0);

            long rebuildStart = Stopwatch.GetTimestamp();
            if (!_rebuildInProgress && now >= _nextRebuildTime)
            {
                BeginRebuild(localAircraft, settings);
            }

            if (_rebuildInProgress)
            {
                ContinueRebuild(settings);
            }

            Snapshot.RebuildMs = (float)(
                (Stopwatch.GetTimestamp() - rebuildStart) * 1000.0 /
                Stopwatch.Frequency);
            long visibleStart = Stopwatch.GetTimestamp();
            _losBudget = 4;
            _losQueries = 0;
            UpdateVisibleCandidates(camera, settings);
            Snapshot.VisibleMs = (float)(
                (Stopwatch.GetTimestamp() - visibleStart) * 1000.0 /
                Stopwatch.Frequency);
            Snapshot.LosQueries = _losQueries;
            ApplyGlobals(settings);
        }

        private void BeginRebuild(
            Aircraft localAircraft,
            ThermalGlowSettings settings)
        {
            _candidateCursor = 0;
            _pendingCandidates.Clear();
            _candidateWriteTarget = _pendingCandidates;
            _rebuildInProgress = true;
            _aircraftUnits.Clear();
            _groundUnits.Clear();
            _shipUnits.Clear();
            _effectUnits.Clear();
            _unitIds.Clear();
            AddEffectSources(settings);

            _rebuildUnits = UnitRegistry.allUnits;
            Snapshot.UnitRegistryCount =
                _rebuildUnits != null ? _rebuildUnits.Count : 0;
            Snapshot.LoadedUnitCount = 0;
            Snapshot.TargetListCount = 0;

            if (_rebuildUnits == null || _rebuildUnits.Count == 0)
            {
                if (_loadedUnitsCache.Count == 0 ||
                    Time.unscaledTime >= _nextLoadedUnitsScan)
                {
                    _nextLoadedUnitsScan = Time.unscaledTime + 5f;
                    Unit[] loadedUnits =
                        UnityEngine.Object.FindObjectsByType<Unit>(
                            FindObjectsInactive.Include,
                            FindObjectsSortMode.None);
                    _loadedUnitsCache.Clear();
                    _loadedUnitsCache.AddRange(loadedUnits);
                }

                Snapshot.LoadedUnitCount = _loadedUnitsCache.Count;
                _rebuildUnits = _loadedUnitsCache;
            }
            else
            {
                Snapshot.LoadedUnitCount = 0;
            }

            _rebuildTargets = null;
            if (localAircraft != null &&
                localAircraft.weaponManager != null)
            {
                _rebuildTargets =
                    localAircraft.weaponManager.GetTargetList();
                if (_rebuildTargets != null)
                {
                    Snapshot.TargetListCount = _rebuildTargets.Count;
                }
            }

            _rebuildCursor = 0;
            _rebuildTargetCursor = 0;
        }

        private void ContinueRebuild(ThermalGlowSettings settings)
        {
            const double budgetMs = 1.5;
            long started = Stopwatch.GetTimestamp();
            if (_rebuildUnits != null)
            {
                while (_rebuildCursor < _rebuildUnits.Count)
                {
                    ProcessUnit(_rebuildUnits[_rebuildCursor], settings);
                    _rebuildCursor++;
                    double elapsedMs =
                        (Stopwatch.GetTimestamp() - started) * 1000.0 /
                        Stopwatch.Frequency;
                    if (elapsedMs >= budgetMs &&
                        _rebuildCursor < _rebuildUnits.Count)
                    {
                        break;
                    }
                }

                if (_rebuildCursor < _rebuildUnits.Count)
                {
                    return;
                }
            }

            if (_rebuildTargets != null)
            {
                while (_rebuildTargetCursor < _rebuildTargets.Count)
                {
                    Unit unit = _rebuildTargets[_rebuildTargetCursor];
                    _rebuildTargetCursor++;
                    if (unit != null &&
                        _unitIds.Add(unit.GetInstanceID()))
                    {
                        ProcessUnit(unit, settings);
                    }

                    double elapsedMs =
                        (Stopwatch.GetTimestamp() - started) * 1000.0 /
                        Stopwatch.Frequency;
                    if (elapsedMs >= budgetMs &&
                        _rebuildTargetCursor < _rebuildTargets.Count)
                    {
                        break;
                    }
                }

                if (_rebuildTargetCursor < _rebuildTargets.Count)
                {
                    return;
                }
            }

            CompleteRebuild(settings);
        }

        private void CompleteRebuild(ThermalGlowSettings settings)
        {
            _staleFiringIds.Clear();
            foreach (int id in _firingHeat.Keys)
            {
                if (!_groundUnits.Contains(id))
                {
                    _staleFiringIds.Add(id);
                }
            }

            for (int i = 0; i < _staleFiringIds.Count; i++)
            {
                _firingHeat.Remove(_staleFiringIds[i]);
            }

            _candidateWriteTarget = null;
            _candidates.Clear();
            _candidates.AddRange(_pendingCandidates);
            _pendingCandidates.Clear();
            _rebuildInProgress = false;
            _rebuildUnits = null;
            _rebuildTargets = null;
            _rebuildCursor = 0;
            _rebuildTargetCursor = 0;
            float rebuildRate = Mathf.Clamp(
                settings.UpdateRate / 3f,
                1f,
                10f);
            if (_unitIds.Count > 1000)
            {
                rebuildRate = Mathf.Min(rebuildRate, 3f);
            }
            else if (_unitIds.Count > 500)
            {
                rebuildRate = Mathf.Min(rebuildRate, 5f);
            }

            _nextRebuildTime = Time.unscaledTime +
                               1f / Mathf.Max(1f, rebuildRate);
            if (Time.unscaledTime >= _nextCachePruneTime)
            {
                _nextCachePruneTime = Time.unscaledTime + 10f;
                PruneUnitCaches();
            }
        }

        private void PruneUnitCaches()
        {
            _staleUnitIds.Clear();
            foreach (int id in _engineAnchors.Keys)
            {
                if (!_unitIds.Contains(id))
                {
                    _staleUnitIds.Add(id);
                }
            }

            for (int i = 0; i < _staleUnitIds.Count; i++)
            {
                _engineAnchors.Remove(_staleUnitIds[i]);
            }

            _staleUnitIds.Clear();
            foreach (int id in _fuelTanks.Keys)
            {
                if (!_unitIds.Contains(id))
                {
                    _staleUnitIds.Add(id);
                }
            }

            for (int i = 0; i < _staleUnitIds.Count; i++)
            {
                _fuelTanks.Remove(_staleUnitIds[i]);
            }

            _staleUnitIds.Clear();
            foreach (int id in _irSources.Keys)
            {
                if (!_unitIds.Contains(id))
                {
                    _staleUnitIds.Add(id);
                }
            }

            for (int i = 0; i < _staleUnitIds.Count; i++)
            {
                _irSources.Remove(_staleUnitIds[i]);
            }

            _staleUnitIds.Clear();
            foreach (KeyValuePair<int, LineOfSightCache> entry in _lineOfSight)
            {
                if (entry.Value.NextCheck < Time.unscaledTime - 5f)
                {
                    _staleUnitIds.Add(entry.Key);
                }
            }

            for (int i = 0; i < _staleUnitIds.Count; i++)
            {
                _lineOfSight.Remove(_staleUnitIds[i]);
            }
        }

        private void ProcessUnit(
            Unit unit,
            ThermalGlowSettings settings)
        {
            if (unit == null ||
                unit == _localAircraft ||
                unit.transform == null ||
                !_unitIds.Add(unit.GetInstanceID()))
            {
                return;
            }

            Aircraft aircraft = unit as Aircraft;
            GroundVehicle ground = unit as GroundVehicle;
            Ship ship = unit as Ship;
            if (aircraft == null && ground == null && ship == null)
            {
                return;
            }

            Vector3 origin = _localAircraft != null
                ? _localAircraft.transform.position
                : unit.transform.position;
            float distance = Vector3.Distance(
                unit.transform.position,
                origin);
            if (distance > settings.MaxRange + unit.maxRadius)
            {
                return;
            }

            bool burning = IsBurning(unit);
            if (unit.disabled && !burning)
            {
                return;
            }

            if (aircraft != null)
            {
                if (!settings.Aircraft)
                {
                    return;
                }

                _aircraftUnits.Add(unit.GetInstanceID());
                AddAircraftSources(unit, aircraft, burning, settings);
            }
            else if (ground != null)
            {
                if (!settings.GroundVehicles)
                {
                    return;
                }

                _groundUnits.Add(unit.GetInstanceID());
                AddGroundSources(unit, ground, burning, settings);
            }
            else
            {
                if (!settings.Ships)
                {
                    return;
                }

                _shipUnits.Add(unit.GetInstanceID());
                AddShipSources(unit, ship, burning, settings);
            }

            AddMuzzleSources(unit, aircraft != null, settings);
        }

        private void AddAircraftSources(
            Unit unit,
            Aircraft aircraft,
            bool burning,
            ThermalGlowSettings settings)
        {
            float maxIntensity = 0f;
            List<IRSource> sources = GetIRSources(unit);
            if (sources != null)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    IRSource source = sources[i];
                    if (source == null || source.transform == null)
                    {
                        continue;
                    }

                    if (source.flare)
                    {
                        continue;
                    }

                    if (Vector3.Distance(
                            source.transform.position,
                            unit.transform.position) > 100f)
                    {
                        continue;
                    }

                    float intensity = Mathf.Clamp(
                        source.intensity,
                        0f,
                        MaxHeat);
                    if (intensity <= 0.05f)
                    {
                        continue;
                    }

                    maxIntensity = Mathf.Max(maxIntensity, intensity);
                    AddCandidate(
                        unit,
                        source.transform,
                        Vector3.zero,
                        ThermalUnitClass.Aircraft,
                        source.flare
                            ? ThermalSourceKind.Flare
                            : ThermalSourceKind.Engine,
                        source.flare,
                        burning,
                        intensity,
                        source.flare
                            ? Mathf.Max(2f, unit.maxRadius * 0.1f)
                            : Mathf.Max(1f, unit.maxRadius * 0.07f));
                }
            }

            if (maxIntensity <= 0.05f &&
                aircraft.engines != null)
            {
                for (int i = 0; i < aircraft.engines.Count; i++)
                {
                    IEngine engine = aircraft.engines[i];
                    if (engine == null || engine.transform == null)
                    {
                        continue;
                    }

                    float rpm = Mathf.Clamp01(engine.GetRPMRatio());
                    float intensity = Mathf.Lerp(1f, 9f, rpm);
                    if (intensity <= 0.05f)
                    {
                        continue;
                    }

                    maxIntensity = Mathf.Max(maxIntensity, intensity);
                    AddCandidate(
                        unit,
                        engine.transform,
                        Vector3.zero,
                        ThermalUnitClass.Aircraft,
                        ThermalSourceKind.Engine,
                        false,
                        burning,
                        intensity,
                        Mathf.Max(1f, unit.maxRadius * 0.07f));
                }
            }

            if (burning)
            {
                maxIntensity = Mathf.Max(maxIntensity, settings.BurningHeat);
            }

            if (settings.AircraftBodyGlow > 0.001f &&
                maxIntensity > 0.05f)
            {
                AddCandidate(
                    unit,
                    unit.transform,
                    Vector3.up * unit.maxRadius * 0.18f,
                    ThermalUnitClass.Aircraft,
                    ThermalSourceKind.Body,
                    false,
                    burning,
                    maxIntensity * settings.AircraftBodyGlow,
                    Mathf.Max(2f, unit.maxRadius * 0.45f));
            }
        }

        private void AddGroundSources(
            Unit unit,
            GroundVehicle ground,
            bool burning,
            ThermalGlowSettings settings)
        {
            float sourceIntensity = AddExistingSources(
                unit,
                ThermalUnitClass.Ground,
                burning,
                settings);
            float maxIntensity = sourceIntensity;
            if (burning)
            {
                maxIntensity = Mathf.Max(
                    maxIntensity,
                    settings.BurningHeat);
            }

            if (sourceIntensity <= 0.05f)
            {
                float topSpeed = 20f;
                try
                {
                    topSpeed = ground.GetTopSpeed();
                }
                catch
                {
                }

                float speed01 = Mathf.Clamp01(
                    Mathf.Abs(unit.speed) /
                    Mathf.Max(1f, topSpeed));
                float heat = Mathf.Lerp(
                    settings.GroundIdleHeat,
                    settings.GroundMovingHeat,
                    speed01);
                heat += UpdateFiringHeat(
                    unit,
                    settings.GroundFiringHeat,
                    settings);
                heat = Mathf.Clamp(heat, 0f, MaxHeat);
                if (burning)
                {
                    heat = Mathf.Max(heat, settings.BurningHeat);
                }

                ThermalAnchor anchor = GetEngineAnchor(unit, false);
                if (anchor != null)
                {
                    AddCandidate(
                        unit,
                        anchor.Transform,
                        anchor.LocalOffset,
                        ThermalUnitClass.Ground,
                        ThermalSourceKind.Engine,
                        false,
                        burning,
                        heat,
                        Mathf.Max(1.2f, unit.maxRadius * 0.18f));
                }

                maxIntensity = heat;
            }

            if (settings.GroundBodyGlow > 0.001f &&
                maxIntensity > 0.05f)
            {
                AddCandidate(
                    unit,
                    unit.transform,
                    Vector3.up * unit.maxRadius * 0.15f,
                    ThermalUnitClass.Ground,
                    ThermalSourceKind.Body,
                    false,
                    burning,
                    maxIntensity * settings.GroundBodyGlow,
                    Mathf.Max(2f, unit.maxRadius * 0.8f));
            }
        }

        private void AddShipSources(
            Unit unit,
            Ship ship,
            bool burning,
            ThermalGlowSettings settings)
        {
            float sourceIntensity = AddExistingSources(
                unit,
                ThermalUnitClass.Ship,
                burning,
                settings);
            float maxIntensity = sourceIntensity;
            if (burning)
            {
                maxIntensity = Mathf.Max(
                    maxIntensity,
                    settings.BurningHeat);
            }

            if (sourceIntensity <= 0.05f)
            {
                float throttle = 0f;
                try
                {
                    ShipInputs inputs = ship.GetInputs();
                    if (inputs != null)
                    {
                        throttle = Mathf.Clamp01(inputs.throttle);
                    }
                }
                catch
                {
                }

                float speed01 = Mathf.Clamp01(
                    Mathf.Abs(unit.speed) / 15f);
                float heat = Mathf.Lerp(
                    settings.ShipIdleHeat,
                    settings.ShipThrottleHeat,
                    Mathf.Max(throttle, speed01));
                if (burning)
                {
                    heat = Mathf.Max(heat, settings.BurningHeat);
                }

                ThermalAnchor anchor = GetEngineAnchor(unit, true);
                if (anchor != null)
                {
                    AddCandidate(
                        unit,
                        anchor.Transform,
                        anchor.LocalOffset,
                        ThermalUnitClass.Ship,
                        ThermalSourceKind.Engine,
                        false,
                        burning,
                        heat,
                        Mathf.Max(2f, unit.maxRadius * 0.12f));
                }

                maxIntensity = heat;
            }

            if (settings.ShipBodyGlow > 0.001f &&
                maxIntensity > 0.05f)
            {
                AddCandidate(
                    unit,
                    unit.transform,
                    Vector3.up * unit.maxRadius * 0.2f,
                    ThermalUnitClass.Ship,
                    ThermalSourceKind.Body,
                    false,
                    burning,
                    maxIntensity * settings.ShipBodyGlow,
                    Mathf.Max(3f, unit.maxRadius * 0.9f));
            }
        }

        private float AddExistingSources(
            Unit unit,
            ThermalUnitClass unitClass,
            bool burning,
            ThermalGlowSettings settings)
        {
            float maxIntensity = 0f;
            List<IRSource> sources = GetIRSources(unit);
            if (sources == null)
            {
                return 0f;
            }

            for (int i = 0; i < sources.Count; i++)
            {
                IRSource source = sources[i];
                if (source == null || source.transform == null)
                {
                    continue;
                }

                if (source.flare)
                {
                    continue;
                }

                if (Vector3.Distance(
                        source.transform.position,
                        unit.transform.position) > 100f)
                {
                    continue;
                }

                float intensity = Mathf.Clamp(
                    source.intensity,
                    0f,
                    MaxHeat);
                if (intensity <= 0.05f)
                {
                    continue;
                }

                maxIntensity = Mathf.Max(maxIntensity, intensity);
                AddCandidate(
                    unit,
                    source.transform,
                    Vector3.zero,
                    unitClass,
                    source.flare
                        ? ThermalSourceKind.Flare
                        : ThermalSourceKind.Engine,
                    source.flare,
                    burning,
                    intensity,
                    source.flare
                        ? Mathf.Max(2f, unit.maxRadius * 0.1f)
                        : Mathf.Max(1.2f, unit.maxRadius * 0.12f));
            }

            return maxIntensity;
        }

        private void AddMuzzleSources(
            Unit unit,
            bool aircraft,
            ThermalGlowSettings settings)
        {
            if (settings.MuzzleHeat <= 0.01f ||
                unit.weaponStations == null)
            {
                return;
            }

            for (int i = 0; i < unit.weaponStations.Count; i++)
            {
                WeaponStation station = unit.weaponStations[i];
                if (station == null ||
                    station.LastFiredTime <= 0f)
                {
                    continue;
                }

                float age = Time.time - station.LastFiredTime;
                if (age < 0f || age > 1.5f)
                {
                    continue;
                }

                Transform anchor = unit.transform;
                bool hasTurret = false;
                if (station.Turrets != null &&
                    station.Turrets.Count > 0 &&
                    station.Turrets[0] != null)
                {
                    anchor = station.Turrets[0].transform;
                    hasTurret = true;
                }

                if (aircraft && !hasTurret)
                {
                    continue;
                }

                float intensity = settings.MuzzleHeat *
                    (1f - age / 1.5f);
                if (intensity <= 0.05f)
                {
                    continue;
                }

                AddCandidate(
                    unit,
                    anchor,
                    Vector3.zero,
                    unit is Aircraft
                        ? ThermalUnitClass.Aircraft
                        : (unit is Ship
                            ? ThermalUnitClass.Ship
                            : ThermalUnitClass.Ground),
                    ThermalSourceKind.Muzzle,
                    false,
                    false,
                    intensity,
                    Mathf.Max(1f, unit.maxRadius * 0.12f));
            }
        }

        private void AddEffectSources(ThermalGlowSettings settings)
        {
            AddFlareEffects(settings);
            if (settings.IncludeExplosions)
            {
                AddExplosionEffects(settings);
            }
        }

        private void RefreshEffectCaches(
            float now,
            ThermalGlowSettings settings)
        {
            if (now < _nextEffectScan)
            {
                return;
            }

            _nextEffectScan = now + 2f;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int step = _effectScanStep;
                _effectScanStep = (_effectScanStep + 1) % 3;
                if (step == 0 && settings.IncludeFlares)
                {
                    _flareCache =
                        UnityEngine.Object.FindObjectsByType<IRFlare>(
                            FindObjectsInactive.Include,
                            FindObjectsSortMode.None);
                    return;
                }

                if (step == 1 && settings.IncludeExplosions)
                {
                    _shockwaveCache =
                        UnityEngine.Object.FindObjectsByType<Shockwave>(
                            FindObjectsInactive.Include,
                            FindObjectsSortMode.None);
                    return;
                }

                if (step == 2 && settings.IncludeExplosions)
                {
                    _explosionAudioCache =
                        UnityEngine.Object.FindObjectsByType<ExplosionAudio>(
                            FindObjectsInactive.Include,
                            FindObjectsSortMode.None);
                    return;
                }
            }
        }

        private void AddFlareEffects(ThermalGlowSettings settings)
        {
            if (!settings.IncludeFlares || settings.FlareHeat <= 0.01f)
            {
                return;
            }

            IRFlare[] flares = _flareCache;
            if (flares == null)
            {
                return;
            }

            for (int i = 0; i < flares.Length; i++)
            {
                IRFlare flare = flares[i];
                if (flare == null ||
                    !flare.isActiveAndEnabled ||
                    flare.transform == null)
                {
                    continue;
                }

                _effectUnits.Add(flare.GetInstanceID());
                AddCandidate(
                    null,
                    flare.transform,
                    Vector3.zero,
                    ThermalUnitClass.Effect,
                    ThermalSourceKind.Flare,
                    true,
                    false,
                    settings.FlareHeat,
                    Mathf.Max(0.5f, settings.FlareRadius),
                    "Flare");
            }
        }

        private void AddExplosionEffects(ThermalGlowSettings settings)
        {
            Shockwave[] waves = _shockwaveCache;
            if (waves == null)
            {
                return;
            }

            _activeExplosionIds.Clear();
            _staleExplosionIds.Clear();

            for (int i = 0; i < waves.Length; i++)
            {
                Shockwave wave = waves[i];
                if (wave == null ||
                    !wave.isActiveAndEnabled ||
                    wave.transform == null)
                {
                    continue;
                }

                float yieldKilotons = ReadFloat(
                    ShockwaveYieldField,
                    wave,
                    0.00001f);
                float blastRadius = ReadFloat(
                    ShockwaveBlastRadiusField,
                    wave,
                    0f);
                AddExplosionCandidate(
                    wave.GetInstanceID(),
                    wave.transform,
                    Mathf.Max(0.1f, yieldKilotons * 1000000f),
                    blastRadius,
                    settings);
            }

            ExplosionAudio[] audios = _explosionAudioCache;
            if (audios != null)
            {
                for (int i = 0; i < audios.Length; i++)
                {
                    ExplosionAudio audio = audios[i];
                    if (audio == null ||
                        !audio.isActiveAndEnabled ||
                        audio.transform == null)
                    {
                        continue;
                    }

                    Shockwave parentWave =
                        audio.GetComponentInParent<Shockwave>(true);
                    if (parentWave != null &&
                        parentWave.isActiveAndEnabled)
                    {
                        continue;
                    }

                    AddExplosionCandidate(
                        audio.GetInstanceID(),
                        audio.transform,
                        Mathf.Max(0.1f, ReadExplosionAudioYield(audio)),
                        0f,
                        settings);
                }
            }

            foreach (KeyValuePair<int, ExplosionState> entry in _explosions)
            {
                if (!_activeExplosionIds.Contains(entry.Key))
                {
                    _staleExplosionIds.Add(entry.Key);
                }
            }

            for (int i = 0; i < _staleExplosionIds.Count; i++)
            {
                _explosions.Remove(_staleExplosionIds[i]);
            }
        }

        private void AddExplosionCandidate(
            int id,
            Transform anchor,
            float yieldKg,
            float blastRadius,
            ThermalGlowSettings settings)
        {
            if (anchor == null)
            {
                return;
            }

            _activeExplosionIds.Add(id);
            ExplosionState state;
            if (!_explosions.TryGetValue(id, out state))
            {
                float yieldScale = Mathf.Clamp01(
                    Mathf.Log10(Mathf.Max(0.1f, yieldKg)) / 5f);
                state = new ExplosionState
                {
                    Anchor = anchor,
                    StartTime = Time.time,
                    Duration = Mathf.Max(
                        0.5f,
                        settings.ExplosionDuration *
                        Mathf.Lerp(0.5f, 2f, yieldScale)),
                    Intensity = Mathf.Lerp(
                        4f,
                        settings.ExplosionHeat,
                        yieldScale),
                    WorldRadius = Mathf.Max(
                        4f,
                        blastRadius > 0.1f
                            ? blastRadius *
                              settings.ExplosionRadiusScale
                            : Mathf.Pow(
                                  Mathf.Max(0.1f, yieldKg),
                                  1f / 3f) * 2.5f),
                    Label = "Explosion"
                };
                _explosions[id] = state;
            }

            float age = Time.time - state.StartTime;
            if (age < 0f || age > state.Duration)
            {
                return;
            }

            float progress = Mathf.Clamp01(
                age / Mathf.Max(0.01f, state.Duration));
            float intensity = state.Intensity *
                Mathf.Pow(1f - progress, 1.15f);
            if (intensity <= 0.05f)
            {
                return;
            }

            _effectUnits.Add(id);
            AddCandidate(
                null,
                anchor,
                Vector3.zero,
                ThermalUnitClass.Effect,
                ThermalSourceKind.Explosion,
                false,
                false,
                intensity,
                state.WorldRadius *
                Mathf.Lerp(1f, 1.35f, progress),
                state.Label);
        }

        private static float ReadExplosionAudioYield(ExplosionAudio audio)
        {
            if (ExplosionSoundsField == null ||
                ExplosionSoundYieldField == null ||
                audio == null)
            {
                return 10f;
            }

            try
            {
                Array sounds = ExplosionSoundsField.GetValue(audio) as Array;
                if (sounds == null)
                {
                    return 10f;
                }

                float yield = 0f;
                for (int i = 0; i < sounds.Length; i++)
                {
                    object sound = sounds.GetValue(i);
                    yield = Mathf.Max(
                        yield,
                        ReadFloat(
                            ExplosionSoundYieldField,
                            sound,
                            0f));
                }

                return yield > 0.1f ? yield : 10f;
            }
            catch
            {
                return 10f;
            }
        }

        private Candidate AddCandidate(
            Unit unit,
            Transform anchor,
            Vector3 localOffset,
            ThermalUnitClass unitClass,
            ThermalSourceKind kind,
            bool flare,
            bool burning,
            float intensity,
            float worldRadius,
            string label = null)
        {
            List<Candidate> target = _candidateWriteTarget ?? _candidates;
            if (anchor == null ||
                intensity <= 0.05f ||
                target.Count >= MaxCandidates)
            {
                return null;
            }

            Candidate candidate;
            if (_rebuildInProgress)
            {
                candidate = new Candidate();
            }
            else if (_candidateCursor < _candidatePool.Count)
            {
                candidate = _candidatePool[_candidateCursor];
            }
            else
            {
                candidate = new Candidate();
                _candidatePool.Add(candidate);
            }

            if (!_rebuildInProgress)
            {
                _candidateCursor++;
            }
            candidate.Reset();
            candidate.Unit = unit;
            candidate.Label = label ?? string.Empty;
            candidate.Anchor = anchor;
            candidate.LocalOffset = localOffset;
            candidate.Class = unitClass;
            candidate.Kind = kind;
            candidate.Flare = flare;
            candidate.Burning = burning;
            candidate.Intensity = Mathf.Clamp(intensity, 0f, MaxHeat);
            candidate.WorldRadius = Mathf.Max(0.1f, worldRadius);
            target.Add(candidate);
            return candidate;
        }

        private void UpdateVisibleCandidates(
            Camera camera,
            ThermalGlowSettings settings)
        {
            _visibleCandidates.Clear();
            _reportCandidates.Clear();
            int occludedCount = 0;
            float halfFovTan = Mathf.Tan(
                camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float minRadius = 0.0025f;
            float maxRadius = 0.28f;
            int maxSources = Mathf.Clamp(
                settings.MaxSources,
                1,
                MaxShaderSources);

            for (int i = 0; i < _candidates.Count; i++)
            {
                Candidate candidate = _candidates[i];
                if (candidate.Anchor == null ||
                    (candidate.Unit != null &&
                     candidate.Unit.disabled &&
                     !candidate.Burning))
                {
                    continue;
                }

                candidate.Position = candidate.Anchor.TransformPoint(
                    candidate.LocalOffset);
                candidate.Viewport = camera.WorldToViewportPoint(
                    candidate.Position);
                if (candidate.Viewport.z <= 0f ||
                    candidate.Viewport.x < -0.15f ||
                    candidate.Viewport.x > 1.15f ||
                    candidate.Viewport.y < -0.15f ||
                    candidate.Viewport.y > 1.15f)
                {
                    continue;
                }

                candidate.Distance = Vector3.Distance(
                    camera.transform.position,
                    candidate.Position);
                if (candidate.Distance > settings.MaxRange)
                {
                    continue;
                }

                float radius = candidate.WorldRadius /
                    Mathf.Max(
                        0.001f,
                        candidate.Distance *
                        Mathf.Max(0.05f, halfFovTan));
                candidate.ScreenRadius = Mathf.Clamp(
                    radius * Mathf.Max(0.05f, settings.RadiusScale),
                    minRadius,
                    maxRadius);

                float classStrength = candidate.Class ==
                    ThermalUnitClass.Ground
                    ? settings.GroundStrength
                    : (candidate.Class == ThermalUnitClass.Ship
                        ? settings.ShipStrength
                        : 1f);
                float intensity = Mathf.Clamp01(
                    candidate.Intensity / MaxHeat) *
                    Mathf.Max(0f, classStrength);
                if (intensity <= 0.001f)
                {
                    continue;
                }

                candidate.Priority = intensity *
                    (0.25f + 0.75f * Mathf.Clamp01(
                        candidate.ScreenRadius * 6f));
                candidate.Selected = false;
                candidate.Occluded = settings.RequireLineOfSight &&
                    !HasLineOfSight(camera, candidate);
                _reportCandidates.Add(candidate);
                if (candidate.Occluded)
                {
                    occludedCount++;
                    continue;
                }

                _visibleCandidates.Add(candidate);
            }

            _visibleCandidates.Sort(CompareCandidates);
            _reportCandidates.Sort(CompareCandidates);
            int shownCount = Mathf.Min(maxSources, _visibleCandidates.Count);

            for (int i = 0; i < _sourceData.Length; i++)
            {
                _sourceData[i] = Vector4.zero;
                _sourceMetaData[i] = Vector4.zero;
            }

            for (int i = 0; i < shownCount; i++)
            {
                Candidate candidate = _visibleCandidates[i];
                candidate.Selected = true;
                float classStrength = candidate.Class ==
                    ThermalUnitClass.Ground
                    ? settings.GroundStrength
                    : (candidate.Class == ThermalUnitClass.Ship
                        ? settings.ShipStrength
                        : 1f);
                _sourceData[i] = new Vector4(
                    candidate.Viewport.x,
                    candidate.Viewport.y,
                    candidate.ScreenRadius,
                    Mathf.Clamp01(candidate.Intensity / MaxHeat) *
                    Mathf.Max(0f, classStrength));
                _sourceMetaData[i] = new Vector4(
                    candidate.Unit == null ? 1f : 0f,
                    0f,
                    0f,
                    0f);
            }

            int reportCount = Mathf.Min(
                _reportCandidates.Count,
                ThermalGlowSnapshot.MaxReportSources);
            for (int i = 0; i < reportCount; i++)
            {
                Candidate candidate = _reportCandidates[i];
                ThermalSourceSnapshot source = Snapshot.Sources[i];
                source.Reset();
                if (candidate.Unit != null)
                {
                    source.UnitName = string.IsNullOrEmpty(
                        candidate.Unit.unitName)
                        ? candidate.Unit.name
                        : candidate.Unit.unitName;
                }
                else
                {
                    source.UnitName = string.IsNullOrEmpty(candidate.Label)
                        ? "Effect"
                        : candidate.Label;
                }

                source.UnitClass = UnitClassNames[(int)candidate.Class];
                source.Kind = SourceKindNames[(int)candidate.Kind];
                source.Intensity = candidate.Intensity;
                source.Distance = candidate.Distance;
                source.ScreenX = candidate.Viewport.x;
                source.ScreenY = candidate.Viewport.y;
                source.ScreenRadius = candidate.ScreenRadius;
                source.Occluded = candidate.Occluded;
                source.Selected = candidate.Selected;
            }

            Snapshot.CandidateCount = _candidates.Count;
            Snapshot.SourceCount = reportCount;
            Snapshot.VisibleCount = _visibleCandidates.Count;
            Snapshot.OccludedCount = occludedCount;
            Snapshot.ShownCount = shownCount;
            Snapshot.AircraftUnits = _aircraftUnits.Count;
            Snapshot.GroundUnits = _groundUnits.Count;
            Snapshot.ShipUnits = _shipUnits.Count;
            Snapshot.EffectUnits = _effectUnits.Count;
            Snapshot.AircraftSources = 0;
            Snapshot.GroundSources = 0;
            Snapshot.ShipSources = 0;
            Snapshot.EffectSources = 0;
            for (int i = 0; i < _candidates.Count; i++)
            {
                switch (_candidates[i].Class)
                {
                    case ThermalUnitClass.Aircraft:
                        Snapshot.AircraftSources++;
                        break;
                    case ThermalUnitClass.Ground:
                        Snapshot.GroundSources++;
                        break;
                    case ThermalUnitClass.Ship:
                        Snapshot.ShipSources++;
                        break;
                    default:
                        Snapshot.EffectSources++;
                        break;
                }
            }
        }

        private void ApplyGlobals(ThermalGlowSettings settings)
        {
            Color color = settings.Color;
            color.a = 1f;
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalCount,
                Snapshot.ShownCount);
            Shader.SetGlobalVectorArray(
                TgpGlobals.ThermalSources,
                _sourceData);
            Shader.SetGlobalVectorArray(
                TgpGlobals.ThermalSourceMeta,
                _sourceMetaData);
            Shader.SetGlobalColor(
                TgpGlobals.ThermalColor,
                color);
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalIntensity,
                Mathf.Max(0f, settings.Intensity));
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalSoftness,
                Mathf.Clamp01(settings.Softness));

            Color contourColor = settings.ThermalContourColor;
            contourColor.a = 1f;
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalContourEnabled,
                settings.ThermalContours ? 1f : 0f);
            Shader.SetGlobalColor(
                TgpGlobals.ThermalContourColor,
                contourColor);
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalContourOpacity,
                Mathf.Clamp01(settings.ThermalContourOpacity));
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalContourBands,
                Mathf.Clamp(settings.ThermalContourBands, 1, 8));
            Shader.SetGlobalFloat(
                TgpGlobals.ThermalContourThickness,
                Mathf.Clamp(
                    settings.ThermalContourThickness,
                    0.005f,
                    0.5f));
        }

        private float UpdateFiringHeat(
            Unit unit,
            float targetHeat,
            ThermalGlowSettings settings)
        {
            if (unit == null)
            {
                return 0f;
            }

            int key = unit.GetInstanceID();
            FiringHeatState state;
            if (!_firingHeat.TryGetValue(key, out state))
            {
                state = new FiringHeatState
                {
                    LastTime = Time.time
                };
                _firingHeat[key] = state;
            }

            float now = Time.time;
            float deltaTime = Mathf.Clamp(
                now - state.LastTime,
                0f,
                0.5f);
            state.LastTime = now;

            float target = HasRecentFiring(unit, 0.75f)
                ? Mathf.Max(0f, targetHeat)
                : 0f;
            float rate = target > state.Heat
                ? settings.FiringHeatBuildRate
                : settings.FiringHeatCoolRate;
            state.Heat = Mathf.MoveTowards(
                state.Heat,
                target,
                Mathf.Max(0f, rate) * deltaTime);
            return state.Heat;
        }

        private static bool HasRecentFiring(Unit unit, float window)
        {
            if (unit == null ||
                unit.weaponStations == null)
            {
                return false;
            }

            for (int i = 0; i < unit.weaponStations.Count; i++)
            {
                WeaponStation station = unit.weaponStations[i];
                if (station == null || station.LastFiredTime <= 0f)
                {
                    continue;
                }

                float age = Time.time - station.LastFiredTime;
                if (age >= 0f && age <= window)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasLineOfSight(Camera camera, Candidate candidate)
        {
            int key = candidate.Anchor.GetInstanceID() * 8 +
                      (int)candidate.Kind;
            LineOfSightCache cached;
            if (_lineOfSight.TryGetValue(key, out cached) &&
                Time.unscaledTime < cached.NextCheck)
            {
                return cached.Visible;
            }

            if (_losBudget <= 0)
            {
                return true;
            }

            _losBudget--;
            _losQueries++;

            Vector3 start = camera.transform.position +
                camera.transform.forward *
                (camera.nearClipPlane + 0.25f);
            Vector3 end = candidate.Position;
            float distance = Vector3.Distance(start, end);
            bool visible = true;
            if (distance > camera.nearClipPlane + 0.3f)
            {
                int mask = ~((1 << OwnAircraftIsolation.PanelLayer) |
                             (1 << OwnAircraftIsolation.CockpitExternalLayer) |
                             (1 << OwnAircraftIsolation.FeedLayer) |
                             (1 << OwnAircraftIsolation.WorldOnlyLayer) |
                             (1 << 5));
                RaycastHit hit;
                if (Physics.Linecast(
                        start,
                        end,
                        out hit,
                        mask,
                        QueryTriggerInteraction.Ignore))
                {
                    Unit hitUnit = hit.collider != null
                        ? hit.collider.GetComponentInParent<Unit>()
                        : null;
                    visible =
                        (candidate.Unit != null &&
                         hitUnit == candidate.Unit) ||
                        hit.distance >= distance - 1.5f;
                }
            }

            if (cached == null)
            {
                cached = new LineOfSightCache();
                _lineOfSight[key] = cached;
            }

            cached.Visible = visible;
            cached.NextCheck = Time.unscaledTime + 0.6f;
            return visible;
        }

        private ThermalAnchor GetEngineAnchor(Unit unit, bool ship)
        {
            int key = unit.GetInstanceID();
            ThermalAnchor cached;
            if (_engineAnchors.TryGetValue(key, out cached) &&
                cached != null &&
                cached.Transform != null)
            {
                return cached;
            }

            Transform anchor = null;
            string[] terms = ship
                ? new[]
                {
                    "engine", "funnel", "stack", "propeller",
                    "exhaust", "smokestack"
                }
                : new[]
                {
                    "engine", "exhaust", "muffler",
                    "motor", "turbine"
                };
            Transform[] transforms =
                unit.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length && anchor == null; i++)
            {
                Transform transform = transforms[i];
                if (transform == null)
                {
                    continue;
                }

                string name = transform.name;
                for (int j = 0; j < terms.Length; j++)
                {
                    if (name.IndexOf(
                            terms[j],
                            StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        anchor = transform;
                        break;
                    }
                }
            }

            ThermalAnchor result = new ThermalAnchor();
            if (anchor != null)
            {
                result.Transform = anchor;
                result.LocalOffset = Vector3.zero;
            }
            else
            {
                result.Transform = unit.transform;
                result.LocalOffset = new Vector3(
                    0f,
                    unit.maxRadius * (ship ? 0.2f : 0.15f),
                    -unit.maxRadius * (ship ? 0.45f : 0.35f));
            }

            _engineAnchors[key] = result;
            return result;
        }

        private static float ReadFloat(
            FieldInfo field,
            object target,
            float fallback)
        {
            if (field == null || target == null)
            {
                return fallback;
            }

            try
            {
                object value = field.GetValue(target);
                return value is float ? (float)value : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private List<IRSource> GetIRSources(Unit unit)
        {
            if (unit == null)
            {
                return null;
            }

            int key = unit.GetInstanceID();
            List<IRSource> sources;
            if (_irSources.TryGetValue(key, out sources))
            {
                return sources;
            }

            if (UnitIRSourcesField != null)
            {
                try
                {
                    sources =
                        UnitIRSourcesField.GetValue(unit) as List<IRSource>;
                }
                catch
                {
                    sources = null;
                }
            }

            _irSources[key] = sources;
            return sources;
        }

        private bool IsBurning(Unit unit)
        {
            if (FuelTankOnFireField == null || unit == null)
            {
                return false;
            }

            int key = unit.GetInstanceID();
            FuelTank[] tanks;
            if (!_fuelTanks.TryGetValue(key, out tanks))
            {
                tanks = unit.GetComponentsInChildren<FuelTank>(true);
                _fuelTanks[key] = tanks;
            }

            if (tanks == null)
            {
                return false;
            }

            for (int i = 0; i < tanks.Length; i++)
            {
                FuelTank tank = tanks[i];
                if (tank == null)
                {
                    continue;
                }

                try
                {
                    object value = FuelTankOnFireField.GetValue(tank);
                    if (value is bool && (bool)value)
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        private static int CompareCandidates(Candidate a, Candidate b)
        {
            return b.Priority.CompareTo(a.Priority);
        }
    }
}
