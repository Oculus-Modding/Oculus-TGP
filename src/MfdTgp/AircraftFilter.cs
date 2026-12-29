using System;
using System.Collections.Generic;

namespace MfdTgp
{
    /// <summary>
    /// Selects aircraft that possess a usable cockpit tacScreen MFD. This
    /// includes fixed-wing aircraft, helicopters, the tilt-wing trainer and
    /// the quad VTOL. Only the placeholder UFO is excluded.
    /// </summary>
    internal static class AircraftFilter
    {
        private static readonly string[] ExcludedTacScreenNames =
        {
            "UFO"
        };

        private static readonly string[] ExcludedUnitPrefixes =
        {
            "UFO", "???"
        };

        public static bool IsSupported(Aircraft aircraft, TacScreen tacScreen, TgpConfig config)
        {
            if (aircraft == null || tacScreen == null)
            {
                return false;
            }

            string unitName = GetUnitName(aircraft);
            string tacName = tacScreen.gameObject != null ? tacScreen.gameObject.name : string.Empty;

            List<string> whitelist = ParseList(config.AircraftWhitelist.Value);
            if (whitelist.Count > 0 && !Contains(whitelist, unitName))
            {
                return false;
            }

            List<string> blacklist = ParseList(config.AircraftBlacklist.Value);
            if (blacklist.Count > 0 && Contains(blacklist, unitName))
            {
                return false;
            }

            for (int i = 0; i < ExcludedTacScreenNames.Length; i++)
            {
                if (tacName.IndexOf(ExcludedTacScreenNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            for (int i = 0; i < ExcludedUnitPrefixes.Length; i++)
            {
                if (unitName.StartsWith(ExcludedUnitPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static string GetUnitName(Aircraft aircraft)
        {
            try
            {
                if (aircraft.definition != null && !string.IsNullOrEmpty(aircraft.definition.unitName))
                {
                    return aircraft.definition.unitName;
                }
            }
            catch
            {
            }
            return string.IsNullOrEmpty(aircraft.unitName) ? aircraft.name : aircraft.unitName;
        }

        private static List<string> ParseList(string value)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrWhiteSpace(value))
            {
                return result;
            }
            string[] parts = value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length > 0)
                {
                    result.Add(p);
                }
            }
            return result;
        }

        private static bool Contains(List<string> list, string unitName)
        {
            if (string.IsNullOrEmpty(unitName))
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], unitName, StringComparison.OrdinalIgnoreCase) ||
                    unitName.IndexOf(list[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
