using System;
using UnityEngine;

namespace YF23
{
    internal sealed partial class InstrumentPanel
    {
        const int AX=264,AY=542,SkyLow=378;              // attitude centre and lower edge of the sky
        const float PerDegree=6.4f,Ball=124;
        // The attitude ball of the game's own displays: the only blue and brown on these pages.
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);

        /// <summary>Primary flight display: attitude ball between the speed and height tapes, compass rose with steering and missile strobes below.</summary>
        internal void Flight(Readings r)
        {
            Clear(Ink);
            Attitude(r);
            float v=MathF.Max(0,Speed(r,r.speed)),h=MathF.Max(0,Height_(r,r.msl));
            Tape(0,false,v,r.imperial?10:20,9999,Speed(r,r.push)*5);
            Label(52,SkyLow+9,SpeedUnit(r),1,Text);
            Tape(Width-TapeW,true,h,r.imperial?100:50,99999,Height_(r,r.climb)*5);
            Terrain(r,h);
            Label(Width-52,SkyLow+9,r.imperial?"FT":"M",1,Text);
            Box(0,SkyLow-2,Width,2,Edge);
            Rose(r);
            Head("FLT",r);
            Tabs(0);
        }

        /// <summary>Horizon inside a circle, or inside a box when wide and high are given.</summary>
        void Horizon(Readings r,int cx,int cy,float perDegree,int wide,int high,float ball)
        {
            var px=Pixels;
            float sine=r.sine,cosine=r.cosine,lift=r.pitch*perDegree;
            for(int y=cy-high;y<=cy+high;y++)
            {
                int half=ball>0?(int)MathF.Sqrt(MathF.Max(0,ball*ball-(y-cy)*(y-cy))):wide,x0=cx-half,x1=cx+half;
                float up=lift+(y-cy)*cosine+(x0-cx)*sine;
                for(int x=x0;x<=x1;x++,up+=sine)px[y*Width+x]=up>-1.3f && up<1.3f?White:up>=0?Sky:Ground;
            }
        }
        void Attitude(Readings r)
        {
            float sine=r.sine,cosine=r.cosine,lift=r.pitch*PerDegree;
            Horizon(r,AX,AY,PerDegree,0,(int)Ball,Ball);
            // The rim changes colour where the horizon meets it.
            float dip=-lift/Ball,zenith=MathF.Atan2(sine,cosine)/Rad;
            if(!(dip>-1 && dip<1))Arc(AX,AY,Ball,0,360,2.6f,dip<=-1?SkyRim:GroundRim);
            else
            {
                float half=MathF.Acos(dip)/Rad;
                Arc(AX,AY,Ball,zenith-half,zenith+half,2.6f,SkyRim);Arc(AX,AY,Ball,zenith+half,zenith+360-half,2.6f,GroundRim);
            }
            // Pitch ladder, lines every 5 degrees, numbers every 10.
            for(int j=-18;j<=18;j++)
            {
                if(j==0)continue;
                float rise=j*5*PerDegree-lift;
                bool major=j%2==0;
                if(!(MathF.Abs(rise)<(major?88:114)))continue;
                float x=AX+sine*rise,y=AY+cosine*rise;
                for(int side=-1;side<=1;side+=2)
                {
                    int edge=major?56:32;
                    if(j>0)Stroke(x+side*18*cosine,y-side*18*sine,x+side*edge*cosine,y-side*edge*sine,2.2f,White);
                    else for(int k=18;k<edge;k+=14)Stroke(x+side*k*cosine,y-side*k*sine,x+side*(k+9)*cosine,y-side*(k+9)*sine,2.2f,White);
                    if(!major)continue;
                    float u=x+side*edge*cosine,v=y-side*edge*sine;
                    Stroke(u,v,u-Math.Sign(j)*sine*8,v-Math.Sign(j)*cosine*8,2.2f,White);
                    int tx=Round(x+side*75*cosine),ty=Round(y-side*75*sine);
                    if(Math.Abs(ty-AY)>28)Value(tx,ty-9,Math.Abs(j*5),0,White);
                }
            }
            // Bank scale and pointer.
            const int R=135;
            for(int a=-60;a<=60;a+=10)
            {
                if(Math.Abs(a)==40||Math.Abs(a)==50)continue;
                Radial(AX,AY,a,R,R+(a%30==0?15:10),a%30==0?3.2f:2.2f,Green);
            }
            Radial(AX,AY,45,R,R+10,2.2f,Green);Radial(AX,AY,-45,R,R+10,2.2f,Green);
            float bank=MathF.Atan2(-sine,cosine)/Rad;
            if(MathF.Abs(bank)<75)
            {
                float a=MathF.Sin(-bank*Rad),b=MathF.Cos(-bank*Rad);
                Arrow(AX+a*(R-3),AY+b*(R-3),-bank,10,15,MathF.Abs(bank)>60?Amber:White);
            }
            // Flight path marker, clamped to the clear part of the sky.
            if(r.moving)
            {
                float dx=Clamp(r.drift*PerDegree,-96,96),dy=Clamp((r.path-r.pitch)*PerDegree,-96,96);
                float x=AX+dx*cosine+dy*sine,y=AY-dx*sine+dy*cosine;
                Arc(x,y,9,0,360,2.8f,Green);
                Stroke(x-22,y,x-10,y,2.8f,Green);Stroke(x+10,y,x+22,y,2.8f,Green);Stroke(x,y+10,x,y+20,2.8f,Green);
            }
            // Flight director: green bars show the bank and pitch still to be added.
            if(r.cue)
            {
                float roll=Clamp(r.bankCue*2.4f,-88,88);
                Stroke(AX+roll,AY-68,AX+roll,AY+68,5,Ink);Stroke(AX+roll,AY-67,AX+roll,AY+67,2.6f,Green);
                if(r.climbCue)
                {
                    float rise=Clamp(r.pitchCue*PerDegree,-88,88);
                    Stroke(AX-68,AY+rise,AX+68,AY+rise,5,Ink);Stroke(AX-67,AY+rise,AX+67,AY+rise,2.6f,Green);
                }
            }
            // Own aircraft symbol.
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?9:5;
                var c=pass==0?Ink:White;
                for(int side=-1;side<=1;side+=2)
                {
                    Stroke(AX+side*86,AY,AX+side*44,AY,w,c);
                    Stroke(AX+side*44,AY,AX+side*44,AY-12,w,c);
                }
                Box(AX-(int)w/2-1,AY-(int)w/2-1,(int)w+2,(int)w+2,c);
            }
            if(r.steer>0)
            {
                string name=r.steer==1?"TGT":r.steer==2?"APP":"BASE";
                Label(112,SkyLow+9,name,1,White,-1);
                Fit(112+Measure(name.AsSpan(),1)+14,SkyLow+9,r.steerName,1,Green,304-Measure(name.AsSpan(),1)-14);
            }
        }

        const int TapeW=104;
        /// <summary>One moving tape on the left or right edge. trend = change in the next five seconds, drawn as a white bar beside the scale:
        /// this wing gives its speed away fast at a high angle of attack, and here the pilot sees it go.</summary>
        void Tape(int x,bool right,float value,float step,int max,float trend)
        {
            const int w=TapeW,perStep=26;
            int inner=right?x:x+w,low=SkyLow+38,high=Height-HeadH;
            Box(right?inner-1:inner,low,2,high-low,Rim);
            float mark=value/step;
            const int span=250/perStep+1;
            for(int i=(int)mark-span;i<=(int)mark+span;i++)
            {
                if(i<0)continue;
                int y=AY+Round((i-mark)*perStep);
                if(y<low+4 || y>high-4)continue;
                bool major=i%2==0;
                int t=major?14:8;
                Box(right?inner:inner-t,y-1,t,major?3:2,major?Green:Edge);
                if(major && y<high-12 && y>low+12 && Math.Abs(y-AY)>40)
                    ValueFit(right?x+w-8:inner-20,y-9,Round(i*step),0,Green,w-26,1);
            }
            int gain=Round(Clamp(trend/step*perStep,-96,96));
            if(Math.Abs(gain)>5)
            {
                int bar=right?inner-9:inner+5;
                Box(bar,gain>0?AY:AY+gain,4,Math.Abs(gain),White);
                Arrow(bar+2,AY+gain+(gain>0?8:-8),gain>0?0:180,6,9,White);
            }
            for(int pass=0;pass<2;pass++)
            {
                int h=pass==0?27:24,e=pass==0?0:3;
                var c=pass==0?Green:Ink;
                Box(x+(right?e:0),AY-h,w-e,2*h+1,c);
                Point(inner,AY-12+e);Point(inner,AY+12-e);Point(right?inner-11+e:inner+11-e,AY);Fill(c);
            }
            ValueFit(x+w-8,AY-15,Math.Min(max,Round(value)),3,Green,w-10,1);
        }

        /// <summary>Hatched ground beside the height tape, once the surface comes into its scale.</summary>
        void Terrain(Readings r,float h)
        {
            float step=r.imperial?100:50,ground=h-Height_(r,r.agl);
            int low=SkyLow+38,y=AY+Round(Clamp((ground-h)/step*26,-400,0)),x=Width-TapeW-1;
            if(r.agl>3000 || y<=low)return;
            Box(x-11,y-1,12,3,GroundRim);
            for(int v=low;v<y-2;v+=8)Stroke(x-10,v,x-2,Math.Min(y-2,v+8),1.8f,GroundRim);
        }

        void Rose(Readings r)
        {
            const int cx=264,cy=206,R=108;
            // Compass card turns, the lubber line stays.
            Arc(cx,cy,R,0,360,2,Edge);
            for(int d=0;d<360;d+=5)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,R-(d%30==0?14:d%10==0?10:6),R,d%30==0?3:1.7f,d%30==0?Green:Dim);
                if(d%30!=0)continue;
                int x=cx+Round((R-30)*MathF.Sin(a*Rad)),y=cy+Round((R-30)*MathF.Cos(a*Rad))-9;
                if(d%90==0)Label(x,y-1,d==0?"N":d==90?"E":d==180?"S":"W",1,White);
                else Value(x,y,d/10,0,Text);
            }
            Arrow(cx,cy+R-1,180,9,14,White);
            if(r.moving)
            {
                float a=r.track-r.heading;
                Radial(cx,cy,a,R-12,R+9,3.4f,Green);
                Disc(cx+(R+7)*MathF.Sin(a*Rad),cy+(R+7)*MathF.Cos(a*Rad),5,Green);
            }
            if(r.steer==2)
            {
                // Course needle with the lateral deviation bar, full scale 2.5 degrees, and the glide path scale.
                float a=r.course-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                float off=Clamp(r.localizer/2.5f,-1,1)*46;
                Radial(cx,cy,a,38,R-54,4,White);Radial(cx,cy,a,-(R-44),-38,4,White);
                Arrow(cx+s*(R-42),cy+c*(R-42),a,9,16,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,8,13,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(cx+c*23*k,cy-s*23*k,3,0,360,2,White);
                Stroke(cx+c*off-s*33,cy-s*off-c*33,cx+c*off+s*33,cy-s*off+c*33,4,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(406,AY+k*32,3,0,360,2,White);
                Box(398,AY-1,17,3,White);
                int gy=AY+Round(Clamp(r.glide/.7f,-1,1)*68);
                Point(406,gy+10);Point(414,gy);Point(406,gy-10);Point(398,gy);Fill(White);
            }
            else if(r.steer>0)
            {
                float a=r.bearing-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                Radial(cx,cy,a,30,R-54,3,White);Radial(cx,cy,a,-(R-44),-30,3,White);
                Arrow(cx+s*(R-42),cy+c*(R-42),a,9,17,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,8,13,White);
            }
            // Missiles on the way to this aircraft: red strobe from the rim, longer when closer.
            for(int i=0;i<r.threats;i++)
            {
                float a=r.threat[i]-r.heading,near=1-Clamp(r.threatRange[i]/20000f,0,1);
                Radial(cx,cy,a,R-12-near*56,R+10,5,Fire);
            }
            Stroke(cx,cy-18,cx,cy+20,5,White);Stroke(cx-18,cy-1,cx+18,cy-1,5,White);Stroke(cx-8,cy-15,cx+8,cy-15,4,White);
            Plate(cx-46,SkyLow-46,92,40,Card,White);
            Value(cx,SkyLow-39,Round(r.heading)%360,2,Green,0,3,0,false,true);

            // Gear at the foot of the rose: a lamp for each leg, and the word while it is not up.
            var leg=r.gear=="DOWN"?Green:r.gear=="UP"?Rim:White;
            for(int i=0;i<3;i++)
            {
                int x=cx+(i-1)*17,y=i==1?100:88;
                if(r.gear=="DOWN")Disc(x,y,6,leg);else Arc(x,y,5,0,360,2,leg);
            }
            Label(134,82,"GEAR",0,r.gear=="UP"?Dim:Text,-1);Label(394,82,r.gear,0,r.gear=="UP"?Dim:leg,1);

            // Data cells left and right of the rose.
            const int L=4,Rr=400,w=124,h=70;
            void Data(int x,int row,string label,int number,Color32 tint,Color32 tone,int places=1,int decimals=0,bool signed=false)
            {
                int y=302-74*row;
                Cell(x,y,w,h,label,tint,Rim);
                ValueFit(x+w-8,y+6,number,3,tone,w-16,1,places,decimals,signed);
            }
            Data(L,0,"MACH",Round(r.mach*100),Text,r.mach>r.machLimit+.02f?Fire:Green,3,2);
            Data(L,1,"G",Round(r.g*10),Text,r.g>r.loadLimit?Fire:r.g>r.loadLimit-.3f||r.g<-.5f?Amber:Green,2,1);
            Data(L,2,"AOA",Round(r.alpha*10),r.stall?Amber:Text,r.stall?Amber:Green,2,1);
            Data(L,3,"GS",Round(Speed(r,r.ground)),Text,Green);
            bool low=r.agl<60 && r.gear!="DOWN";
            if(r.agl>3000){Cell(Rr,302,w,h,"RALT",Text,Rim);Label(Rr+w-8,308,"---",3,Dim,1);}
            else Data(Rr,0,"RALT",Round(Height_(r,r.agl)),low?Amber:Text,low?Amber:Green);
            Data(Rr,1,"V/S",r.imperial?Round(r.climb*19.685f)*10:Round(r.climb),Text,Green,1,0,true);
            Data(Rr,2,r.imperial?"FUEL KLB":"FUEL T",Round(Load(r,r.fuelKg)*10),Text,FuelTone(r.fuel),2,1);
            if(r.steer>0)
            {
                float d=Range(r,r.range);
                Data(Rr,3,RangeUnit(r),d<100?Round(d*10):Round(d),White,White,d<100?2:1,d<100?1:0);
            }
            else Data(Rr,3,"FLAP",Round(r.flaps*100),r.wingLost?Fire:Text,r.wingLost?Fire:Green);
        }
    }
}
