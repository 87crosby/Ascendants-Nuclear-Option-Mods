using System;
using UnityEngine;

namespace Mi26
{
    // Standby and flight engineer dials on one sheet of five by two cells.
    internal sealed partial class InstrumentPanel
    {
        internal const int DialColumns=5,DialRows=2;
        internal struct DialReadings { internal float pitch,bank,second; internal int attitude,dual; }

        internal void StandbyDials(Dial[] dials,float[] values,in DialReadings a)
        {
            Dials(dials,values,DialColumns);
            if(a.dual>=0)
            {
                // Second pointer of the tachometer: mean engine speed.
                float x=(a.dual%DialColumns+.5f)*DialSize,y=(a.dual/DialColumns+.5f)*DialSize,angle=DialAngle(dials[a.dual],a.second);
                Radial(x,y,angle,8,52,2.2f,Faint);Radial(x,y,angle,46,60,4.4f,Faint);
                Disc(x,y,7,Weight);
            }
            if(a.attitude>=0)Ball8((a.attitude%DialColumns+.5f)*DialSize,(a.attitude/DialColumns+.5f)*DialSize,a.pitch,a.bank);
        }

        static readonly Color32 PaintSky=Rgb(38,72,96),PaintEarth=Rgb(66,44,24);
        void Ball8(float cx,float cy,float pitch,float bank)
        {
            const float r=68,unit=1.7f;
            float sine=-MathF.Sin(bank*Rad),cosine=MathF.Cos(bank*Rad),lift=Math.Clamp(pitch*unit,-r+8,r-8);
            Disc(cx,cy,88.6f,Enamel);
            for(int y=Round((cy-r)*S);y<Round((cy+r)*S);y++)
                for(int x=Round((cx-r)*S);x<Round((cx+r)*S);x++)
                {
                    float u=(x+.5f)/S-cx,v=(y+.5f)/S-cy,from=u*u+v*v;
                    if(from>r*r)continue;
                    float up=lift+v*cosine+u*sine;
                    // Matt paint, darker toward the rim of the drum.
                    int shade=(int)(110*from/(r*r));
                    Pixels[y*Width+x]=MathF.Abs(up)<1.1f?Engraved:Mix(up>0?PaintSky:PaintEarth,Well,shade);
                }
            Arc(cx,cy,r,0,360,2.4f,Weight);
            for(int p=-20;p<=20;p+=10)
            {
                float rise=(p*unit)-lift,half=p%20==0?16:9;
                if(p==0 || MathF.Abs(rise)>r-14)continue;
                float x=cx+sine*rise,y=cy+cosine*rise;
                Line(x-half*cosine,y+half*sine,x+half*cosine,y-half*sine,1.8f,Engraved);
            }
            for(int k=-60;k<=60;k+=k>=-30 && k<30?10:30)Radial(cx,cy,k,k%30==0?72:75,84,k%30==0?2.8f:1.8f,k%30==0?Engraved:Faint);
            Span<float> t=stackalloc float[]{cx+sine*70,cy+cosine*70,cx+sine*58-cosine*6,cy+cosine*58+sine*6,cx+sine*58+cosine*6,cy+cosine*58-sine*6};
            Fill(t,Lance);
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?6.4f:3.4f;var c=pass==0?Well:Lance;
                Line(cx-46,cy,cx-18,cy,w,c);Line(cx+18,cy,cx+46,cy,w,c);Line(cx-18,cy,cx-18,cy-7,w,c);Line(cx+18,cy,cx+18,cy-7,w,c);
                Disc(cx,cy,pass==0?4:2.6f,c);
            }
        }
    }
}
