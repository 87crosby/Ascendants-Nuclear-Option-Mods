using System;
using UnityEngine;

namespace AH1Z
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
            internal bool compass,small,clock,ball,drum;      // drum: one turn is a thousand, with a counter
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

        static float DialAngle(in Dial d,float value)=>d.compass?value:d.drum?value%1000*.36f:-135+270*Math.Clamp((value-d.min)/(d.max-d.min),0f,1f);

        void DialFace(in Dial d,float cx,float cy)
        {
            Disc(cx,cy,95.5f,Collar);Arc(cx,cy,90,0,360,2.2f,CollarEdge);Disc(cx,cy,88.6f,Enamel);
            if(d.ball)
            {
                foreach(int b in Banks)Radial(cx,cy,b,72,b%30==0?86:81,b%30==0?3f:2f,Engraved);
                return;
            }
            if(d.high>d.low)
            {
                Arc(cx,cy,83.5f,DialAngle(d,d.low),DialAngle(d,d.high),4.4f,Band);
                Radial(cx,cy,DialAngle(d,d.high),74,87,3.2f,Limit);
            }
            if(d.clock || d.drum)
            {
                int minor=d.clock?60:50,all=d.clock?12:10;
                for(int i=0;i<minor;i++){bool major=i%5==0;Radial(cx,cy,i*360f/minor,major?73:79,86,major?3f:1.6f,major?Engraved:Faint);}
                for(int i=0;i<all;i++)
                {
                    float a=i*360f/all*Rad,u=cx+58*MathF.Sin(a),v=cy+58*MathF.Cos(a)-7.2f;
                    if(d.clock){if(i%3==0)Value(u,v,i==0?12:i,0,Engraved);}
                    else Value(u,v,i,0,Engraved);
                }
                Label(cx,cy+(d.clock?22:27),d.title,5,Engraved);
                if(d.drum){Label(cx,cy-22,d.unit,5,Faint);Box(cx-25,cy-43,50,16,Well);Cell(cx-26,cy-44,52,18,Weight,1.6f);}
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
        static readonly int[] Banks={-90,-60,-45,-30,-20,-10,0,10,20,30,45,60,90};

        // Attitude ball: painted sphere behind fixed wings, turned with the horizon.
        static readonly Color32 BallSky=Rgb(74,92,104),BallGround=Rgb(44,32,22);
        void Sphere(float cx,float cy,float pitch,float sine,float cosine)
        {
            const float r=69;float lift=Math.Clamp(pitch,-88f,88f)*1.45f;
            for(int y=Round((cy-r)*S);y<(cy+r)*S;y++)
                for(int x=Round((cx-r)*S);x<(cx+r)*S;x++)
                {
                    float u=(x+.5f)/S-cx,v=(y+.5f)/S-cy,q=u*u+v*v;if(q>r*r)continue;
                    float up=lift+v*cosine+u*sine,k=1-.45f*q/(r*r);
                    var c=MathF.Abs(up)<1.1f?Engraved:up>0?BallSky:BallGround;
                    Pixels[y*Width+x]=Rgb((byte)(c.r*k),(byte)(c.g*k),(byte)(c.b*k));
                }
            for(int j=-6;j<=6;j++)
            {
                float rise=(j*10-pitch)*1.45f;if(j==0 || !(MathF.Abs(rise)<50))continue;
                float w=j%3==0?20:12,x=cx+sine*rise,y=cy+cosine*rise;Line(x-w*cosine,y+w*sine,x+w*cosine,y-w*sine,1.7f,Engraved);
            }
            float px=sine,py=cosine;
            Span<float> t=stackalloc float[]{cx+px*69,cy+py*69,cx+px*58-py*6,cy+py*58+px*6,cx+px*58+py*6,cy+py*58-px*6};Fill(t,Lance);
            for(int side=-1;side<=1;side+=2){Line(cx+side*16,cy-1.5f,cx+side*46,cy-1.5f,6.4f,Well);Line(cx+side*17,cy,cx+side*45,cy,4f,Olive);Line(cx+side*18,cy+1,cx+side*18,cy-9,4f,Olive);}
            Disc(cx,cy,3.4f,Olive);Arc(cx,cy,70,0,360,2.4f,Well);
        }

        // Values of the up-front display and the attitude ball.
        internal sealed class UpFront
        {
            internal readonly string[] faults=new string[8];
            internal readonly bool[] severe=new bool[8];
            internal int count,missiles,fuel,rotor,heading,cm;
            internal bool imperial,low;
            internal string clock="--:--",weapon;
            internal int left;
            internal float pitch,sine,cosine=1;
        }
        // The free part of the sheet, 576 by 192 units: warnings on the left, a short status on the right, weapon and time below.
        void Front(UpFront u)
        {
            const float X=192,Y=192,W=576,H=192;
            Box(X,Y,W,H,Black);
            for(int i=0;i<7;i++)Box(X+300,Y+62+i*18,2.4f,11,Text);
            Box(X+8,Y+50,W-16,1.6f,Dim);
            int row=0;
            if(u.missiles>0){Label(X+14,Y+162,"MISSILE LAUNCH",1,Red,-1);row++;}
            for(int i=0;i<u.count && i<u.faults.Length && row<4;i++,row++)Label(X+14,Y+162-row*27,u.faults[i]??"FAULT",1,u.severe[i]?Red:Amber,-1);
            if(row==0)Label(X+14,Y+162,"NO WARNINGS",1,Text,-1);
            int more=u.count-(u.missiles>0?3:4);if(more>0)Value(X+286,Y+162,more,1,Amber,1,1,0,true);
            void Put(float y,string name,int value,string unit,Color32 c,int places=1)
            {
                Label(X+316,y,name,1,Text,-1);float right=X+W-12;
                if(unit!=null){Label(right,y,unit,1,Text,1);right-=unit.Length*14.4f+6;}
                Value(right,y,value,1,c,1,places);
            }
            Put(Y+162,"FUEL",u.fuel,u.imperial?"LB":"KG",u.low?Amber:Green);
            Put(Y+135,"ROTOR",u.rotor,"%",RotorTone(u.rotor*.01f));
            Put(Y+108,"HDG",u.heading,null,Green,3);
            Put(Y+81,"CM",u.cm,null,Green);
            var n=u.weapon??"NO WEAPON";Type(X+14,Y+18,n.AsSpan(0,Math.Min(n.Length,11)),2,Green,-1);if(u.weapon!=null)Value(X+286,Y+18,u.left,2,u.left>0?Green:Amber,1);
            Label(X+W-12,Y+18,u.clock,2,Green,1);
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

        internal void Dials(Dial[] dials,float[] values,int columns,UpFront front)
        {
            float X(int i)=>(i%columns+.5f)*DialSize;
            float Y(int i)=>(i/columns+.5f)*DialSize;
            if(faces==null)
            {
                Array.Fill(Pixels,Collar);
                for(int i=0;i<dials.Length;i++)DialFace(dials[i],X(i),Y(i));
                Weather();
                faces=(Color32[])Pixels.Clone();
            }
            else Array.Copy(faces,Pixels,Pixels.Length);
            for(int i=0;i<dials.Length;i++)
            {
                float cx=X(i),cy=Y(i),value=values[i];
                if(dials[i].ball){Sphere(cx,cy,front.pitch,front.sine,front.cosine);continue;}
                if(dials[i].clock)
                {
                    float m=value%1440;                 // minutes of the day
                    Hand(cx,cy,m*.5f,42,5.4f);Hand(cx,cy,m%60*6,66,3.6f);Hub(cx,cy);continue;
                }
                float a=DialAngle(dials[i],value);
                if(dials[i].drum)Value(cx,cy-40.4f,Round(value),5,Lance);
                else Value(cx,cy-(dials[i].compass?35.4f:70.4f),dials[i].compass?Round(value)%360:Round(value),5,Lance,0,dials[i].compass?3:1);
                // A fixed lamp throws the pointer's shadow down and to the right.
                Radial(cx+1.6f,cy-2.6f,a,-17,70,4.2f,Well);
                Radial(cx,cy,a,-20,-3,6.4f,Weight);
                Radial(cx,cy,a,0,44,4.6f,Lance);Radial(cx,cy,a,40,71,2.6f,Lance);
                Hub(cx,cy);
            }
            Front(front);
        }
        void Hub(float cx,float cy){Disc(cx,cy,8,Well);Disc(cx,cy,7,Weight);Radial(cx,cy,38,-4.4f,4.4f,1.6f,Well);}
        void Hand(float cx,float cy,float a,float reach,float weight){Radial(cx+1.6f,cy-2.6f,a,-12,reach,weight,Well);Radial(cx,cy,a,-12,reach,weight,Lance);}
    }
}
