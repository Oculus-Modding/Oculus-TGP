using UnityEngine;
using UnityEngine.UI;

namespace MfdTgp
{
    /// <summary>
    /// Lightweight UGUI mesh for the TGP reticle, heading tape and track
    /// gate. Text readouts are separate TMP objects; this graphic only draws
    /// lines and brackets so it renders crisply inside the cockpit MFD.
    /// </summary>
    internal sealed class TgpHudGraphic : Graphic
    {
        public Color PrimaryColor = Color.white;
        public Color MarkerColor = Color.white;
        public Color WarnColor = Color.yellow;
        public Color DimColor = new Color(1f, 1f, 1f, 0.55f);
        /// <summary>
        /// Resolved HUD layout scale (design height 384 * HUD Scale) shared
        /// with the TMP readouts so geometry and text stay in proportion.
        /// </summary>
        public float LayoutScale = 1f;
        public int Declutter = 0;
        public bool ShowReticle = true;
        public float HeadingDeg;
        public bool HasTrackGate;
        public Vector2 TrackGateViewport;
        public float TrackGateRadiusNorm = 0.04f;
        public bool TrackLive;
        public bool TrackLost;
        public bool Lasing;
        public bool Startup;
        public bool HasLasedMarker;
        public Vector2 LasedViewport;
        public bool LasedIsCurrent;

        public override Texture mainTexture => Texture2D.whiteTexture;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
            color = Color.white;
        }

        public void Refresh()
        {
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 8f || r.height < 8f)
            {
                return;
            }

            float s = Mathf.Clamp(LayoutScale, 0.5f, 3f);
            Vector2 center = r.center;
            Color primary = Multiply(PrimaryColor, color);
            Color marker = Multiply(MarkerColor, color);
            Color warn = Multiply(WarnColor, color);
            Color dim = Multiply(DimColor, color);

            if (Declutter <= 1)
            {
                DrawCornerFrame(vh, r, 9f * s, 20f * s, 1.2f * s, dim);
            }

            if (Declutter == 0 && !Startup)
            {
                DrawHeadingTape(vh, r, center, s, primary, dim);
            }

            if (ShowReticle)
            {
                float gap = 11f * s;
                float arm = 19f * s;
                float thick = Mathf.Max(1.4f * s, 1.1f);
                DrawLine(vh, center + new Vector2(-gap - arm, 0f), center + new Vector2(-gap, 0f), thick, primary);
                DrawLine(vh, center + new Vector2(gap, 0f), center + new Vector2(gap + arm, 0f), thick, primary);
                DrawLine(vh, center + new Vector2(0f, gap), center + new Vector2(0f, gap + arm), thick, primary);
                DrawLine(vh, center + new Vector2(0f, -gap - arm), center + new Vector2(0f, -gap), thick, primary);
                DrawLine(vh, center + new Vector2(-gap, 0f), center + new Vector2(gap, 0f), thick * 0.65f, dim);
                DrawLine(vh, center + new Vector2(0f, -gap), center + new Vector2(0f, gap), thick * 0.65f, dim);
                float dot = 1.6f * s;
                AddQuad(vh, center + new Vector2(-dot, -dot), center + new Vector2(dot, -dot),
                    center + new Vector2(dot, dot), center + new Vector2(-dot, dot), primary);

                // Small outer gate ticks at the cardinal points.
                float outer = 56f * s;
                DrawLine(vh, center + new Vector2(-outer, 0f), center + new Vector2(-outer + 7f * s, 0f), thick * 0.8f, dim);
                DrawLine(vh, center + new Vector2(outer - 7f * s, 0f), center + new Vector2(outer, 0f), thick * 0.8f, dim);
                DrawLine(vh, center + new Vector2(0f, outer - 7f * s), center + new Vector2(0f, outer), thick * 0.8f, dim);
                DrawLine(vh, center + new Vector2(0f, -outer), center + new Vector2(0f, -outer + 7f * s), thick * 0.8f, dim);
            }

            if (HasTrackGate)
            {
                float vx = Mathf.Clamp01(TrackGateViewport.x);
                float vy = Mathf.Clamp01(TrackGateViewport.y);
                Vector2 target = new Vector2(r.xMin + vx * r.width, r.yMin + vy * r.height);
                Color gateColor = TrackLive ? (Lasing ? warn : marker) : (TrackLost ? warn : dim);
                float half = Mathf.Clamp(TrackGateRadiusNorm * r.height * 1.25f, 11f * s, 92f * s);
                DrawBrackets(vh, target, half, Mathf.Max(half * 0.38f, 6f * s), Mathf.Max(1.6f * s, 1.2f), gateColor);

                if (!TrackLive && TrackLost)
                {
                    // Small X through a lost gate.
                    float x = half * 0.55f;
                    DrawLine(vh, target + new Vector2(-x, -x), target + new Vector2(x, x), 1.3f * s, gateColor);
                    DrawLine(vh, target + new Vector2(-x, x), target + new Vector2(x, -x), 1.3f * s, gateColor);
                }
            }

