using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    // The donor owns its original renderers, collider and damage state. Each
    // relief mesh is a child in the very same visibility gate as its owner.
    internal sealed class BlockCharacter
    {
        private readonly Mesh[,] designs = new Mesh[26,8];
        private readonly Material finish;
        private readonly Dictionary<Material,Material[]> coatings=new Dictionary<Material,Material[]>();
        private int houses,works,offices,changed;
        private struct Address { internal float X,Z; internal int Design; }
        private readonly Dictionary<Vector3Int,List<Address>> streets=new Dictionary<Vector3Int,List<Address>>();
        private readonly float[] nearest=new float[8];
        private readonly float[] monitor=new float[3];

        // Give each block the design least represented on this street. Restrict
        // comparisons to the same kind of building in adjacent 180-metre cells.
        private int LocalChoice(int type,float x,float z,uint key)
        {
            const int width=180;
            int tx=Mathf.FloorToInt(x/width), tz=Mathf.FloorToInt(z/width);
            for(int i=0;i<8;i++)nearest[i]=width*width;
            for(int i=0;i<3;i++)monitor[i]=10000;
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
            {
                if(!streets.TryGetValue(new Vector3Int(tx+a,type,tz+b),out var neighbors))continue;
                foreach(var p in neighbors)
                {
                    float d=(p.X-x)*(p.X-x)+(p.Z-z)*(p.Z-z);
                    nearest[p.Design]=Mathf.Min(nearest[p.Design],d);
                    monitor[p.Design%3]=Mathf.Min(monitor[p.Design%3],d);
                }
            }
            int best=(int)(key&7);
            float score=-1;
            for(int i=0;i<8;i++)
            {
                int choice=(int)(key+5u*(uint)i)&7;
                float trial=nearest[choice]+(type==1 ? monitor[choice%3]*.68f : 0f);
                if(trial>score){score=trial;best=choice;}
            }
            var address=new Vector3Int(tx,type,tz);
            if(!streets.TryGetValue(address,out var block))streets.Add(address,block=new List<Address>());
            block.Add(new Address{X=x,Z=z,Design=best});
            return best;
        }
        private static readonly Color[] Wall={
            new Color(.94f,.87f,.75f),new Color(.85f,.88f,.89f),
            new Color(.94f,.95f,.91f),new Color(.83f,.87f,.82f),
            new Color(.92f,.81f,.75f),new Color(.74f,.78f,.82f),
            new Color(.97f,.93f,.84f),new Color(.81f,.77f,.73f)
        };
        private static readonly Color[] Roof={
            new Color(.81f,.68f,.57f),new Color(.57f,.65f,.72f),
            new Color(.79f,.79f,.78f),new Color(.61f,.71f,.65f),
            new Color(.92f,.74f,.64f),new Color(.55f,.56f,.59f),
            new Color(.96f,.91f,.84f),new Color(.69f,.63f,.6f)
        };
        internal BlockCharacter()
        {
            using(var stream=typeof(BlockCharacter).Assembly.GetManifestResourceStream("TridentReach.BlockCharacter"))
            using(var input=new BinaryReader(stream))
            {
                if(Encoding.ASCII.GetString(input.ReadBytes(8))!="TRBLOCK1")throw new InvalidDataException("City block detail version");
                finish=SceneryGeometry.ReadFinish(input,Shader.Find("Universal Render Pipeline/Lit"),"Trident rooftop fittings",true);
                finish.enableInstancing=true;
                for(int i=0;i<26;i++)for(int variant=0;variant<8;variant++){
                    var model=new SceneryGeometry(input,1);
                    var mesh=new Mesh{name="Block profile "+i+" detail "+variant};
                    mesh.SetVertices(model.Points);
                    mesh.SetUVs(0,model.uv);
                    mesh.SetTriangles(model.Triangles[0],0);
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(true);
                    designs[i,variant]=mesh;
                }
                if(stream.Position!=stream.Length)throw new InvalidDataException("Trailing city block data");
            }
        }

        private Material FinishFor(Material source,int tint)
        {
            if(!source || !source.HasProperty("_BaseColor"))return source;
            if(!coatings.TryGetValue(source,out var palette)){
                palette=new Material[8];
                coatings.Add(source,palette);
            }
            if(!palette[tint]){
                var swatches=source.name.IndexOf("roofs",StringComparison.OrdinalIgnoreCase)>=0 ? Roof : Wall;
                var mat=new Material(source){name=source.name+" local finish "+tint};
                mat.SetColor("_BaseColor",source.GetColor("_BaseColor")*swatches[tint]);
                palette[tint]=mat;
            }
            return palette[tint];
        }

        internal void Fit(Transform owner,Bounds bounds,int type,float x,float z)
        {
            if(type<0 || type>=26)return;
            var filter=owner.GetComponent<MeshFilter>();
            var surface=owner.GetComponent<MeshRenderer>();
            if(!filter || !surface || !filter.sharedMesh || filter.sharedMesh.name!=owner.name)return;
            // Use independent coordinate bits for cladding, roof and occupation.
            // Traverse the baked placement table in its saved order on every load.
            uint key=unchecked((uint)Mathf.RoundToInt(x*10)*73856093u^(uint)Mathf.RoundToInt(z*10)*19349663u);
            key=unchecked((key^(key>>16))*2246822519u);
            key^=key>>13;
            var finishes=surface.sharedMaterials;
            for(int j=0;j<finishes.Length;j++)
                finishes[j]=FinishFor(finishes[j],(int)((key>>(3+j*3))&7));
            surface.sharedMaterials=finishes;
            changed++;
            var model=designs[type,LocalChoice(type,x,z,key)];
            // Local geometry is measured against the original roof seats. Skip
            // a changed donor rather than projecting a detached roof treatment.
            if(model.bounds.max.y>bounds.max.y+6 || model.bounds.max.y<bounds.max.y-7)return;
            var part=new GameObject("Roof and frontage"){layer=owner.gameObject.layer};
            part.transform.SetParent(owner,false);
            part.AddComponent<MeshFilter>().sharedMesh=model;
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=finish;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            renderer.enabled=false;
            var detail=part.AddComponent<LODGroup>();
            detail.SetLODs(new[]{new LOD(.034f,new Renderer[]{renderer})});
            detail.localReferencePoint=model.bounds.center;
            // Fade out fine detail only, leaving the native block unaffected.
            detail.size=type>=18?36f:type==1?27f:12f;
            if(type>=18)offices++;else if(type==1)works++;else houses++;
        }

        internal void Finish()
        {
            Debug.Log("[Trident Reach] Block character: "+changed+" finishes, "+houses+" residential clusters, "+works+" warehouses, "+offices+" commercial blocks.");
        }
    }
}
