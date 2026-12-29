using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace MfdTgp
{
    internal sealed class MfdScreenResolution
    {
        public Vector4 Region;
        public string Method = string.Empty;
        public string OverrideKey = string.Empty;
        public string AircraftKey = string.Empty;
        public string TacScreenName = string.Empty;
        public string MeshName = string.Empty;
        public string RendererName = string.Empty;
        public string PanelName = string.Empty;
        public bool HasPanel;
        public Vector4 PanelRect;
        public readonly List<Vector4> Candidates = new List<Vector4>(8);
        public readonly List<string> CandidateLabels = new List<string>(8);
    }

    /// <summary>
    /// Nuclear Option maps every physical MFD in a cockpit onto one shared
    /// TacScreenRenderer texture. This resolver anchors the TGP page to the
    /// main physical MFD island without assuming vanilla mesh names or
    /// readable mesh data:
    ///   1. explicit config override,
    ///   2. per-aircraft saved calibration,
    ///   3. screen renderer discovered by TacScreen material/render-texture,
    ///   4. UV islands extracted from the mesh (GPU UV probe or readable CPU),
    ///   5. main island selected by the TacScreen Canvas main-panel rect,
    ///   6. known vanilla table as validation/fallback.
    /// </summary>
    internal static class MfdScreenRegions
    {
        private static readonly FieldInfo TacScreenRenderField =
            typeof(Cockpit).GetField("tacScreenRender", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo TacScreenMaterialField =
            typeof(TacScreen).GetField("screenMaterial", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo TacScreenRenderTextureField =
            typeof(TacScreen).GetField("renderTexture", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly string[] TexturePropertyNames =
        {
            "_MainTex", "_BaseMap", "_EmissionMap", "_BaseColorMap",
            "_ScreenTex", "_DisplayTex", "_Tex"
        };

        private static readonly string[] ExcludedPanelTerms =
        {
            "background", "boot", "targetcam", "landingcam", "fade",
            "video", "camera", "transition"
        };

        // Main-display UV islands measured from the 0.35 cockpit screen meshes.
        // Values are (uMin, uMax, vMin, vMax) in RenderTexture UV space.
        private static readonly Dictionary<string, Vector4> KnownRegions =
            new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase)
            {
                { "CAS1_tacscreen", new Vector4(0.0005f, 0.9991f, 0.2911f, 0.9969f) },
                { "COIN_targetScreen", new Vector4(0.0011f, 0.7906f, 0.0001f, 0.9999f) },
                { "cargoJet1_tacscreen", new Vector4(0.0f, 0.5000f, 0.2854f, 1.0f) },
                { "sfb_tacscreen", new Vector4(0.0000f, 0.5742f, 0.2803f, 1.0f) },
                { "EW1_targetScreen", new Vector4(0.0003f, 0.5596f, 0.2542f, 0.9998f) },
                { "attackhelo1_tacscreen", new Vector4(0.0002f, 0.7502f, 0.2522f, 1.0000f) },
                { "fastBomber1_tacscreen", new Vector4(0.0028f, 0.5720f, 0.2854f, 0.9542f) },
                { "fighter1_targetScreen", new Vector4(0.0f, 1.0f, 0.2950f, 1.0f) },
                { "smallFighter1_tacScreen", new Vector4(0.0026f, 0.9991f, 0.2930f, 0.9999f) },
                { "trainer_targetscreen", new Vector4(0.0f, 0.9994f, 0.2907f, 1.0f) },
                { "VTOLTrainer1_tacscreen", new Vector4(0.0010f, 0.9995f, 0.2871f, 0.9992f) },
                { "multirole1_tacScreen", new Vector4(0.0f, 0.7500f, 0.2499f, 0.9999f) },
                { "quadVTOL1_tacscreen", new Vector4(0.0009f, 0.5003f, 0.2768f, 0.9946f) },
                { "utilityHelo1_tacscreen", new Vector4(0.0001f, 0.5254f, 0.2489f, 1.0f) }
            };

        private sealed class ScreenCandidate
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public string RendererName = string.Empty;
            public string MeshName = string.Empty;
            public int Score;
            public bool MaterialMatch;
            public bool TextureMatch;
        }

        public static MfdScreenResolution Resolve(
            Aircraft aircraft,
            TacScreen tacScreen,
            Canvas canvas,
            Cockpit cockpit,
            TgpConfig config,
            Shader uvProbeShader,
            Action<string> log)
        {
            MfdScreenResolution result = new MfdScreenResolution
            {
                AircraftKey = GetAircraftKey(aircraft),
                TacScreenName = tacScreen != null && tacScreen.gameObject != null
                    ? StripClone(tacScreen.gameObject.name)
                    : "none"
            };

            Vector4 overrideRegion;
            if (TryParseOverride(config != null ? config.MainScreenRegion.Value : null, out overrideRegion))
            {
                result.Region = overrideRegion;
                result.Method = "config Main Screen Region";
                result.Candidates.Add(overrideRegion);
                result.CandidateLabels.Add("config");
                log?.Invoke("Using configured MFD main-screen UV region " + Format(overrideRegion));
                return result;
            }

            Vector4 panelRect;
            string panelName;
            bool hasPanel = TryFindMainPanelRect(canvas, out panelRect, out panelName);
            result.HasPanel = hasPanel;
            result.PanelRect = panelRect;
            result.PanelName = panelName ?? string.Empty;

            Material screenMaterial;
            Texture screenTexture;
            GetTacScreenVisuals(tacScreen, out screenMaterial, out screenTexture);
            List<ScreenCandidate> candidates = FindScreenCandidates(
                aircraft,
                tacScreen,
                cockpit,
                screenMaterial,
                screenTexture);

            MfdScreenResolution resolved = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                ScreenCandidate candidate = candidates[i];
                List<Vector4> islands = ScreenUvProbe.GetIslands(
                    candidate.Renderer,
                    candidate.Mesh,
                    uvProbeShader,
                    log);
                if (islands.Count == 0)
                {
                    continue;
                }

                string key = BuildKey(aircraft, tacScreen, candidate.MeshName);
                if (resolved == null)
                {
                    result.OverrideKey = key;
                    result.MeshName = candidate.MeshName;
                    result.RendererName = candidate.RendererName;
                    result.Candidates.Clear();
                    result.CandidateLabels.Clear();
                    for (int c = 0; c < islands.Count; c++)
                    {
                        result.Candidates.Add(islands[c]);
                        result.CandidateLabels.Add("UV island " + (c + 1));
                    }
                }

                Vector4 saved;
                if (MfdScreenRegionStore.TryGet(key, out saved))
                {
                    result.Region = saved;
                    result.Method = "saved per-aircraft calibration";
                    result.OverrideKey = key;
                    result.MeshName = candidate.MeshName;
                    result.RendererName = candidate.RendererName;
                    AddCandidate(result, saved, "saved calibration", true);
                    log?.Invoke("Using saved MFD region " + Format(saved) +
                                " for " + result.OverrideKey);
                    return result;
                }

                int selectedIndex;
                Vector4 selected = SelectMainIsland(
                    islands,
                    hasPanel,
                    panelRect,
                    out selectedIndex);
                string method = hasPanel ? "UI panel + UV island" : "UV island";
                if (hasPanel)
                {
                    // A mesh can merge the main display and an auxiliary
                    // display into one broad UV island (or wrap the screen
                    // with a backing quad). In that case prefer the UI panel
                    // rect padded slightly, never the whole merged island.
                    float panelCoverage = OverlapFraction(panelRect, selected);
                    float islandPrecision = OverlapFraction(selected, panelRect);
                    if (panelCoverage > 0.5f && islandPrecision < 0.82f)
                    {
                        selected = ExpandRegion(panelRect, 0.006f);
                        method = "TacScreen UI panel refined";
                    }
                }

                Vector4 known;
                if (KnownRegions.TryGetValue(candidate.MeshName, out known))
                {
                    if (hasPanel && OverlapFraction(known, panelRect) > 0.25f &&
                        OverlapFraction(known, selected) > 0.25f)
                    {
                        selected = known;
                        method = "known vanilla region (verified)";
                    }
                    else if (!hasPanel && OverlapFraction(known, selected) > 0.35f)
                    {
                        selected = known;
                        method = "known vanilla region (verified)";
                    }
                    else if (OverlapFraction(known, selected) < 0.2f)
                    {
                        log?.Invoke("MFD mesh '" + candidate.MeshName +
                                    "' is named like a vanilla screen but its detected UV islands differ; " +
                                    "using detected main island " + Format(selected) + ".");
                    }
                }

                AddCandidate(result, selected, "auto", true);
                result.Region = selected;
                result.Method = method;
                result.MeshName = candidate.MeshName;
                result.RendererName = candidate.RendererName;

                log?.Invoke("Resolved MFD main-screen UV region: " + Format(selected) +
                            " (" + method + ", mesh='" + candidate.MeshName +
                            "', renderer='" + candidate.RendererName +
                            "', islands=" + islands.Count +
                            (hasPanel ? ", panel='" + panelName + "' " + Format(panelRect) : string.Empty) +
                            ")");
                LogCandidateSummary(islands, log);
                return result;
            }

            // No mesh islands could be extracted. Try the known table directly
            // for vanilla meshes, then the TacScreen main UI panel rect.
            for (int i = 0; i < candidates.Count; i++)
            {
                Vector4 known;
                if (KnownRegions.TryGetValue(candidates[i].MeshName, out known))
                {
                    result.Region = known;
                    result.Method = "known vanilla region (fallback)";
                    result.MeshName = candidates[i].MeshName;
                    result.RendererName = candidates[i].RendererName;
                    if (string.IsNullOrEmpty(result.OverrideKey))
                    {
                        result.OverrideKey = BuildKey(aircraft, tacScreen, candidates[i].MeshName);
                    }
                    AddCandidate(result, known, "known", true);
                    log?.Invoke("Using known MFD region " + Format(known) +
                                " ('" + candidates[i].MeshName + "'); mesh UV probe unavailable.");
                    return result;
                }
            }

            if (hasPanel)
            {
                result.Region = panelRect;
                result.Method = "TacScreen UI panel fallback";
                result.MeshName = candidates.Count > 0 ? candidates[0].MeshName : "unknown";
                result.RendererName = candidates.Count > 0 ? candidates[0].RendererName : "unknown";
                AddCandidate(result, panelRect, "UI panel", true);
                log?.Invoke("Using TacScreen main UI panel rect as MFD region " + Format(panelRect) +
                            " (" + panelName + "); mesh UV islands unavailable.");
                return result;
            }

            Vector4 fallback = new Vector4(0.0f, 0.78f, 0.0f, 1.0f);
            result.Region = fallback;
            result.Method = "safe fallback";
            if (candidates.Count > 0)
            {
                result.MeshName = candidates[0].MeshName;
                result.RendererName = candidates[0].RendererName;
                result.OverrideKey = BuildKey(aircraft, tacScreen, candidates[0].MeshName);
            }
            AddCandidate(result, fallback, "fallback", true);
            log?.Invoke("MFD main-screen mesh not recognised" +
                        (string.IsNullOrEmpty(result.MeshName) ? string.Empty : " ('" + result.MeshName + "')") +
                        "; using fallback UV region " + Format(fallback) +
                        ". Press the calibration key to cycle detected islands or set Main Screen Region in config.");
            return result;
        }

        public static Vector4 CycleCandidate(
            MfdScreenResolution resolution,
            int index,
            Action<string> log)
        {
            if (resolution == null || resolution.Candidates.Count == 0)
            {
                return resolution != null ? resolution.Region : new Vector4(0f, 0.78f, 0f, 1f);
            }
            int safe = ((index % resolution.Candidates.Count) + resolution.Candidates.Count) %
                       resolution.Candidates.Count;
            return resolution.Candidates[safe];
        }

        private static void AddCandidate(
            MfdScreenResolution result,
            Vector4 region,
            string label,
            bool moveToFront)
        {
            for (int i = 0; i < result.Candidates.Count; i++)
            {
                if (NearlySame(result.Candidates[i], region))
                {
                    if (moveToFront && i != 0)
                    {
                        Vector4 existing = result.Candidates[i];
                        string existingLabel = result.CandidateLabels[i];
                        result.Candidates.RemoveAt(i);
                        result.CandidateLabels.RemoveAt(i);
                        result.Candidates.Insert(0, existing);
                        result.CandidateLabels.Insert(0, existingLabel);
                    }
                    return;
                }
            }
            if (moveToFront)
            {
                result.Candidates.Insert(0, region);
                result.CandidateLabels.Insert(0, label);
            }
            else
            {
                result.Candidates.Add(region);
                result.CandidateLabels.Add(label);
            }
        }

        private static void LogCandidateSummary(List<Vector4> islands, Action<string> log)
        {
            if (log == null || islands == null || islands.Count <= 1)
            {
                return;
            }
            int count = Mathf.Min(islands.Count, 8);
            string summary = "MFD UV islands (" + islands.Count + "): ";
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    summary += " | ";
                }
                summary += (i + 1) + ":" + Format(islands[i]);
            }
            log.Invoke(summary);
        }

        private static void GetTacScreenVisuals(
            TacScreen tacScreen,
            out Material screenMaterial,
            out Texture screenTexture)
        {
            screenMaterial = null;
            screenTexture = null;
            if (tacScreen == null)
            {
                return;
            }
            try
            {
                screenMaterial = TacScreenMaterialField != null
                    ? TacScreenMaterialField.GetValue(tacScreen) as Material
                    : null;
            }
            catch
            {
            }
            try
            {
                screenTexture = TacScreenRenderTextureField != null
                    ? TacScreenRenderTextureField.GetValue(tacScreen) as Texture
                    : null;
            }
            catch
            {
            }
        }

        private static List<ScreenCandidate> FindScreenCandidates(
            Aircraft aircraft,
            TacScreen tacScreen,
            Cockpit cockpit,
            Material screenMaterial,
            Texture screenTexture)
        {
            List<ScreenCandidate> result = new List<ScreenCandidate>();
            HashSet<Renderer> seen = new HashSet<Renderer>();
            Renderer cockpitRenderer = null;
            if (cockpit != null && TacScreenRenderField != null)
            {
                try
                {
                    cockpitRenderer = TacScreenRenderField.GetValue(cockpit) as Renderer;
                }
                catch
                {
                }
            }

            if (cockpitRenderer != null)
            {
                AddRendererCandidate(
                    result,
                    seen,
                    cockpitRenderer,
                    cockpitRenderer,
                    screenMaterial,
                    screenTexture);
            }

            if (aircraft != null)
            {
                ScanRenderers(aircraft.GetComponentsInChildren<Renderer>(true), result, seen,
                    cockpitRenderer, screenMaterial, screenTexture);
                List<UnitPart> parts = aircraft.partLookup;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        UnitPart part = parts[i];
                        if (part != null)
                        {
                            ScanRenderers(part.GetComponentsInChildren<Renderer>(true), result, seen,
                                cockpitRenderer, screenMaterial, screenTexture);
                        }
                    }
                }
                UnitPart cockpitPart = aircraft.cockpit;
                if (cockpitPart != null)
                {
                    ScanRenderers(cockpitPart.GetComponentsInChildren<Renderer>(true), result, seen,
                        cockpitRenderer, screenMaterial, screenTexture);
                }
            }

            if (cockpit != null)
            {
                ScanRenderers(cockpit.GetComponentsInChildren<Renderer>(true), result, seen,
                    cockpitRenderer, screenMaterial, screenTexture);
            }

            if (tacScreen != null)
            {
                ScanRenderers(tacScreen.GetComponentsInChildren<Renderer>(true), result, seen,
                    cockpitRenderer, screenMaterial, screenTexture);
            }

            result.Sort((a, b) => b.Score.CompareTo(a.Score));
            return result;
        }

        private static void ScanRenderers(
            Renderer[] renderers,
            List<ScreenCandidate> result,
            HashSet<Renderer> seen,
            Renderer cockpitRenderer,
            Material screenMaterial,
            Texture screenTexture)
        {
            if (renderers == null)
            {
                return;
            }
            for (int i = 0; i < renderers.Length; i++)
            {
                AddRendererCandidate(
                    result,
                    seen,
                    renderers[i],
                    cockpitRenderer,
                    screenMaterial,
                    screenTexture);
            }
        }

        private static void AddRendererCandidate(
            List<ScreenCandidate> result,
            HashSet<Renderer> seen,
            Renderer renderer,
            Renderer cockpitRenderer,
            Material screenMaterial,
            Texture screenTexture)
        {
            if (renderer == null || !seen.Add(renderer))
            {
                return;
            }
            Mesh mesh = null;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter != null)
            {
                mesh = filter.sharedMesh;
            }
            if (mesh == null)
            {
                SkinnedMeshRenderer skinned = renderer as SkinnedMeshRenderer;
                if (skinned != null)
                {
                    mesh = skinned.sharedMesh;
                }
            }
            if (mesh == null)
            {
                return;
            }

            string rendererName = renderer.gameObject != null ? renderer.gameObject.name : string.Empty;
            string meshName = mesh.name ?? string.Empty;
            string combined = rendererName + " " + meshName;
            int score = 0;
            bool materialMatch = false;
            bool textureMatch = false;

            if (ReferenceEquals(renderer, cockpitRenderer))
            {
                score += 60;
            }

            Material[] materials = renderer.sharedMaterials;
            if (materials != null)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null)
                    {
                        continue;
                    }
                    if (screenMaterial != null &&
                        (ReferenceEquals(material, screenMaterial) ||
                         string.Equals(material.name, screenMaterial.name, StringComparison.OrdinalIgnoreCase)))
                    {
                        materialMatch = true;
                    }
                    if (material.name.IndexOf("tacscreendisplay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        material.name.IndexOf("tacscreen", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        materialMatch = true;
                    }
                    if (screenTexture != null)
                    {
                        if (ReferenceEquals(material.mainTexture, screenTexture))
                        {
                            textureMatch = true;
                        }
                        for (int p = 0; p < TexturePropertyNames.Length; p++)
                        {
                            if (material.HasProperty(TexturePropertyNames[p]) &&
                                ReferenceEquals(material.GetTexture(TexturePropertyNames[p]), screenTexture))
                            {
                                textureMatch = true;
                                break;
                            }
                        }
                    }
                }
            }

            if (materialMatch)
            {
                score += 100;
            }
            if (textureMatch)
            {
                score += 90;
            }
            if (ContainsScreenTerm(combined))
            {
                score += 30;
            }
            if (KnownRegions.ContainsKey(meshName))
            {
                score += 20;
            }

            if (score <= 0)
            {
                return;
            }

            result.Add(new ScreenCandidate
            {
                Renderer = renderer,
                Mesh = mesh,
                RendererName = rendererName,
                MeshName = meshName,
                Score = score,
                MaterialMatch = materialMatch,
                TextureMatch = textureMatch
            });
        }

        private static bool ContainsScreenTerm(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            return value.IndexOf("tacs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("targetscreen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("mfd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("display", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("screen", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryFindMainPanelRect(Canvas canvas, out Vector4 region, out string panelName)
        {
            region = default(Vector4);
            panelName = string.Empty;
            if (canvas == null)
            {
                return false;
            }
            RectTransform canvasRect = canvas.transform as RectTransform;
            if (canvasRect == null)
            {
                canvasRect = canvas.GetComponent<RectTransform>();
            }
            if (canvasRect == null || canvasRect.rect.width <= 1f || canvasRect.rect.height <= 1f)
            {
                return false;
            }

            float bestScore = float.NegativeInfinity;
            Vector4 bestRect = default(Vector4);
            string bestName = string.Empty;
            for (int i = 0; i < canvas.transform.childCount; i++)
            {
                Transform child = canvas.transform.GetChild(i);
                if (child != null && child.gameObject.activeInHierarchy)
                {
                    EvaluatePanel(child, canvasRect, 0, ref bestScore, ref bestRect, ref bestName);
                }
            }

            if (bestScore == float.NegativeInfinity)
            {
                return false;
            }
            region = bestRect;
            panelName = bestName;
            return true;
        }

        private static void EvaluatePanel(
            Transform node,
            RectTransform canvasRect,
            int depth,
            ref float bestScore,
            ref Vector4 bestRect,
            ref string bestName)
        {
            if (node == null || depth > 3 || !node.gameObject.activeInHierarchy)
            {
                return;
            }
            string name = node.gameObject.name ?? string.Empty;
            if (IsExcludedPanelName(name))
            {
                return;
            }

            RectTransform rt = node as RectTransform;
            if (rt != null)
            {
                Vector4 rect;
                if (TryNormalizePanelRect(rt, canvasRect, out rect))
                {
                    float area = (rect.y - rect.x) * (rect.w - rect.z);
                    float nameScore = 0f;
                    string lower = name.ToLowerInvariant();
                    if (lower.Contains("mainpanel")) nameScore += 100f;
                    else if (lower.Contains("mainleft")) nameScore += 90f;
                    else if (lower.Contains("main")) nameScore += 60f;
                    if (lower.Contains("mfd")) nameScore += 40f;
                    if (lower.Contains("display")) nameScore += 25f;
                    if (lower.Contains("panel")) nameScore += 15f;
                    float score = nameScore + area * 100f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestRect = rect;
                        bestName = name;
                    }
                }
            }

            if (depth < 2 && rt != null)
            {
                // Only descend into containers that are not ordinary leaf
                // panels/backgrounds.
                if (name.IndexOf("canvas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("panel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("mfd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("content", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    for (int i = 0; i < node.childCount; i++)
                    {
                        EvaluatePanel(node.GetChild(i), canvasRect, depth + 1,
                            ref bestScore, ref bestRect, ref bestName);
                    }
                }
            }
        }

        private static bool IsExcludedPanelName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            for (int i = 0; i < ExcludedPanelTerms.Length; i++)
            {
                if (name.IndexOf(ExcludedPanelTerms[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryNormalizePanelRect(
            RectTransform panel,
            RectTransform canvasRect,
            out Vector4 region)
        {
            region = default(Vector4);
            try
            {
                Vector3[] corners = new Vector3[4];
                panel.GetWorldCorners(corners);
                Rect canvasLocalRect = canvasRect.rect;
                if (canvasLocalRect.width <= 1f || canvasLocalRect.height <= 1f)
                {
                    return false;
                }
                float uMin = 1f;
                float uMax = 0f;
                float vMin = 1f;
                float vMax = 0f;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 local = canvasRect.InverseTransformPoint(corners[i]);
                    float u = (local.x - canvasLocalRect.xMin) / canvasLocalRect.width;
                    float v = (local.y - canvasLocalRect.yMin) / canvasLocalRect.height;
                    if (u < uMin) uMin = u;
                    if (u > uMax) uMax = u;
                    if (v < vMin) vMin = v;
                    if (v > vMax) vMax = v;
                }
                uMin = Mathf.Clamp01(uMin);
                uMax = Mathf.Clamp01(uMax);
                vMin = Mathf.Clamp01(vMin);
                vMax = Mathf.Clamp01(vMax);
                if (uMax - uMin < 0.04f || vMax - vMin < 0.04f)
                {
                    return false;
                }
                region = new Vector4(uMin, uMax, vMin, vMax);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Vector4 SelectMainIsland(
            List<Vector4> islands,
            bool hasPanel,
            Vector4 panelRect,
            out int selectedIndex)
        {
            selectedIndex = 0;
            if (islands == null || islands.Count == 0)
            {
                return default(Vector4);
            }
            if (hasPanel)
            {
                float bestScore = -1f;
                for (int i = 0; i < islands.Count; i++)
                {
                    float panelCoverage = OverlapFraction(panelRect, islands[i]);
                    float islandPrecision = OverlapFraction(islands[i], panelRect);
                    float score = panelCoverage * 0.75f + islandPrecision * 0.25f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        selectedIndex = i;
                    }
                }
            }
            else
            {
                float bestArea = -1f;
                for (int i = 0; i < islands.Count; i++)
                {
                    float area = (islands[i].y - islands[i].x) * (islands[i].w - islands[i].z);
                    if (area > bestArea)
                    {
                        bestArea = area;
                        selectedIndex = i;
                    }
                }
            }
            return islands[selectedIndex];
        }

        private static float OverlapFraction(Vector4 a, Vector4 b)
        {
            float areaA = (a.y - a.x) * (a.w - a.z);
            if (areaA <= 0.00001f)
            {
                return 0f;
            }
            float ix0 = Mathf.Max(a.x, b.x);
            float ix1 = Mathf.Min(a.y, b.y);
            float iy0 = Mathf.Max(a.z, b.z);
            float iy1 = Mathf.Min(a.w, b.w);
            if (ix1 <= ix0 || iy1 <= iy0)
            {
                return 0f;
            }
            return ((ix1 - ix0) * (iy1 - iy0)) / areaA;
        }

        private static Vector4 ExpandRegion(Vector4 region, float pad)
        {
            return new Vector4(
                Mathf.Clamp01(region.x - pad),
                Mathf.Clamp01(region.y + pad),
                Mathf.Clamp01(region.z - pad),
                Mathf.Clamp01(region.w + pad));
        }

        private static bool NearlySame(Vector4 a, Vector4 b)
        {
            return Mathf.Abs(a.x - b.x) < 0.002f &&
                   Mathf.Abs(a.y - b.y) < 0.002f &&
                   Mathf.Abs(a.z - b.z) < 0.002f &&
                   Mathf.Abs(a.w - b.w) < 0.002f;
        }

        private static string BuildKey(Aircraft aircraft, TacScreen tacScreen, string meshName)
        {
            string aircraftKey = SanitizeKeyPart(GetAircraftKey(aircraft));
            string tacName = SanitizeKeyPart(
                tacScreen != null && tacScreen.gameObject != null
                    ? StripClone(tacScreen.gameObject.name)
                    : "none");
            string mesh = SanitizeKeyPart(meshName);
            return aircraftKey + "|" + tacName + "|" + mesh;
        }

        private static string SanitizeKeyPart(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "unknown";
            }
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] == '|' || chars[i] == '=' || chars[i] == '\r' || chars[i] == '\n' || chars[i] == '#')
                {
                    chars[i] = '_';
                }
            }
            string result = new string(chars).Trim();
            return result.Length > 0 ? result : "unknown";
        }

        private static string StripClone(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            return value.Replace("(Clone)", string.Empty).Trim();
        }

        private static string GetAircraftKey(Aircraft aircraft)
        {
            if (aircraft == null)
            {
                return "unknown";
            }
            try
            {
                if (aircraft.definition != null && !string.IsNullOrEmpty(aircraft.definition.jsonKey))
                {
                    return aircraft.definition.jsonKey;
                }
            }
            catch
            {
            }
            if (!string.IsNullOrEmpty(aircraft.unitName))
            {
                return aircraft.unitName;
            }
            return aircraft.name;
        }

        private static bool TryParseOverride(string value, out Vector4 region)
        {
            return MfdScreenRegionStore.TryParseRegion(value, out region);
        }

        private static string Format(Vector4 r)
        {
            return "[" + r.x.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   r.y.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   r.z.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   r.w.ToString("0.0000", CultureInfo.InvariantCulture) + "]";
        }
    }
}
