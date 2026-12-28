using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace TridentReach.Runtime
{
    // Fold the new balconies, bracing, entrance and strip glazing into the
    // existing owner and its three LOD meshes. All faces use one atlas.
    internal static class CityFrontages
    {
        private const float Unit = 1f / 4096f;

        private static Material Finish(BinaryReader input)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("Missing URP frontage shader");
            var mat = SceneryGeometry.ReadFinish(input,shader,"Trident curtain walls and stone",true,true);
            int w = input.ReadUInt16(), h = input.ReadUInt16(), size = 0;
            if (w != 2048 || h != 2048) throw new InvalidDataException("Bad glazing atlas");
            for (int n=w; n>0; n/=2) size += 8 * ((n+3)/4) * ((n+3)/4);
            var glow = new Texture2D(w,h,TextureFormat.DXT1,true,false) {
                name="Trident interiors and glass", wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Trilinear, anisoLevel=4
            };
            glow.LoadRawTextureData(input.ReadBytes(size));
            glow.Apply(false,true);
            mat.SetColor("_BaseColor",new Color(.625f,.625f,.625f,1));
            mat.SetTexture("_EmissionMap",glow);
            mat.SetColor("_EmissionColor",new Color(.38f,.37f,.35f,1));
            mat.SetFloat("_Smoothness",.22f);
            mat.EnableKeyword("_EMISSION");
            return mat;
        }

        internal static void Build(Transform map)
        {
            var skyline = map.Find("Trident_OriginalCitySkylines");
            if (!skyline || !skyline.Find("Tower_669_C2")) return;
            var owners = new Dictionary<string,Transform>(skyline.childCount);
            foreach (Transform child in skyline) owners[child.name] = child;
            using (var stream = typeof(CityFrontages).Assembly.GetManifestResourceStream("TridentReach.CityFrontages"))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "TRFRNT02")
                    throw new InvalidDataException("Unrecognized frontage table");
                var finish = Finish(input);
                var skin = new Mapper { Materials = new[]{finish} };
                skin.ReadRegions(input);
                int total=input.ReadInt32(), complete=0, levels=0;
                for (int i=0; i<total; i++)
                {
                    string name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                    var pivot = new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    skin.Theme = input.ReadByte();
                    skin.Seed = input.ReadUInt16();
                    skin.Office = input.ReadBoolean();
                    float height = input.ReadSingle();
                    skin.ReadDetails(input);
                    Transform owner;
                    if (!owners.TryGetValue(name,out owner) || (owner.localPosition-pivot).sqrMagnitude>.25f) continue;
                    if (skin.Theme>=8 || height<1) throw new InvalidDataException("Invalid facade design");
                    string prefix = "Skyline_"+name.Substring(6,name.LastIndexOf('_')-6)+"_LOD";
                    int fitted=0;
                    for (int lod=0; lod<3; lod++)
                    {
                        var child = owner.Find(prefix+lod);
                        if (!child || !skin.Apply(child,lod)) continue;
                        fitted++;
                        levels++;
                    }
                    if (fitted==3)
                    {
                        complete++;
                        // On a deep skyline, scale the transition with the number
                        // of floors. At about two pixels per floor the district
                        // mesh keeps the major beams and the textured glass.
                        var group=owner.GetComponent<LODGroup>();
                        if(group){
                            var tiers=group.GetLODs();
                            if(tiers.Length==3){
                                float limit=Mathf.Min(skin.Office?.094f:.044f,height/1950f);
                                if(limit>tiers[0].screenRelativeTransitionHeight){
                                    tiers[0].screenRelativeTransitionHeight=limit;
                                    group.SetLODs(tiers);
                                }
                            }
                        }
                    }
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing facade data");
                Debug.Log("[Trident Reach] Frontages " + complete + "/" + total + " owners, " + levels
                    + " original LOD meshes, " + skin.Panes + " glazing strips, " + skin.Shops
                    + " street bays, " + skin.Distant + " distant walls. Added " + skin.Extra + " architectural triangles.");
            }
        }

        private sealed class Mapper
        {
            internal Material[] Materials;
            internal int Theme, Seed, Panes, Shops, Distant;
            internal int Extra;
            private int elevation,identity,length;
            private Vector4[] regions;
            private byte[] details=Array.Empty<byte>();
            private readonly List<Vector3> normals=new List<Vector3>(8192);
            internal void ReadRegions(BinaryReader input)
            {
                regions=new Vector4[input.ReadUInt16()];
                for(int i=0;i<regions.Length;i++){
                    float x=input.ReadUInt16(),y=input.ReadUInt16(),w=input.ReadUInt16(),h=input.ReadUInt16();
                    regions[i]=new Vector4((x+2)*Unit,(x+w-2)*Unit,1-(y+h-2)*Unit,1-(y+2)*Unit);
                }
            }
            internal void ReadDetails(BinaryReader input)
            {
                elevation=input.ReadByte();
                identity=input.ReadByte();
                length=input.ReadUInt16()*26;
                if(details.Length<length)details=new byte[length];
                int start=0;
                while(start<length){
                    int n=input.Read(details,start,length-start);
                    if(n==0)throw new EndOfStreamException();
                    start+=n;
                }
            }
            private Vector3 Point(int i)
            {
                return new Vector3((short)(details[i]|details[i+1]<<8),
                    details[i+2]|details[i+3]<<8,(short)(details[i+4]|details[i+5]<<8))*(1f/128f);
            }
            private void JoinRelief(int level)
            {
                for(int i=0;i<length;i+=26)
                {
                    if(details[i]<level)continue;
                    int v=points.Count;
                    var tile=regions[details[i+1]];
                    var a=Point(i+2);var b=Point(i+8);var c=Point(i+14);var d=Point(i+20);
                    var n=Vector3.Cross(b-a,c-a).normalized;
                    points.Add(a);points.Add(b);points.Add(c);points.Add(d);
                    normals.Add(n);normals.Add(n);normals.Add(n);normals.Add(n);
                    uv.Add(new Vector2(tile.y,tile.z));uv.Add(new Vector2(tile.x,tile.z));
                    uv.Add(new Vector2(tile.x,tile.w));uv.Add(new Vector2(tile.y,tile.w));
                    merged.Add(v);merged.Add(v+1);merged.Add(v+2);merged.Add(v);merged.Add(v+2);merged.Add(v+3);
                    Extra+=2;
                }
            }
            internal bool Office;
            // A second map instance can share the already-atlased mesh. Keep
            // counts by stable section name, never a strong reference to an
            // asset. A fresh three-slot mesh always replaces its entry.
            private struct Mapped
            {
                internal int Vertices, Panes, Shops, Distant;
            }
            private static readonly Dictionary<string,Mapped> mapped = new Dictionary<string,Mapped>();
            // The same buffers serve the full skyline. Their high water mark
            // is one building section, independent of total map complexity.
            private readonly List<Vector3> points = new List<Vector3>(8192);
            private readonly List<Vector2> uv = new List<Vector2>(8192);
            private readonly List<int> tris = new List<int>(12288);
            private readonly List<int> merged = new List<int>(12288);

            internal bool Apply(Transform part,int level)
            {
                var filter = part.GetComponent<MeshFilter>();
                var renderer = part.GetComponent<MeshRenderer>();
                if (!filter || !renderer || !filter.sharedMesh) return false;
                var mesh = filter.sharedMesh;
                if (!mesh.isReadable || mesh.vertexCount%4!=0) return false;
                string key = part.name;
                Mapped previous;
                if (mesh.subMeshCount==1 && mapped.TryGetValue(key,out previous)
                    && mesh.vertexCount==previous.Vertices)
                {
                    renderer.sharedMaterials=Materials;
                    Panes+=previous.Panes;
                    Shops+=previous.Shops;
                    Distant+=previous.Distant;
                    return true;
                }
                if (mesh.subMeshCount!=3) return false;
                mesh.GetVertices(points);
                mesh.GetUVs(0,uv);
                if (points.Count!=uv.Count) return false;
                int visited=0, panes=0, shops=0, distant=0;
                merged.Clear();
                for (int slot=0;slot<3;slot++)
                {
                    mesh.GetTriangles(tris,slot);
                    if (tris.Count%6!=0) return false;
                    for (int i=0;i<tris.Count;i+=6)
                    {
                        // CitySkyline.Geometry.Quad owns four distinct vertices
                        // per panel. Leave any unexpected mesh layout untouched.
                        int a=tris[i], b=tris[i+1], c=tris[i+2], d=tris[i+5];
                        if (a!=tris[i+3] || c!=tris[i+4]) return false;
                        // Fan-shaped roof details have a repeated corner, so
                        // the second triangle of these quads has zero area.
                        merged.Add(a);merged.Add(b);merged.Add(c);
                        if(points[d]!=points[a]){merged.Add(a);merged.Add(c);merged.Add(d);}
                        Vector3 p=points[a], q=points[b];
                        float height=points[c].y-p.y;
                        float x=0, y=0, w=0, h=0;
                        int swatch=slot==2 ? 4 : 5;
                        if (height>.005f)
                        {
                            float dx=q.x-p.x, dz=q.z-p.z;
                            float width=Mathf.Sqrt(dx*dx+dz*dz);
                            int floor=Mathf.FloorToInt(p.y*.25f);
                            int code=(Seed*47+Mathf.RoundToInt((p.x+p.z)*3f)*167+floor*1777)&0x7fffffff;
                            // A few low-rise podiums are too short for the original
                            // shop strips. Use the entire existing wall for those bays.
                            bool shortLobby=!Office && slot==1 && p.y<.001f && height>=2.45f
                                && height<3.45f && width>4f;
                            if (shortLobby || (slot==2 && width>=1.4f && height>=.9f))
                            {
                                if (p.y<2.1f)
                                {
                                    int shop=(identity+code/23+Mathf.RoundToInt(p.z*2f))&31;
                                    x=2048+256*(shop%8);y=128*(shop/8);w=256;h=128;
                                    if(Office || shortLobby || (shop&3)!=0)y=1664+128*((shop/8)&1);
                                    shops++;
                                }
                                else
                                {
                                    bool office=Office;
                                    int size=elevation>=4 && elevation<=6 ? 64 : 32;
                                    int capacity=512/size;
                                    float pitch=office ? 2.04f+(Seed%6)*.13f : 2.7f+(Seed%3)*.41f;
                                    int count=Mathf.Clamp(Mathf.RoundToInt(width/pitch),1,capacity);
                                    int floors=level==0 ? 1 : Mathf.Clamp(Mathf.RoundToInt(height/4f),1,4);
                                    x=Theme*512+size*((code/7)%(capacity+1-count));
                                    y=2048+elevation*256+64*((code/13)%(5-floors));
                                    w=count*size; h=floors*64;
                                    panes++;
                                }
                            }
                            else if ((level==2 || (level==1 && !Office && slot==0)) &&
                                     width>3.5f && height>4.5f)
                            {
                                // Broad replacement masses at distance have no
                                // individual window quads. Keep the floor rhythm.
                                int cols=Mathf.Clamp(Mathf.RoundToInt(width/2.5f),1,32);
                                int rows=Mathf.Clamp(Mathf.RoundToInt(height/4f),1,32);
                                x=1792+8*(Seed%(33-cols)); y=128+4*(Seed%(33-rows));
                                w=cols*8; h=rows*4;
                                distant++;
                            }
                            else if (slot==0)
                                swatch=Office && Seed%4!=0 ? 2 : 0;
                            else if (slot==1)
                            {
                                if (p.y<.2f && height>2 && width>3) swatch=0;
                                else if (height>2 && width<1.4f) swatch=1;
                                else if (height<.82f && width>4f) swatch=(p.y<11 ? 3 : 1);
                                else if (height>1 && width>4) swatch=0;
                                else swatch=5;
                            }
                            else if (p.y<10f && width>2f) swatch=3;
                            else swatch=6;
                        }
                        if (w==0)
                        {
                            x=1536+(swatch%4)*64;
                            y=128+(swatch/4)*64;
                            w=h=64;
                        }
                        // Mesh sides are authored from right to left, bottom
                        // to top. Pad swatch edges against mip-level bleeding.
                        if(y<2048 && x<2048)y+=Theme*256;
                        float l=(x+1.25f)*Unit, r=(x+w-1.25f)*Unit;
                        float t=1-(y+1.25f)*Unit, bottom=1-(y+h-1.25f)*Unit;
                        uv[a]=new Vector2(r,bottom);
                        uv[b]=new Vector2(l,bottom);
                        uv[c]=new Vector2(l,t);
                        uv[d]=new Vector2(r,t);
                        visited+=4;
                    }
                }
                if (visited!=points.Count) return false;
                mesh.GetNormals(normals);
                if(normals.Count!=points.Count)return false;
                JoinRelief(level);
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetUVs(0,uv);
                mesh.subMeshCount=1;
                mesh.SetTriangles(merged,0,false);
                mesh.RecalculateBounds();
                mapped[key]=new Mapped { Vertices=points.Count, Panes=panes, Shops=shops, Distant=distant };
                Panes+=panes;
                Shops+=shops;
                Distant+=distant;
                renderer.sharedMaterials=Materials;
                return true;
            }
        }
    }
}
