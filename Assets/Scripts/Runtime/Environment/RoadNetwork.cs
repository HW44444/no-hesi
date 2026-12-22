using System;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Streamed procedural road. The Core generator plans segments, the Core spline integrates them
    /// into a centreline table, and this component builds pooled per-segment meshes (carriageways,
    /// markings, median, shoulders, barriers, tunnels, decks and pillars) in a window around the
    /// player. Registers itself as IRoadNetwork. Distance 0 is the player start pose at the world
    /// origin facing +Z; the road exists from -startBehindM.
    /// </summary>
    [DefaultExecutionOrder(-250)]
    public sealed class RoadNetwork : MonoBehaviour, IRoadNetwork
    {
        const string EvLeftCurve = "LeftCurve", EvRightCurve = "RightCurve", EvLaneDrop = "LaneDrop", EvLaneGain = "LaneGain",
            EvTunnel = "Tunnel", EvBridge = "Bridge", EvOverpass = "Overpass";

        [Header("Layout")]
        [Tooltip("Seed of the segment plan. Same seed = same road.")] public int seed = 12345;
        [Tooltip("Generator policy: lane drop rates, curvature caps, segment length ranges.")] public RoadLayoutSettings layout = new RoadLayoutSettings();
        [Tooltip("Width of one lane in metres.")] public float laneWidth = 3.6f;
        [Tooltip("Half width of the central median.")] public float medianHalfWidth = 1.5f;
        [Tooltip("Length over which a lane tapers in or out.")] public float taperLengthM = 60f;
        [Tooltip("Centreline table step. 1 m is plenty for the curvature cap in use.")] public float splineStepM = 1f;
        [Tooltip("How much road exists behind the start pose at distance 0.")] public float startBehindM = 150f;
        [Tooltip("Fraction of a curve over which curvature ramps in/out (clothoid easing).")] [Range(0.05f, 0.5f)] public float curveEaseFraction = 0.25f;
        [Tooltip("Fraction of an elevated segment used by each deck ramp.")] [Range(0.05f, 0.5f)] public float deckRampFraction = 0.2f;

        [Header("Streaming")]
        [Tooltip("Road built immediately on Awake ahead of the start.")] public float initialAheadM = 600f;
        [Tooltip("Centreline is planned this far ahead of the requested distance; meshes follow one per frame.")] public float keepAheadM = 1500f;
        [Tooltip("Segments ending this far behind the player are released to the pool.")] public float keepBehindM = 400f;
        [Tooltip("Meshes are guaranteed this far ahead of the player every frame (built synchronously if needed).")] public float urgentAheadM = 450f;
        [Tooltip("Maximum segment meshes built per frame from the queue.")] public int maxBuildsPerFrame = 1;
        [Tooltip("Follow GameServices.Player automatically (EnsureGenerated/ReleaseBefore every frame).")] public bool autoTrackPlayer = true;
        [Tooltip("Lookahead used for LaneCountAhead and LaneDropsOnLeft.")] public float laneLookaheadM = 150f;

        [Header("Cross section")]
        public RoadProfileSettings profile = new RoadProfileSettings();

        [Header("Materials")]
        [Tooltip("Dry asphalt carriageway colour.")] public Color asphaltColor = new Color(0.16f, 0.16f, 0.17f);
        [Tooltip("Bridge and overpass deck colour.")] public Color concreteColor = new Color(0.52f, 0.52f, 0.5f);
        [Tooltip("Median, shoulders and closed lanes.")] public Color medianColor = new Color(0.33f, 0.33f, 0.34f);
        [Tooltip("Ground verge beside the road.")] public Color vergeColor = new Color(0.11f, 0.12f, 0.11f);
        [Tooltip("Lane marking emissive colour.")] public Color markingColor = new Color(0.95f, 0.95f, 0.9f);
        [Tooltip("Lane marking emissive intensity.")] public float markingIntensity = 1.2f;
        [Tooltip("Taper chevron colour.")] public Color chevronColor = new Color(1f, 0.62f, 0.1f);
        [Tooltip("Tunnel wall colour.")] public Color tunnelWallColor = new Color(0.3f, 0.3f, 0.32f);
        [Tooltip("Sodium light strip colour inside tunnels.")] public Color tunnelLightColor = new Color(1f, 0.72f, 0.3f);
        [Tooltip("Barrier colour.")] public Color barrierColor = new Color(0.62f, 0.62f, 0.6f);
        [Tooltip("Pillar and deck side colour.")] public Color structureColor = new Color(0.46f, 0.46f, 0.47f);
        [Tooltip("Dynamic friction of the asphalt physic material (ragdoll and debris; tyres use their own curves).")] public float asphaltDynamicFriction = 0.85f;
        [Tooltip("Static friction of the asphalt physic material.")] public float asphaltStaticFriction = 0.95f;

        RoadLayoutGenerator generator;
        RoadSpline spline;
        RoadMeshBuilder builder;
        RoadMaterials materials;
        // PhysicMaterial was renamed PhysicsMaterial in Unity 6 (CS0618 alias). The compile check's 2021.3 reference
        // assemblies have no PhysicsMaterial, so the old name stays until Tools/CompileCheck/fetch-refs.sh is bumped to 6000.x.
#pragma warning disable 618
        PhysicMaterial asphaltPhysics;
#pragma warning restore 618
        readonly List<RoadSegmentView> live = new List<RoadSegmentView>(32);
        readonly Stack<RoadSegmentView> pool = new Stack<RoadSegmentView>(32);
        readonly List<int> pending = new List<int>(64);
        int nextQueued;
        float furthestRequested;
        float releasedBefore;
        float playerDistance;
        bool initialised;
        RoadSplineSample tmp;

        /// <summary>Raised after a segment's meshes are built and shown (index into the spline).</summary>
        public event Action<int> SegmentBuilt;
        /// <summary>Raised when a segment is released to the pool.</summary>
        public event Action<int> SegmentReleased;

        public RoadSpline Spline => spline;
        public RoadLayoutGenerator Generator => generator;
        public float LaneWidth => laneWidth;
        public int Seed => seed;
        /// <summary>Distance of the end of the planned centreline.</summary>
        public float EndDistance => spline != null ? spline.EndDistance : 0f;
        /// <summary>Distance up to which segment meshes exist contiguously.</summary>
        public float BuiltEndDistance => live.Count > 0 ? live[live.Count - 1].EndDistance : (spline != null ? spline.StartDistance : 0f);
        public float ReleasedBefore => releasedBefore;
        public int LiveSegmentCount => live.Count;
        public float PlayerDistance => playerDistance;
        public float GeneratedLength => spline != null ? spline.EndDistance - furthestRequested : 0f;

        void Awake()
        {
            GameServices.Register<IRoadNetwork>(this);
            Initialise();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IRoadNetwork>(), this)) GameServices.Unregister<IRoadNetwork>();
            foreach (var v in live) v.Destroy();
            foreach (var v in pool) v.Destroy();
            live.Clear(); pool.Clear();
        }

        void Initialise()
        {
            if (initialised) return;
            initialised = true;
            materials = new RoadMaterials
            {
                Asphalt = PrimitiveFactory.Lit(asphaltColor, 0.25f),
                Concrete = PrimitiveFactory.Lit(concreteColor, 0.2f),
                Median = PrimitiveFactory.Lit(medianColor, 0.2f),
                Verge = PrimitiveFactory.Lit(vergeColor, 0.1f),
                Marking = PrimitiveFactory.Emissive(markingColor, markingIntensity),
                Chevron = PrimitiveFactory.Emissive(chevronColor, 2f),
                TunnelWall = PrimitiveFactory.Lit(tunnelWallColor, 0.3f),
                TunnelLight = PrimitiveFactory.Emissive(tunnelLightColor, 3f),
                Barrier = PrimitiveFactory.Lit(barrierColor, 0.2f),
                Structure = PrimitiveFactory.Lit(structureColor, 0.2f)
            };
#pragma warning disable 618   // PhysicMaterial / PhysicMaterialCombine: Unity 6 aliases, see the field declaration
            asphaltPhysics = new PhysicMaterial("Asphalt")
            {
                dynamicFriction = asphaltDynamicFriction,
                staticFriction = asphaltStaticFriction,
                bounciness = 0f,
                frictionCombine = PhysicMaterialCombine.Average,
                bounceCombine = PhysicMaterialCombine.Minimum
            };
#pragma warning restore 618
            builder = new RoadMeshBuilder();
            generator = new RoadLayoutGenerator(seed, layout);
            Rebuild();
        }

        RoadSplineSettings MakeSplineSettings() => new RoadSplineSettings
        {
            StepM = splineStepM,
            LaneWidth = laneWidth,
            MedianHalfWidth = medianHalfWidth,
            TaperLengthM = taperLengthM,
            CurveEaseFraction = curveEaseFraction,
            DeckRampFraction = deckRampFraction,
            StartDistance = -startBehindM,
            StartX = 0f,
            StartZ = -startBehindM,
            StartHeadingRad = 0f,
            StartElevation = 0f
        };

        /// <summary>Drops every built segment and restarts streaming from the current generator plan.</summary>
        void Rebuild()
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                int idx = live[i].SegmentIndex;
                ReleaseView(live[i]);
                SegmentReleased?.Invoke(idx);
            }
            live.Clear();
            pending.Clear();
            nextQueued = 0;
            furthestRequested = 0f;
            releasedBefore = float.NegativeInfinity;
            playerDistance = 0f;
            spline = new RoadSpline(MakeSplineSettings());
            EnsureGenerated(initialAheadM);
        }

        /// <summary>Replaces the plan (tests, physics test scene). Rebuilds the road immediately.</summary>
        public void SetPlan(IList<RoadSegmentPlan> plan)
        {
            Initialise();
            generator.SetPlan(plan);
            Rebuild();
        }

        /// <summary>Restarts the procedural plan from a new seed and rebuilds.</summary>
        public void Reseed(int newSeed)
        {
            Initialise();
            seed = newSeed;
            generator.Reset(newSeed);
            Rebuild();
        }

        float Difficulty => GameServices.TryGet<IRunClock>(out var run) ? Mathf.Clamp01(run.Difficulty01) : 0f;

        void Update()
        {
            if (autoTrackPlayer && GameServices.TryGet<IPlayerMotorcycle>(out var player) && player.Transform != null)
            {
                var s = Sample(player.Transform.position);
                if (s.Valid)
                {
                    playerDistance = s.DistanceAlong;
                    EnsureGenerated(playerDistance + urgentAheadM);
                    ReleaseBefore(playerDistance - keepBehindM);
                }
            }
            int budget = Mathf.Max(1, maxBuildsPerFrame);
            while (budget-- > 0 && pending.Count > 0)
            {
                int idx = pending[0];
                pending.RemoveAt(0);
                BuildSegment(idx);
            }
        }

        // ---------------------------------------------------------------- streaming

        public void EnsureGenerated(float distanceAlong)
        {
            if (spline == null) Initialise();
            if (distanceAlong > furthestRequested) furthestRequested = distanceAlong;
            float target = distanceAlong + keepAheadM;
            while (spline.EndDistance < target)
            {
                var plan = generator.GetNext(spline.SegmentCount, Difficulty);
                spline.AppendSegment(plan);
            }
            for (; nextQueued < spline.SegmentCount; nextQueued++) pending.Add(nextQueued);
            // Everything that starts at or before the requested distance must exist right now.
            while (pending.Count > 0 && spline.SegmentStart(pending[0]) <= distanceAlong)
            {
                int idx = pending[0];
                pending.RemoveAt(0);
                BuildSegment(idx);
            }
        }

        public void ReleaseBefore(float distanceAlong)
        {
            if (spline == null) return;
            releasedBefore = distanceAlong;
            while (live.Count > 0 && live[0].EndDistance < distanceAlong)
            {
                var v = live[0];
                live.RemoveAt(0);
                int idx = v.SegmentIndex;
                ReleaseView(v);
                SegmentReleased?.Invoke(idx);
            }
        }

        void ReleaseView(RoadSegmentView v)
        {
            v.Release();
            pool.Push(v);
        }

        void BuildSegment(int index)
        {
            if (index < 0 || index >= spline.SegmentCount) return;
            float start = spline.SegmentStart(index), end = spline.SegmentEnd(index);
            if (end < releasedBefore) return;   // already behind the player
            var view = pool.Count > 0 ? pool.Pop() : new RoadSegmentView(transform, materials, asphaltPhysics);
            var plan = spline.PlanOf(index);
            view.Assign(index, start, end, plan.IsElevated);
            builder.Build(spline, index, profile, view);
            view.Apply();
            // Keep the live list ordered by segment index.
            int at = live.Count;
            while (at > 0 && live[at - 1].SegmentIndex > index) at--;
            live.Insert(at, view);
            SegmentBuilt?.Invoke(index);
        }

        /// <summary>True when the segment's meshes are currently built and shown.</summary>
        public bool IsSegmentLive(int index)
        {
            for (int i = 0; i < live.Count; i++) if (live[i].SegmentIndex == index) return true;
            return false;
        }

        /// <summary>Copies the indices of live segments (ascending) into results.</summary>
        public void GetLiveSegments(List<int> results)
        {
            results.Clear();
            for (int i = 0; i < live.Count; i++) results.Add(live[i].SegmentIndex);
        }

        // ---------------------------------------------------------------- sampling

        float SearchMin => Mathf.Max(spline.StartDistance, float.IsNegativeInfinity(releasedBefore) ? spline.StartDistance : releasedBefore);

        public RoadSample Sample(Vector3 worldPosition)
        {
            var r = new RoadSample();
            if (spline == null || spline.SegmentCount == 0) return r;
            float d = spline.ProjectXZ(worldPosition.x, worldPosition.z, SearchMin, spline.EndDistance, out _);
            if (!spline.SampleAt(d, ref tmp)) return r;
            Fill(ref tmp, ref r);
            float lateral = Vector3.Dot(worldPosition - r.Center, r.Right);
            r.LateralOffset = lateral;
            r.NearestLane = Mathf.Clamp(Mathf.FloorToInt((lateral + r.LaneCount * laneWidth * 0.5f) / laneWidth), 0, r.LaneCount - 1);
            r.Surface = SurfaceFor(ref r);
            return r;
        }

        public RoadSample SampleAt(float distanceAlong)
        {
            var r = new RoadSample();
            if (spline == null || !spline.SampleAt(distanceAlong, ref tmp)) return r;
            Fill(ref tmp, ref r);
            r.LateralOffset = 0f;
            r.NearestLane = r.LaneCount / 2;
            r.Surface = SurfaceFor(ref r);
            return r;
        }

        /// <summary>Sample of the oncoming carriageway at a distance, expressed in its own direction of travel.</summary>
        public RoadSample SampleOpposite(float distanceAlong)
        {
            var r = new RoadSample();
            if (spline == null || !spline.SampleAt(distanceAlong, ref tmp)) return r;
            Fill(ref tmp, ref r);
            var centreline = new Vector3(tmp.X, tmp.Elevation, tmp.Z);
            r.Center = centreline - r.Right * tmp.CenterOffset;
            r.Forward = -r.Forward;
            r.Right = -r.Right;
            r.Curvature = -tmp.Curvature;
            r.GradeDeg = -r.GradeDeg;
            r.LateralOffset = 0f;
            r.NearestLane = r.LaneCount / 2;
            r.LaneCountAhead = spline.LaneCountAt(distanceAlong - laneLookaheadM, r.LaneCount);
            r.LaneDropsOnLeft = false;
            r.Surface = SurfaceFor(ref r);
            return r;
        }

        public bool HasOppositeCarriageway => true;
        public float MedianWidthM => 2f * medianHalfWidth;
        public float LaneTaperLengthM => taperLengthM;

        public int ClosedLanesAt(float distanceAlong)
            => spline != null && spline.SampleAt(distanceAlong, ref tmp) ? LaneFrame.InsetLanes(tmp.CenterOffset, medianHalfWidth, laneWidth, tmp.LaneCount) : 0;

        public int OppositeLaneCount(float distanceAlong) => spline != null ? spline.LaneCountAt(distanceAlong, 1) : 1;

        /// <summary>Segment kind at a distance (Straight beyond the planned road).</summary>
        public RoadSegmentKind SegmentKindAt(float distanceAlong)
        {
            if (spline == null || !spline.SampleAt(distanceAlong, ref tmp)) return RoadSegmentKind.Straight;
            return tmp.Kind;
        }

        /// <summary>Design §9.2: true where the road archetype carries oncoming traffic (city streets, boulevards); false on the median-separated highway. Used by the Traffic area.</summary>
        public bool HasOncomingTrafficAt(float distanceAlong) => RoadArchetype.HasOncomingTraffic(SegmentKindAt(distanceAlong));

        /// <summary>Centre of an oncoming lane (0 = nearest the median) at a distance.</summary>
        public Vector3 OppositeLaneCenter(float distanceAlong, int lane)
        {
            var s = SampleOpposite(distanceAlong);
            return s.Valid ? s.LaneCenter(lane) : Vector3.zero;
        }

        /// <summary>Direction of travel of the oncoming carriageway at a distance.</summary>
        public Vector3 OppositeForward(float distanceAlong)
        {
            if (spline == null || !spline.SampleAt(distanceAlong, ref tmp)) return Vector3.back;
            float cg = Mathf.Cos(tmp.GradeRad), sg = Mathf.Sin(tmp.GradeRad);
            return -new Vector3(tmp.ForwardX * cg, sg, tmp.ForwardZ * cg);
        }

        void Fill(ref RoadSplineSample s, ref RoadSample r)
        {
            float cg = Mathf.Cos(s.GradeRad), sg = Mathf.Sin(s.GradeRad);
            var fwd = new Vector3(s.ForwardX * cg, sg, s.ForwardZ * cg);
            var right = new Vector3(s.RightX, 0f, s.RightZ);
            r.Valid = true;
            r.DistanceAlong = s.Distance;
            r.Forward = fwd;
            r.Right = right;
            r.Up = Vector3.Cross(fwd, right);
            r.Center = new Vector3(s.X, s.Elevation, s.Z) + right * s.CenterOffset;
            r.LaneWidth = laneWidth;
            r.LaneCount = s.LaneCount;
            r.Curvature = s.Curvature;
            r.GradeDeg = s.GradeRad * Mathf.Rad2Deg;
            r.InTunnel = s.Kind == RoadSegmentKind.Tunnel;
            r.OnBridge = s.Kind == RoadSegmentKind.Bridge || s.Kind == RoadSegmentKind.Overpass;
            r.SegmentIndex = s.SegmentIndex;
            r.LaneCountAhead = spline.LaneCountAt(s.Distance + laneLookaheadM, s.LaneCount);
            r.LaneDropsOnLeft = NextLaneDropSide(s.Distance, laneLookaheadM) == LaneSide.Left;
        }

        /// <summary>Side of the first lane drop whose taper has not finished within lookahead metres, or None.</summary>
        public LaneSide NextLaneDropSide(float distanceAlong, float lookaheadM)
        {
            if (spline == null) return LaneSide.None;
            int i = spline.FindSegment(distanceAlong);
            if (i < 0) i = distanceAlong < spline.StartDistance ? 0 : spline.SegmentCount;
            float limit = distanceAlong + lookaheadM;
            for (; i < spline.SegmentCount && spline.SegmentStart(i) < limit; i++)
            {
                if (spline.PlanOf(i).Kind != RoadSegmentKind.LaneDrop) continue;
                float taperEnd = TaperStart(i) + Mathf.Min(taperLengthM, spline.SegmentLength(i));
                if (taperEnd < distanceAlong) continue;
                return spline.EffectiveChangeSide(i);
            }
            return LaneSide.None;
        }

        /// <summary>Distance at which the lane taper of a segment starts (the taper is centred in the segment).</summary>
        public float TaperStart(int segment)
        {
            float L = spline.SegmentLength(segment);
            float taper = Mathf.Min(taperLengthM, L);
            return spline.SegmentStart(segment) + Mathf.Max(0f, L * 0.5f - taper * 0.5f);
        }

        SurfaceState SurfaceFor(ref RoadSample r)
        {
            float wetness = 0f, grip = 1f;
            if (GameServices.TryGet<IWeatherState>(out var w)) { wetness = w.Wetness; grip = w.GripMultiplier; }
            return SurfaceProvider.FromSample(ref r, wetness, grip, profile.dashLengthM, profile.dashGapM);
        }

        public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results)
        {
            results.Clear();
            if (spline == null) return;
            int i = spline.FindSegment(distanceAlong);
            if (i < 0) i = distanceAlong < spline.StartDistance ? 0 : spline.SegmentCount;
            float limit = distanceAlong + lookaheadM;
            for (; i < spline.SegmentCount && spline.SegmentStart(i) < limit; i++)
            {
                if (spline.SegmentEnd(i) <= distanceAlong) continue;
                var p = spline.PlanOf(i);
                float ahead = Mathf.Max(0f, spline.SegmentStart(i) - distanceAlong);
                switch (p.Kind)
                {
                    case RoadSegmentKind.CurveLeft: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = EvLeftCurve, Magnitude = Mathf.Abs(p.Curvature) }); break;
                    case RoadSegmentKind.CurveRight: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = EvRightCurve, Magnitude = Mathf.Abs(p.Curvature) }); break;
                    case RoadSegmentKind.SCurve: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = p.Curvature >= 0f ? EvRightCurve : EvLeftCurve, Magnitude = Mathf.Abs(p.Curvature) }); break;
                    case RoadSegmentKind.LaneDrop: results.Add(new RoadEvent { DistanceAheadM = Mathf.Max(0f, TaperStart(i) - distanceAlong), Kind = EvLaneDrop, Magnitude = p.LanesStart - p.LanesEnd }); break;
                    case RoadSegmentKind.LaneGain: results.Add(new RoadEvent { DistanceAheadM = Mathf.Max(0f, TaperStart(i) - distanceAlong), Kind = EvLaneGain, Magnitude = p.LanesEnd - p.LanesStart }); break;
                    case RoadSegmentKind.Tunnel: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = EvTunnel, Magnitude = p.LengthM }); break;
                    case RoadSegmentKind.Bridge: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = EvBridge, Magnitude = p.LengthM }); break;
                    case RoadSegmentKind.Overpass: results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = EvOverpass, Magnitude = p.LengthM }); break;
                    case RoadSegmentKind.CityStreet:
                    case RoadSegmentKind.Boulevard:
                    case RoadSegmentKind.Ramp:
                        // A turning street, a sweeping boulevard or the ramp spiral reads as a curve for the HUD and traffic.
                        if (Mathf.Abs(p.Curvature) > 1e-6f) results.Add(new RoadEvent { DistanceAheadM = ahead, Kind = p.Curvature >= 0f ? EvRightCurve : EvLeftCurve, Magnitude = Mathf.Abs(p.Curvature) });
                        break;
                }
            }
        }

        public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results)
        {
            results.Clear();
            if (spline == null) return;
            stepM = Mathf.Max(1f, stepM);
            for (float x = -behindM; x <= aheadM + 1e-3f; x += stepM)
            {
                if (!spline.SampleAt(distanceAlong + x, ref tmp)) continue;
                var right = new Vector3(tmp.RightX, 0f, tmp.RightZ);
                results.Add(new Vector3(tmp.X, tmp.Elevation, tmp.Z) + right * tmp.CenterOffset);
            }
        }
    }
}
