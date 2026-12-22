using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Builds the meshes of one road segment from the Core spline into reusable buffers. All lists
    /// are kept between builds so a segment rebuild allocates nothing except what Mesh itself needs.
    /// City streets and boulevards (design §5.3) get their intersections here: the side barriers open at every
    /// cross street and wrap around its stub (so the world stays closed), the stub is paved, and zebra crossings
    /// and stop lines are painted. Rings are inserted exactly at the cross-street edges.
    /// Submesh layout:
    ///   Surface  : 0 carriageways and cross-street stubs, 1 median/shoulders/closed lanes, 2 verge
    ///   Markings : 0 white lines, zebra crossings and stop lines, 1 amber chevrons, 2 tunnel light strips
    ///   Barriers : 0 concrete
    ///   Tunnel   : 0 walls and ceiling
    ///   Structure: 0 deck sides, underside and pillars
    /// </summary>
    public sealed class RoadMeshBuilder
    {
        /// <summary>Lateral anchors of the strips. MedFace / MedBack are the two faces of the median barrier on the player's side; Neg* mirrors to the oncoming side.</summary>
        enum Edge { Const, Inner, Outer, NegInner, NegOuter, MedFace, MedBack, NegMedFace, NegMedBack }

        readonly List<Vector3> ringPos = new List<Vector3>(512);
        readonly List<Vector3> ringRight = new List<Vector3>(512);
        readonly List<Vector3> ringUp = new List<Vector3>(512);
        readonly List<float> ringInner = new List<float>(512);
        readonly List<float> ringOuter = new List<float>(512);
        readonly List<float> ringDist = new List<float>(512);
        readonly List<float> ringDeck = new List<float>(512);
        readonly List<float> ringMedFace = new List<float>(512);  // median barrier: offset of the face toward the traffic
        readonly List<float> ringMedBack = new List<float>(512);  // and of the back face (0 where both barriers meet on the centreline)
        readonly List<float> ringGroundY = new List<float>(512);  // world height of the verge beside the road
        readonly List<float> ringPlan = new List<float>(512);     // distances of the rings before sampling
        readonly List<int> gapFrom = new List<int>(8);            // ring index range of each cross street (street kinds)
        readonly List<int> gapTo = new List<int>(8);

        readonly List<Vector3> verts = new List<Vector3>(16384);
        readonly List<Vector2> uvs = new List<Vector2>(16384);
        readonly List<int>[] tris = { new List<int>(32768), new List<int>(8192), new List<int>(8192) };
        RoadSplineSample tmp;
        float medianHalf;      // half width of the real median (without closed lanes)
        bool hasClosedLanes;   // some ring has a closed lane between the median and the carriageway

        const float VergeDrop = 0.05f;   // the verge's outer edge lies this far below the road

        public int LastRingCount => ringPos.Count;

        /// <summary>Builds every mesh of the segment into the view.</summary>
        public void Build(RoadSpline spline, int seg, RoadProfileSettings p, RoadSegmentView view)
        {
            var plan = spline.PlanOf(seg);
            CacheRings(spline, seg, p, plan);
            BuildSurface(p, plan, view.SurfaceMesh);
            BuildMarkings(spline, seg, p, plan, view.MarkingsMesh);
            BuildBarriers(p, plan, view.BarrierMesh, StreetOrEnd(spline, seg - 1), StreetOrEnd(spline, seg + 1));
            BuildTunnel(p, plan, view.TunnelMesh);
            BuildStructure(p, plan, view.StructureMesh);
        }

        /// <summary>True when a neighbouring segment has no median barrier for this one's to connect to (a street, or no road at all).</summary>
        static bool StreetOrEnd(RoadSpline spline, int seg)
            => seg < 0 || seg >= spline.SegmentCount || RoadArchetype.IsStreet(spline.PlanOf(seg).Kind);

        void CacheRings(RoadSpline spline, int seg, RoadProfileSettings p, RoadSegmentPlan plan)
        {
            ringPos.Clear(); ringRight.Clear(); ringUp.Clear(); ringInner.Clear(); ringOuter.Clear(); ringDist.Clear(); ringDeck.Clear();
            ringMedFace.Clear(); ringMedBack.Clear(); ringGroundY.Clear();
            medianHalf = spline.MedianHalfWidth;
            hasClosedLanes = false;
            ringPlan.Clear(); gapFrom.Clear(); gapTo.Clear();
            float start = spline.SegmentStart(seg), end = spline.SegmentEnd(seg);
            float spacing = Mathf.Max(0.5f, p.ringSpacingM);
            int count = Mathf.Max(2, Mathf.CeilToInt((end - start) / spacing) + 1);
            for (int i = 0; i < count; i++) ringPlan.Add(i == count - 1 ? end : Mathf.Min(end, start + i * spacing));

            // Streets: a ring exactly at both edges of every cross street, so openings, stubs and markings line up.
            int crossings = RoadIntersections.Count(plan, end - start);
            float half = Mathf.Max(1f, p.crossStreetWidthM) * 0.5f;
            for (int k = 0; k < crossings; k++)
            {
                float centre = start + RoadIntersections.Offset(plan, end - start, k);
                InsertRing(Mathf.Max(start, centre - half));
                InsertRing(Mathf.Min(end, centre + half));
            }
            for (int i = 0; i < ringPlan.Count; i++)
            {
                spline.SampleAt(ringPlan[i], ref tmp);
                AddRing(ref tmp, p);
            }
            for (int k = 0; k < crossings; k++)
            {
                float centre = start + RoadIntersections.Offset(plan, end - start, k);
                int from = NearestRing(centre - half), to = NearestRing(centre + half);
                if (to > from) { gapFrom.Add(from); gapTo.Add(to); }
            }
        }

        /// <summary>Adds a ring distance, keeping the list sorted; an existing ring within 5 cm is used instead of a new one.</summary>
        void InsertRing(float d)
        {
            int at = 0;
            while (at < ringPlan.Count && ringPlan[at] < d) at++;
            if (at < ringPlan.Count && ringPlan[at] - d < 0.05f) return;
            if (at > 0 && d - ringPlan[at - 1] < 0.05f) return;
            ringPlan.Insert(at, d);
        }

        int NearestRing(float d)
        {
            int best = 0;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < ringDist.Count; i++)
            {
                float delta = Mathf.Abs(ringDist[i] - d);
                if (delta < bestDelta) { bestDelta = delta; best = i; }
            }
            return best;
        }

        void AddRing(ref RoadSplineSample s, RoadProfileSettings p)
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
            ringGroundY.Add(s.GroundElevation - VergeDrop);
            // The barrier keeps its distance to the innermost open lane, so it moves out with a lane closed on the left.
            float half = MedianBarrierHalf(p);
            float face = s.InnerEdge - (medianHalf - half);
            ringMedFace.Add(face);
            ringMedBack.Add(Mathf.Max(0f, face - 2f * half));
            if (s.InnerEdge > medianHalf + 0.01f) hasClosedLanes = true;
        }

        float MedianBarrierHalf(RoadProfileSettings p) => Mathf.Clamp(p.medianBarrierThickness * 0.5f, 0f, medianHalf * 0.9f);

        float Offset(Edge e, float add, int i)
        {
            switch (e)
            {
                case Edge.Inner: return ringInner[i] + add;
                case Edge.Outer: return ringOuter[i] + add;
                case Edge.NegInner: return -ringInner[i] + add;
                case Edge.NegOuter: return -ringOuter[i] + add;
                case Edge.MedFace: return ringMedFace[i] + add;
                case Edge.MedBack: return ringMedBack[i] + add;
                case Edge.NegMedFace: return -ringMedFace[i] + add;
                case Edge.NegMedBack: return -ringMedBack[i] + add;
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

        /// <summary>Quad strip across all rings, or across the rings from..to (inclusive) when a range is given. Face normal = Cross(forward, B - A) unless flipped.</summary>
        void AddStrip(Edge ea, float addA, float liftA, Edge eb, float addB, float liftB, int sub, float uScale, bool flip = false, int from = 0, int to = -1)
        {
            if (to < 0 || to > ringPos.Count - 1) to = ringPos.Count - 1;
            if (from < 0) from = 0;
            int n = to - from + 1;
            if (n < 2) return;
            int b0 = verts.Count;
            for (int i = from; i <= to; i++)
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

        /// <summary>
        /// Quad strip between two lateral offsets whose edges lie at absolute world heights (the ground beside or below a
        /// lifted deck, embankments): each edge lies its drop below the verge, or on the sea bed when the drop is +∞. Same
        /// winding rule as AddStrip.
        /// </summary>
        void AddGroundStrip(Edge ea, float addA, float dropA, Edge eb, float addB, float dropB, float seaBedY, int sub, float uScale)
        {
            int n = ringPos.Count;
            if (n < 2) return;
            int b0 = verts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 pa = ringPos[i] + ringRight[i] * Offset(ea, addA, i), pb = ringPos[i] + ringRight[i] * Offset(eb, addB, i);
                pa.y = float.IsInfinity(dropA) ? Mathf.Min(seaBedY, ringGroundY[i]) : ringGroundY[i] - dropA;
                pb.y = float.IsInfinity(dropB) ? Mathf.Min(seaBedY, ringGroundY[i]) : ringGroundY[i] - dropB;
                verts.Add(pa); verts.Add(pb);
                float v = ringDist[i] * uScale;
                uvs.Add(new Vector2(0f, v)); uvs.Add(new Vector2(1f, v));
            }
            var t = tris[sub];
            for (int i = 0; i < n - 1; i++)
            {
                int a0 = b0 + i * 2, bb0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                t.Add(a0); t.Add(a1); t.Add(b1); t.Add(a0); t.Add(b1); t.Add(bb0);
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

        /// <summary>Single quad wound so that its normal points along facing.</summary>
        void AddFacingQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 facing, int sub)
        {
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), facing) >= 0f) AddQuad(p0, p1, p2, p3, sub);
            else AddQuad(p0, p3, p2, p1, sub);
        }

        /// <summary>A straight wall from p to q (base line of its inner face), thickness t toward outward, height h: inner face, top, outer face.</summary>
        void AddWall(Vector3 p, Vector3 q, Vector3 outward, float t, float h, int sub)
        {
            Vector3 up = Vector3.up * h, o = outward * t;
            AddFacingQuad(p, p + up, q + up, q, -outward, sub);
            AddFacingQuad(p + up, p + o + up, q + o + up, q + up, Vector3.up, sub);
            AddFacingQuad(p + o, p + o + up, q + o + up, q + o, outward, sub);
        }

        /// <summary>Point on ring i at a lateral offset beyond the outer edge of the carriageway on the given side (+1 right, −1 left).</summary>
        Vector3 EdgePoint(int i, float side, float beyondOuter, float lift)
            => ringPos[i] + ringRight[i] * (side * (ringOuter[i] + beyondOuter)) + ringUp[i] * lift;

        /// <summary>Horizontal direction of the cross street of gap g on a side: square to the main road at the middle of the opening.</summary>
        Vector3 CrossDirection(int g, float side)
        {
            var r = ringRight[gapFrom[g]] + ringRight[gapTo[g]];
            r.y = 0f;
            return r.sqrMagnitude > 1e-6f ? r.normalized * side : ringRight[gapFrom[g]] * side;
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
            // Carriageways (player side to the right, oncoming to the left).
            AddStrip(Edge.Inner, 0f, 0f, Edge.Outer, 0f, 0f, 0, 0.1f);
            AddStrip(Edge.NegOuter, 0f, 0f, Edge.NegInner, 0f, 0f, 0, 0.1f);
            // Median and the closed-lane insets between median and inner edges.
            AddStrip(Edge.Const, -medianHalf, 0.005f, Edge.Const, medianHalf, 0.005f, 1, 0.1f);
            if (hasClosedLanes)
            {
                AddStrip(Edge.Const, medianHalf, 0.002f, Edge.Inner, 0f, 0.002f, 1, 0.1f);
                AddStrip(Edge.NegInner, 0f, 0.002f, Edge.Const, -medianHalf, 0.002f, 1, 0.1f);
            }
            // Shoulders.
            AddStrip(Edge.Outer, 0f, 0f, Edge.Outer, p.shoulderWidth, 0f, 1, 0.1f);
            AddStrip(Edge.NegOuter, -p.shoulderWidth, 0f, Edge.NegOuter, 0f, 0f, 1, 0.1f);
            // Verge at ground level beyond the barriers (not on decks or inside tunnels).
            if (!plan.IsElevated && !plan.IsTunnel)
            {
                float edge = p.shoulderWidth + p.barrierThickness;
                AddStrip(Edge.Outer, edge, -0.02f, Edge.Outer, edge + p.vergeWidth, -VergeDrop, 2, 0.05f);
                AddStrip(Edge.NegOuter, -edge - p.vergeWidth, -VergeDrop, Edge.NegOuter, -edge, -0.02f, 2, 0.05f);
            }
            else if (plan.Kind == RoadSegmentKind.Overpass)
            {
                // An overpass crosses land: the ground carries on under the deck and out to the city's land slabs. Under the
                // deck it lies lower, so it never fights with the road surface where the ramps meet the ground.
                float edge = p.shoulderWidth + p.barrierThickness;
                AddGroundStrip(Edge.Outer, edge, 0f, Edge.Outer, edge + p.vergeWidth, 0f, p.seaBedY, 2, 0.05f);
                AddGroundStrip(Edge.NegOuter, -edge, 0.35f, Edge.Outer, edge, 0.35f, p.seaBedY, 2, 0.05f);
                AddGroundStrip(Edge.NegOuter, -edge - p.vergeWidth, 0f, Edge.NegOuter, -edge, 0f, p.seaBedY, 2, 0.05f);
            }
            // Cross-street stubs of the intersections (streets and boulevards): paved from the shoulder into the city,
            // rising a few centimetres so they sit above the verge and the land.
            for (int g = 0; g < gapFrom.Count; g++)
            {
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    if (!RoadArchetype.HasCrossStreet(plan.Kind, sd < 0 ? LaneSide.Left : LaneSide.Right)) continue;
                    Vector3 a = EdgePoint(gapFrom[g], sd, p.shoulderWidth, 0f), b = EdgePoint(gapTo[g], sd, p.shoulderWidth, 0f);
                    Vector3 reach = CrossDirection(g, sd) * Mathf.Max(1f, p.crossStreetLengthM) + Vector3.up * 0.04f;
                    AddFacingQuad(a, b, b + reach, a + reach, Vector3.up, 0);
                }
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
            float d0 = Mathf.Floor(start / period) * period;
            var a = new RoadSplineSample();
            var b = new RoadSplineSample();
            for (float d = d0; d < end; d += period)
            {
                // A dash that crosses a segment boundary is painted in two parts, so the paint matches the surface classifier everywhere.
                float from = Mathf.Max(d, start), to = Mathf.Min(d + p.dashLengthM, end);
                if (to - from < 0.05f) continue;
                if (!spline.SampleAt(from, ref a) || !spline.SampleAt(to, ref b)) continue;
                var pa = new Vector3(a.X, a.Elevation + lift, a.Z);
                var pb = new Vector3(b.X, b.Elevation + lift, b.Z);
                var ra = new Vector3(a.RightX, 0f, a.RightZ);
                var rb = new Vector3(b.RightX, 0f, b.RightZ);
                for (int k = 1; k < a.LaneCount; k++)
                {
                    // Both ends count the lanes from the same side: the end of a dash on the segment boundary already samples the next segment.
                    bool fromOuter = a.ChangeSide == LaneSide.Left;
                    float offA = fromOuter ? a.OuterEdge - k * lw : a.InnerEdge + k * lw;
                    float offB = fromOuter ? b.OuterEdge - k * lw : b.InnerEdge + k * lw;
                    AddQuad(pa + ra * (offA - hw), pb + rb * (offB - hw), pb + rb * (offB + hw), pa + ra * (offA + hw), 0);
                    AddQuad(pa + ra * (-offA - hw), pb + rb * (-offB - hw), pb + rb * (-offB + hw), pa + ra * (-offA + hw), 0);
                }
            }

            // Intersections: a zebra crossing over both carriageways before and after each cross street, and a stop
            // line across the mouth of every cross street (the main road always has the right of way).
            if (gapFrom.Count > 0)
            {
                float stripe = Mathf.Max(0.1f, p.crosswalkStripeM), zebra = Mathf.Max(0.5f, p.crosswalkLengthM);
                for (int g = 0; g < gapFrom.Count; g++)
                {
                    float before = ringDist[gapFrom[g]] - p.crosswalkSetbackM - zebra, after = ringDist[gapTo[g]] + p.crosswalkSetbackM;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        float d = pass == 0 ? before : after;
                        if (d < start || d + zebra > end) continue;
                        if (!spline.SampleAt(d, ref a) || !spline.SampleAt(d + zebra, ref b)) continue;
                        var pa = new Vector3(a.X, a.Elevation + lift, a.Z);
                        var pb = new Vector3(b.X, b.Elevation + lift, b.Z);
                        var ra = new Vector3(a.RightX, 0f, a.RightZ);
                        var rb = new Vector3(b.RightX, 0f, b.RightZ);
                        float width = Mathf.Min(a.OuterEdge - a.InnerEdge, b.OuterEdge - b.InnerEdge);
                        for (float o = stripe * 0.5f; o + stripe <= width; o += stripe * 2f)
                        {
                            AddQuad(pa + ra * (a.InnerEdge + o), pb + rb * (b.InnerEdge + o), pb + rb * (b.InnerEdge + o + stripe), pa + ra * (a.InnerEdge + o + stripe), 0);
                            AddQuad(pa - ra * (a.InnerEdge + o + stripe), pb - rb * (b.InnerEdge + o + stripe), pb - rb * (b.InnerEdge + o), pa - ra * (a.InnerEdge + o), 0);
                        }
                    }
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        if (!RoadArchetype.HasCrossStreet(plan.Kind, sd < 0 ? LaneSide.Left : LaneSide.Right)) continue;
                        float beyond = p.shoulderWidth + p.stopLineWidthM * 0.5f + 0.3f;
                        AddLineQuad(EdgePoint(gapFrom[g], sd, beyond, lift + 0.04f), EdgePoint(gapTo[g], sd, beyond, lift + 0.04f), Vector3.up, p.stopLineWidthM, 0);
                    }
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

        void BuildBarriers(RoadProfileSettings p, RoadSegmentPlan plan, Mesh mesh, bool capStart, bool capEnd)
        {
            Begin();
            float inner = p.shoulderWidth, outer = p.shoulderWidth + p.barrierThickness, h = p.barrierHeight;
            // Median barrier (Jersey wall) between the carriageways on highway archetypes (design §9.2). Without closed
            // lanes its two halves meet on the centreline; where a lane was closed on the left they part along the taper,
            // so the closed lane ends up behind a wall exactly as it does on the right (design §5.4).
            if (p.medianBarrier && RoadArchetype.IsHighway(plan.Kind) && p.medianBarrierHeight > 0f && MedianBarrierHalf(p) > 0.02f)
            {
                float mh = p.medianBarrierHeight;
                AddStrip(Edge.MedFace, 0f, mh, Edge.MedFace, 0f, 0f, 0, 0.2f);            // face toward the player's carriageway (+right)
                AddStrip(Edge.MedBack, 0f, mh, Edge.MedFace, 0f, mh, 0, 0.2f);            // top, player's half
                AddStrip(Edge.NegMedFace, 0f, mh, Edge.NegMedBack, 0f, mh, 0, 0.2f);      // top, oncoming half
                AddStrip(Edge.NegMedFace, 0f, 0f, Edge.NegMedFace, 0f, mh, 0, 0.2f);      // face toward the oncoming carriageway
                if (hasClosedLanes)
                {
                    AddStrip(Edge.MedBack, 0f, 0f, Edge.MedBack, 0f, mh, 0, 0.2f);        // backs, toward the closed lanes
                    AddStrip(Edge.NegMedBack, 0f, mh, Edge.NegMedBack, 0f, 0f, 0, 0.2f);
                }
                // The barrier starts and ends in the open where the road becomes a street with a flat median: a bike riding
                // the median must meet a wall there, not the hollow end of two one-sided faces.
                if (capStart) AddMedianCap(0, mh, -1f);
                if (capEnd) AddMedianCap(ringPos.Count - 1, mh, 1f);
            }
            // Side barriers. On streets they open at every cross street and wrap around its stub instead.
            for (int sd = -1; sd <= 1; sd += 2)
            {
                bool right = sd > 0;
                bool opens = gapFrom.Count > 0 && RoadArchetype.HasCrossStreet(plan.Kind, right ? LaneSide.Right : LaneSide.Left);
                if (!opens) { AddSideBarrier(right, inner, outer, h, 0, ringPos.Count - 1); continue; }
                int from = 0;
                for (int g = 0; g < gapFrom.Count; g++)
                {
                    AddSideBarrier(right, inner, outer, h, from, gapFrom[g]);
                    from = gapTo[g];
                    // Walls along both sides of the stub and across its far end.
                    Vector3 a = EdgePoint(gapFrom[g], sd, inner, 0f), b = EdgePoint(gapTo[g], sd, inner, 0f);
                    Vector3 dir = CrossDirection(g, sd);
                    Vector3 reach = dir * Mathf.Max(1f, p.crossStreetLengthM);
                    Vector3 along = b - a; along.y = 0f;
                    along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.Cross(Vector3.up, dir);
                    float t = p.barrierThickness;
                    AddWall(a, a + reach, -along, t, h, 0);
                    AddWall(b, b + reach, along, t, h, 0);
                    AddWall(a + reach - along * t, b + reach + along * t, dir, t, h, 0);
                }
                AddSideBarrier(right, inner, outer, h, from, ringPos.Count - 1);
            }
            Commit(mesh, 1);
        }

        /// <summary>End face across the whole median barrier (closed lanes included) at a ring, looking backwards (−1) or forwards (+1) along the road.</summary>
        void AddMedianCap(int i, float height, float direction)
        {
            Vector3 r = ringRight[i] * ringMedFace[i], up = ringUp[i] * height, fwd = Vector3.Cross(ringRight[i], ringUp[i]);
            Vector3 left = ringPos[i] - r, right = ringPos[i] + r;
            AddFacingQuad(left, left + up, right + up, right, fwd * direction, 0);
        }

        /// <summary>The three faces of one side barrier between two rings (inclusive).</summary>
        void AddSideBarrier(bool right, float inner, float outer, float h, int from, int to)
        {
            if (to - from < 1) return;
            if (right)
            {
                AddStrip(Edge.Outer, inner, 0f, Edge.Outer, inner, h, 0, 0.2f, false, from, to);
                AddStrip(Edge.Outer, inner, h, Edge.Outer, outer, h, 0, 0.2f, false, from, to);
                AddStrip(Edge.Outer, outer, h, Edge.Outer, outer, 0f, 0, 0.2f, false, from, to);
            }
            else
            {
                AddStrip(Edge.NegOuter, -inner, h, Edge.NegOuter, -inner, 0f, 0, 0.2f, false, from, to);
                AddStrip(Edge.NegOuter, -outer, h, Edge.NegOuter, -inner, h, 0, 0.2f, false, from, to);
                AddStrip(Edge.NegOuter, -outer, 0f, Edge.NegOuter, -outer, h, 0, 0.2f, false, from, to);
            }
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
            float edge = p.shoulderWidth + p.barrierThickness;
            bool bridge = plan.Kind == RoadSegmentKind.Bridge;
            if (!bridge && !plan.IsTunnel)
            {
                // Embankment from the outer edge of the verge down into the sea: closes the coast side, where no land follows.
                float land = edge + p.vergeWidth;
                AddGroundStrip(Edge.Outer, land, 0f, Edge.Outer, land, float.PositiveInfinity, p.seaBedY, 0, 0.1f);
                AddGroundStrip(Edge.NegOuter, -land, float.PositiveInfinity, Edge.NegOuter, -land, 0f, p.seaBedY, 0, 0.1f);
            }
            if (plan.IsElevated)
            {
                float th = p.deckThickness;
                AddStrip(Edge.Outer, edge, 0f, Edge.Outer, edge, -th, 0, 0.1f);
                AddStrip(Edge.NegOuter, -edge, -th, Edge.NegOuter, -edge, 0f, 0, 0.1f);
                AddStrip(Edge.Outer, edge, -th, Edge.NegOuter, -edge, -th, 0, 0.1f);
                if (bridge)
                {
                    // Abutments: the cut face of the land at both ends of the bridge.
                    AddAbutment(0, edge + p.vergeWidth, p.seaBedY, 1f);
                    AddAbutment(ringPos.Count - 1, edge + p.vergeWidth, p.seaBedY, -1f);
                }
                // Pillars up to the deck underside: from the ground under an overpass, from the sea bed under a bridge.
                float spacing = Mathf.Max(5f, p.pillarSpacingM);
                int lastSlot = Mathf.FloorToInt(ringDist[0] / spacing);
                for (int i = 0; i < ringPos.Count; i++)
                {
                    int slot = Mathf.FloorToInt(ringDist[i] / spacing);
                    if (slot == lastSlot) continue;
                    lastSlot = slot;
                    var top = ringPos[i];
                    float footY = top.y - ringDeck[i] - 0.4f;   // just below the ground strip under the deck
                    if (bridge) footY = Mathf.Min(footY, p.seaBedY);
                    float height = top.y - th - footY;
                    if (height < p.minPillarHeight) continue;
                    var ground = new Vector3(top.x, footY, top.z);
                    var fwd = Vector3.Cross(ringRight[i], ringUp[i]);
                    AddBoxSides(ground, ringRight[i], fwd, ringOuter[i] * 0.7f, p.pillarHalfDepth, height + 0.05f, 0);
                }
            }
            Commit(mesh, 1);
        }

        /// <summary>Vertical face across the road and both verges at a ring, from just below the road down to the sea bed, facing along the road (+1) or against it (−1).</summary>
        void AddAbutment(int i, float beyondOuter, float seaBedY, float direction)
        {
            float topY = ringGroundY[i];
            if (topY <= seaBedY) return;
            Vector3 left = EdgePoint(i, -1f, beyondOuter, 0f), right = EdgePoint(i, 1f, beyondOuter, 0f);
            left.y = right.y = topY;
            var down = Vector3.up * (topY - seaBedY);
            var fwd = Vector3.Cross(ringRight[i], Vector3.up);
            AddFacingQuad(left - down, left, right, right - down, fwd * direction, 0);
        }
    }
}
