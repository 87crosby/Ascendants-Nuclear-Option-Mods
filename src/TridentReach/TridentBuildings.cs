using System;
using System.Collections.Generic;
using System.Reflection;
using CustomMaps;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TridentReach.Runtime
{
    // Build the same networked building sets used by Archipelago while the
    // prefab is inactive. Their indices must match on the host and every client.
    [HarmonyPatch]
    internal static class TridentBuildings
    {
        private const int BuildingsPerSet = 96;
        internal const string CityRoot = "Cities";
        internal const string Marker = "TridentBuilding_";
        private static readonly FieldInfo Wreck = AccessTools.Field(typeof(MapBuilding), "destroyedPrefab");
        private static readonly FieldInfo Armor = AccessTools.Field(typeof(MapBuilding), "armorProperties");
        private static readonly FieldInfo Parts = AccessTools.Field(typeof(MapBuilding), "movingParts");
        private static readonly FieldInfo Radius = AccessTools.Field(typeof(MapBuilding), "radius");
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private sealed class Donor
        {
            internal MapBuilding Building;
            internal Bounds Bounds;
            internal GameObject Debris;
        }

        private sealed class Sets
        {
            private readonly Dictionary<Transform, Transform> last = new Dictionary<Transform, Transform>();
            private int next;
            // The airports come first, so set names keep the numbers they had in earlier releases.
            internal Sets(int airports) { next = airports; }

            internal Transform For(Transform container)
            {
                if (!last.TryGetValue(container, out var set) || set.childCount >= BuildingsPerSet)
                {
                    var go = new GameObject("TridentBuildingSet_" + next++);
                    set = go.transform;
                    set.SetParent(container, false);
                    go.AddComponent<NetworkIdentity>();
                    go.AddComponent<MapBuildingSet>();
                    last[container] = set;
                }
                return set;
            }
        }

        private static void Postfix(object __0, MapSettings __result)
        {
            if (__result == null) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(), "Manifest").GetValue(__0);
            if (manifest.MapId != "tridentreach" || __result.transform.Find(CityRoot) != null) return;
            // The new bundle opts in through authored airport and landmark building roots.
            // Older installed copies must keep their original network object table.
            var targets = new List<Transform>();
            Transform skyline = __result.transform.Find("Trident_OriginalCitySkylines");
            if (!skyline) return;
            var buildingHulls = TerminalArchitecture.Build(__result.transform);
            FarmLandscape.Build(__result.transform,buildingHulls);
            SkylineIdentity.Build(skyline,buildingHulls);
            WesthavenPair.Build(skyline,buildingHulls);
            CityRoofs.Build(__result.transform,buildingHulls);
            CityFrontages.Build(__result.transform);
            var paving = CityFabric.Build(__result.transform);
            Neighborhoods.Build(__result.transform);
            HighlandStrata.Build(__result.transform);
            HeadlandStations.Build(__result.transform,buildingHulls);
            SportsGrounds.Build(skyline,buildingHulls);
            WesthavenTheatres.Build(__result.transform,buildingHulls);
            VillageArchitecture.Build(__result.transform,buildingHulls);
            Settlements.Build(__result.transform,buildingHulls);
            HarborQuays.Build(__result.transform,buildingHulls);
            RoadsideStops.Build(__result.transform,buildingHulls);
            EastportMarkets.Build(__result.transform,buildingHulls);
            AirportParking.Build(__result.transform,buildingHulls);
            AirportActivity.Build(__result.transform);
            RuralScenery.Build(__result.transform,buildingHulls);
            Strands.Build(__result.transform);
            IslandAirfields.Build(__result.transform,buildingHulls);
            // Append the new owners after every existing marker, keeping the
            // pre-existing building sets in their original network order.
            var infill = CityInfill.Build(__result.transform,paving);
            int infillCount = infill?.Count ?? 0;
            foreach (Transform tower in skyline) targets.Add(tower);
            int skylineCount = targets.Count;
            foreach (var t in __result.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(Marker, StringComparison.Ordinal)) targets.Add(t);
            if (targets.Count == skylineCount) return;

            var catalogue = new Donor[CityCatalogue.Entries.Length];
            var choices = new List<Donor>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Since game 0.35 the shipped maps are scenes. Custom Maps 1.5 keeps one inactive copy of each donor.
            var shipped = (MapSettings)AccessTools.Method("CustomMaps.MapFixups:ShippedMap")
                .Invoke(null, new object[]{ CityCatalogue.DonorMap });
            if (!shipped) throw new InvalidOperationException("Archipelago building donors are unavailable");
            foreach (var b in shipped.GetComponentsInChildren<MapBuilding>(true))
            {
                var filter = b.GetComponentInChildren<MeshFilter>(true);
                if (!filter || !filter.sharedMesh) continue;
                string name = filter.sharedMesh.name;
                int type = CityCatalogue.IndexOf(name);
                if (type < 0 && !name.StartsWith("highrise", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(name)) continue;
                var donor = new Donor { Building = b, Bounds = MeshBounds(b.transform), Debris = (GameObject)Wreck.GetValue(b) };
                if (type >= 0) catalogue[type] = donor;
                if (donor.Debris && b.GetArmorProperties() != null) choices.Add(donor);
            }
            if (choices.Count == 0) throw new InvalidOperationException("No stock building with a destruction prefab");
            var getAsset = __0.GetType().GetMethod("Asset").MakeGenericMethod(typeof(TextAsset));
            var asset = (TextAsset)getAsset.Invoke(__0, new object[]{ manifest.CityPlacements });
            var placements = CityData.Read(asset.bytes);
            var sets = new Sets(__result.GetComponentsInChildren<NetworkIdentity>(true).Length);

            var cities = new GameObject(CityRoot);
            cities.transform.SetParent(__result.transform, false);
            var blocks = new BlockCharacter();
            foreach (var p in placements)
            {
                var donor = catalogue[p.Type];
                if (donor == null) throw new InvalidOperationException("Missing native city model " + CityCatalogue.Entries[p.Type].Name);
                var copy = Object.Instantiate(donor.Building, sets.For(cities.transform), false);
                copy.name = CityCatalogue.Entries[p.Type].Name;
                var yaw = Quaternion.Euler(0f, p.Yaw, 0f);
                Vector3 pivot = Vector3.Scale(donor.Bounds.center, copy.transform.localScale);
                copy.transform.localRotation = yaw;
                copy.transform.localPosition = new Vector3(p.X,p.Y,p.Z) - yaw * new Vector3(pivot.x,0f,pivot.z);
                blocks.Fit(copy.transform,donor.Bounds,p.Type,p.X,p.Z);
                // Native donors already carry their exact physical shape and wreck.
                // The loader's tile gate turns the surviving renderers back on near the camera.
                foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
                copy.gameObject.SetActive(true);
            }
            blocks.Finish();
            var templates = new GameObject("TridentRubbleTemplates");
            templates.SetActive(false);
            templates.transform.SetParent(__result.transform, false);
            var wrecks = new Dictionary<string, GameObject>();
            foreach (var target in targets)
            {
                var set = sets.For(target.parent);
                // Set transforms are at the old parent's origin, with unit scale and rotation.
                target.SetParent(set, false);
                buildingHulls.TryGetValue(target,out var roof);
                var bounds = AttachHitShape(target,roof);
                var donor = Nearest(choices, bounds.size);
                var building = target.gameObject.AddComponent<MapBuilding>();
                Parts.SetValue(building, Array.Empty<MapBuilding.MoveablePart>());
                Armor.SetValue(building, donor.Building.GetArmorProperties());
                Radius.SetValue(building, Mathf.Max(bounds.extents.x,bounds.extents.z));
                Wreck.SetValue(building, FitWreck(templates.transform, wrecks, donor, bounds));
            }
            infill?.Combine();
            // Custom Maps numbers every NetworkIdentity of the map in hierarchy order when it makes the
            // scene (MapScenes.AssignSceneIds). This build order is fixed, so host and clients agree.
            Debug.Log("[Trident Reach] Native buildings registered: catalogue=" + placements.Count + ", skyline=" +
                skylineCount + ", airport and landmark structures=" + (targets.Count-skylineCount-infillCount) + ".");
        }

        // Bounds are measured in the same local frame used for placement and debris.
        private static Bounds MeshBounds(Transform root)
        {
            var result = new Bounds(); bool first=true;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh) Include(ref result,ref first,root.worldToLocalMatrix * filter.transform.localToWorldMatrix,filter.sharedMesh.bounds);
            return result;
        }

        // Blast and fire queries deliver damage per collider. Preserve the
        // authored wall shapes, but expose one damage receiver per structure
        // just as the stock models do. A courtyard stays open to a raycast.
        private static readonly int[] BoxFaces = {
            0,2,1, 1,2,3, 4,5,6, 5,7,6, 0,4,2, 2,4,6,
            1,3,5, 3,7,5, 0,1,4, 1,5,4, 2,6,3, 3,6,7
        };

        private static Bounds AttachHitShape(Transform root,BuildingHull roof)
        {
            BoxCollider[] original = root.GetComponentsInChildren<BoxCollider>(true);
            var boxes = roof != null && roof.ReplacesAuthoredBoxes ? Array.Empty<BoxCollider>() : original;
            if (boxes.Length==0 && roof==null) throw new InvalidOperationException("Building has no solid shape: "+root.name);
            root.gameObject.layer=PhysicsLayers.Statics;
            if (roof==null && boxes.Length==1 && boxes[0].transform==root) return new Bounds(boxes[0].center,boxes[0].size);
            int roofStart=boxes.Length*8, roofTriangleStart=boxes.Length*BoxFaces.Length;
            var vertices=new Vector3[roofStart+(roof?.Vertices.Length ?? 0)];
            var triangles=new int[roofTriangleStart+(roof?.Indices.Length ?? 0)];
            for(int b=0;b<boxes.Length;b++)
            {
                var box=boxes[b];
                var local=root.worldToLocalMatrix*box.transform.localToWorldMatrix;
                var bounds=new Bounds(box.center,box.size);
                var min=bounds.min;
                var max=bounds.max;
                for(int i=0;i<8;i++)
                    vertices[b*8+i]=local.MultiplyPoint3x4(new Vector3((i&1)==0?min.x:max.x,(i&2)==0?min.y:max.y,(i&4)==0?min.z:max.z));
                for(int i=0;i<BoxFaces.Length;i++) triangles[b*BoxFaces.Length+i]=b*8+BoxFaces[i];
            }
            if (roof!=null)
            {
                Array.Copy(roof.Vertices,0,vertices,roofStart,roof.Vertices.Length);
                for(int i=0;i<roof.Indices.Length;i++) triangles[roofTriangleStart+i]=roofStart+roof.Indices[i];
            }
            var mesh=new Mesh{name="Trident solid "+root.name,vertices=vertices,triangles=triangles};
            mesh.RecalculateBounds();
            var shape=root.gameObject.AddComponent<MeshCollider>();
            shape.sharedMesh=mesh;
            foreach(var box in original) box.enabled=false;
            return mesh.bounds;
        }

        private static void Include(ref Bounds result,ref bool first,Matrix4x4 local,Bounds b)
        {
            for (int i=0;i<8;i++)
            {
                var v=local.MultiplyPoint3x4(new Vector3((i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z));
                if (first) {result=new Bounds(v,Vector3.zero);first=false;} else result.Encapsulate(v);
            }
        }

        private static Donor Nearest(List<Donor> choices, Vector3 size)
        {
            float best=float.PositiveInfinity; Donor found=null;
            foreach (var donor in choices)
            {
                var v=donor.Bounds.size;
                if (Mathf.Min(v.x,v.y,v.z)<.1f) continue;
                float score=Mathf.Abs(Mathf.Log(size.x/v.x))+Mathf.Abs(Mathf.Log(size.z/v.z))+Mathf.Abs(Mathf.Log(size.y/v.y));
                if (score<best){best=score;found=donor;}
            }
            return found ?? throw new InvalidOperationException("Stock building donor has empty bounds");
        }

        private static GameObject FitWreck(Transform holder,Dictionary<string,GameObject> wrecks,Donor donor,Bounds target)
        {
            // Share nearby sizes. Match width/depth and the base elevation.
            // Keep vertical debris proportions close to the stock collapse.
            var size = donor.Bounds.size;
            Func<float,float> bin = x => Mathf.Max(.05f,Mathf.Round(x*10f)*.1f);
            var scale=new Vector3(bin(target.size.x/size.x),bin(Mathf.Clamp(target.size.y/size.y,.6f,2f)),bin(target.size.z/size.z));
            Vector3 p=target.center-Vector3.Scale(donor.Bounds.center,scale);
            p.y=target.min.y-donor.Bounds.min.y*scale.y;
            p=new Vector3(Mathf.Round(p.x),Mathf.Round(p.y),Mathf.Round(p.z));
            string key=donor.Debris.GetInstanceID()+"/"+scale.ToString("F2")+"/"+p.ToString("F0");
            if (!wrecks.TryGetValue(key,out var result))
            {
                result=Object.Instantiate(donor.Debris,holder,false);
                result.transform.localScale=Vector3.Scale(result.transform.localScale,scale);
                result.transform.localPosition=p+Vector3.Scale(result.transform.localPosition,scale);
                result.name="TridentRubble_"+donor.Debris.name;
                wrecks.Add(key,result);
            }
            return result;
        }
    }

    [HarmonyPatch]
    internal static class TridentCityVisibility
    {
        private static MethodBase TargetMethod()=>AccessTools.Method("CustomMaps.CityBuilder:Populate");
        private static void Prefix(MapSettings __0)
        {
            var city=__0 ? __0.transform.Find(TridentBuildings.CityRoot) : null;
            if (!city || city.childCount==0 || !city.GetChild(0).GetComponent<MapBuildingSet>() ||
                !city.GetChild(0).name.StartsWith("TridentBuildingSet_",StringComparison.Ordinal)) return;
            var gateType=AccessTools.TypeByName("CustomMaps.CityTileGate");
            if (city.GetComponent(gateType) || (bool)AccessTools.PropertyGetter(gateType,"Headless").Invoke(null,null)) return;
            var gate=city.gameObject.AddComponent(gateType);
            var add=AccessTools.Method(gateType,"Add",new[]{typeof(float),typeof(float),typeof(Renderer[]),typeof(bool)});
            foreach (var b in city.GetComponentsInChildren<MapBuilding>(true))
            {
                int type=CityCatalogue.IndexOf(b.name);
                if(type<0) continue;
                var p=city.InverseTransformPoint(b.transform.position);
                add.Invoke(gate,new object[]{p.x,p.z,b.GetComponentsInChildren<Renderer>(true),CityCatalogue.Entries[type].Tier==CityCatalogue.Commercial});
            }
            AccessTools.Method(gateType,"Bind").Invoke(gate,null);
            SceneAircraft.Bind(__0);
        }
    }
}
