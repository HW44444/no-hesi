using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    public class SirenModelTests
    {
        const float Dt = 1f / 60f;

        [Test]
        public void DistantGain_IsZeroBelowStartAndFullAboveFullThreat()
        {
            var s = new SirenModel();
            Assert.AreEqual(0f, s.TargetDistantGain(0f));
            Assert.AreEqual(0f, s.TargetDistantGain(s.Config.DistantStartThreat));
            Assert.AreEqual(s.Config.DistantMaxGain, s.TargetDistantGain(s.Config.DistantFullThreat), 1e-5f);
            Assert.AreEqual(s.Config.DistantMaxGain, s.TargetDistantGain(1f), 1e-5f);
            float prev = -1f;
            for (float t = 0f; t <= 1f; t += 0.01f) { float g = s.TargetDistantGain(t); Assert.GreaterOrEqual(g, prev); prev = g; }
        }

        [Test]
        public void Step_SmoothsTowardsTargetAndWobblesPitch()
        {
            var s = new SirenModel();
            s.SetThreat(1f);
            s.Step(Dt);
            Assert.Less(s.DistantGain, s.Config.DistantMaxGain * 0.5f, "gain ramps, it does not jump");
            float minP = 2f, maxP = 0f;
            for (int i = 0; i < 600; i++) { s.Step(Dt); minP = MathUtil.Min(minP, s.DistantPitch); maxP = MathUtil.Max(maxP, s.DistantPitch); }
            Assert.AreEqual(s.Config.CaughtGain, s.DistantGain, 0.01f);
            Assert.IsTrue(s.DistantAudible);
            Assert.Less(minP, 1f); Assert.Greater(maxP, 1f);
            Assert.LessOrEqual(maxP, 1f + s.Config.DistantPitchWobble + 1e-4f);
        }

        [Test]
        public void Caught_SwellsTheSirenOverTheOverlay_AndFallsBack()
        {
            var s = new SirenModel();
            Assert.AreEqual(0f, s.TargetDistantGain(0.4f), 1e-6f, "design §10.4: the siren layer starts above threat 0.4");
            Assert.Greater(s.TargetDistantGain(0.5f), 0.005f);
            s.SetThreat(0.95f);
            for (int i = 0; i < 600; i++) s.Step(Dt);
            float pressure = s.DistantGain;
            Assert.AreEqual(s.Config.DistantMaxGain, pressure, 0.01f, "almost caught: still the distant siren");
            Assert.AreEqual(0f, s.Caught01, 0f);
            s.SetThreat(1f);
            float prev = pressure;
            for (int i = 0; i < 120; i++) { s.Step(Dt); Assert.GreaterOrEqual(s.DistantGain, prev - 1e-4f); prev = s.DistantGain; }   // the 2 s CAUGHT overlay
            Assert.Greater(s.DistantGain, pressure * 1.7f, "a climax by the end of the overlay");
            Assert.LessOrEqual(s.DistantGain, s.Config.CaughtGain + 1e-4f);
            s.SetThreat(0f);
            for (int i = 0; i < 300; i++) s.Step(Dt);
            Assert.AreEqual(0f, s.DistantGain, 0.01f);
        }

        [Test]
        public void Muffle_OnlyAboveHighThreat()
        {
            var s = new SirenModel();
            Assert.AreEqual(0f, s.TargetMuffle(0.5f));
            Assert.AreEqual(0f, s.TargetMuffle(s.Config.MuffleStartThreat));
            Assert.AreEqual(1f, s.TargetMuffle(1f), 1e-5f);
            s.SetThreat(1f);
            for (int i = 0; i < 600; i++) s.Step(Dt);
            Assert.AreEqual(s.Config.MuffleCutoffHz, s.GlobalCutoffHz, 50f);
            s.SetThreat(0f);
            for (int i = 0; i < 600; i++) s.Step(Dt);
            Assert.Greater(s.GlobalCutoffHz, 20000f);
        }

        [Test]
        public void Pattern_SwitchesWithHysteresis()
        {
            var s = new SirenModel();
            float y = s.Config.YelpIntensity, h = s.Config.YelpHysteresis;
            Assert.AreEqual(SirenModel.Pattern.Wail, s.PatternFor(y, false));
            Assert.AreEqual(SirenModel.Pattern.Wail, s.PatternFor(y + h * 0.5f, false));
            Assert.AreEqual(SirenModel.Pattern.Yelp, s.PatternFor(y + h * 1.5f, false));
            Assert.AreEqual(SirenModel.Pattern.Yelp, s.PatternFor(y - h * 0.5f, true));
            Assert.AreEqual(SirenModel.Pattern.Wail, s.PatternFor(y - h * 1.5f, true));
        }

        [Test]
        public void PursuitGain_ZeroWhenOff()
        {
            var s = new SirenModel();
            Assert.AreEqual(0f, s.PursuitGainFor(false, 1f));
            Assert.Greater(s.PursuitGainFor(true, 0f), 0f);
            Assert.Greater(s.PursuitGainFor(true, 1f), s.PursuitGainFor(true, 0f));
            Assert.LessOrEqual(s.PursuitGainFor(true, 1f), 1f);
        }
    }

    public class TrafficAudioModelTests
    {
        const float Dt = 0.02f;

        static TrafficAudioModel.Tracked V(int id, float lon, float lat, float rel) => new TrafficAudioModel.Tracked { Id = id, Longitudinal = lon, Lateral = lat, RelativeSpeedMs = rel };

        [Test]
        public void HumGain_ScalesWithCountAndIsCapped()
        {
            var m = new TrafficAudioModel(8);
            Assert.AreEqual(0f, m.TargetHumGain(0));
            Assert.AreEqual(m.Config.HumMaxGain * 0.5f, m.TargetHumGain(m.Config.HumFullCount / 2), 1e-5f);
            Assert.AreEqual(m.Config.HumMaxGain, m.TargetHumGain(m.Config.HumFullCount * 3), 1e-5f);
            Assert.Greater(m.TargetHumPitch(30f), m.TargetHumPitch(5f));
        }

        [Test]
        public void DronePitch_RisesWithSpeedAndFollowsClass()
        {
            var m = new TrafficAudioModel(8);
            Assert.Greater(m.DronePitch(30f, TrafficAudioModel.VehicleKind.Car), m.DronePitch(5f, TrafficAudioModel.VehicleKind.Car));
            Assert.Greater(m.DronePitch(20f, TrafficAudioModel.VehicleKind.Bike), m.DronePitch(20f, TrafficAudioModel.VehicleKind.Car));
            Assert.Less(m.DronePitch(20f, TrafficAudioModel.VehicleKind.Truck), m.DronePitch(20f, TrafficAudioModel.VehicleKind.Car));
            Assert.LessOrEqual(m.DroneGain(TrafficAudioModel.VehicleKind.Truck, 100f), 1f);
            Assert.Greater(m.DroneGain(TrafficAudioModel.VehicleKind.Truck, 20f), m.DroneGain(TrafficAudioModel.VehicleKind.Bike, 20f));
        }

        [Test]
        public void PassBy_FiresWhenAVehicleCrossesWithinWindowAtSpeed()
        {
            var m = new TrafficAudioModel(8);
            m.BeginFrame(Dt);
            var r = m.Track(V(1, 5f, 1.5f, -20f));
            m.EndFrame(1, 20f, Dt);
            Assert.IsFalse(r.Fired, "first sighting never fires");
            m.BeginFrame(Dt);
            r = m.Track(V(1, -0.5f, 1.5f, -20f));
            m.EndFrame(1, 20f, Dt);
            Assert.IsTrue(r.Fired);
            Assert.AreEqual(1, r.VehicleId);
            Assert.Greater(r.Pan, 0f, "vehicle on the right pans right");
            Assert.Greater(r.Gain, 0.3f); Assert.LessOrEqual(r.Gain, 1f);
            // Cooldown: crossing back immediately does not fire again.
            m.BeginFrame(Dt);
            r = m.Track(V(1, 0.5f, 1.5f, 20f));
            m.EndFrame(1, 20f, Dt);
            Assert.IsFalse(r.Fired);
        }

        [Test]
        public void PassBy_IgnoresWideOrSlowCrossings()
        {
            var m = new TrafficAudioModel(8);
            m.BeginFrame(Dt); m.Track(V(1, 3f, 5f, -20f)); m.Track(V(2, 3f, 1f, -3f)); m.EndFrame(2, 20f, Dt);
            m.BeginFrame(Dt);
            var wide = m.Track(V(1, -1f, 5f, -20f));
            var slow = m.Track(V(2, -1f, 1f, -3f));
            m.EndFrame(2, 20f, Dt);
            Assert.IsFalse(wide.Fired); Assert.IsFalse(slow.Fired);
        }

        [Test]
        public void PassBy_GainAndPitchGrowWithRelativeSpeed()
        {
            var m = new TrafficAudioModel(8);
            m.BeginFrame(Dt); m.Track(V(1, 2f, -1f, -10f)); m.Track(V(2, 2f, -1f, -40f)); m.EndFrame(2, 20f, Dt);
            m.BeginFrame(Dt);
            var a = m.Track(V(1, -1f, -1f, -10f));
            var b = m.Track(V(2, -1f, -1f, -40f));
            m.EndFrame(2, 20f, Dt);
            Assert.IsTrue(a.Fired && b.Fired);
            Assert.Greater(b.Gain, a.Gain); Assert.Greater(b.Pitch, a.Pitch);
            Assert.Less(a.Pan, 0f);
        }

        [Test]
        public void PassBy_IsLouderTheCloserTheVehicle()
        {
            var m = new TrafficAudioModel(8);
            m.BeginFrame(Dt); m.Track(V(1, 2f, 1.2f, -25f)); m.Track(V(2, 2f, -2.9f, -25f)); m.EndFrame(2, 20f, Dt);
            m.BeginFrame(Dt);
            var close = m.Track(V(1, -1f, 1.2f, -25f));
            var wide = m.Track(V(2, -1f, -2.9f, -25f));
            m.EndFrame(2, 20f, Dt);
            Assert.IsTrue(close.Fired && wide.Fired);
            Assert.Greater(close.Gain, wide.Gain * 1.4f);
        }

        [Test]
        public void PassedRecently_KeepsTheNearMissEventFromSoundingThePassTwice()
        {
            var m = new TrafficAudioModel(8);
            Assert.IsFalse(m.PassedRecently(1), "unknown vehicle");
            m.BeginFrame(Dt); m.Track(V(1, 2f, 1f, -10f)); m.Track(V(2, 2f, -1f, -10f)); m.EndFrame(2, 20f, Dt);
            Assert.IsFalse(m.PassedRecently(1), "not passed yet");
            m.BeginFrame(Dt); Assert.IsTrue(m.Track(V(1, -0.1f, 1f, -10f)).Fired); m.Track(V(2, 1f, -1f, -10f)); m.EndFrame(2, 20f, Dt);
            // The event arrives when the bike has cleared the car: 3.3 m at 10 m/s later.
            for (float t = 0f; t < 0.33f; t += Dt) { m.BeginFrame(Dt); m.Track(V(1, -0.1f - t * 10f, 1f, -10f)); m.Track(V(2, 0.5f, -1f, -10f)); m.EndFrame(2, 20f, Dt); }
            Assert.IsTrue(m.PassedRecently(1));
            Assert.IsFalse(m.PassedRecently(2), "the other side is another vehicle");
            // The event first (it can come in the physics step before the frame that sees the crossing).
            m.MarkPassed(2);
            m.BeginFrame(Dt);
            Assert.IsFalse(m.Track(V(2, -0.5f, -1f, -10f)).Fired);
            m.EndFrame(1, 20f, Dt);
        }

        [Test]
        public void Slots_AreRecycledForUnseenVehicles()
        {
            var m = new TrafficAudioModel(2);
            m.BeginFrame(Dt); m.Track(V(1, 5f, 0f, -20f)); m.Track(V(2, 5f, 0f, -20f)); m.EndFrame(2, 20f, Dt);
            // Vehicle 3 cannot be tracked while both slots are busy...
            m.BeginFrame(Dt); m.Track(V(1, 4f, 0f, -20f)); m.Track(V(2, 4f, 0f, -20f)); var r3 = m.Track(V(3, 4f, 0f, -20f)); m.EndFrame(3, 20f, Dt);
            Assert.IsFalse(r3.Fired);
            // ...but once vehicle 2 vanishes, 3 takes its slot and can fire on its next crossing.
            m.BeginFrame(Dt); m.Track(V(1, 3f, 0f, -20f)); m.EndFrame(1, 20f, Dt);
            m.BeginFrame(Dt); m.Track(V(1, 2f, 0f, -20f)); m.Track(V(3, 1f, 0f, -20f)); m.EndFrame(2, 20f, Dt);
            m.BeginFrame(Dt); m.Track(V(1, 1f, 0f, -20f)); r3 = m.Track(V(3, -1f, 0f, -20f)); m.EndFrame(2, 20f, Dt);
            Assert.IsTrue(r3.Fired);
        }

        [Test]
        public void Hum_SmoothsAndStaysBounded()
        {
            var m = new TrafficAudioModel(8);
            for (int i = 0; i < 600; i++) { m.BeginFrame(Dt); m.EndFrame(50, 40f, Dt); }
            Assert.AreEqual(m.Config.HumMaxGain, m.HumGain, 0.01f);
            Assert.AreEqual(m.Config.HumPitchMax, m.HumPitch, 0.01f);
            var rng = new NoiseRng(8);
            for (int i = 0; i < 5000; i++)
            {
                m.BeginFrame(Dt);
                for (int v = 0; v < 8; v++) m.Track(V(v, rng.Range(-50f, 50f), rng.Range(-6f, 6f), rng.Range(-40f, 40f)));
                m.EndFrame((int)rng.Range(0f, 30f), rng.Range(0f, 60f), rng.Range(0f, 0.05f));
                Assert.GreaterOrEqual(m.HumGain, 0f); Assert.LessOrEqual(m.HumGain, m.Config.HumMaxGain + 1e-4f);
            }
        }
    }

    public class ImpactAudioModelTests
    {
        const float Dt = 0.01f;

        [Test]
        public void CrashImpact_ScalesWithSeverity()
        {
            var m = new ImpactAudioModel(4);
            var light = m.CrashImpact(0f); var heavy = m.CrashImpact(1f); var over = m.CrashImpact(5f);
            Assert.IsTrue(light.Fired && heavy.Fired);
            Assert.Greater(heavy.Gain, light.Gain);
            Assert.Less(heavy.Pitch, light.Pitch, "heavier impacts are lower");
            Assert.AreEqual(heavy.Gain, over.Gain, 1e-6f);
            Assert.LessOrEqual(heavy.Gain, 1f); Assert.GreaterOrEqual(light.Gain, 0f);
        }

        [Test]
        public void CollisionImpact_HasThresholdAndCooldown()
        {
            var m = new ImpactAudioModel(4);
            Assert.IsFalse(m.CollisionImpact(m.Config.ImpulseMinNs * 0.5f).Fired);
            var hit = m.CollisionImpact(m.Config.ImpulseFullNs);
            Assert.IsTrue(hit.Fired); Assert.AreEqual(1f, hit.Gain, 1e-5f);
            Assert.IsFalse(m.CollisionImpact(m.Config.ImpulseFullNs).Fired, "cooldown");
            m.Step(false, 0f, m.Config.ImpactCooldownS + 0.01f);
            Assert.IsTrue(m.CollisionImpact(m.Config.ImpulseFullNs).Fired);
        }

        [Test]
        public void HeldImpact_GivesWayToTheCrashEventOfTheSameHit()
        {
            // The real order: collision callback, then the next physics step (this model's step first, then the crash system).
            var m = new ImpactAudioModel(4);
            m.HoldImpact(3000f);
            Assert.IsFalse(m.StepHeldImpact().Fired, "the step in which the crash system decides");
            m.DiscardHeldImpact();
            for (int i = 0; i < 10; i++) Assert.IsFalse(m.StepHeldImpact().Fired, "one hit, one sound");
        }

        [Test]
        public void HeldImpact_WithoutACrash_PlaysTheStrongestOnce()
        {
            var m = new ImpactAudioModel(4);
            m.HoldImpact(m.Config.ImpulseMinNs * 0.5f);
            Assert.IsFalse(m.StepHeldImpact().Fired); Assert.IsFalse(m.StepHeldImpact().Fired, "below the threshold");
            m.HoldImpact(500f); m.HoldImpact(m.Config.ImpulseFullNs); m.HoldImpact(800f);
            Assert.IsFalse(m.StepHeldImpact().Fired);
            var shot = m.StepHeldImpact();
            Assert.IsTrue(shot.Fired); Assert.AreEqual(1f, shot.Gain, 1e-5f);
            Assert.IsFalse(m.StepHeldImpact().Fired);
        }

        [Test]
        public void Scrape_OnlyWhileCrashedAndSliding()
        {
            var m = new ImpactAudioModel(4);
            Assert.AreEqual(0f, m.TargetScrapeGain(false, 30f));
            Assert.AreEqual(0f, m.TargetScrapeGain(true, m.Config.ScrapeMinSpeedMs));
            Assert.Greater(m.TargetScrapeGain(true, m.Config.ScrapeMinSpeedMs + 1f), 0f);
            Assert.AreEqual(m.Config.ScrapeMaxGain, m.TargetScrapeGain(true, 100f), 1e-5f);
            for (int i = 0; i < 300; i++) m.Step(true, 15f, Dt);
            Assert.AreEqual(m.TargetScrapeGain(true, 15f), m.ScrapeGain, 0.01f);
            Assert.Greater(m.ScrapePitch, m.Config.ScrapePitchMin);
            for (int i = 0; i < 300; i++) m.Step(true, 1f, Dt);
            Assert.Less(m.ScrapeGain, 0.01f);
        }

        [Test]
        public void BodyThud_FiresOnSharpVelocityChange_WithCooldowns()
        {
            var m = new ImpactAudioModel(3);
            Assert.IsFalse(m.BodyVelocity(0, 0f, -8f, 0f).Fired, "no previous sample");
            Assert.IsFalse(m.BodyVelocity(0, 0f, -8.5f, 0f).Fired, "small change");
            var thud = m.BodyVelocity(0, 0f, 0f, 0f);
            Assert.IsTrue(thud.Fired);
            Assert.Greater(thud.Gain, 0.5f); Assert.LessOrEqual(thud.Gain, 1f);
            // Same body: cooldown. Another body right after: global cooldown.
            Assert.IsFalse(m.BodyVelocity(0, 0f, -8f, 0f).Fired);
            m.BodyVelocity(1, 0f, -8f, 0f);
            Assert.IsFalse(m.BodyVelocity(1, 0f, 0f, 0f).Fired);
            m.Step(false, 0f, m.Config.ThudGlobalCooldownS + 0.01f);
            Assert.IsFalse(m.BodyVelocity(1, 0f, 0f, 0f).Fired, "no velocity change");
            Assert.IsTrue(m.BodyVelocity(1, 0f, -8f, 0f).Fired, "global cooldown elapsed, body 1 never fired");
            Assert.IsFalse(m.BodyVelocity(7, 0f, 0f, 0f).Fired, "out of range body index is ignored");
        }

        [Test]
        public void ClearBodies_ForgetsPreviousVelocities()
        {
            var m = new ImpactAudioModel(2);
            m.BodyVelocity(0, 0f, -10f, 0f);
            m.ClearBodies();
            Assert.IsFalse(m.BodyVelocity(0, 0f, 0f, 0f).Fired);
        }

        [Test]
        public void Model_StaysBoundedOverRandomUse()
        {
            var m = new ImpactAudioModel(6);
            var rng = new NoiseRng(21);
            for (int i = 0; i < 20000; i++)
            {
                m.Step(rng.Next01() < 0.5f, rng.Range(0f, 40f), rng.Range(0f, 0.05f));
                var r = m.BodyVelocity((int)rng.Range(0f, 6f), rng.Range(-20f, 20f), rng.Range(-20f, 20f), rng.Range(-20f, 20f));
                if (r.Fired) { Assert.GreaterOrEqual(r.Gain, 0f); Assert.LessOrEqual(r.Gain, 1f); Assert.Greater(r.Pitch, 0f); }
                var c = m.CollisionImpact(rng.Range(0f, 10000f));
                if (c.Fired) { Assert.GreaterOrEqual(c.Gain, 0f); Assert.LessOrEqual(c.Gain, 1f); }
                Assert.GreaterOrEqual(m.ScrapeGain, 0f); Assert.LessOrEqual(m.ScrapeGain, m.Config.ScrapeMaxGain + 1e-4f);
            }
        }
    }
}
