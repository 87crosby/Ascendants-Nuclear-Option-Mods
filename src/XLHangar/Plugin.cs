using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace XLHangar
{
    /// <summary>XL Hangar 2: one building, hangar_xl, for aircraft that no hangar of the game holds. The building is put together when the game
    /// starts (Building.cs) from the shapes and surfaces in XLHangar.xlh; the working parts (doors, spawning, damage, repair, capture) are the game's own.</summary>
    [BepInPlugin(Guid, "XL Hangar", "2.0.1")]
    [BepInProcess("NuclearOption.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.nuclearoption.xlhangar", Key = "hangar_xl";      // other mods and saved missions know the hangar by these two
        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> AutoPlace, ReachableRunwayEnd, TurnThrust, OpenHelicopterStarts;
        internal static ConfigEntry<float> MinRunwayLength, OversizeSpan, OversizeHeight;
        Sites sites;

        void Awake()
        {
            Instance = this; Log = Logger;
            AutoPlace = Config.Bind("Placement", "AutoPlace", true, "Put an XL hangar at every large land airbase that has room for one, when a mission starts. Bases that already have one are left alone.");
            MinRunwayLength = Config.Bind("Placement", "MinRunwayLength", 2000f, "Only airbases with a take-off runway of at least this length (metres) get one.");
            OversizeSpan = Config.Bind("Routing", "OversizeSpan", 44f, "Aircraft wider than this (metres) start from the XL hangar when their base has one.");
            OversizeHeight = Config.Bind("Routing", "OversizeHeight", 7.5f, "The same for aircraft taller than this (metres). Aircraft longer than 40 m always do.");
            ReachableRunwayEnd = Config.Bind("Routing", "ReachableRunwayEnd", true, "AI aircraft at an airbase with an XL hangar take off from the runway end the taxiways lead to, if they reach only one.");
            TurnThrust = Config.Bind("Routing", "TurnThrust", true, "Heavy AI aircraft from an XL hangar get more throttle when they almost stop in a taxiway turn.");
            OpenHelicopterStarts = Config.Bind("Routing", "OpenHelicopterStarts", true, "AI helicopters and tiltrotors do not start inside the XL hangar, they need open sky. Players still can.");
            Hall.BeginRead(Path.Combine(Path.GetDirectoryName(Info.Location), "XLHangar.xlh"));
            var harmony = new Harmony(Guid);
            foreach (var type in new[] { typeof(Registration), typeof(OfferedAircraft), typeof(AcceptedAircraft), typeof(HelicopterStarts), typeof(RunwayEnd), typeof(RunwayEndKeep), typeof(TaxiExit), typeof(TaxiThrust), typeof(TaxiTurn), typeof(TakeoffQueue) })
            {
                try { harmony.CreateClassProcessor(type).Patch(); }
                catch (Exception e) { Log.LogError(type.Name + " does not fit this version of the game: " + e); }
            }
            sites = new Sites();
        }

        void Update() => sites?.Tick();

        /// <summary>True for an XL hangar, whoever placed it.</summary>
        internal static bool IsHeavy(Hangar hangar) => hangar && hangar.attachedUnit && hangar.attachedUnit.definition && hangar.attachedUnit.definition.jsonKey == Key;
    }
}
