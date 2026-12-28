using System;
using System.IO;
using UnityEngine;

namespace AH64E
{
    // Attitude, moving scales, compass and dials shared by every page.
    internal sealed partial class InstrumentPanel
    {
        // Parts of the airframe that the plan view colours.
        internal enum Zone { Nose, Cabin, Body, EngineL, EngineR, Rotor, SideL, SideR, Tail, Fin }

        internal void Blank() => Array.Fill(Pixels,Rgb(1,3,2));

        static Color32 EngineTone(bool run,float part)=>!run?Red:part<.70f?Amber:Green;
        static Color32 RotorTone(float part)=>part<.55f?Red:part<.8f?Amber:Green;

        float CX=266,CY=304,Ball=116,Low=186,High=422,climbX=546,reach=88,PitchScale=5f;
        const float Sink=-12;
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);

        // Project world up into the cockpit plane so the pilot can pan without
        // disturbing the horizon, even in inverted flight. Each row crosses the
        // horizon at most once, so it is drawn as two plain runs.
        void Horizon(float pitch,float sine,float cosine)
        {
            float lift=pitch*PitchScale;
            for(int y=Round((CY-Ball)*S);y<Round((CY+Ball)*S);y++)
            {
                float v=y+.5f-CY*S,chord=Ball*Ball*S*S-v*v;
                if(chord<=0)continue;
                chord=MathF.Sqrt(chord);
                int x0=Round(CX*S-chord),x1=Round(CX*S+chord);
                float up=lift*S+v*cosine+(x0+.5f-CX*S)*sine;
                float last=up+(x1-x0-1)*sine;
                int cut=(up>=0)==(last>=0)?x1:Math.Clamp(x0+(int)MathF.Ceiling(-up/sine),x0,x1);
                Array.Fill(Pixels,up>=0?Sky:Ground,y*Width+x0,cut-x0);
                if(cut<x1)Array.Fill(Pixels,up>=0?Ground:Sky,y*Width+cut,x1-cut);
            }
            // The rim changes colour where the horizon meets it.
            float edge=-lift/Ball,top=MathF.Atan2(sine,cosine)/Rad;
            if(edge<=-1)Arc(CX,CY,Ball,0,360,2.4f,SkyRim);
            else if(edge>=1)Arc(CX,CY,Ball,0,360,2.4f,GroundRim);
            else
            {
                float half=MathF.Acos(edge)/Rad,reach=MathF.Sqrt(1-edge*edge)*Ball;
                Arc(CX,CY,Ball,top-half,top+half,2.4f,SkyRim);
                Arc(CX,CY,Ball,top+half,top+360-half,2.4f,GroundRim);
                float mx=CX-sine*lift,my=CY-cosine*lift;
                Line(mx-cosine*reach,my+sine*reach,mx+cosine*reach,my-sine*reach,2.2f,White);
            }
        }

        void Ladder(float pitch,float sine,float cosine)
        {
            // Half divisions every 2.5 degrees. Descent bars carry inboard ticks.
            for(int j=-36;j<=36;j++)
            {
                if(j==0)continue;
                float rise=(j*2.5f-pitch)*PitchScale;
                if(rise>Ball-44 || rise< -(Ball-34))continue;
                bool ten=j%4==0,five=j%2==0;
                float edge=ten?34:five?18:9,x=CX+sine*rise,y=CY+cosine*rise;
                Line(x-edge*cosine,y+edge*sine,x+edge*cosine,y-edge*sine,1.8f,White);
                if(!ten)continue;
                int n=Math.Abs(j)*5/2;
                for(int side=-1;side<=1;side+=2)
                {
                    if(j<0)
                    {
                        float u=x+side*edge*cosine,v=y-side*edge*sine;
                        Line(u,v,u+sine*8,v+cosine*8,1.8f,White);
                    }
                    Turned(x+side*50*cosine,y-side*50*sine,Digits(n),0,White,sine,cosine);
                }
            }
        }

