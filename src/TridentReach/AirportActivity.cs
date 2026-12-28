using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class AirportActivity
    {
        private const string Group = "Trident_AirportActivity";
        private static readonly string[] Ports = {"Southwatch","Crosswind","Northreach"};

        internal static void Build(Transform map)
        {
            if (map.Find(Group)) return;
            var precincts = new Transform[Ports.Length];
            for (int i=0;i<Ports.Length;i++)
            {
                precincts[i]=map.Find(Ports[i]+" International_OriginalAirportPrecinct");
                if (!precincts[i]) return;
            }
            using (var stream=typeof(AirportActivity).Assembly.GetManifestResourceStream("TridentReach.AirportActivity"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRACTI01")
                    throw new InvalidDataException("Unexpected Trident airport transport artwork");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing airport transit shader");
                var mat=SceneryGeometry.ReadFinish(input,shader,"Terminal transit and wayfinding",true);
                var lights=SceneryGeometry.ReadLighting(input,"Passenger information and windows");
                mat.GetTexture("_BaseMap").mipMapBias=-.65f;
                lights.mipMapBias=-.65f;
                mat.SetTexture("_EmissionMap",lights);
                mat.SetColor("_EmissionColor",new Color(.57f,.54f,.48f,1f));
                mat.EnableKeyword("_EMISSION");
                var palette=new[]{mat};
                var root=new GameObject(Group).transform;
                root.SetParent(map,false);
                for (int i=0;i<Ports.Length;i++)
                {
                    var court=new GameObject(Ports[i]+" forecourt").transform;
                    court.SetParent(root,false);
                    court.localPosition=precincts[i].localPosition;
                    for (int j=0;j<4;j++)
                        ReadSite(input,court,palette,"Transfer station "+"ABCD"[j],.27f,.014f);
                    ReadSite(input,court,palette,"Arrivals plaza",.067f,.004f);
                    var sign=new GameObject("Terminal and parking entrance signs");
                    sign.transform.SetParent(court,false);
                    sign.transform.localPosition=new Vector3(-2470,0,0);
                    var signRenderer=new SceneryGeometry(input,1).Render(sign,palette);
                    signRenderer.shadowCastingMode=ShadowCastingMode.Off;
                    sign.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                    var gate=sign.AddComponent<LODGroup>();
                    gate.SetLODs(new[]{new LOD(.009f,new Renderer[]{signRenderer})});
                    gate.RecalculateBounds();
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Unread airport artwork");
                Debug.Log("[Trident Reach] Fitted 12 transfer stations, three arrivals plazas and three airport entrance gantries.");
            }
        }

        private static void ReadSite(BinaryReader input,Transform court,Material[] palette,string name,float near,float far)
        {
            var site=new GameObject(name) {layer=PhysicsLayers.Statics};
            site.transform.SetParent(court,false);
            site.transform.localPosition=new Vector3(input.ReadSingle(),0,input.ReadSingle());
            var levels=new LOD[2];
            for (int i=0;i<2;i++)
            {
                var part=new GameObject(i==0 ? "Passenger facilities" : "Transfer silhouette");
                part.transform.SetParent(site.transform,false);
                var renderer=new SceneryGeometry(input,1).Render(part,palette);
                if(i==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                part.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                levels[i]=new LOD(i==0 ? near : far,new Renderer[]{renderer});
            }
            var lod=site.AddComponent<LODGroup>();
            lod.SetLODs(levels);
            lod.RecalculateBounds();
            var structure=new SceneryGeometry(input,1);
            var shell=new Mesh { name=name+" structure" };
            shell.SetVertices(structure.Points);
            shell.SetTriangles(structure.Triangles[0],0);
            site.AddComponent<MeshCollider>().sharedMesh=shell;
        }
    }
}
