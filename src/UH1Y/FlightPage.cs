using System;
using UnityEngine;

namespace UH1Y
{
    internal sealed partial class GlassCanvas
    {
        const int AX=264,AY=542,SkyLow=378;              // attitude centre and lower edge of the sky
        const float PerDegree=6.4f,Ball=124;
        // The attitude ball of the game's own displays: the only blue and brown on these pages.
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);

        /// <summary>Flight: attitude ball with the tapes above; descent trend, compass and rotor gauges below.</summary>
        internal void Flight(GlassData r)
        {
            Clear(Ink);
            Attitude(r);
            float v=MathF.Max(0,Speed(r,r.speed)),h=MathF.Max(0,Height_(r,r.msl)),step=r.imperial?10:20,rise=r.imperial?50:20;
            Tape(0,false,v,step,9999);
            SpeedLimits(r,v,step);
            Label(52,SkyLow+9,SpeedUnit(r),1,Text);
            Tape(Width-TapeW,true,h,rise,99999);
            // The ground comes up beside the height tape.
            int low=SkyLow+38,high=Height-HeadH,soil=Math.Min(high,AY-Round(Height_(r,r.agl)/rise*26));
            if(soil>low)for(int y=low;y<soil;y+=8)Stroke(Width-TapeW-13,y,Width-TapeW-3,Math.Min(soil,y+8),2.2f,GroundRim);
            Label(Width-52,SkyLow+9,HeightUnit(r),1,Text);
            Box(0,SkyLow-2,Width,2,Edge);
            Descent(r,4,142,166,230);
            Rose(r);
            RotorGauges(r,358,142,166,230);

            // Data cells along the foot.
            void Data(int i,string label,int number,Color32 tint,Color32 tone,int places=1,int decimals=0,bool signed=false)
            {
                int x=4+i*105;
                Cell(x,78,100,60,label,tint,Rim);
                ValueFit(x+93,82,number,2,tone,86,1,places,decimals,signed);
            }
            bool near=r.agl<30 && r.climb<-3.5f;
            Data(0,"GS",Round(Speed(r,r.ground)),Text,Green);
            if(r.agl>1500){Cell(109,78,100,60,"RALT",Text,Rim);Label(202,82,"---",2,Dim,1);}
            else Data(1,"RALT",Round(Height_(r,r.agl)),near?Amber:Text,near?Amber:Green);
            Data(2,"V/S",Climb(r),Text,Green,1+ClimbPlaces(r),ClimbPlaces(r),true);
            Data(3,"G",Round(r.g*10),Text,r.g>r.loadLimit?Fire:r.g>r.loadLimit-.2f||r.g<-.7f?Amber:Green,2,1);
            Data(4,"WIND",Round(Speed(r,r.wind)),Text,Green);
            Head("FLT",r);
            Tabs(0);
        }

        /// <summary>Airspeed against the design limit.</summary>
        void SpeedLimits(GlassData r,float value,float step)
        {
            int low=SkyLow+38,high=Height-HeadH;
            const int x=TapeW+4;
            int At(float ms)=>AY+Round(Clamp((Speed(r,ms)-value)/step*26,-900,900));
            int slow=Math.Clamp(At(r.slowNow),low,high),fast=Math.Clamp(At(r.fastNow),low,high),zero=Math.Clamp(At(0),low,high);
            if(r.slowNow>1 && r.agl>3 && slow>zero)Box(x,zero,4,slow-zero,Amber);
            Box(x,slow,4,Math.Max(0,fast-slow),Green);
            if(fast<high){Box(x,fast,6,high-fast,Fire);Box(x-4,fast-1,12,3,Fire);}
        }

