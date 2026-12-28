using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal sealed class CityInfill
    {
        private const string Root = "Trident_StreetBlocks";
        private const float Cell=432f;
        internal struct Address
        {
            internal Transform owner;
            internal MeshRenderer close;
            internal Mesh silhouette;
        }
        private readonly List<List<Address>> cells=new List<List<Address>>();
        private readonly Dictionary<Vector2Int,List<Address>> byCell=new Dictionary<Vector2Int,List<Address>>();
        internal int Count { get; private set; }

        // Called after the native damage sets have been assigned. Do not cross
        // a set boundary, or change the member order within a networked set.
        internal void Combine()
        {
            int tiles=0;
            foreach(var cell in cells)
            {
                for(int start=0;start<cell.Count;)
                {
                    Transform parent=cell[start].owner.parent;
                    int end=start+1;
                    while(end<cell.Count && cell[end].owner.parent==parent) end++;
                    StreetBatch.Create(parent,cell,start,end);
                    tiles++;
                    start=end;
                }
            }
            Debug.Log("[Trident Reach] Batched street silhouettes into "+tiles+" independently updated groups.");
        }

        private static Mesh[,] Architecture(out Material finish)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing street building shader");
            using (var stream=typeof(CityInfill).Assembly.GetManifestResourceStream("TridentReach.InfillArchitecture"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRROW001")
                    throw new InvalidDataException("Unexpected street architecture version");
                finish=SceneryGeometry.ReadFinish(input,shader,"Street building facades",true,true);
                finish.enableInstancing=true;
                int models=input.ReadInt32();
                if (models!=128) throw new InvalidDataException("Unexpected street design count");
                var library=new Mesh[models,2];
                for (int i=0;i<models;i++) for (int j=0;j<2;j++)
                {
                    var shape=new SceneryGeometry(input,1);
                    var mesh=new Mesh{name="Street building "+i+" LOD"+j};
                    if (shape.Points.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
                    mesh.SetVertices(shape.Points);
                    mesh.SetUVs(0,shape.uv);
                    mesh.SetTriangles(shape.Triangles[0],0);
                    mesh.RecalculateNormals();
                    // Keep only the small set of distant source shapes readable
                    // so a single changed block can be rebuilt after damage.
                    mesh.UploadMeshData(j==0);
                    library[i,j]=mesh;
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing street architecture data");
                return library;
            }
        }

        private void ReadBuilding(BinaryReader input,Transform root,Mesh[,] library,Material finish,int index)
        {
            int city=input.ReadByte(),model=input.ReadByte();
            var position=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
            float yaw=input.ReadSingle();
            var size=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
            if (city<1 || city>4 || model>=library.GetLength(0) || !(size.x>0 && size.y>0 && size.z>0))
                throw new InvalidDataException("Invalid street building record "+index);

            // Keep the owner in metres for the native collider, debris and damage
            // registration. Only the shared unit meshes are stretched to fit.
            var owner=new GameObject(TridentBuildings.Marker+"Row_C"+city+"_"+index);
            owner.transform.SetParent(root,false);
            owner.transform.localPosition=position;
            owner.transform.localRotation=Quaternion.Euler(0,yaw,0);
            var box=owner.AddComponent<BoxCollider>();
            box.center=new Vector3(0,.445f*size.y,0);
            box.size=new Vector3(.97f*size.x,.89f*size.y,.94f*size.z);

            var part=new GameObject("Street detail");
            part.transform.SetParent(owner.transform,false);
            part.transform.localScale=size;
            part.AddComponent<MeshFilter>().sharedMesh=library[model,0];
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=finish;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            var key=new Vector2Int(Mathf.FloorToInt(position.x/Cell),Mathf.FloorToInt(position.z/Cell));
            if(!byCell.TryGetValue(key,out var cell))
            {
                cell=new List<Address>();
                cells.Add(cell);
                byCell.Add(key,cell);
            }
            cell.Add(new Address{owner=owner.transform,close=renderer,silhouette=library[model,1]});
        }

        internal static CityInfill Build(Transform map,Material[] paving)
        {
            if (paving==null || map.Find(Root)) return null;
            var fabric=map.Find(CityFabric.Name);
            var library=Architecture(out var finish);
            int modelCount=library.GetLength(0);
            using (var stream=typeof(CityInfill).Assembly.GetManifestResourceStream("TridentReach.InfillLayout"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRGRID01")
                    throw new InvalidDataException("Unexpected street layout version");
                int count=input.ReadInt32();
                if (count<1 || 30L*count+4>stream.Length-stream.Position)
                    throw new InvalidDataException("Invalid street building count");
                var root=new GameObject(Root).transform;
                root.SetParent(map,false);
                var plan=new CityInfill{Count=count};
                for (int i=0;i<count;i++) plan.ReadBuilding(input,root,library,finish,i);
                // Stable first-seen order. Each street cell occupies consecutive
                // IDs and is split only when it reaches the 96-address boundary.
                foreach(var cell in plan.cells) foreach(var a in cell) a.owner.SetAsLastSibling();

                // The ground persists when a building goes away. Its existing
                // grass exclusion pass discovers every tile's Paving child.
                int tiles=input.ReadInt32(),triangles=0;
                if (tiles<0) throw new InvalidDataException("Invalid street paving tile count");
                for (int i=0;i<tiles;i++)
                {
                    var tile=new GameObject("Street court "+i).transform;
                    tile.SetParent(fabric,false);
                    tile.localPosition=new Vector3(input.ReadSingle(),0,input.ReadSingle());
                    int surfaces=input.ReadInt32();
                    if (surfaces<1) throw new InvalidDataException("Empty street paving tile");
                    CityFabric.ReadPaving(input,tile,paving,surfaces,ref triangles);
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing street layout data");
                Debug.Log("[Trident Reach] City infill "+count+" new street buildings, "+modelCount+" shared designs, "+tiles+" paving tiles.");
                return plan;
            }
        }
    }
}
