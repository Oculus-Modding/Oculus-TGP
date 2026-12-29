using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using UnityEngine;

namespace MfdTgp
{
    /// <summary>
    /// Per-aircraft MFD region overrides/calibration cache. This lets modded
    /// aircraft with ambiguous or non-readable screen meshes be mapped once
    /// and remembered independently of the global Main Screen Region config.
    /// </summary>
    internal static class MfdScreenRegionStore
    {
        private static readonly Dictionary<string, Vector4> Regions =
            new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;
        private static string _path;

        private static string FilePath
        {
            get
            {
                if (!string.IsNullOrEmpty(_path))
                {
                    return _path;
                }
                string dir = Paths.ConfigPath;
                if (string.IsNullOrEmpty(dir))
                {
                    dir = ".";
                }
                _path = Path.Combine(dir, "MfdTgp.screenregions.txt");
                return _path;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }
            _loaded = true;
            Regions.Clear();
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }
                string[] lines = File.ReadAllLines(FilePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#"))
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    Vector4 region;
                    if (key.Length > 0 && TryParseRegion(value, out region))
                    {
                        Regions[key] = region;
                    }
                }
            }
            catch
            {
            }
        }

        public static bool TryGet(string key, out Vector4 region)
        {
            region = default(Vector4);
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }
            EnsureLoaded();
            return Regions.TryGetValue(key, out region);
        }

        public static void Save(string key, Vector4 region, Action<string> log)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            EnsureLoaded();
            Regions[key] = region;
            WriteFile(log);
        }

        public static void Remove(string key, Action<string> log)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            EnsureLoaded();
            if (Regions.Remove(key))
            {
                WriteFile(log);
            }
        }

        private static void WriteFile(Action<string> log)
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                List<string> lines = new List<string>(); 
                lines.Add("# MFD TGP per-aircraft main-screen UV region calibrations");
                lines.Add("# key = uMin,uMax,vMin,vMax");
                List<string> keys = new List<string>(Regions.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < keys.Count; i++)
                {
                    Vector4 r = Regions[keys[i]];
                    lines.Add(keys[i] + " = " +
                              r.x.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                              r.y.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                              r.z.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                              r.w.ToString("0.0000", CultureInfo.InvariantCulture));
                }
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch (Exception exception)
            {
                log?.Invoke("Could not save MfdTgp screen region file: " + exception.Message);
            }
        }

        internal static bool TryParseRegion(string value, out Vector4 region)
        {
            region = default(Vector4);
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            string[] parts = value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4)
            {
                return false;
            }
            float u0, u1, v0, v1;
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out u0) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out u1) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v0) ||
                !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out v1))
            {
                return false;
            }
            region = new Vector4(
                Mathf.Clamp01(Mathf.Min(u0, u1)),
                Mathf.Clamp01(Mathf.Max(u0, u1)),
                Mathf.Clamp01(Mathf.Min(v0, v1)),
                Mathf.Clamp01(Mathf.Max(v0, v1)));
            return region.y - region.x > 0.05f && region.w - region.z > 0.05f;
        }
    }
}
