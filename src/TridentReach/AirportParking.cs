using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class AirportParking
    {
        private static readonly string[] Ports={"Southwatch","Crosswind","Northreach"};

        internal static void Build(Transform map,Dictionary<Transform,BuildingHull> hulls)
        {
            const string group="Trident_TerminalParking";
            if (map.Find(group)) return;
            foreach (var port in Ports)
                if (!map.Find(port+" International_OriginalAirportPrecinct")) return;
            using (var stream=typeof(AirportParking).Assembly.GetManifestResourceStream("TridentReach.AirportParking"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRPARK03" || input.ReadInt32()!=15)
                    throw new InvalidDataException("Unexpected terminal parking artwork");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Terminal parking requires URP Lit");
                var palette=new Material[15];
                for(int i=0;i<palette.Length;i++)
                {
                    bool sign=i>=11 && i<=13;
                    var mat=SceneryGeometry.ReadFinish(input,shader,"Airport parking finish "+i,sign);
                    if (i==4 || sign)
                    {
                        float light=i==4?.14f:.31f;
                        mat.EnableKeyword("_EMISSION");
                        mat.SetTexture("_EmissionMap",mat.GetTexture("_BaseMap"));
                        mat.SetColor("_EmissionColor",new Color(light,light,light,1));
                    }
                    palette[i]=mat;
                }
                var parent=new GameObject(group).transform;
                parent.SetParent(map,false);
                int count=input.ReadInt32();
                for (int building=0;building<count;building++)
                {
                    string name=Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                    var owner=new GameObject(TridentBuildings.Marker+name).transform;
                    owner.SetParent(parent,false);
                    owner.localPosition=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    var levels=new LOD[2];
                    for (int i=0;i<2;i++)
                    {
                        var part=new GameObject(i==0?"Parking structure detail":"Parking structure distant");
                        part.transform.SetParent(owner,false);
                        var geometry=new SceneryGeometry(input,palette.Length);
                        var renderer=geometry.Render(part,palette);
                        if(i==1)renderer.shadowCastingMode=ShadowCastingMode.Off;
                        part.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[i]=new LOD(i==0?.14f:.0032f,new Renderer[]{renderer});
                    }
                    var lod=owner.gameObject.AddComponent<LODGroup>();
                    lod.SetLODs(levels);
                    lod.RecalculateBounds();
                    var surface=new SceneryGeometry(input,1);
                    hulls.Add(owner,new BuildingHull {Vertices=surface.Points.ToArray(),Indices=surface.Triangles[0].ToArray(),
                        ReplacesAuthoredBoxes=true});
                }
                for(int i=0;i<Ports.Length;i++)
                {
                    var precinct=map.Find(Ports[i]+" International_OriginalAirportPrecinct");
                    var markings=precinct.Find("TridentAirport_"+i+"_apron_and_taxi_markings");
                    bool fitted=markings && RemoveOldStalls(markings.GetComponent<MeshFilter>());
                    if(!fitted) Debug.LogWarning("[Trident Reach] Original parking rectangles could not be identified at "+Ports[i]);
                    for(int side=-1;side<=1;side+=2)
                    {
                        var lot=new GameObject(Ports[i]+(side<0?" south surface lot":" north surface lot")).transform;
                        lot.SetParent(parent,false);
                        lot.localPosition=precinct.localPosition+new Vector3(-2090,0,side*300);
                        var lod=new LOD[2];
                        for(int level=0;level<2;level++)
                        {
                            var geo=new SceneryGeometry(input,palette.Length);
                            if(!fitted) continue;
                            var part=new GameObject(level==0?"Surface parking":"Surface parking distant");
                            part.transform.SetParent(lot,false);
                            var renderer=geo.Render(part,palette);
                            renderer.shadowCastingMode=level==0?ShadowCastingMode.On:ShadowCastingMode.Off;
                            part.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                            lod[level]=new LOD(level==0?.38f:.010f,new Renderer[]{renderer});
                        }
                        if(fitted)
                        {
                            var gate=lot.gameObject.AddComponent<LODGroup>();
                            gate.SetLODs(lod);
                            gate.RecalculateBounds();
                        }
                    }
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Trailing airport parking data");
            }
            Debug.Log("[Trident Reach] Installed three landside parking structures and the four Crosswind skybridge spans.");
        }

        // Match only the two triangles of each of the four 14 x 22 m stall outline
        // edges. All three airports must have the full set of 150 before replacing any.
        private static bool RemoveOldStalls(MeshFilter source)
        {
            if(!source || !source.sharedMesh || !source.sharedMesh.isReadable || source.sharedMesh.subMeshCount!=1) return false;
            var original=source.sharedMesh;
            var vertices=original.vertices;
            var indices=original.GetTriangles(0);
            var retained=new List<int>(indices.Length);
            int removed=0;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                var lo=Vector3.Min(a,Vector3.Min(b,c));var hi=Vector3.Max(a,Vector3.Max(b,c));
                if(IsStallEdge((lo+hi)*.5f,hi-lo)) {removed++;continue;}
                retained.Add(indices[i]);retained.Add(indices[i+1]);retained.Add(indices[i+2]);
            }
            if(removed!=1200) return false;
            var copy=UnityEngine.Object.Instantiate(original);
            copy.name=original.name;
            copy.SetTriangles(retained,0,false);
            source.sharedMesh=copy;
            Debug.Log("[Trident Reach] Replaced 150 original parking outlines on "+original.name);
            return true;
        }

        private static bool IsStallEdge(Vector3 c,Vector3 span)
        {
            if(Mathf.Abs(c.y-.14f)>.015f || span.y>.01f || Mathf.Abs(c.z)>515 || Mathf.Abs(c.x+2090)>236) return false;
            bool horizontal=Mathf.Abs(span.x-14)<.02f && Mathf.Abs(span.z-.45f)<.02f;
            bool vertical=Mathf.Abs(span.x-.45f)<.02f && Mathf.Abs(span.z-22)<.02f;
            if(!horizontal && !vertical) return false;
            int col=Mathf.RoundToInt((c.x+2300)/28);
            float baseZ=c.z<0?-470:130;
            int row=Mathf.RoundToInt((c.z-baseZ)/78);
            if(col<0 || col>=15 || row<0 || row>=5) return false;
            float dx=Mathf.Abs(c.x-(-2300+col*28)),dz=Mathf.Abs(c.z-(baseZ+row*78));
            return horizontal ? dx<.02f && Mathf.Abs(dz-11)<.02f : dz<.02f && Mathf.Abs(dx-7)<.02f;
        }
    }
}