            if (HasLasedMarker)
            {
                float vx = Mathf.Clamp01(LasedViewport.x);
                float vy = Mathf.Clamp01(LasedViewport.y);
                Vector2 lp = new Vector2(r.xMin + vx * r.width, r.yMin + vy * r.height);
                float d = 12f * s;
                Color lasedColor = LasedIsCurrent ? warn : primary;
                Vector2 top = lp + new Vector2(0f, d);
                Vector2 right = lp + new Vector2(d, 0f);
                Vector2 bottom = lp + new Vector2(0f, -d);
                Vector2 left = lp + new Vector2(-d, 0f);
                float thick = Mathf.Max(1.5f * s, 1.1f);
                DrawLine(vh, top, right, thick, lasedColor);
                DrawLine(vh, right, bottom, thick, lasedColor);
                DrawLine(vh, bottom, left, thick, lasedColor);
                DrawLine(vh, left, top, thick, lasedColor);
                float dot = 2.2f * s;
                AddQuad(vh, lp + new Vector2(-dot, -dot), lp + new Vector2(dot, -dot),
                    lp + new Vector2(dot, dot), lp + new Vector2(-dot, dot), lasedColor);
            }

            if (Lasing)
            {
                // Laser-active flash in the lower reticle area.
                float y = center.y - 104f * s;
                float w = 28f * s;
                DrawLine(vh, new Vector2(center.x - w, y), new Vector2(center.x - w - 12f * s, y), 2f * s, warn);
                DrawLine(vh, new Vector2(center.x + w, y), new Vector2(center.x + w + 12f * s, y), 2f * s, warn);
                DrawBrackets(vh, new Vector2(center.x, y), 5f * s, 4f * s, 1.6f * s, warn);
            }
        }

        private static void DrawHeadingTape(VertexHelper vh, Rect r, Vector2 center, float s, Color primary, Color dim)
        {
            float tapeY = r.yMax - 43f * s;
            float halfWidth = 90f * s;
            float thick = Mathf.Max(1f, 1.1f * s);
            DrawLine(vh, new Vector2(center.x - halfWidth, tapeY), new Vector2(center.x + halfWidth, tapeY), thick * 0.7f, dim);
            for (int deg = -30; deg <= 30; deg += 5)
            {
                float x = center.x + (deg / 30f) * halfWidth;
                bool major = deg % 10 == 0;
                float height = major ? 8f * s : 4.5f * s;
                DrawLine(vh, new Vector2(x, tapeY), new Vector2(x, tapeY - height), thick * (major ? 1.0f : 0.75f),
                    major ? primary : dim);
            }
            // Center index caret.
            Vector2 tip = new Vector2(center.x, tapeY + 2f * s);
            AddTriangle(vh, tip, new Vector2(center.x - 4f * s, tapeY + 9f * s), new Vector2(center.x + 4f * s, tapeY + 9f * s), primary);
        }

        private static void DrawCornerFrame(VertexHelper vh, Rect r, float inset, float length, float thick, Color col)
        {
            Vector2 tl = new Vector2(r.xMin + inset, r.yMax - inset);
            Vector2 tr = new Vector2(r.xMax - inset, r.yMax - inset);
            Vector2 bl = new Vector2(r.xMin + inset, r.yMin + inset);
            Vector2 br = new Vector2(r.xMax - inset, r.yMin + inset);
            DrawLine(vh, tl, tl + new Vector2(length, 0f), thick, col);
            DrawLine(vh, tl, tl + new Vector2(0f, -length), thick, col);
            DrawLine(vh, tr, tr - new Vector2(length, 0f), thick, col);
            DrawLine(vh, tr, tr + new Vector2(0f, -length), thick, col);
            DrawLine(vh, bl, bl + new Vector2(length, 0f), thick, col);
            DrawLine(vh, bl, bl + new Vector2(0f, length), thick, col);
            DrawLine(vh, br, br - new Vector2(length, 0f), thick, col);
            DrawLine(vh, br, br + new Vector2(0f, length), thick, col);
        }

        private static void DrawBrackets(VertexHelper vh, Vector2 center, float half, float arm, float thick, Color col)
        {
            Vector2 tl = center + new Vector2(-half, half);
            Vector2 tr = center + new Vector2(half, half);
            Vector2 bl = center + new Vector2(-half, -half);
            Vector2 br = center + new Vector2(half, -half);
            DrawLine(vh, tl, tl + new Vector2(arm, 0f), thick, col);
            DrawLine(vh, tl, tl + new Vector2(0f, -arm), thick, col);
            DrawLine(vh, tr, tr - new Vector2(arm, 0f), thick, col);
            DrawLine(vh, tr, tr + new Vector2(0f, -arm), thick, col);
            DrawLine(vh, bl, bl + new Vector2(arm, 0f), thick, col);
            DrawLine(vh, bl, bl + new Vector2(0f, arm), thick, col);
            DrawLine(vh, br, br - new Vector2(arm, 0f), thick, col);
            DrawLine(vh, br, br + new Vector2(0f, arm), thick, col);
        }

        private static void DrawLine(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color col)
        {
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 0.0001f)
            {
                return;
            }
            Vector2 normal = new Vector2(-delta.y, delta.x) / length * (thickness * 0.5f);
            AddQuad(vh, a - normal, b - normal, b + normal, a + normal, col);
        }

        private static void AddTriangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            int start = vh.currentVertCount;
            vh.AddVert(new Vector3(a.x, a.y, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(b.x, b.y, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(c.x, c.y, 0f), col, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2);
        }

        private static void AddQuad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color col)
        {
            int start = vh.currentVertCount;
            vh.AddVert(new Vector3(a.x, a.y, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(b.x, b.y, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(c.x, c.y, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(d.x, d.y, 0f), col, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        private static Color Multiply(Color a, Color b)
        {
            return new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        }
    }
}
