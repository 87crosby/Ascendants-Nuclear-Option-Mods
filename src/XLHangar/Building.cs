using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Mirage;
using NuclearOption.Effects;
using UnityEngine;
using Object = UnityEngine.Object;

namespace XLHangar
{
    /// <summary>Adds the building to the game's encyclopedia before it is indexed, so that it is known in missions, in the editor and over the network.</summary>
    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
    internal static class Registration
    {
        static void Prefix(Encyclopedia __instance)
        {
            try
            {
                if (__instance.buildings.Any(b => b && b.jsonKey == Plugin.Key))
                {
                    if (!Hall.Definition) Plugin.Log.LogError("Another file already brings a building called " + Plugin.Key + ". Delete XLHangar.nobp of version 1 from the plugins folder.");
                    return;
                }
                __instance.buildings.Add(Hall.Definition ? Hall.Definition : Hall.Make(__instance));
                Plugin.Log.LogInfo("XL Aircraft Hangar registered");
            }
            catch (Exception e) { Plugin.Log.LogError("The XL hangar could not be built: " + e); }
        }
    }

    /// <summary>Builds the hangar once per game start. It starts as a copy of the game's own large hangar, which brings the components the game expects
    /// (network identity, building, hangar, damage). Everything that can be seen or touched is then replaced by the parts from XLHangar.xlh.</summary>
    internal static class Hall
    {
        const string Donor = "hangar_large1";
        const int NetworkKey = 0x584C4832;
        const float Floor = .10f, LeafWidth = 15.4f, LeafHeight = 31.75f, LeafDepth = .42f, Pocket = 69f;
        static readonly float[] Rails = { 56.95f, 57.65f, 58.35f, 59.05f };
        internal static BuildingDefinition Definition;
        static Task<Shapes> reading;

        internal static void BeginRead(string path) => reading = Task.Run(() => Shapes.Read(path));

        static AccessTools.FieldRef<Hangar, T> Of<T>(string name) => AccessTools.FieldRefAccess<Hangar, T>(name);

        internal static BuildingDefinition Make(Encyclopedia encyclopedia)
        {
            var shapes = reading.GetAwaiter().GetResult();
            var stock = encyclopedia.buildings.First(b => b && b.jsonKey == Donor);
            if (encyclopedia.buildings.Any(b => b && b.unitPrefab && b.unitPrefab.TryGetComponent<NetworkIdentity>(out var id) && id.PrefabHash == NetworkKey)) throw new InvalidOperationException("network key in use");
            var shelf = new GameObject("XLHangar parts"); shelf.SetActive(false); Object.DontDestroyOnLoad(shelf);
            try { Definition = Assemble(shapes, stock, shelf.transform); return Definition; }
            catch { Object.Destroy(shelf); throw; }
        }

        static BuildingDefinition Assemble(Shapes shapes, BuildingDefinition stock, Transform shelf)
        {
            var root = Object.Instantiate(stock.unitPrefab, shelf, false); root.name = Plugin.Key;
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); root.GetComponent<NetworkIdentity>().PrefabHash = NetworkKey;
            var hangar = root.GetComponent<Hangar>(); var building = root.GetComponent<Building>();

            // what is taken over from the donor: one door, one lamp, the glowing materials
            var stockDoors = Of<HangarDoor[]>("doors")(hangar); var stockLights = Of<HangarLighting[]>("lights")(hangar);
            var doorSample = stockDoors[0].transform.GetComponentInChildren<UnitPart>(true).gameObject; var lampSample = stockLights.First(l => l.light).light.gameObject;
            var glow = stockLights.First(l => l.lightRenderer && l.onlyAtNight).lightRenderer.sharedMaterial;
            var beaconSample = stockLights.First(l => l.lightRenderer && !l.onlyAtNight).lightRenderer.gameObject;
            var lit = doorSample.GetComponent<MeshRenderer>().sharedMaterial;
            var old = new List<GameObject>(); foreach (Transform child in root.transform) old.Add(child.gameObject);

            var surfaces = new[] { shapes.Surface(lit, "cladding", new Color(.93f, .95f, .95f)), shapes.Surface(lit, "roof", Color.white), shapes.Surface(lit, "concrete", Color.white), shapes.Surface(lit, "sheet", Color.white), glow };
            var doorSkin = new Material(surfaces[0]) { name = "XLHangar_door" }; doorSkin.SetColor("_BaseColor", new Color(.60f, .72f, .84f));
            Material[] For(string part) => shapes[part].Surface.Select(i => surfaces[i]).ToArray();

            // the hall itself
            var hall = root.GetComponent<MeshRenderer>(); root.GetComponent<MeshFilter>().sharedMesh = shapes.Mesh("far"); hall.sharedMaterials = For("far");
            root.GetComponent<MeshCollider>().sharedMesh = shapes.Mesh("collision", keep: true);
            MeshRenderer Add(string part, int layer, Material[] materials, Color32? paint = null)
            {
                var o = new GameObject(part) { layer = layer }; o.transform.SetParent(root.transform, false);
                o.AddComponent<MeshFilter>().sharedMesh = shapes.Mesh(part, paint: paint); var r = o.AddComponent<MeshRenderer>(); r.sharedMaterials = materials;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; return r;
            }
            var near = Add("near", PhysicsLayers.Statics, For("near")); var lamps = Add("lamps", PhysicsLayers.CockpitAndExternal, For("lamps"));

