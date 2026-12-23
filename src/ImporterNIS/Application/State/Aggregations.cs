using S100Framework.Applications.S57.esri;

namespace ImporterNIS.Singletons
{
    internal sealed class BridgeParts
    {
        private static BridgeParts? _instance;

        private readonly Dictionary<string, CulturalFeaturesA> _partsA = [];
        private readonly Dictionary<string, CulturalFeaturesL> _partsL = [];

        internal static void Initialize() {
            _instance = new BridgeParts();
        }

        public static BridgeParts Instance {
            get {
                if (_instance == null)
                    Initialize();
                return _instance!;
            }
        }

        public void Add(string UID, CulturalFeaturesA culturalFeaturesA) {
            this._partsA.Add(UID, culturalFeaturesA);
        }

        public void Add(string UID, CulturalFeaturesL culturalFeaturesL) {
            this._partsL.Add(UID, culturalFeaturesL);
        }

        public CulturalFeaturesA? PartsA(string UID) => this._partsA.ContainsKey(UID) ? this._partsA[UID] : null;

        public CulturalFeaturesL? PartsL(string UID) => this._partsL.ContainsKey(UID) ? this._partsL[UID] : null;
    }

    //internal sealed class TrafficSeparationSchemeAggregationParts
    //{
    //    private static TrafficSeparationSchemeAggregationParts? _instance;

    //    private readonly Dictionary<string, TracksAndRoutesA> _parts = [];

    //    internal static void Initialize() {
    //        _instance = new TrafficSeparationSchemeAggregationParts();
    //    }

    //    public static TrafficSeparationSchemeAggregationParts Instance {
    //        get {
    //            if (_instance == null)
    //                Initialize();
    //            return _instance!;
    //        }
    //    }

    //    public void Add(string UID, TracksAndRoutesA culturalFeaturesA) {
    //        this._parts.Add(UID, culturalFeaturesA);
    //    }

    //    public TracksAndRoutesA? Parts(string UID) => this._parts.ContainsKey(UID) ? this._parts[UID] : null;
    //}
}