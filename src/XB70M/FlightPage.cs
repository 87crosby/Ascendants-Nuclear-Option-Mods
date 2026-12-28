using System;
using UnityEngine;

namespace XB70M
{
    internal sealed partial class InstrumentPanel
    {
        // Attitude ball and the row shared by all three moving scales.
        const float CX=308,CY=268,Ball=170,Low=84,High=436,PitchScale=7.2f;
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);

        internal void Flight(float heading,float pitch,float sine,float cosine,
                             float kmh,float agl,float mach,float g,float climb,float msl)
        {
            Clear();
            Cell(2,2,114,476,Dim);Cell(120,2,376,476,Dim);Cell(500,2,218,476,Dim);
            Horizon(pitch,sine,cosine);
            Ladder(pitch,sine,cosine);
            Bank(sine,cosine);
            Datum();
            Tape(false,8,96,MathF.Max(0,kmh));
            Tape(true,510,110,MathF.Max(0,agl));
            Climb(climb);
            Heading(heading,132,352,14,50);
            Label(58,449,"km/h",0,Text);
            Label(567,449,"AGL m",0,Text);
            Label(684,449,"VSI",0,Text);
            Row(8,104,42,"M");Value(104,44,Round(mach*100),1,Green,1,1,2);
            Row(8,104,10,"G");Value(104,12,Round(g*10),1,Green,1,1,1,true);
            Row(510,622,10,"MSL");Value(622,12,Round(msl),msl>=9999.5f?0:1,Green,1);
        }
        // A named reading between two hairlines.
        void Row(float x0,float x1,float y,string name)
        {
            Box(x0,y-4,x1-x0,1.5f,Dim);Box(x0,y+25,x1-x0,1.5f,Dim);
            Label(x0+2,y+3,name,0,Text,-1);
        }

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
                if(rise>112 || rise< -128)continue;
                bool ten=j%4==0,five=j%2==0;
                float edge=ten?50:five?26:12,x=CX+sine*rise,y=CY+cosine*rise;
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
                    Turned(x+side*69*cosine,y-side*69*sine,Digits(n),0,White,sine,cosine);
                }
            }
        }

        void Bank(float sine,float cosine)
        {
            const float r=Ball+7;
            for(int a=-60;a<=60;a+=10)
            {
                if(Math.Abs(a)==40 || Math.Abs(a)==50)continue;
                Radial(CX,CY,a,r,r+(a%30==0?16:10),a%30==0?2.6f:2f,a%30==0?Green:Line1);
            }
            Radial(CX,CY,45,r,r+10,2f,Line1);Radial(CX,CY,-45,r,r+10,2f,Line1);
            // The sky pointer stays with the horizon under the fixed scale.
            float px=sine,py=cosine;
            const float q=Ball-3;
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
                    Line(CX+side*(pass==0?126:124),CY,CX+side*(pass==0?86:88),CY,w,c);
                    Line(CX+side*88,CY+1.5f,CX+side*88,CY-(pass==0?13:11),w,c);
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
            int size=reading>=10000?1:reading>=1000?2-(right?0:1):3;
            float cap=size==3?14f:size==2?11f:8.7f;
            Value(left+wide*.5f,CY-cap,reading,size,Green);
        }

        // Compressed scale, so small rates near level flight stay readable.
        static float Rate(float v)
        {
            float a=MathF.Abs(v),n=a<10?a*8:a<20?80+(a-10)*4.5f:125+(MathF.Min(a,52)-20)*1.05f;
            return v<0?-n:n;
        }
        void Climb(float value)
        {
            const float x=654,mid=CY-4;
            Box(x,Low,2,High-Low,Line1);Box(x,Low,13,2,Line1);Box(x,High-2,13,2,Line1);
            for(int i=-7;i<=7;i++)
            {
                int k=Math.Abs(i),v=k==0?0:k==1?2:k==2?5:k==3?10:k==4?15:k==5?20:k==6?35:50;
                float y=mid+Math.Sign(i)*Rate(v);
                bool named=k==0 || k==3 || k==5 || k==7;
                Line(x,y,x+(named?13:7),y,named?2.2f:1.8f,named?Green:Line1);
                if(named && k>0)Value(x+24,y-7.2f,v,0,Text,-1);
            }
            float tip=mid+Rate(value);
            bool steep=value< -30;
            Box(x+2,MathF.Min(mid,tip),4,MathF.Abs(tip-mid),steep?Amber:Green);
            Span<float> arrow=stackalloc float[]{x+3,tip,x+17,tip+8,x+17,tip-8};
            Fill(arrow,steep?Amber:White);
            Value(710,44,Round(value),1,steep?Amber:Green,1,1,0,true);
            Label(710,13,"m/s",0,Text,1);
        }

        // Horizontal compass bracket with a boxed current heading.
        void Heading(float heading,float x,float w,float y,float h)
        {
            float mid=x+w/2;
            Box(x,y+h-2,w,2,Line1);Box(x,y+h-13,2,13,Line1);Box(x+w-2,y+h-13,2,13,Line1);
            const float unit=6.2f;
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

        // A status line for the aircraft's own standby picture. The active game
        // camera supplies its own overlays and is never a draw destination.
        // Written at one texel per unit for a 720 pixel wide picture.
        internal const int LegendWidth=720,LegendHeight=36;
        internal void CameraLegend(int agl,int heading,Color32[] strip)
        {
            Box(0,0,720/S,64/S,Black);
            Box(0,34/S,720/S,2/S,Line1);
            const float y=8/S;
            Label(14/S,y,"FWD CAM",0,Green,-1);
            Label(214/S,y,"FOV",0,Text,-1);Value(270/S,y,37,0,Green,-1,1,0,false,true);
            Label(370/S,y,"HDG",0,Text,-1);Value(426/S,y,heading,0,Green,-1,3);
            Label(532/S,y,"AGL",0,Text,-1);Value(690/S,y,agl,0,Green,1);Label(706/S,y,"m",0,Text,1);
            for(int row=0;row<LegendHeight;row++)
                Array.Copy(Pixels,row*Width,strip,row*LegendWidth,LegendWidth);
        }

        // Heading is the fuselage reference. The track marker follows the
        // horizontal velocity and disappears below walking speed.
        internal void Navigation(float heading,float vx,float vz,float vy,float msl,float agl,bool valid)
        {
            Clear();
            const float x=226,y=222,r=184;
            Cell(2,2,448,452,Green,1.9f);Cell(456,2,262,476,Dim);
            float speed=MathF.Sqrt(vx*vx+vz*vz);
            float track=(MathF.Atan2(vx,vz)/Rad+360f)%360f;
            float drift=(track-heading+540f)%360f-180f;
            bool tracking=valid && speed>1f;
            // The wedge is the drift angle between the nose and the track.
            if(tracking && MathF.Abs(drift)>.5f)Sector(x,y,r-50,MathF.Min(0,drift),MathF.Max(0,drift),Line1);
            Arc(x,y,r,0,360,2.2f,Line1);Arc(x,y,r-50,0,360,1.8f,Dim);Arc(x,y,(r-50)*.5f,0,360,1.8f,Dim);
            Line(x-r+50,y,x+r-50,y,1.8f,Dim);Line(x,y-r+50,x,y+r-50,1.8f,Dim);
            for(int d=0;d<360;d+=5)
            {
                float a=d-heading;
                Radial(x,y,a,r-(d%10==0?13:7),r,d%30==0?2.4f:1.8f,d%30==0?Green:Line1);
                if(d%30!=0)continue;
                float si=MathF.Sin(a*Rad),co=MathF.Cos(a*Rad);
                if(d%90==0)Turned(x+si*(r-30),y+co*(r-30),(d==0?"N":d==90?"E":d==180?"S":"W").AsSpan(),2,White,si,co);
                else Turned(x+si*(r-29),y+co*(r-29),Digits(d/10),1,Text,si,co);
            }
            if(tracking)
            {
                float si=MathF.Sin(drift*Rad),co=MathF.Cos(drift*Rad);
                Line(x+si*34,y+co*34,x+si*(r-50),y+co*(r-50),2.6f,Green);
                Span<float> mark=stackalloc float[]{x+si*(r-1),y+co*(r-1),x+si*(r-17)+co*8,y+co*(r-17)-si*8,
                    x+si*(r-17)-co*8,y+co*(r-17)+si*8};
                Fill(mark,Green);
            }
            // Fixed aircraft symbol in plan.
            Line(x,y-20,x,y+23,3.4f,White);Line(x-24,y+2,x+24,y+2,3.4f,White);Line(x-9,y-16,x+9,y-16,3.4f,White);
            // The heading sits in a tab through the top of the frame.
            Box(x-58,430,116,48,Black);Cell(x-58,430,116,48,Green,1.9f);
            Value(x,440,Round(heading)%360,3,Green,0,3,0,false,true);
            Span<float> index=stackalloc float[]{x,y+r+2,x-8,y+r+16,x+8,y+r+16};
            Fill(index,White);

            for(int i=0;i<6;i++)
            {
                float row=424-i*78;
                if(i>0)Box(466,row+62,242,1.5f,Dim);
                Label(468,row+4,i==0?"TRK":i==1?"DRIFT":i==2?"GS":i==3?"VSI":i==4?"MSL":"AGL",1,Text,-1);
                Label(706,row+4,i<2?"°":i==2?"km/h":i==3?"m/s":"m",0,Text,1);
                float right=i<2 || i>3?686:i==2?654:664;
                if((i<2 && !tracking)||(i<4 && !valid)){Label(right,row,"---",2,Text,1);continue;}
                int n=i==0?Round(track)%360:i==1?Round(drift):i==2?Round(speed*3.6f):
                    i==3?Round(vy):i==4?Round(msl):Round(agl);
                Value(right,row,n,n>99999?1:2,Green,1,i==0?3:1,0,i==1||i==3);
            }
        }

        internal void Highlight(int page, int tab)
        {
            // Soft keys occupy precisely the upper sixth of either face while
            // aimed. The instruments return on release.
            Box(0,400,720,80,Black);Box(0,400,720,2,Line1);
            for(int i=0;i<3;i++)
            {
                float x=240*i;
                bool on=i==tab;
                if(on)Box(x+10,410,220,60,Key);
                else Cell(x+10,410,220,60,i==page?Fuel:Key,i==page?3f:2f);
                Label(x+120,429,i==0?"FLIGHT":i==1?"SYSTEMS":"NAV",2,on?Black:i==page?Fuel:Olive);
            }
            Cell(0,0,720,480,Key,3f);
        }
    }
}
