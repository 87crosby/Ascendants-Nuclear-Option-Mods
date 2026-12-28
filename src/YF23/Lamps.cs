using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace YF23
{
    // New lens surfaces on the seven stock switching rows, seated in the fixtures the art draws.
    // Luminous materials, gear callbacks and switching stay native; StrobeLamps follows them.
    // Points are art metres (x right, station, h above the engine axis), right side; the left side mirrors.
    internal static class Lamps
    {
        const float Proud = .0065f;                                  // over the skin; the drawn strips are 3.5 mm
        // Every number below comes from the art modules (shape, paint, aero, undercarriage_rig); they move with the art.
        // Formation strips, three points along one edge and three along the other, seen from outside clockwise.
        // Shoulder of the front body (paint.top, 4.55 to 5.05): two pieces that stay ahead of the joint of the cockpit part.
        static readonly Vector3[][] FrontStrips = {
            new[]{new Vector3(0.8152f,4.5712f,0.4380f), new Vector3(0.8212f,4.6710f,0.4382f), new Vector3(0.8272f,4.7709f,0.4363f),
                new Vector3(0.8572f,4.5687f,0.3527f), new Vector3(0.8631f,4.6685f,0.3553f), new Vector3(0.8691f,4.7683f,0.3559f)},
            new[]{new Vector3(0.8290f,4.8008f,0.4354f), new Vector3(0.8347f,4.8956f,0.4324f), new Vector3(0.8404f,4.9905f,0.4298f),
                new Vector3(0.8709f,4.7983f,0.3559f), new Vector3(0.8766f,4.8931f,0.3554f), new Vector3(0.8823f,4.9880f,0.3551f)}};
        static readonly Vector3 FrontNormal = new Vector3(.8841f,-.0460f,.4651f);
        // Outer face of the ruddervator along its leading edge (paint.tails): aft edge top to foot, front edge top to foot.
        static readonly Vector3[][] RearStrips = {
            new[]{new Vector3(3.9897f,17.8134f,1.2446f), new Vector3(3.5876f,17.4680f,0.9070f), new Vector3(3.1855f,17.1227f,0.5695f),
                new Vector3(3.9881f,17.7581f,1.2465f), new Vector3(3.5856f,17.4127f,0.9093f), new Vector3(3.1836f,17.0673f,0.5717f)}};
        static readonly Vector3 RearNormal = new Vector3(.6414f,0f,-.7672f);
        // Coloured lamp and white strobe behind the glazing of the clipped wing tip (aero.lamp). The lenses close over the drawn bulbs.
        static readonly Vector3 TipLamp = new Vector3(6.617f,11.925f,.0057f), TipStrobe = new Vector3(6.617f,12.025f,.0061f);
        // Red light on the spine behind the cabin, white lights on the two rear points of the body. Their dark housings are made here.
        static readonly Vector3 Spine = new Vector3(0f,10.000f,.9200f), SpineNormal = new Vector3(0f,.1515f,.9885f), TailLamp = new Vector3(2.050f,20.168f,-.119f);
        // Landing and taxi lamps on the nose leg: x, station, h, lens radius (undercarriage_rig.py N_LAMP, N_TAXI).
        static readonly Vector4[] LegLamps = {
            new Vector4(0f,4.5581f,-.6299f,.062f), new Vector4(-.118f,4.5490f,-.9767f,.036f)};
        const float Bezel = .004f;                                   // the drawn lip covers this much of the lens
        const float BeamDown = 4.6f;                                 // degrees; 3.2 below the horizon standing

        static Vector3 Body(Vector3 p,int side) => new Vector3(side*p.x,p.z,Rig.Datum-p.y);

        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes)
        {
            var root=a.transform;
            var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var installed=new HashSet<string>();
            var strobes=a.gameObject.AddComponent<StrobeLamps>();
            strobes.gates=new GameObject[2];
            Material glow=null;
            foreach(var row in Fields.Get<Array>(a.GetComponent<NavLights>(),"navLights"))
            {
                var renderer=Fields.Get<Renderer>(row,"renderer");
                var lamp=renderer.transform;
                string name=lamp.name;
                bool nose=name=="gearLight_F";
                bool tip=name=="navlight_L" || name=="navlight_R";
                bool forward=name=="slimelight_FL" || name=="slimelight_FR";
                bool aft=name=="slimelight_RL" || name=="slimelight_RR";
                if(!(nose || tip || forward || aft)) continue;
                if(!installed.Add(name))throw new InvalidOperationException("Repeated YF-23 lamp "+name);
                int d=name.EndsWith("L",StringComparison.Ordinal) ? -1 : 1;
                string side=d<0 ? "L" : "R";
                var owner=parts[nose || forward ? "cockpit" : tip ? "wingtip_"+side : "elevator_"+side];
                // The rear strips turn with the ruddervator.
                lamp.SetParent(nose ? nodes["gear_F_sprung"] : aft ? nodes["YF23_Pivot_elevator_"+side] : owner.transform,false);
                lamp.localScale=Vector3.one;
                Vector3 center,facing;
                Mesh lens;
                Color tint;
                if(nose)
                {
                    center=(Body(LegLamps[0],1)+Body(LegLamps[1],1))*.5f;
                    facing=Vector3.forward;
                    lens=Cluster(center);
                    tint=new Color(.78f,.79f,.73f);
                }
                else if(tip)
                {
                    center=Body(TipLamp,d);
                    facing=new Vector3(d,0f,.10f);
                    lens=Join("Tip",new[]{Glass(.0145f,.0145f,.0245f,1f,true)},new[]{Vector3.zero});
                    tint=d<0 ? new Color(.64f,.028f,.024f) : new Color(.023f,.58f,.18f);
                    glow=Fields.Get<Material>(row,"litMaterial");
                }
                else
                {
                    center=Body(Middle(forward ? FrontStrips : RearStrips),d);
                    facing=Body(forward ? FrontNormal : RearNormal,d)-Body(Vector3.zero,d);
                    lens=null;                                      // needs the final lamp pose
                    tint=new Color(.43f,.49f,.37f);
                }
                lamp.SetPositionAndRotation(root.TransformPoint(center),root.rotation*Quaternion.LookRotation(facing,Vector3.up));
                if(!lens)lens=Strips(root,lamp,forward ? FrontStrips : RearStrips,facing.normalized,d);
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="YF23_Cold_"+name,color=tint};
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.forceRenderingOff=false;
                renderer.enabled=true;
                lamp.gameObject.SetActive(true);
                Fields.Set(row,"part",owner);
                var objects=Fields.Get<GameObject[]>(row,"objects");
                foreach(var obj in objects)
                {
                    if(!obj)continue;
                    obj.transform.SetParent(lamp,false);
                    obj.transform.localPosition=Vector3.zero;
                    obj.transform.localRotation=nose ? Quaternion.Euler(BeamDown,0,0) : Quaternion.identity;
                }
                if(tip)strobes.gates[d<0 ? 0 : 1]=objects.First(o=>o);
            }
            if(installed.Count!=7)throw new InvalidOperationException("YF-23 light rows "+installed.Count+"/7");

            // Three flashing lenses and two steady white tail lights. They follow the native lamps.
            var lit=new List<Renderer>();
            Renderer Extra(string name,UnitPart owner,Vector3 at,Vector3 facing,Mesh mesh,Color color)
            {
                var lens=new GameObject("YF23_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(owner.transform,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Quaternion.LookRotation(facing,facing.y>.9f ? Vector3.forward : Vector3.up));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                r.sharedMaterial=Luminous(shader,glow,"YF23_"+name,color);
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false;
                r.enabled=false;
                return r;
            }
            // Base and unlit lens where the art draws no fixture. Always shown.
            void Housing(string name,UnitPart owner,Vector3 at,Vector3 facing,Mesh mesh,Color color)
            {
                var r=Extra(name+"_Base",owner,at,facing,mesh,color);
                r.sharedMaterial=new Material(shader){name="YF23_Cold_"+name,color=color};
                r.receiveShadows=true;
                r.enabled=true;
            }
            var white=new Color(1f,.97f,.92f);
            foreach(int d in new[]{-1,1})
                lit.Add(Extra("Strobe_Tip_"+(d<0 ? "L" : "R"),parts["wingtip_"+(d<0 ? "L" : "R")],Body(TipStrobe,d),new Vector3(d,0,-.10f),
                    Join("Strobe",new[]{Glass(.0115f,.0115f,.0185f,1f,true)},new[]{Vector3.zero}),white));
            var up=Body(SpineNormal,1)-Body(Vector3.zero,1);
            Housing("Beacon",parts["YF23"],Body(Spine,1),up,Join("BeaconBase",new[]{Glass(.040f,.048f,.0070f,1f),Glass(.0300f,.0362f,.0190f,1f,true)},new[]{Vector3.zero,Vector3.zero}),new Color(.13f,.020f,.018f));
            lit.Add(Extra("Beacon",parts["YF23"],Body(Spine,1),up,
                Join("Beacon",new[]{Glass(.0315f,.0378f,.0205f,1f,true)},new[]{Vector3.zero}),new Color(1f,.006f,.003f)));     // at level 8 green and blue must stay far below 1, or the lens turns cream
            strobes.flashing=lit.ToArray();
            strobes.owners=new[]{parts["wingtip_L"],parts["wingtip_R"],parts["YF23"]};
            strobes.tailLights=new Renderer[2];
            strobes.tails=new[]{parts["tail_L"],parts["tail_R"]};
            for(int i=0;i<2;i++)
            {
                var at=Body(TailLamp,i==0 ? -1 : 1);
                Housing("TailLight_"+(i==0 ? "L" : "R"),strobes.tails[i],at,Vector3.back,Join("TailBase",new[]{Glass(.0230f,.0105f,.0060f,1f),Glass(.0160f,.0070f,.0170f,1f,true)},new[]{Vector3.zero,Vector3.zero}),new Color(.30f,.31f,.30f));
                strobes.tailLights[i]=Extra("TailLight_"+(i==0 ? "L" : "R"),strobes.tails[i],at,Vector3.back,
                    Join("Tail",new[]{Glass(.0168f,.0076f,.0180f,1f,true)},new[]{Vector3.zero}),white);
            }
            strobes.steady=strobes.tailLights[1];
        }

        static Vector3 Middle(Vector3[][] strips)
        {
            var sum=Vector3.zero; int n=0;
            foreach(var strip in strips)foreach(var p in strip){sum+=p;n++;}
            return sum/n;
        }

        // Same brightness as the native lit lens, own colour.
        static Material Luminous(Shader shader,Material native,string name,Color color)
        {
            float level=native && native.HasProperty("_EmissionColor") ? native.GetColor("_EmissionColor").maxColorComponent : 0f;
            if(level<1f)level=8f;
            var mat=new Material(shader){name=name,color=color*.3f};
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor",color*level);
            return mat;
        }

        static Mesh Cluster(Vector3 origin)=>Join("Landing",
            LegLamps.Select(p=>Glass(p.w-Bezel,p.w-Bezel,.009f,1f)).ToArray(),LegLamps.Select(p=>Body(p,1)-origin).ToArray());

        // Strips that keep the curve of the skin below them, all in one mesh.
        static Mesh Strips(Transform root,Transform lamp,Vector3[][] strips,Vector3 normal,int d)
        {
            var points=new Vector3[12*strips.Length]; var uv=new Vector2[points.Length];
            var tri=new List<int>();
            for(int s=0;s<strips.Length;s++)
            {
                int first=12*s;
                for(int i=0;i<6;i++)
                    for(int k=0;k<2;k++)
                    {
                        points[first+6*k+i]=lamp.InverseTransformPoint(root.TransformPoint(Body(strips[s][i],d)+normal*(k==0 ? Proud : -.004f)));
                        uv[first+6*k+i]=new Vector2(.05f+.45f*(i%3),i<3 ? .95f : .05f);
                    }
                // Face, then the four side walls. The left strip is a mirror image, so its winding turns.
                void Quad(int a,int b,int c,int e)
                {
                    a+=first;b+=first;c+=first;e+=first;
                    tri.AddRange(d>0 ? new[]{a,b,c,a,c,e} : new[]{a,c,b,a,e,c});
                }
                for(int i=0;i<2;i++){Quad(i+1,i,i+3,i+4);Quad(i,i+1,i+7,i+6);Quad(i+4,i+3,i+9,i+10);}
                Quad(3,0,6,9);Quad(2,5,11,8);
            }
            var mesh=new Mesh{name="YF23_FormationGlass",vertices=points,uv=uv,triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }

        sealed class Shell { internal Vector3[] points; internal Vector2[] uv; internal int[] tri; }
        static Mesh Join(string name,Shell[] shells,Vector3[] offsets)
        {
            var points=new List<Vector3>(); var uv=new List<Vector2>(); var tri=new List<int>();
            for(int i=0;i<shells.Length;i++)
            {
                int first=points.Count;
                foreach(var p in shells[i].points)points.Add(p+offsets[i]);
                uv.AddRange(shells[i].uv);
                foreach(int t in shells[i].tri)tri.Add(first+t);
            }
            var mesh=new Mesh{name="YF23_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }

        // A round (exponent 1) or squared lens that faces +z. Its skirt reaches back into the socket.
        static Shell Glass(float rx,float ry,float depth,float exponent,bool bulb=false)
        {
            const int n=24;
            Vector2[] rings=bulb ? new[]{new Vector2(-.12f,.99f),new Vector2(.0f,1.0f),
                new Vector2(.45f,.92f),new Vector2(.77f,.70f),new Vector2(.94f,.40f),
                new Vector2(1.0f,.11f)} :
                new[]{new Vector2(-1.45f,1f),new Vector2(.46f,1f),new Vector2(1f,.945f)};
            var points=new Vector3[n*rings.Length];
            var uv=new Vector2[points.Length];
            var tri=new List<int>(n*6*rings.Length);
            float Arc(float t)=>Mathf.Sign(t)*Mathf.Pow(Mathf.Abs(t)<.000001f ? 0f : Mathf.Abs(t),exponent);
            for(int r=0;r<rings.Length;r++)
            for(int i=0;i<n;i++)
            {
                float t=2*Mathf.PI*i/n;
                float x=Arc(Mathf.Cos(t))*rings[r].y,y=Arc(Mathf.Sin(t))*rings[r].y;
                int a=r*n+i,b=r*n+(i+1)%n;
                points[a]=new Vector3(rx*x,ry*y,depth*rings[r].x);
                uv[a]=new Vector2(.5f+.45f*x,.5f+.45f*y);
                if(r+1<rings.Length)tri.AddRange(new[]{a,b,b+n,a,b+n,a+n});
                else if(i>0 && i<n-1)tri.AddRange(new[]{r*n,a,b});
            }
            return new Shell{points=points,uv=uv,tri=tri.ToArray()};
        }
    }

    // Double flash every 1.2 s while the native position lamps are lit. No light sources, no allocation.
    public sealed class StrobeLamps : MonoBehaviour
    {
        public GameObject[] gates;                                   // native light objects of the left and right tip lamps
        public Renderer[] flashing;                                  // tip left, tip right, spine
        public UnitPart[] owners;
        public Renderer[] tailLights;                                // steady white, left and right
        public Renderer steady;                                      // the right one, read by QA/Views.cs
        public UnitPart[] tails;
        int state=-1;

        void Update()
        {
            float t=Mathf.Repeat(Time.time,1.2f);
            bool tips=t<.06f || t>.16f && t<.22f, spine=t>.60f && t<.68f || t>.78f && t<.86f;
            bool left=gates[0] && gates[0].activeInHierarchy, right=gates[1] && gates[1].activeInHierarchy;
            bool any=left || right;
            int now=(tips && left ? 1 : 0)|(tips && right ? 2 : 0)|(spine && any ? 4 : 0)|(any ? 8 : 0);
            if(now==state)return;
            state=now;
            for(int i=0;i<flashing.Length;i++)
                if(flashing[i])flashing[i].enabled=(now&1<<i)!=0 && owners[i] && !owners[i].IsDetached();
            for(int i=0;i<tailLights.Length;i++)
                if(tailLights[i])tailLights[i].enabled=(now&8)!=0 && tails[i] && !tails[i].IsDetached();
        }
    }
}
