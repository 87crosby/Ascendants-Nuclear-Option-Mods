using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class RoadsideStops
    {
        internal const string Pavement="Trident roadside pavement exclusions";
        private static readonly string[] Sites={"service-01_service","service-02_service"};
        private static readonly string[] Buildings={"Roadside_cafe","Service_office"};

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            var landmarks=map.Find("Trident_MapLandmarks");
            if (!landmarks) return;
            var sites=new Transform[2];
            var owners=new Transform[4];
            var plinths=new BoxCollider[4];
            for (int s=0;s<2;s++)
            {
                sites[s]=landmarks.Find(Sites[s]);
                if (!sites[s]) return;
                for (int b=0;b<2;b++)
                {
                    int i=2*s+b;
                    owners[i]=sites[s].Find(TridentBuildings.Marker+Buildings[b]);
                    var foundation=owners[i] ? owners[i].Find(Buildings[b]+"_foundation") : null;
                    if (!foundation || owners[i].Find("Roadside architecture")) return;
                    plinths[i]=foundation.GetComponent<BoxCollider>();
                    if (!plinths[i]) return;
                }
            }
            using (var stream=typeof(RoadsideStops).Assembly.GetManifestResourceStream("TridentReach.RoadsideStops"))
            using (var reader=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRSTOP03") throw new InvalidDataException("Unexpected roadside artwork");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing roadside URP shader");
                var finish=SceneryGeometry.ReadFinish(reader,shader,"Northreach wayside enamel, joinery and lettering",true);
                var glow=SceneryGeometry.ReadLighting(reader,"Northreach windows and enamel signs");
                finish.SetTexture("_EmissionMap",glow);
                finish.SetColor("_EmissionColor",new Color(.21f,.20f,.17f,1));
                finish.EnableKeyword("_EMISSION");
                var palette=new[]{finish};
                for (int i=0;i<4;i++)
                {
                    var owner=owners[i];
                    var footing=plinths[i];
                    foreach (var previous in owner.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        previous.forceRenderingOff=true;
                        previous.gameObject.SetActive(false);
                    }
                    var fit=new GameObject("Roadside architecture").transform;
                    fit.SetParent(owner,false);
                    fit.localRotation=footing.transform.localRotation;
                    fit.localPosition=footing.transform.localPosition+fit.localRotation*(footing.center+Vector3.up*(footing.size.y*.5f));
                    LodPair(reader,fit,palette,footing.size.y,.06f,.0022f);
                    var shell=ReadShape(reader,footing.size.y);
                    var points=shell.Points.ToArray();
                    for(int j=0;j<points.Length;j++) points[j]=fit.localPosition+fit.localRotation*points[j];
                    hulls.Add(owner,new BuildingHull{Vertices=points,Indices=shell.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true});
                }
                var grass=new GameObject(Pavement).transform;
                grass.SetParent(map,false);
                foreach (var site in sites)
                {
                    var yard=new GameObject("Roadside forecourt").transform;
                    yard.SetParent(site,false);
                    LodPair(reader,yard,palette,0,.11f,.006f);
                    // One grass-only mesh per site follows the exact graded asphalt polygon and entrance.
                    var geometry=new SceneryGeometry(reader,1);
                    var blocker=new GameObject(site.name+" pavement");
                    blocker.transform.SetParent(site,false);
                    blocker.transform.SetParent(grass,true);
                    var mesh=new Mesh{name="Roadside paved area"};
                    mesh.SetVertices(geometry.Points);
                    mesh.SetTriangles(geometry.Triangles[0],0);
                    mesh.RecalculateBounds();
                    blocker.AddComponent<MeshFilter>().sharedMesh=mesh;
                    blocker.AddComponent<MeshRenderer>().enabled=false;
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread roadside artwork");
                Debug.Log("[Trident Reach] Fitted four Northreach roadside businesses, two fuel forecourts and their grass exclusions.");
            }
        }

        private static SceneryGeometry ReadShape(BinaryReader reader,float depth)
        {
            var shape=new SceneryGeometry(reader,1);
            if (depth>0)
                for (int i=0;i<shape.Points.Count;i++)
                {
                    var v=shape.Points[i];
                    if (v.y<0) shape.Points[i]=new Vector3(v.x,v.y*depth,v.z);
                }
            return shape;
        }

        private static void LodPair(BinaryReader reader,Transform root,Material[] palette,float foundation,float near,float far)
        {
            var levels=new LOD[2];
            for(int j=0;j<2;j++)
            {
                var child=new GameObject(j==0?"Roadside detail":"Roadside silhouette");
                child.transform.SetParent(root,false);
                var renderer=ReadShape(reader,foundation).Render(child,palette);
                if(j==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                levels[j]=new LOD(j==0?near:far,new[]{(Renderer)renderer});
            }
            var group=root.gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }
    }
}