        /// <summary>Horizon inside a circle, or inside a box when wide and high are given.</summary>
        void Horizon(GlassData r,int cx,int cy,float perDegree,int wide,int high,float ball)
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
        void Attitude(GlassData r)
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
            if(r.moving)
            {
                // Flight path marker, clamped to the clear part of the sky.
                float dx=Clamp(r.drift*PerDegree,-96,96),dy=Clamp((r.path-r.pitch)*PerDegree,-96,96);
                float x=AX+dx*cosine+dy*sine,y=AY-dx*sine+dy*cosine;
                Arc(x,y,9,0,360,2.8f,Green);
                Stroke(x-22,y,x-10,y,2.8f,Green);Stroke(x+10,y,x+22,y,2.8f,Green);Stroke(x,y+10,x,y+20,2.8f,Green);
            }
            else if(r.agl>.5f)
            {
                // Slow: the velocity over the ground takes its place, seen from above, 6 pixels for each m/s.
                float x=AX+Clamp(r.right*6,-100,100),y=AY+Clamp(r.ahead*6,-100,100);
                Stroke(AX,AY,x,y,6,Ink);Stroke(AX,AY,x,y,3.2f,Green);Arc(x,y,7,0,360,3,Green);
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
                float d=Range(r,r.range);
                int from=112+Measure(name.AsSpan(),1)+12;
                Label(416,SkyLow+9,RangeUnit(r),1,Text,1);ValueFit(377,SkyLow+9,d<100?Round(d*10):Round(d),1,White,74,1,d<100?2:1,d<100?1:0);
                Fit(from,SkyLow+9,r.steerName,1,Green,298-from);
            }
        }

        const int TapeW=104;
        /// <summary>One moving tape on the left or right edge.</summary>
        void Tape(int x,bool right,float value,float step,int max)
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
            for(int pass=0;pass<2;pass++)
            {
                int h=pass==0?27:24,e=pass==0?0:3;
                var c=pass==0?Green:Ink;
                Box(x+(right?e:0),AY-h,w-e,2*h+1,c);
                Point(inner,AY-12+e);Point(inner,AY+12-e);Point(right?inner-11+e:inner+11-e,AY);Fill(c);
            }
            ValueFit(x+w-8,AY-15,Math.Min(max,Round(value)),3,Green,w-10,1);
        }

        // Own height and projected height three seconds ahead if the sink rate is held.
        // This is a trend against the present ground plane, not a terrain prediction.
        void Descent(GlassData r,int x,int y,int w,int h)
        {
            Frame(x,y,w,h,2,Rim);
            float floor=r.agl,trend=r.agl+3*r.climb,span=50;
            bool warn=trend<0 && r.climb<-1 && floor>0;
            var tone=warn?Fire:trend<10 && r.climb<-2?Amber:Green;
            Label(x+w/2,y+h-31,"AGL +3S",1,Text);
            ValueFit(x+w-37,y+h-66,Round(Height_(r,MathF.Max(0,trend))),2,tone,118,1);
            Label(x+w-7,y+h-65,HeightUnit(r),1,Text,1);
            float at=y+22+Clamp(floor/span,0,1)*116,next=y+22+Clamp(trend/span,0,1)*116;
            for(int i=0;i<=5;i++)Box(x+12,y+22+23*i,8,2,Edge);
            Stroke(x+12,y+21,x+w-12,y+21,3,GroundRim);
            for(int i=0;i<8;i++)Stroke(x+13+17*i,y+10,x+23+17*i,y+20,1.7f,GroundRim);
            Dashes(x+34,at,x+w-26,next,2.4f,8,4,tone);
            Disc(x+34,at,6,White);Arc(x+w-26,next,7,0,360,3,tone);
        }

        void RotorGauges(GlassData r,int x,int y,int w,int h)
        {
            Frame(x,y,w,h,2,Rim);Box(x+w/2-1,y,2,h,Rim);
            for(int col=0;col<2;col++)
            {
                ref var o=ref r.rotors[col];
                int cx=x+w/4+col*w/2,foot=y+30,tall=128;
                var tone=o.gone || o.speed>1.15f || !r.cold && r.agl>1 && o.speed<.9f?Fire:Green;
                Label(cx,y+h-30,col==0?"MAIN":"TAIL",1,Text);
                ValueFit(cx,y+h-60,o.gone?int.MinValue:Round(o.speed*100),2,tone,74);
                Box(cx-11,foot,22,tall,Well);
                Box(cx-11,foot,22,Round(Clamp(o.speed/1.25f,0,1)*tall),tone);
                for(int p=0;p<=4;p++)Box(cx-19,foot+Round(p*.2f*tall)-1,p==4?38:6,2,p==4?White:Text);
                Label(cx,y+8,"%",0,Text);
            }
        }

        void Rose(GlassData r)
        {
            const int cx=264,cy=234,R=82;
            // Compass card turns, the lubber line stays.
            Arc(cx,cy,R,0,360,2,Edge);
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,R-(d%30==0?12:7),R,d%30==0?3:1.7f,d%30==0?Green:Dim);
                if(d%90!=0)continue;
                int x=cx+Round((R-27)*MathF.Sin(a*Rad)),y=cy+Round((R-27)*MathF.Cos(a*Rad))-11;
                Label(x,y,d==0?"N":d==90?"E":d==180?"S":"W",1,White);
            }
            Arrow(cx,cy+R-1,180,8,12,White);
            if(r.moving)
            {
                float a=r.track-r.heading;
                Radial(cx,cy,a,R-12,R+5,3.4f,Green);
                Disc(cx+(R+4)*MathF.Sin(a*Rad),cy+(R+4)*MathF.Cos(a*Rad),5,Green);
            }
            if(r.steer==2)
            {
                // Course needle with the lateral deviation bar, full scale 2.5 degrees, and the glide path scale.
                float a=r.course-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                float off=Clamp(r.localizer/2.5f,-1,1)*36;
                Radial(cx,cy,a,28,R-42,4,White);Radial(cx,cy,a,-(R-36),-28,4,White);
                Arrow(cx+s*(R-32),cy+c*(R-32),a,8,14,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(cx+c*18*k,cy-s*18*k,2.6f,0,360,2,White);
                Stroke(cx+c*off-s*24,cy-s*off-c*24,cx+c*off+s*24,cy-s*off+c*24,4,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(406,AY+k*32,3,0,360,2,White);
                Box(398,AY-1,17,3,White);
                int gy=AY+Round(Clamp(r.glide/.7f,-1,1)*68);
                Point(406,gy+10);Point(414,gy);Point(406,gy-10);Point(398,gy);Fill(White);
            }
            else if(r.steer>0)
            {
                float a=r.bearing-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                Radial(cx,cy,a,24,R-40,3,White);Radial(cx,cy,a,-(R-34),-24,3,White);
                Arrow(cx+s*(R-30),cy+c*(R-30),a,8,15,White);
            }
            // Missiles on the way to this aircraft: red strobe from the rim, longer when closer.
            for(int i=0;i<r.threats;i++)
            {
                float a=r.threat[i]-r.heading,near=1-Clamp(r.threatRange[i]/20000f,0,1);
                Radial(cx,cy,a,R-10-near*44,R+6,5,Fire);
            }
            Helicopter(cx,cy,16,White);
            Plate(cx-46,332,92,38,Card,White);
            Value(cx,338,Round(r.heading)%360,2,Green,0,3,0,false,true);
            Label(174,144,"COL",0,Text,-1);
            ValueFit(355,144,Round(r.throttle*100),0,Green,65,1);
        }
        void Helicopter(float x,float y,float size,Color32 c)
        {
            Stroke(x,y-size*1.35f,x,y+size*.65f,4,c);
            Stroke(x-size*.35f,y-size,x+size*.35f,y-size,2,c);
            Ellipse(x,y,size,size,1.8f,c);
            Stroke(x-size*.62f,y-size*.62f,x+size*.62f,y+size*.62f,2,c);
            Stroke(x-size*.62f,y+size*.62f,x+size*.62f,y-size*.62f,2,c);
        }

        /// <summary>Hover: speed over the ground as a vector on the aircraft seen from above, with the speed three seconds ahead, radar height, climb and wind.</summary>
        internal void Hover(GlassData r)
        {
            Clear(Ink);
            const int cx=214,cy=424,R=186;
            // Scale by speed: the vector always uses a good part of the circle.
            float now=MathF.Max(Speed(r,r.ground),MathF.Sqrt(Sq(Speed(r,r.ahead+3*r.pushAhead))+Sq(Speed(r,r.right+3*r.pushRight)))*.7f);
            int full=r.imperial?10:20;
            while(full<(r.imperial?80:160) && now>full*.85f)full*=2;
            float k=R/(float)full;
            Airplane(r,cx,cy+AxisS*9,9,false,Ink,Rim);
            Arc(cx,cy,R,0,360,2.2f,Edge);Arc(cx,cy,R*.5f,0,360,1.5f,Rim);
            Stroke(cx-R,cy,cx+R,cy,1.3f,Rim);Stroke(cx,cy-R,cx,cy+R,1.3f,Rim);
            for(int a=0;a<360;a+=30)Radial(cx,cy,a,R-(a%90==0?14:8),R,a%90==0?3:2,Text);
            // Compass marks on the rim.
            for(int d=0;d<4;d++)
            {
                float a=(d*90-r.heading)*Rad;
                int u=cx+Round((R-28)*MathF.Sin(a)),v=cy+Round((R-28)*MathF.Cos(a))-11;
                Label(u,v,d==0?"N":d==1?"E":d==2?"S":"W",1,White);
            }
            if(r.steer>0){float a=r.bearing-r.heading;Arrow(cx+(R-3)*MathF.Sin(a*Rad),cy+(R-3)*MathF.Cos(a*Rad),a,11,19,White);}
            if(r.wind>.5f)
            {
                float a=r.windFrom-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                Stroke(cx+s*(R+2),cy+c*(R+2),cx+s*(R-30),cy+c*(R-30),2.6f,Green);Arrow(cx+s*(R-44),cy+c*(R-44),a+180,8,16,Green);
            }
            float vx=Speed(r,r.right)*k,vy=Speed(r,r.ahead)*k,l=MathF.Sqrt(vx*vx+vy*vy);
            if(l>R){vx*=R/l;vy*=R/l;}
            float px=vx+Speed(r,r.pushRight*3)*k,py=vy+Speed(r,r.pushAhead*3)*k;l=MathF.Sqrt(px*px+py*py);
            if(l>R){px*=R/l;py*=R/l;}
            Dashes(cx+vx,cy+vy,cx+px,cy+py,2,7,5,Text);Arc(cx+px,cy+py,10,0,360,2.4f,Text);
            Stroke(cx,cy,cx+vx,cy+vy,9,Ink);Stroke(cx,cy,cx+vx,cy+vy,5,Lime);Disc(cx+vx,cy+vy,9,Lime);
            Disc(cx,cy,4,White);
            // Figures round the circle.
            Value(10,664,full,1,Text,-1);Label(10+(full>99?3:2)*17+8,664,SpeedUnit(r),1,Text,-1);
            Plate(cx-52,652,104,42,Card,White);Value(cx,660,Round(r.heading)%360,2,Green,0,3,0,false,true);
            if(r.hook>1)
            {
                Label(10,638,r.hook==3?"LOAD":"HOOK",0,White,-1);
                if(r.hook==3)Pair_(118,612,Round(r.imperial?r.hookLoad*2.2046f:r.hookLoad),r.imperial?"LB":"KG",0,72);else Label(10,612,"DOWN",1,White,-1);
            }
            Label(10,250,"WIND",0,Text,-1);
            if(r.wind>.5f){ValueFit(10,226,Round(Speed(r,r.wind)),1,Green,60,-1);}else Label(10,226,"CALM",0,Dim,-1);
            // Radar height as a column that ends at the ground; the climb stands beside it.
            const int tx=452,foot=238,tall=370;
            float top=r.imperial?150:50,height=Height_(r,r.agl);
            Label(518,673,"RALT",1,Text,1);
            bool near=r.agl<30 && r.climb<-3.5f;
            if(r.agl>1500)Label(518,619,"---",4,Dim,1);else ValueFit(518,619,Round(height),5,near?Amber:Green,118,1);
            Box(tx,foot,30,tall,Well);
            Box(tx,foot,30,Round(Clamp(height/top,0,1)*tall),near?Amber:Green);
            for(int i=0;i<=5;i++)
            {
                int y=foot+tall*i/5;
                Box(tx+30,y-1,9,2,Text);
                ValueFit(520,Math.Min(y-9,foot+tall-19),Round(top*i/5),0,Text,36,1);
            }
            for(int i=0;i<34;i+=8)Stroke(tx-2+i,foot-9,tx+6+i,foot-1,2.2f,GroundRim);
            int mid=foot+tall/2;
            Box(tx-14,foot,2,tall,Rim);Box(tx-20,mid-1,14,2,White);
            float rate=Clamp(r.climb/5,-1,1)*tall/2;
            Box(tx-19,rate>0?mid:mid+Round(rate),9,Math.Abs(Round(rate)),r.climb<-3.5f && r.agl<30?Amber:White);

            void Data(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0,bool signed=false,bool degrees=false)
            {
                int x=4+col*131,y=144-66*row;
                Cell(x,y,127,62,label,Text,Rim);ValueFit(x+119,y+5,number,2,tone,110,1,places,decimals,signed,degrees);
            }
            Data(0,0,"AHEAD",Round(Speed(r,r.ahead)),Green,1,0,true);Data(1,0,"RIGHT",Round(Speed(r,r.right)),Green,1,0,true);
            Data(2,0,"V/S",Climb(r),Green,1+ClimbPlaces(r),ClimbPlaces(r),true);
            Data(0,1,"COL %",Round(r.throttle*100),Green);
            float speed=r.rotors[0].speed*100;
            Data(1,1,"PWR %",Round(r.power/MathF.Max(1,r.powerMax)*100),Green);Data(2,1,"NR %",Round(speed),!r.cold && r.agl>1 && speed<r.governed*90?Fire:Green);
            Key(397,78,127,128,"HOVER",r.holdFitted?r.hold?"HOLD":"OFF":"NONE",r.holdFitted?r.hold?1:0:-1,GlassKey.Hold);
            Head("HVR",r);
            Tabs(1);
        }
        static float Sq(float v)=>v*v;
    }
}
