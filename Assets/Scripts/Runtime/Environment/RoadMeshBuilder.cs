using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Builds the meshes of one road segment from the Core spline into reusable buffers. All lists
    /// are kept between builds so a segment rebuild allocates nothing except what Mesh itself needs.
    /// Submesh layout:
    ///   Surface  : 0 carriageways, 1 median/shoulders/closed lanes, 2 verge
    ///   Markings : 0 white lines, 1 amber chevrons, 2 tunnel light strips
    ///   Barriers : 0 concrete
    ///   Tunnel   : 0 walls and ceiling
    ///   Structure: 0 deck sides, underside and pillars
    /// </summary>
    public sealed class RoadMeshBuilder
    {
        enum Edge { Const, Inner, Outer, NegInner, NegOuter }

        readonly List<Vector3> ringPos = new List<Vector3>(512);
        readonly List<Vector3> ringRight = new List<Vector3>(512);
        readonly List<Vector3> ringUp = new List<Vector3>(512);
        readonly List<float> ringInner = new List<float>(512);
        readonly List<float> ringOuter = new List<float>(512);
        readonly List<float> ringDist = new List<float>(512);
        readonly List<float> ringDeck = new List<float>(512);

        readonly List<Vector3> verts = new List<Vector3>(16384);
        readonly List<Vector2> uvs = new List<Vector2>(16384);
        readonly List<int>[] tris = { new List<int>(32768), new List<int>(8192), new List<int>(8192) };
        RoadSplineSample tmp;

        public int LastRingCount => ringPos.Count;

        /// <summary>Builds every mesh of the segment into the view.</summary>
        public void Build(RoadSpline spline, int seg, RoadProfileSettings p, RoadSegmentView view)
        {
            CacheRings(spline, seg, p.ringSpacingM);
            var plan = spline.PlanOf(seg);
            BuildSurface(p, plan, view.SurfaceMesh);
            BuildMarkings(spline, seg, p, plan, view.MarkingsMesh);
            BuildBarriers(p, plan, view.BarrierMesh);
            BuildTunnel(p, plan, view.TunnelMesh);
            BuildStructure(p, plan, view.StructureMesh);
        }

        void CacheRings(RoadSpline spline, int seg, float spacing)
        {
            ringPos.Clear(); ringRight.Clear(); ringUp.Clear(); ringInner.Clear(); ringOuter.Clear(); ringDist.Clear(); ringDeck.Clear();
            float start = spline.SegmentStart(seg), end = spline.SegmentEnd(seg);
            spacing = Mathf.Max(0.5f, spacing);
            int count = Mathf.Max(2, Mathf.CeilToInt((end - start) / spacing) + 1);
            for (int i = 0; i < count; i++)
            {
                float d = i == count - 1 ? end : Mathf.Min(end, start + i * spacing);
                spline.SampleAt(d, ref tmp);
                AddRing(ref tmp);
            }
        }

        void AddRing(ref RoadSplineSample s)
        {
            float cg = Mathf.Cos(s.GradeRad), sg = Mathf.Sin(s.GradeRad);
            var fwd = new Vector3(s.ForwardX * cg, sg, s.ForwardZ * cg);
            var right = new Vector3(s.RightX, 0f, s.RightZ);
            ringPos.Add(new Vector3(s.X, s.Elevation, s.Z));
            ringRight.Add(right);
            ringUp.Add(Vector3.Cross(fwd, right));
            ringInner.Add(s.InnerEdge);
            ringOuter.Add(s.OuterEdge);
            ringDist.Add(s.Distance);
            ringDeck.Add(s.DeckHeight);
        }

        float Offset(Edge e, float add, int i)
        {
            switch (e)
            {
                case Edge.Inner: return ringInner[i] + add;
                case Edge.Outer: return ringOuter[i] + add;
                case Edge.NegInner: return -ringInner[i] + add;
                case Edge.NegOuter: return -ringOuter[i] + add;
                default: return add;
            }
        }

        void Begin()
        {
            verts.Clear(); uvs.Clear();
            for (int i = 0; i < tris.Length; i++) tris[i].Clear();
        }

        void Commit(Mesh mesh, int submeshes)
        {
            mesh.Clear(false);
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = submeshes;
            for (int i = 0; i < submeshes; i++) mesh.SetTriangles(tris[i], i, false);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>Quad strip across all rings. Face normal = Cross(forward, B - A) unless flipped.</summary>
        void AddStrip(Edge ea, float addA, float liftA, Edge eb, float addB, float liftB, int sub, float uScale, bool flip = false)
        {
            int n = ringPos.Count;
            int b0 = verts.Count;
            for (int i = 0; i < n; i++)
            {
                var pa = ringPos[i] + ringRight[i] * Offset(ea, addA, i) + ringUp[i] * liftA;
                var pb = ringPos[i] + ringRight[i] * Offset(eb, addB, i) + ringUp[i] * liftB;
                verts.Add(pa); verts.Add(pb);
                float v = ringDist[i] * uScale;
                uvs.Add(new Vector2(0f, v)); uvs.Add(new Vector2(1f, v));
            }
            var t = tris[sub];
            for (int i = 0; i < n - 1; i++)
            {
                int a0 = b0 + i * 2, bb0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                if (!flip) { t.Add(a0); t.Add(a1); t.Add(b1); t.Add(a0); t.Add(b1); t.Add(bb0); }
                else { t.Add(a0); t.Add(b1); t.Add(a1); t.Add(a0); t.Add(bb0); t.Add(b1); }
            }
        }

        /// <summary>Single quad; normal follows the winding p0,p1,p2.</summary>
        void AddQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, int sub)
        {
            int b = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, 1f)); uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(1f, 0f));
            var t = tris[sub];
            t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3);
        }

        /// <summary>Flat quad of the given width between two points, lying in the plane with normal up.</summary>
        void AddLineQuad(Vector3 from, Vector3 to, Vector3 up, float width, int sub)
        {
            var dir = to - from;
            if (dir.sqrMagnitude < 1e-6f) return;
            var side = Vector3.Cross(up, dir).normalized * (width * 0.5f);
            // Corners ordered so that Cross(p1-p0, p2-p0) points along up.
            AddQuad(from - side, to - side, to + side, from + side, sub);
        }

        /// <summary>Four side faces of a box with outward normals (no top/bottom).</summary>
        void AddBoxSides(Vector3 centerBottom, Vector3 right, Vector3 fwd, float halfR, float halfF, float height, int sub)
        {
            var up = Vector3.up * height;
            Vector3 r = right * halfR, f = fwd * halfF;
            Vector3 bnr = centerBottom + r - f, bfr = centerBottom + r + f, bnl = centerBottom - r - f, bfl = centerBottom - r + f;
            AddQuad(bnr, bnr + up, bfr + up, bfr, sub);          // +right
            AddQuad(bfl, bfl + up, bnl + up, bnl, sub);          // -right
            AddQuad(bfr, bfr + up, bfl + up, bfl, sub);          // +forward
            AddQuad(bnl, bnl + up, bnr + up, bnr, sub);          // -forward
        }

        void BuildSurface(RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh)
        {
            Begin();
            float medianHalf = Mathf.Min(ringInner[0], ringInner[ringInner.Count - 1]);
            for (int i = 0; i < ringInner.Count; i++) medianHalf = Mathf.Min(medianHalf, ringInner[i]);
            // Carriageways (player side to the right, oncoming to the left).
            AddStrip(Edge.Inner, 0f, 0f, Edge.Outer, 0f, 0f, 0, 0.1f);
            AddStrip(Edge.NegOuter, 0f, 0f, Edge.NegInner, 0f, 0f, 0, 0.1f);
            // Median and the closed-lane insets between median and inner edges.
            AddStrip(Edge.Const, -medianHalf, 0.005f, Edge.Const, medianHalf, 0.005f, 1, 0.1f);
            AddStrip(Edge.Const, medianHalf, 0.002f, Edge.Inner, 0f, 0.002f, 1, 0.1f);
            AddStrip(Edge.NegInner, 0f, 0.002f, Edge.Const, -medianHalf, 0.002f, 1, 0.1f);
            // Shoulders.
            AddStrip(Edge.Outer, 0f, 0f, Edge.Outer, p.shoulderWidth, 0f, 1, 0.1f);
            AddStrip(Edge.NegOuter, -p.shoulderWidth, 0f, Edge.NegOuter, 0f, 0f, 1, 0.1f);
            // Verge at ground level beyond the barriers (not on decks or inside tunnels).
            if (!plan.IsElevated && !plan.IsTunnel)
            {
                float edge = p.shoulderWidth + p.barrierThickness;
                AddStrip(Edge.Outer, edge, -0.02f, Edge.Outer, edge + p.vergeWidth, -0.05f, 2, 0.05f);
                AddStrip(Edge.NegOuter, -edge - p.vergeWidth, -0.05f, Edge.NegOuter, -edge, -0.02f, 2, 0.05f);
            }
            Commit(mesh, 3);
        }

        void BuildMarkings(RoadSpline spline, int seg, RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh)
        {
            Begin();
            float w = p.markingWidth, lift = p.markingLift, hw = w * 0.5f;
            // Solid edge lines, both carriageways.
            AddStrip(Edge.Inner, -hw, lift, Edge.Inner, hw, lift, 0, 0.1f);
            AddStrip(Edge.Outer, -hw, lift, Edge.Outer, hw, lift, 0, 0.1f);
            AddStrip(Edge.NegInner, -hw, lift, Edge.NegInner, hw, lift, 0, 0.1f);
            AddStrip(Edge.NegOuter, -hw, lift, Edge.NegOuter, hw, lift, 0, 0.1f);

            float start = spline.SegmentStart(seg), end = spline.SegmentEnd(seg);
            float lw = spline.LaneWidth;
            float period = Mathf.Max(0.5f, p.dashLengthM + p.dashGapM);
            float d0 = Mathf.Ceil(start / period) * period;
            var a = new RoadSplineSample();
            var b = new RoadSplineSample();
            for (float d = d0; d + p.dashLengthM <= end; d += period)
            {
                if (!spline.SampleAt(d, ref a) || !spline.SampleAt(d + p.dashLengthM, ref b)) continue;
                var pa = new Vector3(a.X, a.Elevation + lift, a.Z);
                var pb = new Vector3(b.X, b.Elevation + lift, b.Z);
                var ra = new Vector3(a.RightX, 0f, a.RightZ);
                var rb = new Vector3(b.RightX, 0f, b.RightZ);
                for (int k = 1; k < a.LaneCount; k++)
                {
                    float offA = a.ChangeSide == LaneSide.Left ? a.OuterEdge - k * lw : a.InnerEdge + k * lw;
                    float offB = b.ChangeSide == LaneSide.Left ? b.OuterEdge - k * lw : b.InnerEdge + k * lw;
                    AddQuad(pa + ra * (offA - hw), pb + rb * (offB - hw), pb + rb * (offB + hw), pa + ra * (offA + hw), 0);
                    AddQuad(pa + ra * (-offA - hw), pb + rb * (-offB - hw), pb + rb * (-offB + hw), pa + ra * (-offA + hw), 0);
                }
            }

            // Amber chevrons over the closing/opening lane inside the taper.
            if (plan.IsLaneChange)
            {
                int keep = Mathf.Min(plan.LanesStart, plan.LanesEnd);
                float step = Mathf.Max(1f, p.chevronSpacingM);
                for (float d = start; d + step * 0.5f <= end; d += step)
                {
                    if (!spline.SampleAt(d, ref a) || !spline.SampleAt(d + step * 0.5f, ref b)) continue;
                    bool left = a.ChangeSide == LaneSide.Left;
                    float fixedA = left ? a.OuterEdge - keep * lw : a.InnerEdge + keep * lw;
                    float moveB = left ? b.InnerEdge : b.OuterEdge;
                    float fixedB = left ? b.OuterEdge - keep * lw : b.InnerEdge + keep * lw;
                    if (Mathf.Abs(moveB - fixedB) < 0.6f && Mathf.Abs((left ? a.InnerEdge : a.OuterEdge) - fixedA) < 0.6f) continue;
                    if (!(a.InTaper || b.InTaper)) continue;
                    var pa = new Vector3(a.X, a.Elevation + lift, a.Z);
                    var pb = new Vector3(b.X, b.Elevation + lift, b.Z);
                    var ra = new Vector3(a.RightX, 0f, a.RightZ);
                    var rb = new Vector3(b.RightX, 0f, b.RightZ);
                    AddLineQuad(pa + ra * fixedA, pb + rb * moveB, Vector3.up, p.chevronWidth, 1);
                    AddLineQuad(pa + ra * (-fixedA), pb + rb * (-moveB), Vector3.up, p.chevronWidth, 1);
                }
            }

            // Sodium light strips under the tunnel ceiling, facing down.
            if (plan.IsTunnel)
            {
                float stepL = Mathf.Max(2f, p.tunnelLightSpacingM);
                float len = Mathf.Clamp(p.tunnelLightLengthM, 0.5f, stepL);
                float y = p.tunnelHeight - 0.25f;
                for (float d = start + 2f; d + len <= end - 2f; d += stepL)
                {
                    if (!spline.SampleAt(d, ref a) || !spline.SampleAt(d + len, ref b)) continue;
                    var pa = new Vector3(a.X, a.Elevation + y, a.Z);
                    var pb = new Vector3(b.X, b.Elevation + y, b.Z);
                    var ra = new Vector3(a.RightX, 0f, a.RightZ);
                    var rb = new Vector3(b.RightX, 0f, b.RightZ);
                    float o1 = a.OuterEdge * 0.5f, o2 = b.OuterEdge * 0.5f;
                    // Downward facing: winding reversed relative to the road surface quads.
                    AddQuad(pa + ra * (o1 + 0.3f), pb + rb * (o2 + 0.3f), pb + rb * (o2 - 0.3f), pa + ra * (o1 - 0.3f), 2);
                    AddQuad(pa - ra * (o1 - 0.3f), pb - rb * (o2 - 0.3f), pb - rb * (o2 + 0.3f), pa - ra * (o1 + 0.3f), 2);
                }
            }
            Commit(mesh, 3);
        }

        void BuildBarriers(RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh)
        {
            Begin();
            float inner = p.shoulderWidth, outer = p.shoulderWidth + p.barrierThickness, h = p.barrierHeight;
            // Median barrier (Jersey wall) between the carriageways on highway archetypes (design §9.2).
            if (p.medianBarrier && RoadArchetype.IsHighway(plan.Kind) && p.medianBarrierHeight > 0f)
            {
                float medianHalf = ringInner.Count > 0 ? ringInner[0] : 0f;
                for (int i = 0; i < ringInner.Count; i++) medianHalf = Mathf.Min(medianHalf, ringInner[i]);
                float half = Mathf.Min(p.medianBarrierThickness * 0.5f, medianHalf * 0.9f);
                if (half > 0.02f)
                {
                    float mh = p.medianBarrierHeight;
                    AddStrip(Edge.Const, half, mh, Edge.Const, half, 0f, 0, 0.2f);      // face toward the player's carriageway (+right)
                    AddStrip(Edge.Const, half, mh, Edge.Const, -half, mh, 0, 0.2f);     // top
                    AddStrip(Edge.Const, -half, 0f, Edge.Const, -half, mh, 0, 0.2f);    // face toward the oncoming carriageway
                }
            }
            // Right barrier.
            AddStrip(Edge.Outer, inner, 0f, Edge.Outer, inner, h, 0, 0.2f);
            AddStrip(Edge.Outer, inner, h, Edge.Outer, outer, h, 0, 0.2f);
            AddStrip(Edge.Outer, outer, h, Edge.Outer, outer, 0f, 0, 0.2f);
            // Left barrier.
            AddStrip(Edge.NegOuter, -inner, h, Edge.NegOuter, -inner, 0f, 0, 0.2f);
            AddStrip(Edge.NegOuter, -outer, h, Edge.NegOuter, -inner, h, 0, 0.2f);
            AddStrip(Edge.NegOuter, -outer, 0f, Edge.NegOuter, -outer, h, 0, 0.2f);
            Commit(mesh, 1);
        }

        void BuildTunnel(RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh)
        {
            Begin();
            if (plan.IsTunnel)
            {
                float wall = p.shoulderWidth + p.barrierThickness, H = p.tunnelHeight, t = p.tunnelWallThickness;
                // Inner faces.
                AddStrip(Edge.Outer, wall, 0f, Edge.Outer, wall, H, 0, 0.1f);
                AddStrip(Edge.NegOuter, -wall, H, Edge.NegOuter, -wall, 0f, 0, 0.1f);
                AddStrip(Edge.Outer, wall, H, Edge.NegOuter, -wall, H, 0, 0.1f);
                // Outer shell.
                AddStrip(Edge.Outer, wall + t, H + t, Edge.Outer, wall + t, 0f, 0, 0.1f);
                AddStrip(Edge.NegOuter, -wall - t, 0f, Edge.NegOuter, -wall - t, H + t, 0, 0.1f);
                AddStrip(Edge.NegOuter, -wall - t, H + t, Edge.Outer, wall + t, H + t, 0, 0.1f);
                // Portal faces at both ends.
                AddPortal(0, wall, H, t, true);
                AddPortal(ringPos.Count - 1, wall, H, t, false);
            }
            Commit(mesh, 1);
        }

        void AddPortal(int i, float wall, float H, float t, bool entry)
        {
            var c = ringPos[i]; var r = ringRight[i]; var u = ringUp[i];
            float rIn = ringOuter[i] + wall, rOut = rIn + t;
            float lIn = -ringOuter[i] - wall, lOut = lIn - t;
            Vector3 a = c + r * rOut, b = c + r * rOut + u * (H + t), d = c + r * rIn + u * H, e = c + r * rIn;
            Vector3 f = c + r * lOut, g = c + r * lOut + u * (H + t), h = c + r * lIn + u * H, k = c + r * lIn;
            if (entry)
            {
                AddQuad(e, d, b, a, 0);          // right pier face (normal -forward)
                AddQuad(f, g, h, k, 0);          // left pier face
                AddQuad(d, h, g, b, 0);          // lintel
            }
            else
            {
                AddQuad(a, b, d, e, 0);
                AddQuad(k, h, g, f, 0);
                AddQuad(b, g, h, d, 0);
            }
        }

        void BuildStructure(RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh)
        {
            Begin();
            if (plan.IsElevated)
            {
                float edge = p.shoulderWidth + p.barrierThickness, th = p.deckThickness;
                AddStrip(Edge.Outer, edge, 0f, Edge.Outer, edge, -th, 0, 0.1f);
                AddStrip(Edge.NegOuter, -edge, -th, Edge.NegOuter, -edge, 0f, 0, 0.1f);
                AddStrip(Edge.Outer, edge, -th, Edge.NegOuter, -edge, -th, 0, 0.1f);
                // Pillars from the ground up to the deck underside.
                float spacing = Mathf.Max(5f, p.pillarSpacingM);
                int lastSlot = int.MinValue;
                for (int i = 0; i < ringPos.Count; i++)
                {
                    int slot = Mathf.FloorToInt(ringDist[i] / spacing);
                    if (slot == lastSlot) continue;
                    lastSlot = slot;
                    float deck = ringDeck[i];
                    if (deck - th < p.minPillarHeight) continue;
                    var top = ringPos[i];
                    var ground = new Vector3(top.x, top.y - deck, top.z);
                    var fwd = Vector3.Cross(ringRight[i], ringUp[i]);
                    AddBoxSides(ground, ringRight[i], fwd, ringOuter[i] * 0.7f, p.pillarHalfDepth, deck - th + 0.05f, 0);
                }
            }
            Commit(mesh, 1);
        }
    }
}
