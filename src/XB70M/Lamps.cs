using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XB70M
{
    // Build new lens surfaces on the stock switching rows. The luminous
    // materials, gear callbacks, flare systems and light timing stay native.
    internal static class Lamps
    {
        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes)
        {
            var controls=a.GetComponent<NavLights>();
            var stock=Fields.Get<Array>(controls,"navLights");
            var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var installed=new HashSet<string>();
            foreach(var row in stock)
            {
                var renderer=Fields.Get<Renderer>(row,"renderer");
                var lamp=renderer.transform;
                string name=lamp.name;
                bool nose=name=="gearLight_F";
                bool tip=name=="navlight_L" || name=="navlight_R";
                bool forward=name=="slimelight_FL" || name=="slimelight_FR";
                bool aft=name=="slimelight_RL" || name=="slimelight_RR";
                if(!(nose || tip || forward || aft)) continue;
                if(!installed.Add(name))throw new InvalidOperationException("Repeated XB-70M lamp "+name);
                string side=name.EndsWith("L",StringComparison.Ordinal) ? "L" : "R";
                int d=side=="L" ? -1 : 1;
                var owner=parts[nose ? "XB70M" : tip ? "wingtip_"+side :
                                    forward ? "intake_"+side : "engine_"+side];
                var support=nose ? nodes["gear_F_sprung"] :
                            tip ? nodes["XB70M_Pivot_wingtip_"+side] : owner.transform;
                Vector3 center,normal;
                Mesh lens;
                Color tint;
                if(nose)
                {
                    // In front of the polished reflector on the sprung strut.
                    center=new Vector3(0,-2.858f,11.349f);
                    normal=Vector3.forward;
                    lens=Glass("Landing",.087f,.087f,.013f,1f);
                    tint=new Color(.78f,.79f,.73f);
                }
                else if(tip)
                {
                    center=new Vector3(d*15.975f,0,-18.32f);
                    normal=Vector3.right*d;
                    lens=Glass("Tip",.153f,.091f,.077f,1f,true);
                    tint=d<0 ? new Color(.64f,.028f,.024f) : new Color(.023f,.58f,.18f);
                }
                else
                {
                    // Interpolate the two straight flank strips in engines.py.
                    // Station increases aft, so its outward normal points forward.
                    float q=forward ? 32.25f : 48.125f;
                    float slope=forward ? (4.197f-3.646f)/4f : (4.604f-4.592f)/4.14f;
                    float beam=forward ? 3.646f+slope*(q-31f) : 4.592f+slope*(q-44.8f);
                    const float bevel=.021f/1.984f;
                    const float height=-1.368f;
                    float x=beam+bevel*(height+.415f);
                    center=new Vector3(d*x,height,37.5f-q);
                    normal=new Vector3(d,-bevel,slope).normalized;
                    lens=Glass("Formation",.503f,.041f,.011f,.235f);
                    tint=new Color(.43f,.49f,.37f);
                }
                lamp.SetParent(support,false);
                lamp.localScale=Vector3.one;
                lamp.SetPositionAndRotation(a.transform.TransformPoint(center),
                    a.transform.rotation*Quaternion.LookRotation(normal,Vector3.up));
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="XB70M_Cold_"+name,color=tint};
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.forceRenderingOff=false;
                renderer.enabled=true;
                lamp.gameObject.SetActive(true);
                Fields.Set(row,"part",owner);
                foreach(var obj in Fields.Get<GameObject[]>(row,"objects"))
                {
                    if(!obj)continue;
                    obj.transform.SetParent(lamp,false);
                    obj.transform.localPosition=Vector3.zero;
                    obj.transform.localRotation=nose ? Quaternion.Euler(4.6f,0,0) : Quaternion.identity;
                }
            }
            if(installed.Count!=7)throw new InvalidOperationException("XB-70M light rows "+installed.Count+"/7");
        }

        // Recess the lower skirt into the physical socket. The five tip
        // sections wrap the spherical cover rather than cutting through it.
        static Mesh Glass(string name,float rx,float ry,float depth,float exponent,bool bulb=false)
        {
            const int n=24;
            Vector2[] rings=bulb ? new[]{new Vector2(-.12f,.99f),new Vector2(.0f,1.043f),
                new Vector2(.45f,.96f),new Vector2(.77f,.727f),new Vector2(.964f,.424f),
                new Vector2(1.064f,.115f)} :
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
            var mesh=new Mesh{name="XB70M_"+name+"Glass",vertices=points,uv=uv,triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
