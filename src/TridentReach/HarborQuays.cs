using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class HarborQuays
    {
        internal const string PavedAreas = "Trident paved harbor basins";
        private static readonly string[] Names =
        {
            "Harbor_warehouse_west", "Harbor_warehouse_east", "Harbor_office"
        };

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            var landmarks = map.Find("Trident_MapLandmarks");
            if (!landmarks || map.Find(PavedAreas)) return;
            var sites = new Transform[9];
            var foundations = new BoxCollider[9,3];
            for (int i=0; i<sites.Length; i++)
            {
                var site = landmarks.Find("harbor-0"+(i+1)+"_harbor");
                if (!site) return;
                sites[i] = site;
                for (int j=0; j<Names.Length; j++)
                {
                    var building = site.Find(TridentBuildings.Marker+Names[j]);
                    var footing = building ? building.Find(Names[j]+"_foundation") : null;
                    if (!footing) return;
                    foundations[i,j] = footing.GetComponent<BoxCollider>();
                    if (!foundations[i,j]) return;
                }
            }
            using (var stream=typeof(HarborQuays).Assembly.GetManifestResourceStream("TridentReach.HarborQuays"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRQUAY03")
                    throw new InvalidDataException("Unexpected Trident quayside material or mesh version");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing quayside shader");
                var mat = SceneryGeometry.ReadFinish(input,shader,"Quayside brick, glass, enamel and sheet metal",true);
                mat.SetTexture("_EmissionMap",SceneryGeometry.ReadLighting(input,"Quayside windows, lamps and signs"));
                mat.SetColor("_EmissionColor",new Color(.39f,.37f,.34f,1f));
                mat.EnableKeyword("_EMISSION");
                mat.GetTexture("_BaseMap").mipMapBias=-.65f;
                mat.GetTexture("_EmissionMap").mipMapBias=-.65f;
                var palette = new[]{mat};
                var pavement = new GameObject(PavedAreas).transform;
                pavement.SetParent(map,false);
                for (int i=0; i<sites.Length; i++)
                {
                    for (int j=0; j<Names.Length; j++)
                        Refit(input,foundations[i,j],palette,hulls);
                    var cargo = new GameObject("Quayside freight").transform;
                    cargo.SetParent(sites[i],false);
                    ReadLevels(input,cargo,palette,0f,.23f,.025f);
                    var blocker = new GameObject(sites[i].name+" freight apron");
                    blocker.transform.SetParent(sites[i],false);
                    blocker.transform.SetParent(pavement,true);
                    var surface = new SceneryGeometry(input,1);
                    var mesh = new Mesh { name="Harbor paving footprint" };
                    mesh.SetVertices(surface.Points);
                    mesh.SetTriangles(surface.Triangles[0],0);
                    blocker.AddComponent<MeshFilter>().sharedMesh = mesh;
                    blocker.AddComponent<MeshRenderer>().enabled = false;
                    var slope = new SceneryGeometry(input,1);
                    var ramp = new GameObject("Freight transfer slope") {layer=PhysicsLayers.Statics};
                    ramp.transform.SetParent(sites[i],false);
                    var rampMesh = new Mesh {name="Graded loading apron"};
                    rampMesh.SetVertices(slope.Points);
                    rampMesh.SetTriangles(slope.Triangles[0],0);
                    ramp.AddComponent<MeshCollider>().sharedMesh = rampMesh;
                    ReadCranePair(input,sites[i],palette);
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread harbor mesh data");
                Debug.Log("[Trident Reach] Fitted 18 cargo halls and 9 port offices to their existing harbor owners, plus nine freight aprons and eighteen dock cranes.");
            }
        }

        private static void ReadCranePair(BinaryReader input, Transform site, Material[] palette)
        {
            // Two identically named owners per site. Each trim layer must disappear
            // with its own crane. Both renderers share the same pair of mesh assets.
            GameObject prototype = null;
            int fitted = 0;
            foreach (Transform owner in site)
            {
                if (owner.name!=TridentBuildings.Marker+"Dock_crane") continue;
                var mount = owner.Find("Dock_crane_base");
                if (!mount) throw new InvalidDataException("Missing crane footing at "+site.name);
                var box = mount.GetComponent<BoxCollider>();
                var trim = prototype ? UnityEngine.Object.Instantiate(prototype) : new GameObject("Dock crane fittings");
                trim.name = "Dock crane fittings";
                trim.transform.SetParent(owner,false);
                trim.transform.localRotation = mount.localRotation;
                trim.transform.localPosition = mount.localPosition + box.center - Vector3.up*box.size.y*.5f;
                if (!prototype)
                {
                    ReadLevels(input,trim.transform,palette,0f,.051f,.0035f);
                    prototype = trim;
                }
                fitted++;
            }
            if (fitted!=2) throw new InvalidDataException("Expected two dock cranes at "+site.name);
        }

        private static void Refit(BinaryReader input, BoxCollider footing, Material[] palette, Dictionary<Transform,BuildingHull> hulls)
        {
            var owner = footing.transform.parent;
            foreach (var renderer in owner.GetComponentsInChildren<MeshRenderer>(true))
            {
                renderer.forceRenderingOff = true;
                renderer.gameObject.SetActive(false);
            }
            var fit = new GameObject("Quayside architecture").transform;
            fit.SetParent(owner,false);
            fit.localRotation = footing.transform.localRotation;
            fit.localPosition = footing.transform.localPosition + fit.localRotation*(footing.center+Vector3.up*(footing.size.y*.5f));
            ReadLevels(input,fit,palette,footing.size.y,.083f,.0028f);
            var shell = Geometry(input,footing.size.y);
            var corners = shell.Points.ToArray();
            for (int j=0; j<corners.Length; j++) corners[j] = fit.localPosition+fit.localRotation*corners[j];
            hulls.Add(owner,new BuildingHull
            {
                Vertices=corners, Indices=shell.Triangles[0].ToArray(), ReplacesAuthoredBoxes=true
            });
        }

        private static SceneryGeometry Geometry(BinaryReader input, float depth)
        {
            var geometry = new SceneryGeometry(input,1);
            // Each owner has a measured foundation. Only its buried lower edge needs rescaling.
            if (depth<=0) return geometry;
            for (int i=0; i<geometry.Points.Count; i++)
            {
                Vector3 p = geometry.Points[i];
                if (p.y<0) geometry.Points[i] = new Vector3(p.x,p.y*depth,p.z);
            }
            return geometry;
        }

        private static void ReadLevels(BinaryReader input, Transform parent, Material[] palette, float depth, float near, float far)
        {
            var levels = new LOD[2];
            for (int k=0; k<2; k++)
            {
                var part = new GameObject(k==0 ? "Quayside detail" : "Quayside silhouette");
                part.transform.SetParent(parent,false);
                var renderer = Geometry(input,depth).Render(part,palette);
                if (k==1) renderer.shadowCastingMode = ShadowCastingMode.Off;
                part.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                levels[k] = new LOD(k==0 ? near : far,new[]{(Renderer)renderer});
            }
            var group = parent.gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }
    }

    [HarmonyPatch]
    internal static class HarborPavement
    {
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0,Transform __1)
        {
            var root = __1.Find(HarborQuays.PavedAreas);
            if (!root) return;
            foreach (var area in root.GetComponentsInChildren<MeshRenderer>(true))
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(area,TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
        }
    }
}
