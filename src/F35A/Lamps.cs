using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace F35A
{
    // New lens surfaces on the seven stock switching rows, seated in the fixtures the art draws.
    // Luminous materials, gear callbacks and switching stay native; StrobeLamps follows them.
    // Points are art metres (x right, station, h above the engine axis), right side; the left side mirrors.
    internal static class Lamps
    {
        const float Proud = .0065f;                                  // over the skin; the drawn strips are 3.5 mm
        // Formation strips, three points along one edge and three along the other, seen from outside clockwise.
        // Cowl sides, two on each side (body_outside.py): upper edge front to aft, lower edge front to aft.
        static readonly Vector3[][] FrontStrips = {
            new[]{new Vector3(1.5777f,4.770f,-0.090f), new Vector3(1.5977f,4.920f,-0.090f), new Vector3(1.6147f,5.070f,-0.090f),
                new Vector3(1.5593f,4.770f,-0.130f), new Vector3(1.5803f,4.920f,-0.130f), new Vector3(1.5988f,5.070f,-0.130f)},
            new[]{new Vector3(1.6298f,5.240f,-0.090f), new Vector3(1.6408f,5.395f,-0.090f), new Vector3(1.6503f,5.550f,-0.090f),
                new Vector3(1.6145f,5.240f,-0.130f), new Vector3(1.6257f,5.395f,-0.130f), new Vector3(1.6349f,5.550f,-0.130f)}};
        static readonly Vector3 FrontNormal = new Vector3(.918f,-.085f,-.387f);
        // Outer side of the fin along its leading edge (paint.py): aft edge top to foot, front edge top to foot.
        static readonly Vector3[][] RearStrips = {
            new[]{new Vector3(2.0273f,13.2143f,1.8497f), new Vector3(1.8790f,12.8413f,1.4270f), new Vector3(1.7311f,12.4684f,1.0051f),
                new Vector3(2.0257f,13.1703f,1.8503f), new Vector3(1.8773f,12.7973f,1.4276f), new Vector3(1.7293f,12.4244f,1.0057f)}};
        static readonly Vector3 RearNormal = new Vector3(.9385f,0f,-.3453f);
        // Position lamp and strobe side by side in the tray of the clipped wing tip (aero.py lamp).
        static readonly Vector3 TipLamp = new Vector3(5.302f,10.5415f,.120f), TipStrobe = new Vector3(5.302f,10.6515f,.120f);
        // Red light on the spine (body_outside.py), white lights in the ends of the fin fairings (empennage.py details).
        static readonly Vector3 Spine = new Vector3(0f,10.600f,.9018f), TailLamp = new Vector3(1.417f,13.9895f,.2515f);
        // Landing and taxi lamps on the nose leg: x, station, h, lens radius (undercarriage_rig.py N_LAMP, N_TAXI).
        static readonly Vector4[] LegLamps = {
            new Vector4(0f,4.0354f,-.9601f,.062f), new Vector4(.105f,4.0607f,-1.1751f,.036f)};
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
                if(!installed.Add(name))throw new InvalidOperationException("Repeated F-35A lamp "+name);
                int d=name.EndsWith("L",StringComparison.Ordinal) ? -1 : 1;
                string side=d<0 ? "L" : "R";
                var owner=parts[nose ? "belly_F" : tip ? "wingtip_"+side : forward ? "intake_"+side : "fin_"+side];
                lamp.SetParent(nose ? nodes["gear_F_sprung"] : owner.transform,false);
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
                    facing=new Vector3(d,0f,.15f);
                    lens=Join("Tip",new[]{Glass(.0212f,.0212f,.0235f,1f,true)},new[]{Vector3.zero});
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
                renderer.sharedMaterial=new Material(shader){name="F35A_Cold_"+name,color=tint};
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
            if(installed.Count!=7)throw new InvalidOperationException("F-35A light rows "+installed.Count+"/7");

            // Three flashing lenses and two steady white tail lights. They follow the native lamps.
            var lit=new List<Renderer>();
            Renderer Extra(string name,UnitPart owner,Vector3 at,Vector3 facing,Mesh mesh,Color color)
            {
                var lens=new GameObject("F35A_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(owner.transform,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Quaternion.LookRotation(facing,facing.y>.9f ? Vector3.forward : Vector3.up));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                r.sharedMaterial=Luminous(shader,glow,"F35A_"+name,color);
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false;
                r.enabled=false;
                return r;
            }
            var white=new Color(1f,.97f,.92f);
            foreach(int d in new[]{-1,1})
                lit.Add(Extra("Strobe_Tip_"+(d<0 ? "L" : "R"),parts["wingtip_"+(d<0 ? "L" : "R")],Body(TipStrobe,d),new Vector3(d,0,-.10f),
                    Join("Strobe",new[]{Glass(.0162f,.0162f,.0185f,1f,true)},new[]{Vector3.zero}),white));
            lit.Add(Extra("Beacon",parts["F35A"],Body(Spine,1),Vector3.up,
                Join("Beacon",new[]{Glass(.0315f,.0378f,.0205f,1f,true)},new[]{Vector3.zero}),new Color(1f,.006f,.003f)));     // at level 8 green and blue must stay far below 1, or the lens turns cream
            strobes.flashing=lit.ToArray();
            strobes.owners=new[]{parts["wingtip_L"],parts["wingtip_R"],parts["F35A"]};
            strobes.tailLights=new Renderer[2];
            strobes.tails=new[]{parts["boom_L"],parts["boom_R"]};
            for(int i=0;i<2;i++)
                strobes.tailLights[i]=Extra("TailLight_"+(i==0 ? "L" : "R"),strobes.tails[i],Body(TailLamp,i==0 ? -1 : 1),new Vector3(0,.177f,-.984f),
                    Join("Tail",new[]{Glass(.0164f,.0164f,.0200f,1f,true)},new[]{Vector3.zero}),white);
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
            var mesh=new Mesh{name="F35A_FormationGlass",vertices=points,uv=uv,triangles=tri.ToArray()};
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
            var mesh=new Mesh{name="F35A_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
