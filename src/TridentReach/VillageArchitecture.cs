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
    internal static class VillageArchitecture
    {
        private static readonly string[] Sites={"village-05_village","village-07_village","village-09_village"};
        internal const string CivicPlinths="Trident village civic plinths";

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            var landmarks=map.Find("Trident_MapLandmarks");
            if (!landmarks) return;
            var owners=new Transform[Sites.Length,11];
            var plinths=new BoxCollider[Sites.Length,11];
            for (int s=0;s<Sites.Length;s++)
            {
                var village=landmarks.Find(Sites[s]);
                if (!village) return;
                for (int i=0;i<11;i++)
                {
                    string bare=i==10 ? "Village_workshop" : "Village_house_"+i;
                    var owner=village.Find(TridentBuildings.Marker+bare);
                    var foundation=owner ? owner.Find(bare+"_foundation") : null;
                    var box=foundation ? foundation.GetComponent<BoxCollider>() : null;
                    if (!box || owner.Find("Village architecture")) return;
                    owners[s,i]=owner;
                    plinths[s,i]=box;
                }
            }
            using (var stream=typeof(VillageArchitecture).Assembly.GetManifestResourceStream("TridentReach.VillageArchitecture"))
            using (var reader=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRVILL02")
                    throw new InvalidDataException("Unexpected village architecture");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing URP Lit village shader");
                var mat=SceneryGeometry.ReadFinish(reader,shader,"Outer island village materials",true);
                var glow=SceneryGeometry.ReadLighting(reader,"Village windows and signs");
                mat.SetTexture("_EmissionMap",glow);
                mat.SetColor("_EmissionColor",new Color(.32f,.32f,.32f,1));
                mat.EnableKeyword("_EMISSION");
                var palette=new[]{mat};
                var grass=new GameObject(CivicPlinths).transform;
                grass.SetParent(map,false);
                for (int s=0;s<Sites.Length;s++) for (int i=0;i<11;i++)
                {
                    var footing=plinths[s,i];var owner=owners[s,i];
                    float width=reader.ReadSingle(),depth=reader.ReadSingle();
                    if (Mathf.Abs(footing.size.x-width)>.03f || Mathf.Abs(footing.size.z-depth)>.03f)
                        throw new InvalidDataException("Unexpected village lot size at "+owner.name);
                    foreach(var original in owner.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        original.forceRenderingOff=true;
                        original.gameObject.SetActive(false);
                    }
                    var fit=new GameObject("Village architecture").transform;
                    fit.SetParent(owner,false);
                    fit.localPosition=footing.transform.localPosition+footing.transform.localRotation*
                        (footing.center+Vector3.up*(footing.size.y*.5f));
                    fit.localRotation=footing.transform.localRotation;
                    if (i==10) ExcludeGrass(grass,fit,width,depth);
                    var levels=new LOD[2];
                    for (int j=0;j<levels.Length;j++)
                    {
                        var child=new GameObject(j==0?"Village building detail":"Village building silhouette");
                        child.transform.SetParent(fit,false);
                        var renderer=new SceneryGeometry(reader,1).Render(child,palette);
                        if(j==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                        child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[j]=new LOD(j==0?.075f:.0027f,new[]{(Renderer)renderer});
                    }
                    var lod=fit.gameObject.AddComponent<LODGroup>();
                    lod.SetLODs(levels);lod.RecalculateBounds();
                    var shell=new SceneryGeometry(reader,1);
                    var vertices=shell.Points.ToArray();
                    for (int k=0;k<vertices.Length;k++) vertices[k]=fit.localPosition+fit.localRotation*vertices[k];
                    hulls.Add(owner,new BuildingHull{Vertices=vertices,Indices=shell.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true});
                }
                foreach (string site in Sites)
                {
                    var yard=new GameObject("Village gardens").transform;
                    yard.SetParent(landmarks.Find(site),false);
                    var levels=new LOD[2];
                    for (int j=0;j<2;j++)
                    {
                        var child=new GameObject(j==0?"Garden detail":"Garden silhouette");
                        child.transform.SetParent(yard,false);
                        var renderer=new SceneryGeometry(reader,1).Render(child,palette);
                        if(j==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                        child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[j]=new LOD(j==0?.22f:.035f,new[]{(Renderer)renderer});
                    }
                    var lod=yard.gameObject.AddComponent<LODGroup>();
                    lod.SetLODs(levels);lod.RecalculateBounds();
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread village architecture");
                Debug.Log("[Trident Reach] Fitted 30 island cottages, Kestrel Post Hall, Shoal Boatworks and the Sentinel Inn to their native village owners, with 30 roadside gardens and workyards.");
            }
        }

        private static void ExcludeGrass(Transform root,Transform floor,float width,float depth)
        {
            // The native vegetation baker draws this rectangle in the plane of the original foundation.
            // Keep the planted plots, sidewalks and gravel outside the plinth exposed to terrain scatter.
            var node=new GameObject(floor.parent.parent.name+" civic footprint").transform;
            node.SetParent(root,false);
            node.localPosition=root.InverseTransformPoint(floor.position);
            node.localRotation=Quaternion.Inverse(root.rotation)*floor.rotation;
            float x=width*.5f,z=depth*.5f;
            var mesh=new Mesh {name="Village civic foundation footprint"};
            mesh.vertices=new[]{new Vector3(-x,0,-z),new Vector3(-x,0,z),
                                new Vector3(x,0,z),new Vector3(x,0,-z)};
            mesh.triangles=new[]{0,1,2,0,2,3};
            mesh.RecalculateBounds();
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            node.gameObject.AddComponent<MeshRenderer>().enabled=false;
        }


    }

    [HarmonyPatch]
    internal static class LandmarkGrassExclusions
    {
        private static MethodBase TargetMethod()=>AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0,Transform __1)
        {
            Register(__0,__1.Find(VillageArchitecture.CivicPlinths),"village civic plinth");
            Register(__0,__1.Find(RoadsideStops.Pavement),"roadside pavement");
            Register(__0,__1.Find(Settlements.Pavement),"village and lookout pavement");
        }

        private static void Register(TerrainHeightMap terrain,Transform plinths,string label)
        {
            if (!plinths) return;
            var shapes=plinths.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var shape in shapes)
                terrain.RegisterObject(new TerrainHeightMap.RenderFilter(shape,TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
            Debug.Log("[Trident Reach] Registered "+shapes.Length+" "+label+" grass exclusions.");
        }
    }
}
