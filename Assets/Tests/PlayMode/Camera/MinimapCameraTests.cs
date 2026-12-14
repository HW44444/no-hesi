using System.Collections;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>Minimap camera: render texture created in code, Minimap-layer-only culling, heading rotation and marker upkeep.</summary>
    public class MinimapCameraTests
    {
        GameObject ground;
        MotorcycleController bike;
        ScriptedInputSource input;
        GameObject minimapGo;
        MinimapCamera minimap;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            ground = BikeTestRig.CreateFlatGround(2000f);
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            var pos = new Vector3(0f, 0.05f, 0f);
            bike = BikeTestRig.CreateBike(new BikeSpec(), pos);
            input = BikeTestRig.AttachScriptedInput(bike);
            bike.ResetTo(pos, Quaternion.Euler(0f, 90f, 0f), 10f);     // heading east
            minimapGo = new GameObject("TestMinimap");
            minimap = minimapGo.AddComponent<MinimapCamera>();
        }

        [TearDown]
        public void TearDown()
        {
            if (minimap != null && minimap.Markers != null) BikeTestRig.Destroy(minimap.Markers.gameObject);
            BikeTestRig.Destroy(minimapGo);
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator RendersMinimapLayerOnly_IntoA256Texture_AndRotatesWithHeading()
        {
            Assert.IsNotNull(minimap.Texture);
            Assert.AreEqual(256, minimap.Texture.width);
            Assert.AreEqual(256, minimap.Texture.height);
            Assert.IsTrue(minimap.Texture.IsCreated());
            Assert.AreEqual(1 << Layers.Minimap, minimap.Camera.cullingMask);
            Assert.IsTrue(minimap.Camera.orthographic);
            Assert.AreEqual(minimap.Texture, minimap.Camera.targetTexture);

            for (int i = 0; i < 90; i++) { input.Next = new RiderInput { Throttle = 0.3f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; yield return null; }
            Assert.IsTrue(minimap.HasPlayer);
            Assert.AreEqual(90f, minimap.HeadingDeg, 15f, "map heading follows the bike (east)");
            Assert.Greater(minimapGo.transform.position.y, bike.Transform.position.y + 100f, "looks down from above");
            var down = minimapGo.transform.forward;
            Assert.Less(down.y, -0.99f, "camera points straight down");
            var up = minimapGo.transform.up; up.y = 0f;
            Assert.Greater(Vector3.Dot(up.normalized, Vector3.right), 0.9f, "forward (east) is up on the map");

            var markers = minimap.Markers;
            Assert.IsNotNull(markers);
            Assert.IsTrue(markers.PlayerMarker.gameObject.activeSelf);
            Assert.AreEqual(Layers.Minimap, markers.PlayerMarker.gameObject.layer);
            Assert.Less(Vector3.Distance(new Vector3(markers.PlayerMarker.position.x, 0f, markers.PlayerMarker.position.z), new Vector3(bike.Transform.position.x, 0f, bike.Transform.position.z)), 0.5f);
            Assert.AreEqual(0, markers.ActiveTrafficMarkers, "no traffic manager in this scene");
        }

        [UnityTest]
        public IEnumerator PoliceMarkers_FollowPoliceLayerBodies()
        {
            var police = GameObject.CreatePrimitive(PrimitiveType.Cube);
            police.name = "FakePolice";
            police.layer = Layers.Police;
            police.transform.position = bike.Transform.position + new Vector3(40f, 1f, 0f);
            var rb = police.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            try
            {
                for (int i = 0; i < 5; i++) yield return null;
                Assert.AreEqual(1, minimap.Markers.ActivePoliceMarkers);
                police.transform.position = bike.Transform.position + new Vector3(2000f, 1f, 0f);
                for (int i = 0; i < 5; i++) yield return null;
                Assert.AreEqual(0, minimap.Markers.ActivePoliceMarkers, "out of the scan radius");
            }
            finally { BikeTestRig.Destroy(police); }
        }
    }
}
