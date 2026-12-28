using System;
using UnityEngine;

namespace Z9
{
    // Black enamel dials with engraved marks, drawn as one sheet. Pointers and
    // counters are laid over a stored picture of the faces.
    internal sealed partial class InstrumentPanel
    {
#pragma warning disable 0649 // not every cabin needs every option
        internal struct Dial
        {
            internal string title,unit;
            internal float min,max,low,high;
            internal bool compass,small,clock;
            // Marks with a numeral, and what the numerals are divided by.
            internal int steps,per;
        }
#pragma warning restore 0649
        internal const float DialSize=192;
        static readonly Color32 Enamel=Rgb(13,14,14),Collar=Rgb(44,46,45),CollarEdge=Rgb(74,75,71),
            Engraved=Rgb(212,207,190),Faint=Rgb(126,124,114),Lance=Rgb(228,223,206),Weight=Rgb(62,62,58),
            Well=Rgb(4,5,5),Band=Rgb(52,120,58),Limit=Rgb(170,44,30);
        Color32[] faces;

        // Smooth value noise in the range 0 to 1.
        static float Hash(int x,int y)
        {
            uint n=(uint)(x*374761393+y*668265263);
            n=(n^(n>>13))*1274126177u;
            return ((n^(n>>16))&0xffff)/65535f;
        }
        static float Grain(float x,float y)
        {
            int ix=(int)MathF.Floor(x),iy=(int)MathF.Floor(y);
            float u=x-ix,v=y-iy;u=u*u*(3-2*u);v=v*v*(3-2*v);
            float a=Hash(ix,iy),b=Hash(ix+1,iy),c=Hash(ix,iy+1),d=Hash(ix+1,iy+1);
            return a+(b-a)*u+(c-a)*v+(a-b-c+d)*u*v;
        }

        static float DialAngle(in Dial d,float value)=>d.compass?value:-135+270*Math.Clamp((value-d.min)/(d.max-d.min),0f,1f);

        void DialFace(in Dial d,float cx,float cy)
        {
            Disc(cx,cy,95.5f,Collar);Arc(cx,cy,90,0,360,2.2f,CollarEdge);Disc(cx,cy,88.6f,Enamel);
            if(d.high>d.low)
            {
                Arc(cx,cy,83.5f,DialAngle(d,d.low),DialAngle(d,d.high),4.4f,Band);
                Radial(cx,cy,DialAngle(d,d.high),74,87,3.2f,Limit);
            }
            if(d.clock)
            {
                for(int i=0;i<60;i++)Radial(cx,cy,i*6,i%5==0?72:80,86,i%5==0?3f:1.6f,i%5==0?Engraved:Faint);
                for(int i=0;i<4;i++)Value(cx+57*MathF.Sin(i*90*Rad),cy+57*MathF.Cos(i*90*Rad)-7.2f,i==0?12:i*3,0,Engraved);
                Label(cx,cy+21,d.title,5,Engraved);
                return;
            }
            // Small dials carry fewer, larger numerals.
            int marks=d.steps>0?d.steps:6,steps=d.compass?36:marks*5,face=d.small?0:5;
            float drop=d.small?7.2f:5.4f;
            for(int i=0;i<=(d.compass?steps-1:steps);i++)
            {
                float angle=d.compass?i*10:-135+270f*i/steps;
                bool major=d.compass?i%3==0:i%5==0;
                Radial(cx,cy,angle,major?72:78,86,major?3f:1.8f,major?Engraved:Faint);
                if(!major)continue;
                float u=cx+57*MathF.Sin(angle*Rad),v=cy+57*MathF.Cos(angle*Rad)-drop;
                if(!d.compass)Value(u,v,Round((d.min+(d.max-d.min)*i/steps)/Math.Max(1,d.per)),face,Engraved);
                else if(i%9==0)Label(u,cy+57*MathF.Cos(angle*Rad)-7.2f,i==0?"N":i==9?"E":i==18?"S":"W",0,Engraved);
                else if(!d.small)Value(u,v,i,5,Faint,0,2);
            }
            Label(cx,cy+21,d.title,face,Engraved);
            if(!d.compass)Label(cx,cy-29,d.unit,5,Faint);
            float well=cy-(d.compass?38:73);
            Box(cx-22,well,44,16,Well);Cell(cx-23,well-1,46,18,Weight,1.6f);
        }

