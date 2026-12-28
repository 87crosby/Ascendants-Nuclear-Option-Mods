using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using CustomMaps;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    [HarmonyPatch]
    internal static class CityStreets
    {
        private const string Group = "Trident_CityStreets";
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0,MapSettings __result)
        {
            if (!__result || __result.transform.Find(Group)) return;
            var manifest=(MapManifest)AccessTools.Field(__0.GetType(),"Manifest").GetValue(__0);
            if (manifest.MapId!="tridentreach" || !__result.transform.Find("Trident_CityGroundDetails") ||
                !__result.transform.Find("Gull_Mountain_Complex/Tunnel_and_gallery_lining")) return;
            using (var stream=typeof(CityStreets).Assembly.GetManifestResourceStream("TridentReach.CityStreets"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRSTRT04")
                    throw new InvalidDataException("Unexpected city streets artwork");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing city street shader");
                var finish=SceneryGeometry.ReadFinish(input,shader,"City transit, planting and street furniture",true);
                finish.SetTexture("_EmissionMap",SceneryGeometry.ReadLighting(input,"Transit maps and fountain water"));
                finish.SetColor("_EmissionColor",new Color(.22f,.22f,.20f,1));
                finish.EnableKeyword("_EMISSION");
                var root=new GameObject(Group).transform;
                root.SetParent(__result.transform,false);
                var all=ReadLibrary(input,finish,2);
                int places=input.ReadInt32();
                for (int i=0;i<places;i++)
                {
                    string name=Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                    int shape=input.ReadInt32();
                    var place=new GameObject(name).transform;
                    place.SetParent(root,false);
                    place.localPosition=ReadPoint(input);
                    place.localRotation=Quaternion.Euler(0,input.ReadSingle(),0);
                    AddLevels(place,finish,all[shape,0],all[shape,1],.043f,.009f);
                }
                int tiles=input.ReadInt32(),trees=0;
                var openings=CityFabric.ReadOpenings();
                for (int i=0;i<tiles;i++)
                    trees+=PlantStreet(input,root,finish,all,openings);
                if (openings.Count!=0) throw new InvalidDataException("Unmatched avenue openings");
                // Last twelve pairs are the tree source meshes, already baked into local tile batches.
                for (int i=0;i<all.GetLength(0);i++)
                    for (int j=0;j<2;j++)
                        if (i>=all.GetLength(0)-12) UnityEngine.Object.Destroy(all[i,j]);
                        else all[i,j].UploadMeshData(true);
                PaintParking(input,__result.transform.Find("Trident_CityGroundDetails"),finish);
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread street planting");
                Debug.Log("[Trident Reach] Fitted city streets with "+places+" decorated public spaces, "+trees+
                          " avenue trees in "+tiles+" local batches.");
            }
        }

        private static Vector3 ReadPoint(BinaryReader reader) =>
            new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());

        private static Mesh[,] ReadLibrary(BinaryReader reader,Material finish,int columns)
        {
            int count=reader.ReadInt32();
            var result=new Mesh[count,columns];
            var palette=new[]{finish};
            var library=new GameObject("Trident temporary street mesh library");
            library.SetActive(false);
            for (int i=0;i<count;i++)
                for(int j=0;j<columns;j++)
                {
                    var part=new GameObject("City street artwork "+i+" LOD"+j);
                    part.transform.SetParent(library.transform,false);
                    new SceneryGeometry(reader,1).Render(part,palette);
                    result[i,j]=part.GetComponent<MeshFilter>().sharedMesh;
                    if (columns==2 && i>=count-12) SoftenCanopy(result[i,j]);
                }
            UnityEngine.Object.Destroy(library);
            return result;
        }

        private static void SoftenCanopy(Mesh mesh)
        {
            // Blend the leaf clusters toward a common crown normal without softening the trunk or grate.
            var uv=mesh.uv;
            var vertices=mesh.vertices;
            var normals=mesh.normals;
            var center=Vector3.up*(mesh.bounds.max.y-.30f*mesh.bounds.size.y);
            for (int i=0;i<vertices.Length;i++)
            {
                if (uv[i].y>.75f || (uv[i].y>.625f && uv[i].x<.5f)) continue;
                var direction=(vertices[i]-center).normalized;
                normals[i]=Vector3.Lerp(normals[i],direction,.58f).normalized;
            }
            mesh.normals=normals;
        }

        private static void PaintParking(BinaryReader reader,Transform ground,Material finish)
        {
            var paint=ReadLibrary(reader,finish,1);
            Mesh[,] solar;
            var additions=new Dictionary<Vector3Int,CombineInstance[]>();
            int installed=0;
            using(var stream=typeof(CityStreets).Assembly.GetManifestResourceStream("TridentReach.SolarCourts"))
            using(var data=new BinaryReader(stream))
            {
                if(Encoding.ASCII.GetString(data.ReadBytes(8))!="TRSOL001")throw new InvalidDataException("Unexpected solar court resource");
                solar=ReadLibrary(data,finish,1);
                int blocks=data.ReadInt32();
                for(int i=0;i<blocks;i++)
                {
                    int city=data.ReadInt32(),x=data.ReadInt32(),z=data.ReadInt32();
                    var tile=ground.Find("Props_C"+city+"_"+x+"_"+z);
                    var row=new CombineInstance[data.ReadInt32()];
                    for(int k=0;k<row.Length;k++)
                    {
                        int code=data.ReadInt32();
                        var center=ReadPoint(data);
                        var q=Quaternion.Euler(0,data.ReadSingle(),0);
                        if(!tile)continue;
                        row[k].mesh=solar[code,0];
                        row[k].transform=Matrix4x4.TRS(center-tile.localPosition,q,Vector3.one);
                    }
                    if(tile)additions.Add(new Vector3Int(city,x,z),row);
                }
                if(stream.Position!=stream.Length)throw new InvalidDataException("Unread court artwork");
            }
            int count=reader.ReadInt32(),cars=0,painted=0,aligned=0;
            for (int i=0;i<count;i++)
            {
                int city=reader.ReadInt32(),x=reader.ReadInt32(),z=reader.ReadInt32();
                var tile=ground.Find("Props_C"+city+"_"+x+"_"+z);
                int n=reader.ReadInt32();
                var instances=new CombineInstance[n];
                var material=new int[n];
                var offsets=new Vector3[n];
                for (int k=0;k<n;k++)
                {
                    int shade=reader.ReadInt32();
                    var p=ReadPoint(reader);
                    var q=Quaternion.Euler(0,reader.ReadSingle(),0);
                    offsets[k]=new Vector3(reader.ReadSingle(),0,reader.ReadSingle());
                    if (!tile) continue;
                    instances[k].transform=Matrix4x4.TRS(p-tile.localPosition,q,Vector3.one);
                    instances[k].mesh=paint[shade%100,0];
                    material[k]=shade/100;
                }
                var group=tile ? tile.GetComponent<LODGroup>() : null;
                if (!group) continue;
                var levels=group.GetLODs();
                if (levels.Length==0) continue;
                aligned+=AlignParking(tile,instances,material,offsets);
                var combined=new Mesh{name="Parked vehicle finishes"};
                int vertices=n*40;
                if(additions.TryGetValue(new Vector3Int(city,x,z),out var courts))
                {
                    // Only append after AlignParking has checked the original body buffers.
                    Array.Resize(ref instances,n+courts.Length);
                    Array.Copy(courts,0,instances,n,courts.Length);
                    foreach(var court in courts)vertices+=court.mesh.vertexCount;
                    installed+=courts.Length;
                }
                if (vertices>65535) combined.indexFormat=IndexFormat.UInt32;
                combined.CombineMeshes(instances,true,true);
                combined.UploadMeshData(true);
                var go=new GameObject("Parked vehicle finishes");
                go.transform.SetParent(tile,false);
                go.AddComponent<MeshFilter>().sharedMesh=combined;
                var renderer=go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=finish;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                // Follow the original cars' visibility and fade exactly, including sparsely filled tiles.
                var members=levels[0].renderers;
                Array.Resize(ref members,members.Length+1);
                members[members.Length-1]=renderer;
                levels[0].renderers=members;
                group.SetLODs(levels);
                painted++;
                cars+=n;
            }
            for (int i=0;i<paint.GetLength(0);i++) UnityEngine.Object.Destroy(paint[i,0]);
            foreach(var source in solar)UnityEngine.Object.Destroy(source);
            Debug.Log("[Trident Reach] Integrated "+installed+" solar galleries and planted islands into existing parking meshes.");
            Debug.Log("[Trident Reach] Aligned "+aligned+" existing cars with their marked parking bays.");
            Debug.Log("[Trident Reach] Applied fitted paint to "+cars+" parked cars in "+painted+" city tiles.");
        }

        // The original lot batch used the stall row bearing as the car's longitudinal axis.
        // Inspect each body's transformed vertices in reverse authoring order before touching
        // any mesh in a tile. A different source layout keeps its original orientation.
        private static int AlignParking(Transform tile,CombineInstance[] cars,int[] material,Vector3[] offsets)
        {
            var filters=new MeshFilter[3];
            foreach (var filter in tile.GetComponentsInChildren<MeshFilter>(true))
                for (int m=0;m<3;m++)
                    if (filter.name.EndsWith("_"+m,StringComparison.Ordinal)) filters[m]=filter;
            var points=new Vector3[3][];
            var cursor=new int[3];
            int matched=0;
            for (int k=cars.Length-1;k>=0;k--)
            {
                if (material[k]==0) continue;
                var pivot=(Vector3)cars[k].transform.GetColumn(3);
                var inverse=cars[k].transform.inverse;
                for (int piece=0;piece<2;piece++)
                {
                    int m=piece==0?(material[k]==1?0:2):1;
                    if (points[m]==null)
                    {
                        if (!filters[m] || !filters[m].sharedMesh.isReadable) return 0;
                        points[m]=filters[m].sharedMesh.vertices;
                        cursor[m]=points[m].Length;
                    }
                    // 3 boxes and 1 roof quad in the body buffer; 4 windows and 4 wheel boxes in the dark buffer.
                    int end=cursor[m];
                    cursor[m]-=piece==0?76:112;
                    if (cursor[m]<0) return 0;
                    for (int v=cursor[m];v<end;v++)
                    {
                        var p=points[m][v];
                        var local=inverse.MultiplyPoint3x4(p);
                        if (Mathf.Abs(local.x)>1.01f || Mathf.Abs(local.z)>2.15f || local.y<-.01f || local.y>1.45f)
                            return 0;
                        var d=p-pivot;
                        points[m][v]=pivot+offsets[k]+new Vector3(d.z,d.y,-d.x);
                    }
                }
                matched++;
            }
            for (int m=0;m<3;m++)
            {
                if (points[m]==null) continue;
                var source=filters[m].sharedMesh;
                var copy=UnityEngine.Object.Instantiate(source);
                copy.name=source.name;
                copy.vertices=points[m];
                copy.RecalculateNormals();
                copy.RecalculateTangents();
                copy.RecalculateBounds();
                copy.UploadMeshData(true);
                filters[m].sharedMesh=copy;
            }
            var quarterTurn=Matrix4x4.Rotate(Quaternion.Euler(0,90,0));
            for (int k=0;k<cars.Length;k++)
                if (material[k]!=0) cars[k].transform=Matrix4x4.Translate(offsets[k])*cars[k].transform*quarterTurn;
            return matched;
        }

        private static int PlantStreet(BinaryReader reader,Transform root,Material finish,Mesh[,] library,
                                       HashSet<Vector2> openings)
        {
            int city=reader.ReadInt32(),x=reader.ReadInt32(),z=reader.ReadInt32();
            var block=new GameObject("C"+city+" avenue "+x+" "+z).transform;
            block.SetParent(root,false);
            block.localPosition=new Vector3((x+.5f)*400,0,(z+.5f)*400);
            int count=reader.ReadInt32();
            var instances=new CombineInstance[count];
            var shapes=new int[count];
            int retained=0;
            for (int k=0;k<count;k++)
            {
                int shape=reader.ReadInt32();
                var p=ReadPoint(reader);
                var q=Quaternion.Euler(0,reader.ReadSingle(),0);
                if (openings.Remove(new Vector2(p.x,p.z))) continue;
                shapes[retained]=shape;
                instances[retained++].transform=Matrix4x4.TRS(p-block.localPosition,q,Vector3.one);
            }
            if (retained==0) { UnityEngine.Object.Destroy(block.gameObject); return 0; }
            Array.Resize(ref instances,retained);
            count=retained;
            var levels=new Mesh[2];
            for (int j=0;j<2;j++)
            {
                int vertices=0;
                for (int k=0;k<count;k++)
                {
                    instances[k].mesh=library[shapes[k],j];
                    vertices+=instances[k].mesh.vertexCount;
                }
                var combined=new Mesh{name=block.name+" LOD"+j};
                if (vertices>65535) combined.indexFormat=IndexFormat.UInt32;
                combined.CombineMeshes(instances,true,true);
                combined.RecalculateBounds();
                levels[j]=combined;
            }
            AddLevels(block,finish,levels[0],levels[1],.34f,.085f);
            SceneryResidency.Register(block,true);
            return count;
        }

        private static void AddLevels(Transform parent,Material finish,Mesh detail,Mesh distant,float near,float far)
        {
            var levels=new LOD[2];
            for (int j=0;j<2;j++)
            {
                var go=new GameObject(j==0?"Street detail":"Street silhouette");
                go.transform.SetParent(parent,false);
                go.AddComponent<MeshFilter>().sharedMesh=j==0?detail:distant;
                var renderer=go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=finish;
                if (j==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                levels[j]=new LOD(j==0?near:far,new Renderer[]{renderer});
            }
            var group=parent.gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }
    }

    [HarmonyPatch]
    internal static class CityPavementGrass
    {
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0, Transform __1)
        {
            if (!__1.Find("Trident_CityStreets")) return;
            // Only road-adjacent walking surfaces and paved courts are blockers. The
            // inherited prop tiles include garden furnishings and must never mask the lawns.
            int baseTiles=Register(__0,__1.Find("Trident_CityGroundDetails"),"Surfaces_");
            int districtTiles=Register(__0,__1.Find("Trident_CivicGrounds"),"DistrictWalk_");
            Debug.Log("[Trident Reach] Registered city paving grass exclusions across "+baseTiles+
                      " core tiles and "+districtTiles+" expansion street tiles.");
        }

        private static int Register(TerrainHeightMap terrain, Transform root, string prefix)
        {
            if (!root) return 0;
            int count=0;
            foreach (Transform tile in root)
            {
                if (!tile.name.StartsWith(prefix,StringComparison.Ordinal)) continue;
                foreach (var mr in tile.GetComponentsInChildren<MeshRenderer>(true))
                    terrain.RegisterObject(new TerrainHeightMap.RenderFilter(mr,TerrainHeightMap.SubmeshFilter.All,
                                                                           TerrainHeightMap.EntryType.Blocker));
                count++;
            }
            return count;
        }
    }
}
