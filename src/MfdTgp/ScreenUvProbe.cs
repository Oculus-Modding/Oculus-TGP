using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MfdTgp
{
    /// <summary>
    /// Extracts UV-space islands from a screen mesh. The primary path
    /// rasterises the mesh's UVs into a small float render target with
    /// MfdTgp/UvIslandProbe, so it also works for modded meshes whose vertex
    /// data is not readable from C#. A readable-mesh CPU union-find fallback
    /// is kept for shader/GPU failures.
    /// </summary>
    internal static class ScreenUvProbe
    {
        private const int ProbeWidth = 512;
        private const int ProbeHeight = 256;
        private const int MaxIslands = 64;

        private static readonly Dictionary<long, List<Vector4>> Cache =
            new Dictionary<long, List<Vector4>>();
        private static Material _probeMaterial;
        private static Shader _probeShader;
        private static bool _probeFailed;

        public static List<Vector4> GetIslands(
            Renderer renderer,
            Mesh mesh,
            Shader probeShader,
            Action<string> log)
        {
            if (renderer == null || mesh == null)
            {
                return new List<Vector4>();
            }

            long key = ((long)renderer.GetInstanceID() << 32) ^ (uint)mesh.GetInstanceID();
            List<Vector4> cached;
            if (Cache.TryGetValue(key, out cached))
            {
                return cached;
            }

            List<Vector4> islands = ProbeGpu(renderer, mesh, probeShader, log);
            if (islands == null || islands.Count == 0)
            {
                islands = ProbeReadableMesh(mesh);
            }
            if (islands == null)
            {
                islands = new List<Vector4>();
            }

            Cache[key] = islands;
            return islands;
        }

        public static void ClearCache()
        {
            Cache.Clear();
            if (_probeMaterial != null)
            {
                UnityEngine.Object.Destroy(_probeMaterial);
                _probeMaterial = null;
            }
            _probeShader = null;
            _probeFailed = false;
        }

        private static List<Vector4> ProbeGpu(
            Renderer renderer,
            Mesh mesh,
            Shader probeShader,
            Action<string> log)
        {
            if (probeShader == null || !probeShader.isSupported || _probeFailed)
            {
                return null;
            }

            RenderTexture rt = null;
            Texture2D readback = null;
            CommandBuffer command = null;
            try
            {
                if (_probeMaterial == null || _probeShader != probeShader)
                {
                    _probeShader = probeShader;
                    if (_probeMaterial != null)
                    {
                        UnityEngine.Object.Destroy(_probeMaterial);
                    }
                    _probeMaterial = new Material(probeShader)
                    {
                        name = "MfdTgpUvIslandProbeMaterial",
                        hideFlags = HideFlags.DontSave
                    };
                }

                rt = RenderTexture.GetTemporary(
                    ProbeWidth,
                    ProbeHeight,
                    0,
                    RenderTextureFormat.ARGBFloat,
                    RenderTextureReadWrite.Linear);
                rt.name = "MfdTgpUvIslandProbe";
                rt.filterMode = FilterMode.Point;
                rt.wrapMode = TextureWrapMode.Clamp;

                int submeshCount = Mathf.Max(1, mesh.subMeshCount);
                command = new CommandBuffer { name = "MfdTgpUvIslandProbe" };
                command.SetRenderTarget(rt);
                command.ClearRenderTarget(true, false, Color.clear);

                bool wasEnabled = renderer.enabled;
                if (!wasEnabled)
                {
                    renderer.enabled = true;
                }
                try
                {
                    for (int submesh = 0; submesh < submeshCount; submesh++)
                    {
                        command.DrawRenderer(renderer, _probeMaterial, submesh, 0);
                    }
                    Graphics.ExecuteCommandBuffer(command);
                }
                finally
                {
                    renderer.enabled = wasEnabled;
                }

                readback = new Texture2D(
                    ProbeWidth,
                    ProbeHeight,
                    TextureFormat.RGBAFloat,
                    false,
                    true)
                {
                    name = "MfdTgpUvIslandProbeReadback",
                    hideFlags = HideFlags.DontSave
                };
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = rt;
                    readback.ReadPixels(
                        new Rect(0, 0, ProbeWidth, ProbeHeight),
                        0,
                        0,
                        false);
                    readback.Apply(false, false);
                }
                finally
                {
                    RenderTexture.active = previous;
                }

                List<Vector4> islands = ExtractIslands(readback.GetPixels(), ProbeWidth, ProbeHeight);
                if (islands.Count == 0)
                {
                    return null;
                }
                return islands;
            }
            catch (Exception exception)
            {
                _probeFailed = true;
                log?.Invoke("Modded MFD UV probe failed; falling back to readable mesh/cached regions: " +
                            exception.Message);
                return null;
            }
            finally
            {
                if (command != null)
                {
                    try
                    {
                        command.Release();
                    }
                    catch
                    {
                    }
                }
                if (readback != null)
                {
                    UnityEngine.Object.Destroy(readback);
                }
                if (rt != null)
                {
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
        }

        private static List<Vector4> ExtractIslands(Color[] pixels, int width, int height)
        {
            List<Vector4> result = new List<Vector4>();
            if (pixels == null || pixels.Length < width * height)
            {
                return result;
            }

            int total = width * height;
            bool[] visited = new bool[total];
            int[] stack = new int[total];
            int[] queue = new int[total];

            for (int start = 0; start < total; start++)
            {
                if (visited[start])
                {
                    continue;
                }
                Color c = pixels[start];
                if (c.a <= 0.5f || c.b <= 0.1f)
                {
                    continue;
                }

                int stackCount = 0;
                int queueCount = 0;
                stack[stackCount++] = start;
                visited[start] = true;
                float uMin = 1f;
                float uMax = 0f;
                float vMin = 1f;
                float vMax = 0f;
                int minX = width;
                int maxX = 0;
                int minY = height;
                int maxY = 0;

                while (stackCount > 0)
                {
                    int index = stack[--stackCount];
                    queue[queueCount++] = index;
                    int x = index % width;
                    int y = index / width;
                    Color p = pixels[index];
                    if (p.r < uMin) uMin = p.r;
                    if (p.r > uMax) uMax = p.r;
                    if (p.g < vMin) vMin = p.g;
                    if (p.g > vMax) vMax = p.g;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;

                    for (int ny = Mathf.Max(0, y - 1); ny <= Mathf.Min(height - 1, y + 1); ny++)
                    {
                        for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(width - 1, x + 1); nx++)
                        {
                            int ni = ny * width + nx;
                            if (visited[ni])
                            {
                                continue;
                            }
                            Color np = pixels[ni];
                            if (np.a <= 0.5f || np.b <= 0.1f)
                            {
                                continue;
                            }
                            visited[ni] = true;
                            stack[stackCount++] = ni;
                        }
                    }
                }

                if (queueCount < 4)
                {
                    continue;
                }

                // Rasterised pixels are sampled at centres; expand one texel so
                // the recovered rectangle includes the full island border.
                float padU = 1.0f / width;
                float padV = 1.0f / height;
                uMin = Mathf.Clamp01(uMin - padU);
                uMax = Mathf.Clamp01(uMax + padU);
                vMin = Mathf.Clamp01(vMin - padV);
                vMax = Mathf.Clamp01(vMax + padV);
                float area = (uMax - uMin) * (vMax - vMin);
                if (area < 0.0015f || uMax - uMin < 0.02f || vMax - vMin < 0.02f)
                {
                    continue;
                }

                result.Add(new Vector4(uMin, uMax, vMin, vMax));
            }

            result.Sort((a, b) =>
                ((b.y - b.x) * (b.w - b.z)).CompareTo((a.y - a.x) * (a.w - a.z)));
            if (result.Count > MaxIslands)
            {
                result.RemoveRange(MaxIslands, result.Count - MaxIslands);
            }
            return result;
        }

        private static List<Vector4> ProbeReadableMesh(Mesh mesh)
        {
            List<Vector4> result = new List<Vector4>();
            if (mesh == null || !mesh.isReadable)
            {
                return result;
            }

            try
            {
                Vector2[] uv = mesh.uv;
                int[] triangles = mesh.triangles;
                if (uv == null || uv.Length == 0 || triangles == null || triangles.Length == 0)
                {
                    return result;
                }

                int vertexCount = uv.Length;
                int[] parent = new int[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    parent[i] = i;
                }

                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    Union(parent, triangles[i], triangles[i + 1]);
                    Union(parent, triangles[i + 1], triangles[i + 2]);
                }

                Dictionary<int, Bounds2D> bounds = new Dictionary<int, Bounds2D>();
                for (int i = 0; i < vertexCount; i++)
                {
                    int root = Find(parent, i);
                    Bounds2D b;
                    bounds.TryGetValue(root, out b);
                    b.Encapsulate(uv[i]);
                    bounds[root] = b;
                }

                foreach (KeyValuePair<int, Bounds2D> pair in bounds)
                {
                    Bounds2D b = pair.Value;
                    float u0 = Mathf.Clamp01(b.Min.x);
                    float u1 = Mathf.Clamp01(b.Max.x);
                    float v0 = Mathf.Clamp01(b.Min.y);
                    float v1 = Mathf.Clamp01(b.Max.y);
                    float area = (u1 - u0) * (v1 - v0);
                    if (area >= 0.0015f && u1 - u0 >= 0.02f && v1 - v0 >= 0.02f)
                    {
                        result.Add(new Vector4(u0, u1, v0, v1));
                    }
                }
            }
            catch
            {
            }

            result.Sort((a, b) =>
                ((b.y - b.x) * (b.w - b.z)).CompareTo((a.y - a.x) * (a.w - a.z)));
            return result;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        private struct Bounds2D
        {
            public Vector2 Min;
            public Vector2 Max;
            private bool _hasValue;

            public void Encapsulate(Vector2 p)
            {
                if (!_hasValue)
                {
                    Min = p;
                    Max = p;
                    _hasValue = true;
                }
                else
                {
                    Min = Vector2.Min(Min, p);
                    Max = Vector2.Max(Max, p);
                }
            }
        }
    }
}