        void Bank(float sine,float cosine)
        {
            float r=Ball+7;
            for(int a=-60;a<=60;a+=10)
            {
                if(Math.Abs(a)==40 || Math.Abs(a)==50)continue;
                Radial(CX,CY,a,r,r+(a%30==0?16:10),a%30==0?2.6f:2f,a%30==0?Green:Line1);
            }
            Radial(CX,CY,45,r,r+10,2f,Line1);Radial(CX,CY,-45,r,r+10,2f,Line1);
            // The sky pointer stays with the horizon under the fixed scale.
            float px=sine,py=cosine;
            float q=Ball-3;
            Span<float> t=stackalloc float[]{CX+px*q,CY+py*q,CX+px*(q-17)-py*9,CY+py*(q-17)+px*9,CX+px*(q-17)+py*9,CY+py*(q-17)-px*9};
            Fill(t,White);
        }

        // Fixed aircraft reference with a dark edge, so it never merges with
        // the ladder behind it.
        void Datum()
        {
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?7f:3.2f;
                var c=pass==0?Black:White;
                for(int side=-1;side<=1;side+=2)
                {
                    Line(CX+side*(pass==0?reach+2:reach),CY,CX+side*(pass==0?reach-38:reach-36),CY,w,c);
                    Line(CX+side*(reach-36),CY+1.5f,CX+side*(reach-36),CY-(pass==0?13:11),w,c);
                    Line(CX+side*21,CY-13,CX,CY+1,w,c);
                }
            }
        }

        // Moving scale on an open bracket.
        void Tape(bool right,float x,float w,float value)
        {
            float edge=right?x:x+w,sign=right?1:-1;
            Box(right?x:x+w-2,Low,2,High-Low,Line1);
            for(int end=0;end<2;end++)Box(right?x:x+w-13,end==0?Low:High-2,13,2,Line1);
            int minor=right?20:10,major=right?100:50;
            float unit=right?.62f:1.16f;
            int first=(int)MathF.Ceiling((value-(CY-Low)/unit)/minor),last=(int)MathF.Floor((value+(High-CY)/unit)/minor);
            for(int i=Math.Max(0,first);i<=last;i++)
            {
                int n=i*minor;
                float y=CY+(n-value)*unit;
                bool named=n%major==0;
                if(y<Low+4 || y>High-4)continue;
                Line(edge,y,edge+sign*(named?13:7),y,named?2.2f:1.8f,named?Green:Line1);
                if(named && y>Low+11 && y<High-11 && MathF.Abs(y-CY)>33)
                    Value(edge+sign*20,y-7.2f,n,0,Text,right?-1:1);
            }
            // Boxed reading with a white index against the bracket.
            float body=edge+sign*15,far=right?x+w+2:x-2,left=MathF.Min(far,body),wide=MathF.Abs(far-body);
            Box(MathF.Min(edge,far),CY-23,MathF.Abs(far-edge),46,Black);
            Box(right?x:x+w-2,CY-23,2,46,Line1);
            Cell(left,CY-22,wide,44,Green,1.9f);
            Span<float> index=stackalloc float[]{edge+sign*2,CY,edge+sign*14,CY+7,edge+sign*14,CY-7};
            Fill(index,White);
            int reading=Round(value);
            int size=reading>=10000?1:reading>=1000?2-(right?0:1):wide<74?2:3;
            float cap=size==3?14f:size==2?11f:8.7f;
            Value(left+wide*.5f,CY-cap,reading,size,Green);
        }

        // Compressed scale, so small rates near level flight stay readable.
        static float Rate(float v)
        {
            float a=MathF.Abs(v),n=a<10?a*5.2f:a<20?52+(a-10)*3f:82+(MathF.Min(a,52)-20)*.9f;
            return v<0?-n:n;
        }
        void Climb(float value,bool steep)
        {
            float x=climbX,mid=CY-4;
            Box(x,Low,2,High-Low,Line1);Box(x,Low,13,2,Line1);Box(x,High-2,13,2,Line1);
            for(int i=-7;i<=7;i++)
            {
                int k=Math.Abs(i),v=k==0?0:k==1?2:k==2?5:k==3?10:k==4?15:k==5?20:k==6?35:50;
                float y=mid+Math.Sign(i)*Rate(v);
                if(y<Low+6 || y>High-6)continue;
                bool named=k==0 || k==3 || k==5 || k==7;
                Line(x,y,x+(named?13:7),y,named?2.2f:1.8f,named?Green:Line1);
                if(named && k>0)Value(x+24,y-7.2f,v,0,Text,-1);
            }
            float tip=value>-1e6f && value<1e6f?Math.Clamp(mid+Rate(value),Low,High):mid;
            Box(x+2,MathF.Min(mid,tip),4,MathF.Abs(tip-mid),steep?Amber:Green);
            Span<float> arrow=stackalloc float[]{x+3,tip,x+17,tip+8,x+17,tip-8};
            Fill(arrow,steep?Amber:White);
        }

        // Horizontal compass bracket with a boxed current heading.
        void Heading(float heading,float x,float w,float y,float h)
        {
            float mid=x+w/2;
            Box(x,y+h-2,w,2,Line1);Box(x,y+h-13,2,13,Line1);Box(x+w-2,y+h-13,2,13,Line1);
            float unit=w>300?6.2f:4.4f;
            int first=(int)MathF.Ceiling((heading-w/2/unit)/5),last=(int)MathF.Floor((heading+w/2/unit)/5);
            for(int i=first;i<=last;i++)
            {
                float px=mid+(5*i-heading)*unit;
                bool ten=(i&1)==0;
                if(px<x+4 || px>x+w-4)continue;
                Line(px,y+h,px,y+h-(ten?13:7),ten?2.2f:1.8f,ten?Green:Line1);
                if(!ten || px<x+16 || px>x+w-16 || MathF.Abs(px-mid)<62)continue;
                int n=((5*i)%360+360)%360;
                if(n%90==0)Label(px,y+10,n==0?"N":n==90?"E":n==180?"S":"W",1,White);
                else Value(px,y+10,n/10,1,Text,0,2);
            }
            Box(mid-44,y-6,88,h-7,Black);Cell(mid-42,y-5,84,h-9,Green,1.9f);
            Span<float> index=stackalloc float[]{mid,y+h-1,mid-7,y+h-13,mid+7,y+h-13};
            Fill(index,White);
            Value(mid,y+1,Round(heading)%360,3,Green,0,3);
        }

        // Plan view traced from the exported airframe. One byte names the zone,
        // one the solid coverage and one the drawn edge.
        static int planW,planH;
        static readonly byte[] planZone,planBody,planEdge;
        static InstrumentPanel()
        {
            using var r=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("AH64E.Planform"));
            planW=r.ReadUInt16();planH=r.ReadUInt16();
            byte[] Plane()
            {
                var data=new byte[planW*planH];
                for(int i=0;i<data.Length;)
                {
                    int run=r.ReadByte();byte value=r.ReadByte();
                    for(int j=0;j<run;j++)data[i++]=value;
                }
                return data;
            }
            planZone=Plane();planBody=Plane();planEdge=Plane();
        }
        static readonly Color32 Body=Rgb(5,8,7),BodyAmber=Rgb(74,42,0),BodyRed=Rgb(84,8,4),Edge=Rgb(196,200,196);
        void Planform(float cx,float cy,byte[] zones)
        {
            int x0=Round(cx*S)-planW/2,y0=Round(cy*S)-planH/2;
            for(int y=0;y<planH;y++)
            {
                int dst=(y0+y)*Width+x0,src=(planH-1-y)*planW;
                for(int x=0;x<planW;x++)
                {
                    int i=src+x,zone=planZone[i];
                    if(zone==0)continue;
                    int state=zones[zone-1];
                    var p=Pixels[dst+x];
                    if(planBody[i]>0)p=Mix(p,state==2?BodyRed:state==1?BodyAmber:Body,planBody[i]);
                    if(planEdge[i]>0)p=Mix(p,state==2?Red:state==1?Amber:Edge,planEdge[i]);
                    Pixels[dst+x]=p;
                }
            }
        }
    }
}
