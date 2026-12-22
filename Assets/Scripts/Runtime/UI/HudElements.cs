using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Pre-sized vertex/index buffer for elements that draw their own geometry through
    /// generateVisualContent. Shapes are appended between <see cref="Clear"/> and <see cref="Flush"/>;
    /// nothing allocates after construction. Coordinates are local element pixels (y down).
    /// </summary>
    public sealed class UiMeshBuffer
    {
        readonly Vertex[] verts;
        readonly ushort[] indices;
        int vCount, iCount;

        public UiMeshBuffer(int maxVertices, int maxIndices)
        {
            if (maxVertices > 65000) maxVertices = 65000;
            verts = new Vertex[Mathf.Max(4, maxVertices)];
            indices = new ushort[Mathf.Max(6, maxIndices)];
        }

        public int VertexCount => vCount;
        public int IndexCount => iCount;
        public void Clear() { vCount = 0; iCount = 0; }

        bool Room(int v, int i) => vCount + v <= verts.Length && iCount + i <= indices.Length;

        public void AddTriangle(Vector2 a, Vector2 b, Vector2 c, Color32 color)
        {
            if (!Room(3, 3)) return;
            int s = vCount;
            verts[vCount++] = Make(a, color); verts[vCount++] = Make(b, color); verts[vCount++] = Make(c, color);
            indices[iCount++] = (ushort)s; indices[iCount++] = (ushort)(s + 1); indices[iCount++] = (ushort)(s + 2);
        }

        /// <summary>Quad from four corners in perimeter order.</summary>
        public void AddQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            if (!Room(4, 6)) return;
            int s = vCount;
            verts[vCount++] = Make(a, color); verts[vCount++] = Make(b, color); verts[vCount++] = Make(c, color); verts[vCount++] = Make(d, color);
            indices[iCount++] = (ushort)s; indices[iCount++] = (ushort)(s + 1); indices[iCount++] = (ushort)(s + 2);
            indices[iCount++] = (ushort)(s + 2); indices[iCount++] = (ushort)(s + 3); indices[iCount++] = (ushort)s;
        }

        public void AddRect(float x, float y, float w, float h, Color32 color) => AddQuad(new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h), color);

        /// <summary>Line segment as a quad, wound clockwise on screen (y down) like every other shape here.</summary>
        public void AddLine(Vector2 p0, Vector2 p1, float width, Color32 color)
        {
            Vector2 d = p1 - p0;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Vector2 n = new Vector2(-d.y, d.x) * (width * 0.5f / len);
            AddQuad(p0 - n, p1 - n, p1 + n, p0 + n, color);
        }

        /// <summary>Polyline as line quads with small bevel quads bridging the joints.</summary>
        public void AddPolyline(List<Vector2> points, int count, float width, Color32 color)
        {
            if (points == null) return;
            if (count > points.Count) count = points.Count;
            for (int i = 0; i + 1 < count; i++) AddLine(points[i], points[i + 1], width, color);
            for (int i = 1; i + 1 < count; i++) AddDisc(points[i], width * 0.5f, color, 6);
        }

        /// <summary>
        /// Road ribbon: a polyline whose width changes from point to point, in 'color' except where the width shrinks (a
        /// lane-drop taper), which is drawn in 'narrowing'.
        /// </summary>
        public void AddRibbon(List<Vector2> points, List<float> widths, Color32 color, Color32 narrowing)
        {
            int count = Mathf.Min(points.Count, widths.Count);
            for (int i = 0; i + 1 < count; i++)
            {
                Vector2 p0 = points[i], p1 = points[i + 1], d = p1 - p0;
                float len = d.magnitude;
                if (len < 1e-4f) continue;
                Vector2 n = new Vector2(-d.y, d.x) / len;
                bool shrinks = widths[i + 1] < widths[i] - 1e-3f;
                AddQuad(p0 - n * (widths[i] * 0.5f), p1 - n * (widths[i + 1] * 0.5f), p1 + n * (widths[i + 1] * 0.5f), p0 + n * (widths[i] * 0.5f), shrinks ? narrowing : color);
                if (i > 0) AddDisc(p0, widths[i] * 0.5f, shrinks || widths[i] < widths[i - 1] - 1e-3f ? narrowing : color, 6);
            }
        }

        public void AddDisc(Vector2 c, float r, Color32 color, int segments = 12)
        {
            if (segments < 3) segments = 3;
            if (!Room(segments + 1, segments * 3)) return;
            int centre = vCount;
            verts[vCount++] = Make(c, color);
            for (int i = 0; i < segments; i++)
            {
                float a = i * MathUtil.TwoPi / segments;
                verts[vCount++] = Make(new Vector2(c.x + r * Mathf.Cos(a), c.y + r * Mathf.Sin(a)), color);
            }
            for (int i = 0; i < segments; i++)
            {
                indices[iCount++] = (ushort)centre;
                indices[iCount++] = (ushort)(centre + 1 + i);
                indices[iCount++] = (ushort)(centre + 1 + (i + 1) % segments);
            }
        }

        /// <summary>Ring sector from startDeg to endDeg (clockwise from 12 o'clock) between radius−thickness and radius.</summary>
        public void AddArc(float cx, float cy, float radius, float thickness, float startDeg, float endDeg, Color32 color, int segments)
        {
            if (segments < 1) segments = 1;
            if (!Room((segments + 1) * 2, segments * 6)) return;
            float inner = Mathf.Max(0f, radius - thickness);
            int s = vCount;
            for (int i = 0; i <= segments; i++)
            {
                float a = Mathf.Lerp(startDeg, endDeg, (float)i / segments);
                GaugeMath.PointOnArc(cx, cy, radius, a, out float ox, out float oy);
                GaugeMath.PointOnArc(cx, cy, inner, a, out float ix, out float iy);
                verts[vCount++] = Make(new Vector2(ox, oy), color);
                verts[vCount++] = Make(new Vector2(ix, iy), color);
            }
            for (int i = 0; i < segments; i++)
            {
                int o0 = s + i * 2, i0 = o0 + 1, o1 = o0 + 2, i1 = o0 + 3;
                indices[iCount++] = (ushort)o0; indices[iCount++] = (ushort)o1; indices[iCount++] = (ushort)i1;
                indices[iCount++] = (ushort)i1; indices[iCount++] = (ushort)i0; indices[iCount++] = (ushort)o0;
            }
        }

        /// <summary>
        /// True when every triangle in the buffer is wound clockwise on screen (y down), the winding UI Toolkit
        /// expects of generated geometry. For tests.
        /// </summary>
        public bool AllClockwise()
        {
            for (int i = 0; i + 2 < iCount; i += 3)
            {
                Vector3 a = verts[indices[i]].position, b = verts[indices[i + 1]].position, c = verts[indices[i + 2]].position;
                if ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x) < -1e-3f) return false;
            }
            return true;
        }

        public void Flush(MeshGenerationContext mgc)
        {
            if (vCount < 3 || iCount < 3) return;
            var mwd = mgc.Allocate(vCount, iCount);
            for (int i = 0; i < vCount; i++) mwd.SetNextVertex(verts[i]);
            for (int i = 0; i < iCount; i++) mwd.SetNextIndex(indices[i]);
        }

        static Vertex Make(Vector2 p, Color32 c) => new Vertex { position = new Vector3(p.x, p.y, Vertex.nearZ), tint = c };
    }

    /// <summary>Tachometer arc: dim track, lit sweep up to the current rpm, red redline zone, limiter flash.</summary>
    public sealed class TachometerElement : VisualElement
    {
        readonly UiMeshBuffer mesh = new UiMeshBuffer(1024, 1536);

        public float Fraction;          // 0..1 of the dial
        public float RedlineFraction = 0.9f;
        public float RedlineBlend;      // 0..1 colour blend toward the danger colour
        public bool Flash;              // limiter cut flash
        public float Thickness = 10f;
        public float StartDeg = -135f;
        public float SweepDeg = 270f;
        public Color TrackColor = new Color(1f, 1f, 1f, 0.12f);
        public Color SweepColor = UiStyle.Cyan;
        public Color RedlineColor = UiStyle.Danger;
        public Color FlashColor = Color.white;
        public float MaxDegPerSegment = 5f;

        public TachometerElement() { pickingMode = PickingMode.Ignore; generateVisualContent += OnGenerate; }

        void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            float size = Mathf.Min(r.width, r.height);
            if (size < 4f) return;
            float cx = r.width * 0.5f, cy = r.height * 0.5f, radius = size * 0.5f;
            mesh.Clear();
            float end = StartDeg + SweepDeg;
            float redStart = GaugeMath.AngleDeg(RedlineFraction, StartDeg, SweepDeg);
            mesh.AddArc(cx, cy, radius, Thickness, StartDeg, redStart, TrackColor, GaugeMath.ArcSegments(redStart - StartDeg, MaxDegPerSegment));
            mesh.AddArc(cx, cy, radius, Thickness, redStart, end, UiStyle.WithAlpha(RedlineColor, 0.35f), GaugeMath.ArcSegments(end - redStart, MaxDegPerSegment));
            float needle = GaugeMath.AngleDeg(Fraction, StartDeg, SweepDeg);
            if (needle > StartDeg + 0.01f)
            {
                Color c = Flash ? FlashColor : Color.Lerp(SweepColor, RedlineColor, RedlineBlend);
                mesh.AddArc(cx, cy, radius + 2f, Thickness + 4f, StartDeg, needle, c, GaugeMath.ArcSegments(needle - StartDeg, MaxDegPerSegment));
            }
            mesh.Flush(mgc);
        }
    }

    /// <summary>
    /// Vertical wheelie balance gauge (design §7.7): track, red loop-out band above the balance tick, the
    /// fixed tick at θ/θ_b = 1 and the moving pitch marker whose colour blends white → amber → red (0.85, 1.0).
    /// Purely presentational: it reads the balance values and never writes anything back.
    /// </summary>
    public sealed class WheelieGaugeElement : VisualElement
    {
        readonly UiMeshBuffer mesh = new UiMeshBuffer(64, 96);

        public float Marker01;          // current normalised pitch position on the gauge
        public float Tick01 = WheelieGaugeMath.BalanceTick01();
        public float ColorBlend;        // 0 white .. 1 amber .. 2 red
        public float TrackWidth = 6f;
        public float MarkerWidth = 26f;
        public float MarkerHeight = 6f;
        public Color TrackColor = new Color(1f, 1f, 1f, 0.25f);
        public Color DangerBand = new Color(1f, 0.16f, 0.16f, 0.45f);
        public Color TickColor = Color.white;
        public Color SafeColor = UiStyle.Text;       // design §7.7: white → amber → red
        public Color CautionColor = UiStyle.Amber;
        public Color DangerColor = UiStyle.Danger;

        public WheelieGaugeElement() { pickingMode = PickingMode.Ignore; generateVisualContent += OnGenerate; }

        public Color MarkerColor => ColorBlend < 1f ? Color.Lerp(SafeColor, CautionColor, ColorBlend) : Color.Lerp(CautionColor, DangerColor, ColorBlend - 1f);

        void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.height < 4f || r.width < 4f) return;
            float cx = r.width * 0.5f;
            float bottom = r.height, top = 0f;
            float tickY = Mathf.Lerp(bottom, top, Mathf.Clamp01(Tick01));
            float markerY = Mathf.Lerp(bottom, top, Mathf.Clamp01(Marker01));
            mesh.Clear();
            mesh.AddRect(cx - TrackWidth * 0.5f, top, TrackWidth, bottom - top, TrackColor);
            mesh.AddRect(cx - TrackWidth * 1.5f, top, TrackWidth * 3f, Mathf.Max(0f, tickY - top), DangerBand);
            mesh.AddRect(cx - MarkerWidth * 0.5f, tickY - 1.5f, MarkerWidth, 3f, TickColor);
            mesh.AddRect(cx - MarkerWidth * 0.5f, markerY - MarkerHeight * 0.5f, MarkerWidth, MarkerHeight, MarkerColor);
            mesh.Flush(mgc);
        }
    }

    /// <summary>
    /// Minimap drawn from the road centreline: the map is centred on the player, rotated so the heading
    /// points up, and scaled with speed. The road is as wide as its lanes, and lane-drop tapers are drawn in orange
    /// (design §13.1). Traffic and police markers are projected the same way.
    /// Callers fill the world-space arrays (no allocation) and the element projects on repaint.
    /// </summary>
    public sealed class MinimapElement : VisualElement
    {
        readonly UiMeshBuffer mesh = new UiMeshBuffer(6000, 9000);
        readonly List<Vector2> projected = new List<Vector2>(512);

        readonly List<float> widths = new List<float>(512);

        public readonly List<Vector3> Centerline = new List<Vector3>(512);
        /// <summary>Lanes at each point of the centreline (fractional inside a taper); a missing entry reads as the last one.</summary>
        public readonly List<float> Lanes = new List<float>(512);
        public Vector3[] Traffic = new Vector3[128];
        public int TrafficCount;
        public Vector3[] Police = new Vector3[8];
        public int PoliceCount;

        public Vector3 PlayerPosition;
        public float HeadingRad;
        public float ExtentM = 300f;
        public float LookAheadFraction = 0.55f;
        public float LaneWidthM = 3.6f;
        public float RoadMinPx = 2f, RoadMaxPx = 14f;
        public float TrafficDotPx = 3.5f, PoliceDotPx = 4.5f, PlayerPx = 9f;
        public Color RoadColor = new Color(0.85f, 0.9f, 1f, 0.75f);
        public Color PlayerColor = UiStyle.Cyan;
        public Color TrafficColor = new Color(1f, 1f, 1f, 0.9f);
        public Color PoliceColor = UiStyle.PoliceBlue;
        public Color TaperColor = UiStyle.Amber;

        public MinimapElement() { pickingMode = PickingMode.Ignore; generateVisualContent += OnGenerate; }

        void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            float size = Mathf.Min(r.width, r.height);
            if (size < 8f) return;
            float ppm = MinimapMath.PixelsPerMeter(size * 0.5f, ExtentM);
            float cx = r.width * 0.5f;
            float cy = MinimapMath.PlayerCenterY(size, LookAheadFraction) + (r.height - size) * 0.5f;
            mesh.Clear();

            projected.Clear(); widths.Clear();
            float lanes = 3f;
            for (int i = 0; i < Centerline.Count; i++)
            {
                var p = Centerline[i];
                MinimapMath.Project(p.x - PlayerPosition.x, p.z - PlayerPosition.z, HeadingRad, ppm, cx, cy, out float px, out float py);
                projected.Add(new Vector2(px, py));
                if (i < Lanes.Count) lanes = Lanes[i];
                widths.Add(MinimapMath.RoadWidthPx(lanes, LaneWidthM, ppm, RoadMinPx, RoadMaxPx));
            }
            mesh.AddRibbon(projected, widths, RoadColor, TaperColor);

            for (int i = 0; i < TrafficCount && i < Traffic.Length; i++) Dot(Traffic[i], TrafficDotPx, TrafficColor, ppm, cx, cy, size, false);
            for (int i = 0; i < PoliceCount && i < Police.Length; i++) Dot(Police[i], PoliceDotPx, PoliceColor, ppm, cx, cy, size, true);

            // Player: triangle pointing up.
            mesh.AddTriangle(new Vector2(cx, cy - PlayerPx), new Vector2(cx + PlayerPx * 0.7f, cy + PlayerPx * 0.7f), new Vector2(cx - PlayerPx * 0.7f, cy + PlayerPx * 0.7f), PlayerColor);
            mesh.Flush(mgc);
        }

        void Dot(Vector3 world, float radius, Color color, float ppm, float cx, float cy, float size, bool clampToEdge)
        {
            MinimapMath.Project(world.x - PlayerPosition.x, world.z - PlayerPosition.z, HeadingRad, ppm, cx, cy, out float px, out float py);
            if (!MinimapMath.Inside(px, py, size, radius))
            {
                if (!clampToEdge) return;
                MinimapMath.ClampToPanel(ref px, ref py, size, radius + 1f);
            }
            mesh.AddDisc(new Vector2(px, py), radius, color, 8);
        }
    }
}
