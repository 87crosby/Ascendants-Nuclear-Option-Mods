using System;
using UnityEngine;

namespace B1B
{
    internal sealed partial class InstrumentPanel
    {
        const int AX=352,AY=664,SkyLow=430;              // attitude centre and lower edge of the sky
        const float PerDegree=8.2f,Ball=158;
        // The attitude ball of the game's own displays: the only blue and brown on these pages.
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);

        /// <summary>Primary flight display: attitude ball with tapes above, compass rose with steering below.</summary>
        internal void Flight(Readings r)
        {
            Clear(Ink);
            Attitude(r,SkyLow,Height-HeadH);
            SpeedTape(r);
            HeightTape(r);
            Box(0,SkyLow-3,Width,3,Edge);
            Rose(r);
            Head(r.stall?"PFD  ALPHA":"PFD",r);
            Tabs(TallTabs,0,Touch.Pfd);
        }

        void Attitude(Readings r,int y0,int y1)
        {
            var px=Pixels;
            float sine=r.sine,cosine=r.cosine,lift=r.pitch*PerDegree;
            for(int y=AY-(int)Ball;y<=AY+(int)Ball;y++)
            {
                float half=MathF.Sqrt(MathF.Max(0,Ball*Ball-(y-AY)*(y-AY)));
                int x0=AX-(int)half,x1=AX+(int)half;
                float up=lift+(y-AY)*cosine+(x0-AX)*sine;
                for(int x=x0;x<=x1;x++,up+=sine)px[y*Width+x]=up>-1.3f && up<1.3f?White:up>=0?Sky:Ground;
            }
            // The rim changes colour where the horizon meets it.
            float dip=-lift/Ball,zenith=MathF.Atan2(sine,cosine)/Rad;
            if(!(dip>-1 && dip<1))Arc(AX,AY,Ball,0,360,2.6f,dip<=-1?SkyRim:GroundRim);
            else
            {
                float half=MathF.Acos(dip)/Rad;
                Arc(AX,AY,Ball,zenith-half,zenith+half,2.6f,SkyRim);Arc(AX,AY,Ball,zenith+half,zenith+360-half,2.6f,GroundRim);
            }
            // Pitch ladder: a rung every 5 degrees, numbers every 10, dashed below the horizon.
            for(int j=-18;j<=18;j++)
            {
                if(j==0)continue;
                float rise=(j*5-r.pitch)*PerDegree;
                bool major=j%2==0;
                if(!(MathF.Abs(rise)<(major?116:148)))continue;
                float x=AX+sine*rise,y=AY+cosine*rise;
                for(int side=-1;side<=1;side+=2)
                {
                    int edge=major?72:40;
                    if(j>0)Stroke(x+side*22*cosine,y-side*22*sine,x+side*edge*cosine,y-side*edge*sine,2.4f,White);
                    else for(int k=22;k<edge;k+=17)Stroke(x+side*k*cosine,y-side*k*sine,x+side*(k+11)*cosine,y-side*(k+11)*sine,2.4f,White);
                    if(!major)continue;
                    float u=x+side*edge*cosine,v=y-side*edge*sine;
                    Stroke(u,v,u-Math.Sign(j)*sine*9,v-Math.Sign(j)*cosine*9,2.4f,White);
                    int tx=Round(x+side*96*cosine),ty=Round(y-side*96*sine);
                    if(Math.Abs(ty-AY)>30)Value(tx,ty-9,Math.Abs(j*5),0,White);
                }
            }
            // Bank scale and pointer.
            const int R=188;
            Arc(AX,AY,R,-60,60,2,Edge);
            for(int a=-60;a<=60;a+=10)
            {
                if(Math.Abs(a)==40||Math.Abs(a)==50)continue;
                Radial(AX,AY,a,R,R+(a%30==0?18:11),a%30==0?3.4f:2.2f,Green);
            }
            Radial(AX,AY,45,R,R+11,2.2f,Green);Radial(AX,AY,-45,R,R+11,2.2f,Green);
            Arrow(AX,AY+R+2,180,13,20,Green);
            float bank=MathF.Atan2(-sine,cosine)/Rad;
            if(MathF.Abs(bank)<75)
            {
                float a=MathF.Sin(-bank*Rad),b=MathF.Cos(-bank*Rad);
                Arrow(AX+a*(R-3),AY+b*(R-3),-bank,14,20,MathF.Abs(bank)>60?Amber:White);
            }
            // Flight path marker, clamped to the clear part of the sky.
            if(r.moving)
            {
                float dx=Clamp(r.drift*PerDegree,-150,150),dy=Clamp((r.path-r.pitch)*PerDegree,-170,150);
                float x=AX+dx*cosine+dy*sine,y=AY-dx*sine+dy*cosine;
                Arc(x,y,11,0,360,3,Green);
                Stroke(x-26,y,x-12,y,3,Green);Stroke(x+12,y,x+26,y,3,Green);Stroke(x,y+12,x,y+24,3,Green);
            }
            // Flight director: green bars show the bank and pitch still to be added.
            if(r.cue)
            {
                float roll=Clamp(r.bankCue*2.4f,-110,110);
                Stroke(AX+roll,AY-86,AX+roll,AY+86,5,Ink);Stroke(AX+roll,AY-85,AX+roll,AY+85,3,Green);
                if(r.climbCue)
                {
                    float rise=Clamp(r.pitchCue*PerDegree,-120,120);
                    Stroke(AX-86,AY+rise,AX+86,AY+rise,5,Ink);Stroke(AX-85,AY+rise,AX+85,AY+rise,3,Green);
                }
            }
            // Own aircraft symbol.
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?11:6;
                var c=pass==0?Ink:White;
                for(int side=-1;side<=1;side+=2)
                {
                    Stroke(AX+side*104,AY,AX+side*52,AY,w,c);
                    Stroke(AX+side*52,AY,AX+side*52,AY-15,w,c);
                }
                Box(AX-(int)w/2-1,AY-(int)w/2-1,(int)w+2,(int)w+2,c);
            }
            if(r.steer>0)
            {
                string name=r.steer==1?"TGT":r.steer==2?"APPR":"BASE";
                Shade(AX-150,y0+4,300,34,Ink,150);
                Label(AX-142,y0+12,name,0,White,-1);
                Fit(AX-66,y0+12,r.steerName,0,Green,208);
            }
        }

        /// <summary>One moving tape. inner = side towards the picture.</summary>
        void Tape(int x,int w,bool right,float value,float step,float perStep,int labelEvery,int max)
        {
            int inner=right?x:x+w;
            Box(right?inner-1:inner,SkyLow,2,Height-HeadH-SkyLow,Rim);
            float mark=value/step;
            int span=(int)(250/perStep)+1;
            for(int i=(int)mark-span;i<=(int)mark+span;i++)
            {
                if(i<0)continue;
                int y=AY+Round((i-mark)*perStep);
                if(y<SkyLow+46 || y>Height-HeadH-6)continue;
                bool major=i%labelEvery==0;
                int t=major?18:9;
                Box(right?inner:inner-t,y-1,t,major?3:2,major?Green:Edge);
                if(major && y<Height-HeadH-14 && y>SkyLow+52 && Math.Abs(y-AY)>50)
                    ValueFit(right?inner+24:inner-24,y-9,Round(i*step),0,Green,w-28,right?-1:1);
            }
            for(int pass=0;pass<2;pass++)
            {
                int h=pass==0?34:31;
                var c=pass==0?Edge:Ink;
                int e=pass==0?0:3;
                Box(x+(right?e:0),AY-h,w-e,2*h+1,c);
                Point(inner,AY-14+e);Point(inner,AY+14-e);Point(right?inner-13+e:inner+13-e,AY);Fill(c);
            }
            int n=Math.Min(max,Math.Max(0,Round(value)));
            ValueFit(right?x+w-8:x+w-10,AY-18,n,4,Green,w-14,1);
        }

        void SpeedTape(Readings r)
        {
            float v=MathF.Max(0,Speed(r,r.speed));
            Tape(0,136,false,v,r.imperial?10:20,r.imperial?26:26,2,9999);
            Box(0,SkyLow,136,40,Bed);
            Label(68,SkyLow+11,SpeedUnit(r),0,Text);
        }

        void HeightTape(Readings r)
        {
            float h=MathF.Max(0,Height_(r,r.msl));
            Tape(568,122,true,h,r.imperial?100:50,26,2,99999);
            Box(568,SkyLow,152,40,Bed);
            Label(629,SkyLow+11,r.imperial?"FT MSL":"M MSL",0,Text);
            // Vertical speed bar on the outer edge, full scale 60 m/s.
            Box(690,SkyLow+40,2,Height-HeadH-SkyLow-40,Rim);
            for(int i=-3;i<=3;i++)Box(690,AY-1+i*62,i==0?16:9,i==0?3:2,i==0?White:Dim);
            int len=Round(Clamp(r.climb/60f,-1,1)*186);
            Box(700,len<0?AY+len:AY,14,Math.Max(2,Math.Abs(len)),r.climb<-30?Amber:Green);
        }

        void Card_(int x,int y,int w,string label,Color32 tint)
        {
            Frame(x,y,w,76,2,Rim);
            Label(x+10,y+49,label,0,tint,-1);
        }

        void Rose(Readings r)
        {
            const int cx=360,cy=232,R=142;
            Box(0,TabH,Width,SkyLow-3-TabH,Ink);
            // Compass card turns, the lubber line stays.
            Arc(cx,cy,R,0,360,2,Edge);
            for(int d=0;d<360;d+=5)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,R-(d%30==0?18:d%10==0?12:7),R,d%30==0?3.2f:1.8f,d%30==0?White:Dim);
                if(d%30!=0)continue;
                int x=cx+Round((R-37)*MathF.Sin(a*Rad)),y=cy+Round((R-37)*MathF.Cos(a*Rad))-9;
                if(d%90==0)Label(x,y-1,d==0?"N":d==90?"E":d==180?"S":"W",1,d==0?Text:Green);
                else Value(x,y,d/10,0,Dim);
            }
            Arrow(cx,cy+R-1,180,11,17,White);
            if(r.moving)
            {
                float a=r.track-r.heading;
                Radial(cx,cy,a,R-16,R+13,4,Green);
                Disc(cx+(R+9)*MathF.Sin(a*Rad),cy+(R+9)*MathF.Cos(a*Rad),6,Green);
            }
            if(r.steer==2)
            {
                // Course needle with the lateral deviation bar, full scale 2.5 degrees, and the glide path scale.
                float a=r.course-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                float off=Clamp(r.localizer/2.5f,-1,1)*62;
                Radial(cx,cy,a,54,R-66,5,White);Radial(cx,cy,a,-(R-54),-54,5,White);
                Arrow(cx+s*(R-52),cy+c*(R-52),a,11,20,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,9,16,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(cx+c*31*k,cy-s*31*k,4,0,360,2,White);
                Stroke(cx+c*off-s*48,cy-s*off-c*48,cx+c*off+s*48,cy-s*off+c*48,5,White);
                for(int k=-2;k<=2;k++)Arc(544,AY+k*40,k==0?0:4,0,360,k==0?0:2,White);
                Box(536,AY-1,17,3,White);
                int gy=AY+Round(Clamp(r.glide/.7f,-1,1)*84);
                Point(544,gy+11);Point(553,gy);Point(544,gy-11);Point(535,gy);Fill(White);
            }
            else if(r.steer>0)
            {
                float a=r.bearing-r.heading;
                float s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                Radial(cx,cy,a,40,R-68,3.4f,White);Radial(cx,cy,a,-(R-54),-40,3.4f,White);
                Arrow(cx+s*(R-52),cy+c*(R-52),a,11,22,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,9,16,White);
            }
            Stroke(cx,cy-25,cx,cy+26,6,White);Stroke(cx-24,cy-1,cx+24,cy-1,6,White);Stroke(cx-10,cy-20,cx+10,cy-20,5,White);
            Plate(cx-54,SkyLow-46,108,44,Card,White);
            Value(cx,SkyLow-37,Round(r.heading)%360,2,Green,0,3,0,false,true);

            // Data cards left and right of the rose.
            const int L=8,Rr=542,w=170;
            Card_(L,342,w,"MACH",Text);ValueFit(L+w-10,355,Round(r.mach*100),4,r.mach>r.machLimit+.02f?Fire:Green,w-90,1,3,2);
            Card_(L,260,w,"G",Text);ValueFit(L+w-10,273,Round(r.g*10),4,r.g>r.loadLimit?Fire:r.g>r.loadLimit-.3f||r.g<-.5f?Amber:Green,w-60,1,2,1);
            Card_(L,178,w,"AOA",r.stall?Fire:Text);ValueFit(L+w-10,191,Round(r.alpha*10),4,r.stall?Fire:Green,w-70,1,2,1);
            Card_(L,96,w,"GS",Text);ValueFit(L+w-10,109,Round(Speed(r,r.ground)),4,Green,w-56,1);
            bool low=r.agl<60 && r.gear!="DOWN";
            Card_(Rr,342,w,"RALT",low?Amber:Text);
            if(r.agl>3000)Label(Rr+w-12,355,"---",3,Dim,1);
            else ValueFit(Rr+w-10,355,Round(Height_(r,r.agl)),4,low?Amber:Green,w-84,1);
            Card_(Rr,260,w,"V/S",Text);ValueFit(Rr+w-10,273,r.imperial?Round(r.climb*19.685f)*10:Round(r.climb),4,Green,w-70,1,1,0,true);
            Card_(Rr,178,w,"WING",r.wingLost?Fire:Text);ValueFit(Rr+w-8,191,Round(r.wing),4,r.wingLost?Fire:Green,w-84,1,1,0,false,true);
            if(r.steer>0)
            {
                Card_(Rr,96,w,RangeUnit(r),White);
                float d=Range(r,r.range);
                if(d<100)ValueFit(Rr+w-10,109,Round(d*10),4,White,w-62,1,2,1);
                else ValueFit(Rr+w-10,109,Round(d),4,White,w-62,1);
            }
            else
            {
                Card_(Rr,96,w,"GEAR",Text);
                Fit(Rr+w-10,109,r.gear,2,r.gear=="DOWN"?Green:r.gear=="MOVE"?White:Green,w-80,1);
            }
        }
    }
}
