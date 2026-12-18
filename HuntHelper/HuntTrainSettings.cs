using System.Collections.Generic;
using System.Numerics;
using System.Runtime.Serialization;
using Newtonsoft.Json;
namespace HuntHelper;
public class HuntTrainSettings
{
        #region Hunt Train Window
        public Vector2 HuntTrainWindowSize { get; set; } = new Vector2(520, 300);
        public float CompactMonsterColumnWidth { get; set; } = 120f;
        public bool CompactShowLocationColumn { get; set; } = true;
        public bool CompactLayoutMode { get; set; } = true;
        public float CompactLocationColumnWidth { get; set; } = 128f;
        public List<uint> HuntTrainToolbarOrder { get; set; } = new();
        public Vector2 NativeTrainWindowSize { get; set; } = new Vector2(540, 520);
        public bool NativeVersionOrderInitialized { get; set; } = false;
        public Vector2 HuntTrainWindowPos { get; set; } = new Vector2(150, 150);
        public bool HuntTrainShowLastSeen { get; set; } = false;
        public bool HuntTrainUseBorder { get; set; } = false;
        public bool HuntTrainNextOpensMap { get; set; } = false;
        public bool HuntTrainNextTeleportMe { get; set; } = false;
        public bool HuntTrainNextTeleportMeOnCommand { get; set; } = false;

        // Older profiles routed command teleportation exclusively through /hhna.
        // Removing that route must not enable an unexpected teleport on /hhn.
        private bool _legacyCrystalCommandTeleport;
        [JsonProperty("HuntTrainTeleportToAetheryte")]
        private bool LegacyCrystalCommandTeleport { set => _legacyCrystalCommandTeleport = value; }

        [OnDeserialized]
        private void MigrateCommandTeleport(StreamingContext _)
        {
            if (_legacyCrystalCommandTeleport) HuntTrainNextTeleportMeOnCommand = false;
        }

        public bool HuntTrainShowTeleportButtons { get; set; } = true;
        public bool HuntTrainShowFlagInChat { get; set; } = true;
        public bool HuntTrainShowUIDuringIPCImport { get; set; } = true;

        public bool HuntTrainShowMapName { get; set; } = false;
        public bool HuntTrainShowMissingRoster { get; set; } = false;
        public bool STrainLeaderEnabled { get; set; } = false;
        public Dictionary<uint, List<uint>> HuntTrainVersionTabOrders { get; set; } = new();
        public List<uint> HuntTrainWorldTabOrder { get; set; } = new();

        #endregion
    public bool HuntTrainCaptureSonar { get; set; } = true;
    public bool HuntTrainCaptureNest { get; set; } = true;
}