        // Handling marks: thinned filling in the engraving, dust on the enamel.
        void Weather()
        {
            for(int y=0;y<Height;y++)
                for(int x=0;x<Width;x++)
                {
                    int i=y*Width+x;var p=Pixels[i];
                    float fine=Grain(x*.31f,y*.31f),broad=Grain(x*.035f+40,y*.035f);
                    int light=Math.Max(p.r,Math.Max(p.g,p.b));
                    if(light>60)
                    {
                        float worn=Math.Clamp((fine*.65f+broad*.5f-.62f)*2.6f,0f,.62f);
                        Pixels[i]=Mix(p,Enamel,(int)(255*worn));
                    }
                    else
                    {
                        int dust=(int)((broad-.45f)*9+(fine-.5f)*4);
                        Pixels[i]=Rgb((byte)Math.Clamp(p.r+dust,0,255),(byte)Math.Clamp(p.g+dust,0,255),(byte)Math.Clamp(p.b+dust,0,255));
                    }
                }
        }

        // The engine gauges are 27 mm wide: a green arc, five marks, the name and a pointer.
        const float SmallSize=DialSize/3;
        void SmallFace(in Dial d,float cx,float cy)
        {
            Disc(cx,cy,31.6f,Collar);Disc(cx,cy,29.4f,Enamel);
            Arc(cx,cy,26.6f,DialAngle(d,d.low),DialAngle(d,d.high),3.6f,Band);
            Radial(cx,cy,DialAngle(d,d.high),21,29,2.4f,Limit);
            for(int i=0;i<=4;i++)Radial(cx,cy,-135+67.5f*i,22,28.4f,1.9f,Engraved);
            Label(cx,cy-21,d.title,5,Engraved);
        }

        internal void Dials(Dial[] dials,float[] values,Dial[] small,float[] readings,int columns)
        {
            float X(int i)=>(i%columns+.5f)*DialSize;
            float Y(int i)=>(i/columns+.5f)*DialSize;
            float SX(int i)=>(dials.Length%columns)*DialSize+(i%3+.5f)*SmallSize;
            float SY(int i)=>(dials.Length/columns)*DialSize+(i/3+.5f)*SmallSize;
            if(faces==null)
            {
                Array.Fill(Pixels,Collar);
                for(int i=0;i<dials.Length;i++)DialFace(dials[i],X(i),Y(i));
                for(int i=0;i<readings.Length;i++)SmallFace(small[i/2],SX(i),SY(i));
                Weather();
                faces=(Color32[])Pixels.Clone();
            }
            else Array.Copy(faces,Pixels,Pixels.Length);
            for(int i=0;i<dials.Length;i++)
            {
                float cx=X(i),cy=Y(i),value=values[i];
                if(dials[i].clock)
                {
                    float hour=value*30f%360f,minute=value*360f%360f;
                    Radial(cx+1.6f,cy-2.6f,hour,-12,44,6f,Well);Radial(cx,cy,hour,-12,44,5.6f,Lance);
                    Radial(cx+1.6f,cy-2.6f,minute,-14,72,4.2f,Well);Radial(cx,cy,minute,-14,72,3.6f,Lance);
                    Disc(cx,cy,7,Weight);
                    continue;
                }
                float a=DialAngle(dials[i],value);
                Value(cx,cy-(dials[i].compass?35.4f:70.4f),dials[i].compass?Round(value)%360:Round(value),5,Lance,0,dials[i].compass?3:1);
                // A fixed lamp throws the pointer's shadow down and to the right.
                Radial(cx+1.6f,cy-2.6f,a,-17,70,4.2f,Well);
                Radial(cx,cy,a,-20,-3,6.4f,Weight);
                Radial(cx,cy,a,0,44,4.6f,Lance);Radial(cx,cy,a,40,71,2.6f,Lance);
                Disc(cx,cy,8,Well);Disc(cx,cy,7,Weight);Radial(cx,cy,38,-4.4f,4.4f,1.6f,Well);
            }
            for(int i=0;i<readings.Length;i++)
            {
                float cx=SX(i),cy=SY(i),a=DialAngle(small[i/2],readings[i]);
                Radial(cx+.8f,cy-1.2f,a,-7,24,2.6f,Well);
                Radial(cx,cy,a,-7,25,2.3f,Lance);
                Disc(cx,cy,4,Weight);
            }
        }
    }
}
