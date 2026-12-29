using System;
using System.Collections.Generic;
using UnityEngine;

namespace MfdTgp
{
    internal enum TgpThermalClass
    {
        Cold = 0,
        Ambient = 1,
        Warm = 2,
        Hot = 3
    }

    internal struct TgpThermalProfile
    {
        public TgpThermalClass Class;
        public bool IsHot;
        public bool IsCold;
        public float ClassGain;
        public float HullHeat;
        public string Label;
    }

    /// <summary>
    /// Assigns thermal classes (cold/ambient/warm/hot) to units and world
    /// colliders. Built-in defaults cover the stock game; the 'Hot Object
    /// Overrides' and 'Cold Object Overrides' config lists let users or mod
    /// authors force arbitrary names/materials into either class.
    /// </summary>
    internal static class TgpThermalClassifier
    {
        private static readonly string[] MaterialHotTerms =
        {
            "engine", "exhaust", "nozzle", "burn", "fire", "flare", "jet"
        };

        private static readonly string[] MaterialColdTerms =
        {
            "water", "snow", "ice"
        };

        public static TgpThermalProfile ClassifyUnit(Unit unit, TgpConfig config)
        {
            return ClassifyUnit(unit, ParseTerms(config != null ? config.HotObjects.Value : null),
                ParseTerms(config != null ? config.ColdObjects.Value : null));
        }

        public static TgpThermalProfile ClassifyUnit(Unit unit, List<string> hotTerms, List<string> coldTerms)
        {
            TgpThermalProfile profile = new TgpThermalProfile
            {
                Class = TgpThermalClass.Ambient,
                ClassGain = 1f,
                HullHeat = 0.55f,
                Label = "Ambient"
            };
            if (unit == null)
            {
                return profile;
            }

            string display = GetUnitSearchText(unit);
            if (Matches(coldTerms, display))
            {
                profile.Class = TgpThermalClass.Cold;
                profile.IsCold = true;
                profile.ClassGain = 0.68f;
                profile.HullHeat = 0.28f;
                profile.Label = "Cold (override)";
                return profile;
            }
            if (Matches(hotTerms, display))
            {
                profile.Class = TgpThermalClass.Hot;
                profile.IsHot = true;
                profile.ClassGain = 1.24f;
                profile.HullHeat = 0.95f;
                profile.Label = "Hot (override)";
                return profile;
            }

            if (unit is Aircraft)
            {
                profile.Class = TgpThermalClass.Hot;
                profile.IsHot = true;
                profile.ClassGain = 1.14f;
                profile.HullHeat = 0.72f;
                profile.Label = "Aircraft";
            }
            else if (unit is GroundVehicle)
            {
                profile.Class = TgpThermalClass.Hot;
                profile.IsHot = true;
                profile.ClassGain = 1.16f;
                profile.HullHeat = 0.78f;
                profile.Label = "Ground vehicle";
            }
            else if (unit is Ship)
            {
                profile.Class = TgpThermalClass.Warm;
                profile.IsHot = true;
                profile.ClassGain = 1.08f;
                profile.HullHeat = 0.60f;
                profile.Label = "Ship";
            }
            else if (unit is Building)
            {
                profile.Class = TgpThermalClass.Ambient;
                profile.ClassGain = 0.88f;
                profile.HullHeat = 0.42f;
                profile.Label = "Structure";
            }
            return profile;
        }

        public static float ComputeColliderGain(
            Collider collider,
            List<string> hotTerms,
            List<string> coldTerms)
        {
            if (collider == null)
            {
                return 1f;
            }

            Unit unit = collider.GetComponentInParent<Unit>();
            if (unit != null)
            {
                TgpThermalProfile profile = ClassifyUnit(unit, hotTerms, coldTerms);
                return profile.ClassGain;
            }

            string text = collider.gameObject != null ? collider.gameObject.name : string.Empty;
            Renderer renderer = collider.GetComponentInParent<Renderer>();
            if (renderer != null && renderer.sharedMaterials != null)
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat != null)
                    {
                        text = text + " " + mat.name;
                    }
                }
            }
            if (collider.GetType().Name.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                text = text + " terrain ground";
            }

            if (Matches(coldTerms, text))
            {
                return 0.66f;
            }
            if (Matches(hotTerms, text))
            {
                return 1.24f;
            }

            if (collider.GetComponentInParent<Building>() != null)
            {
                return 0.88f;
            }

            string lower = text.ToLowerInvariant();
            for (int i = 0; i < MaterialColdTerms.Length; i++)
            {
                if (lower.Contains(MaterialColdTerms[i]))
                {
                    return 0.72f;
                }
            }
            for (int i = 0; i < MaterialHotTerms.Length; i++)
            {
                if (lower.Contains(MaterialHotTerms[i]))
                {
                    return 1.20f;
                }
            }
            if (lower.Contains("runway") || lower.Contains("asphalt") || lower.Contains("concrete") ||
                lower.Contains("road") || lower.Contains("tarmac"))
            {
                return 0.93f;
            }
            if (lower.Contains("sand") || lower.Contains("rock") || lower.Contains("cliff"))
            {
                return 1.06f;
            }
            if (lower.Contains("grass") || lower.Contains("forest") || lower.Contains("tree") ||
                lower.Contains("vegetation") || lower.Contains("mud"))
            {
                return 1.02f;
            }
            return 1.0f;
        }

        public static List<string> ParseTerms(string raw)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return result;
            }
            string[] parts = raw.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string term = parts[i].Trim();
                if (term.Length > 0)
                {
                    result.Add(term);
                }
            }
            return result;
        }

        public static bool Matches(List<string> terms, string text)
        {
            if (terms == null || terms.Count == 0 || string.IsNullOrEmpty(text))
            {
                return false;
            }
            for (int i = 0; i < terms.Count; i++)
            {
                if (text.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static string GetUnitSearchText(Unit unit)
        {
            string text = unit.GetType().Name + " " + unit.name + " " + unit.unitName;
            try
            {
                if (unit.definition != null && !string.IsNullOrEmpty(unit.definition.unitName))
                {
                    text += " " + unit.definition.unitName;
                }
            }
            catch
            {
            }
            return text;
        }
    }
}
