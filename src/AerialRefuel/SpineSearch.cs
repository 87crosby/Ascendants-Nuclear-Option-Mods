using System;
using UnityEngine;

// Looks for a clean dry spine point behind the canopy on an aircraft without a table entry (receivers.md 4). Pure: the casts come through IHullProbe.
namespace AerialRefuel
{
    /// <summary>Casts against the aircraft's own colliders, root frame.</summary>
    public interface IHullProbe
    {
        /// <summary>Highest skin straight down at x,z. bad = canopy or other surface no boom may touch.</summary>
        bool Down(float x,float z,out float y,out bool bad);
        bool Blocked(Vector3 from,Vector3 direction,float length);
    }

    /// <summary>Runs in small steps: call Step with a budget of casts until Done.</summary>
    public sealed class SpineSearch
    {
        public const float Pitch=14f,Horizon=17f,SideDrop=.22f,MaxPenalty=5f;
        const float Dz=.1f,Gap=1.6f;
        readonly IHullProbe hull; readonly float eyeY,start,end,top; readonly float[] height; readonly bool[] ok; int row,pick; float best=float.MaxValue; int bestRow=-1;
        public bool Done { get; private set; }
        /// <summary>A usable point was found. Weak = it broke one of the rules a little.</summary>
        public bool Found { get; private set; }
        public bool Weak=>best>0f;
        public float Penalty=>best;
        public Vector3 Point { get; private set; }
        public Vector3 Normal { get; private set; }=Vector3.up;

        /// <summary>eyeY = pilot eye height, rearCrewZ = rearmost seat less than 6 m behind the eye, noseZ and tailZ = ends of the hull, length = aircraft length.</summary>
        public SpineSearch(IHullProbe hull,float eyeY,float rearCrewZ,float noseZ,float tailZ,float length)
        {
            this.hull=hull; this.eyeY=eyeY; start=rearCrewZ-Gap; end=Mathf.Max(start-Mathf.Max(5f,.30f*length),tailZ+.5f); top=Mathf.Min(noseZ,start+80f);
            int n=start>end&&top>end?Mathf.Clamp((int)((top-end+.8f)/Dz)+1,0,1200):0; height=new float[n]; ok=new bool[n];
            if(n==0) Done=true;
        }
        float Z(int i)=>top-i*Dz;
        /// <summary>Uses about this many casts, then returns Done.</summary>
        public bool Step(int casts)
        {
            while(!Done&&casts>0)
            {
                if(row<height.Length)
                {
                    float z=Z(row); bool hit=hull.Down(0f,z,out float y,out bool bad); casts--;
                    height[row]=hit?y:float.NaN; ok[row]=hit&&!bad&&z<=start&&z>=end&&y>eyeY-2.5f; row++; continue;
                }
                if(pick>=height.Length){ Finish(); break; }
                if(ok[pick]){ float p=Judge(pick,ref casts); if(p<best){ best=p; bestRow=pick; } if(p<=0f){ Finish(); break; } }
                pick++; casts--;
            }
            return Done;
        }
        float At(float z)
        {
            float f=(top-z)/Dz; int i=Mathf.Clamp((int)f,0,height.Length-1),k=Mathf.Min(i+1,height.Length-1); f=Mathf.Clamp01(f-i);
            float a=height[i],b=height[k]; return float.IsNaN(a)?b:float.IsNaN(b)?a:a+(b-a)*f;
        }
        float Judge(int i,ref int casts)
        {
            float z=Z(i),y=height[i],ahead=At(z+.25f),aft=At(z-.25f); if(float.IsNaN(ahead)||float.IsNaN(aft)) return float.MaxValue;
            float penalty=Mathf.Max(0f,Mathf.Abs((float)Math.Atan2(aft-ahead,.5f)*57.29578f)-Pitch),horizon=-90f;
            for(int k=0;k<i-2;k++) if(!float.IsNaN(height[k])) horizon=Mathf.Max(horizon,(float)Math.Atan2(height[k]-y,Z(k)-z)*57.29578f);
            penalty+=Mathf.Max(0f,horizon-Horizon); if(penalty>=best) return penalty;
            for(int s=-1;s<=1;s+=2){ float side=hull.Down(.3f*s,z,out float v,out _)?Mathf.Abs(v-y):1f; casts--; penalty+=60f*Mathf.Max(0f,side-SideDrop); }
            if(penalty>=best) return penalty;
            for(int e=20;e<=40;e+=10) for(int a=-8;a<=8;a+=8)
            {
                double el=e*Math.PI/180,az=a*Math.PI/180; casts--;
                if(hull.Blocked(new Vector3(0f,y+.15f,z),new Vector3((float)(Math.Sin(az)*Math.Cos(el)),(float)Math.Sin(el),(float)(Math.Cos(az)*Math.Cos(el))),30f)) return penalty+25f;
            }
            return penalty;
        }
        void Finish()
        {
            Done=true; if(bestRow<0||best>MaxPenalty) return; Found=true; float z=Z(bestRow); Point=new Vector3(0f,height[bestRow],z);
            // Median of pair slopes over +-.6 m: hull facets make single slopes jump.
            var slope=new System.Collections.Generic.List<float>(64);
            for(int i=Math.Max(0,bestRow-6);i<=bestRow+6&&i<height.Length;i++) for(int k=i+3;k<=bestRow+6&&k<height.Length;k++) if(!float.IsNaN(height[i])&&!float.IsNaN(height[k])) slope.Add((height[i]-height[k])/((k-i)*Dz));
            if(slope.Count==0) return; slope.Sort(); float m=slope[slope.Count/2],q=1f/(float)Math.Sqrt(1+m*m); Normal=new Vector3(0f,q,-m*q);
        }
    }
}