            // eight door leaves, four to each side; the innermost runs on the rearmost rail and goes the longest way
            var leafMesh = shapes.Mesh("leaf"); var leafMaterials = shapes["leaf"].Surface.Select(i => i == 0 ? doorSkin : surfaces[i]).ToArray();
            var doors = new List<HangarDoor>(); var leaves = new List<Renderer>();
            foreach (int side in new[] { 1, -1 })
                for (int i = 0; i < Rails.Length; i++)
                {
                    var rail = new GameObject("rail" + (side > 0 ? "R" : "L") + (i + 1)) { layer = PhysicsLayers.Statics }; rail.transform.SetParent(root.transform, false);
                    var leaf = Object.Instantiate(doorSample, rail.transform, false); leaf.name = "leaf"; for (int c = leaf.transform.childCount - 1; c >= 0; c--) Object.DestroyImmediate(leaf.transform.GetChild(c).gameObject);
                    float shut = 15f * i + 7.5f;                                                   // as in the game's hangar the rail moves and the leaf hangs in it
                    leaf.transform.SetLocalPositionAndRotation(new Vector3(side * shut, Floor + .08f + LeafHeight / 2f, Rails[i]), Quaternion.identity); leaf.transform.localScale = Vector3.one;
                    leaf.GetComponent<MeshFilter>().sharedMesh = leafMesh; var skin = leaf.GetComponent<MeshRenderer>(); skin.sharedMaterials = leafMaterials; leaves.Add(skin);
                    var box = leaf.GetComponent<BoxCollider>(); box.center = Vector3.zero; box.size = new Vector3(LeafWidth, LeafHeight, LeafDepth);
                    doors.Add(new HangarDoor { transform = rail.transform, openPos = new Vector3(side * (Pocket - shut), 0f, 0f), openAngle = Vector3.zero });
                }

            // light: six lamps in the hall and two over the apron at night, beacons on the jambs while the doors move
            var lights = new List<HangarLighting> { new HangarLighting { lightRenderer = lamps, onlyAtNight = true } };
            void Lamp(Vector3 at, Vector3 aim, float strength, float range, float angle)
            {
                var o = Object.Instantiate(lampSample, root.transform, false); o.name = "lamp"; o.transform.SetLocalPositionAndRotation(at, Quaternion.LookRotation(aim, Mathf.Abs(aim.y) > .9f ? Vector3.forward : Vector3.up));
                var l = o.GetComponent<Light>(); l.type = LightType.Spot; l.intensity = strength; l.range = range; l.spotAngle = angle; l.innerSpotAngle = angle * .6f; l.shadows = LightShadows.None; l.enabled = false;
                lights.Add(new HangarLighting { light = l, onlyAtNight = true });
            }
            foreach (int x in new[] { -34, 34 }) foreach (int z in new[] { -40, 0, 40 }) Lamp(new Vector3(x, 33.5f, z), Vector3.down, 420f, 80f, 150f);
            foreach (int x in new[] { -64, 64 }) Lamp(new Vector3(x, 33.6f, 61.6f), new Vector3(-Mathf.Sign(x) * .45f, -.75f, .75f), 700f, 120f, 120f);
            var beacons = Object.Instantiate(beaconSample, root.transform, false); beacons.name = "beacons"; beacons.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            beacons.GetComponent<MeshFilter>().sharedMesh = shapes.Mesh("beacons", paint: new Color32(255, 150, 20, 255));
            lights.Add(new HangarLighting { lightRenderer = beacons.GetComponent<MeshRenderer>(), onlyAtNight = false });

            var start = new GameObject("start") { layer = PhysicsLayers.Statics }.transform; start.SetParent(root.transform, false); start.localPosition = new Vector3(0f, Floor, 0f);
            Of<HangarDoor[]>("doors")(hangar) = doors.ToArray(); Of<HangarLighting[]>("lights")(hangar) = lights.ToArray(); Of<Transform>("spawnTransform")(hangar) = start;
            Of<float>("doorSpeed")(hangar) = .1f; Of<float>("priority")(hangar) = -1f;          // the other hangars are asked first
            Of<float>("clearDistance")(hangar) = 118f;                                          // the doors stay open until the tail of the longest aircraft is out
            foreach (var o in old) Object.DestroyImmediate(o);
            root.AddComponent<Clearing>();

            var detail = root.GetComponent<LODGroup>(); var body = leaves.Prepend(hall).ToArray();
            detail.SetLODs(new[] { new LOD(.11f, body.Concat(new Renderer[] { near, lamps, beacons.GetComponent<MeshRenderer>() }).ToArray()), new LOD(.007f, body) }); detail.RecalculateBounds();
            if (root.TryGetComponent<TerrainHeightMapBlocker>(out var grass)) grass.Renderers = new List<TerrainHeightMap.RenderFilter> { new TerrainHeightMap.RenderFilter(hall) };
            var wreck = AccessTools.FieldRefAccess<Building, GameObject>("wreckage");
            if (wreck(building)) { var ruin = Object.Instantiate(wreck(building), shelf, false); ruin.name = "XLHangar_ruin"; ruin.transform.localScale = Vector3.Scale(ruin.transform.localScale, new Vector3(1.22f, 1.5f, 1.5f)); wreck(building) = ruin; }

            var d = Object.Instantiate(stock); d.name = d.jsonKey = Plugin.Key; d.unitName = "XL Aircraft Hangar"; d.unitPrefab = root;
            d.description = "Arched hall for the largest aircraft. The door is 120 m wide and 32 m high, eight leaves slide into the walls beside it. Takes aircraft up to 110 m span, 100 m length and 28 m height, one at a time.";
            d.width = 157f; d.length = 121f; d.height = 49f; d.value = stock.value * 2f; d.dontAutomaticallyAddToEncyclopedia = false; d.ShowInEncyclopedia = true; ((Unit)building).definition = d;
            return d;
        }
    }
}
