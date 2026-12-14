using System;

namespace NoHesi.Core
{
    public enum CameraMode { ThirdPerson, FirstPerson }
    public enum GraphicsTier { Low, Medium, High }

    /// <summary>Player preferences; persisted inside SaveData.</summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        public SpeedUnit speedUnit = SpeedUnit.Kmh;
        public CameraMode cameraMode = CameraMode.ThirdPerson;
        public GraphicsTier graphicsTier = GraphicsTier.Medium;
        public float masterVolume = 0.8f;
        public float engineVolume = 0.9f;
        public float musicVolume = 0.5f;
        public float steerSensitivity = 1f;
        public bool wheelieAssist = false;
        public bool invertRiderWeight = false;
        public bool motionBlur = true;
        public bool showMinimap = true;
        public bool vsync = true;
        public int targetFrameRate = 60;
    }
}
