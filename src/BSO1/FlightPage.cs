using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        const int AX=352,AY=560,SkyLow=376;              // attitude centre and lower edge of the sky of the PFD
        // The attitude ball of the game's own displays: the only blue and brown on these pages.
        static readonly Color32 Sky=Rgb(0,46,102),Ground=Rgb(94,44,4),SkyRim=Rgb(12,118,226),GroundRim=Rgb(226,112,16);
        /// <summary>Knots on every flight page (user order), whatever unit the player set for the rest.</summary>
        const float Knots=1.943844f;

        /// <summary>Primary flight display: attitude ball with tapes above, half a compass rose with steering below.</summary>
        internal void Flight(Readings r)
        {
            Attitude(r,AX,AY,137,7.4f,2,true,true);
            Steering(r,SkyLow+8,AX,404);
            SpeedTape(r);
            HeightTape(r);
            Box(0,SkyLow-3,Width,3,Edge);
            Rose(r);
            Head(r.stall?"PFD  ALPHA":"PFD",r);
            Tabs(TallTabs,0,Touch.Pfd);
        }

        /// <summary>Second flight display in a side window: attitude, then the numbers.</summary>
        void FlightStrip(Readings r)
        {
            Attitude(r,280,564,142,7.4f,2,true,true);
            Steering(r,384,280,500);
            const int w=264,L=12,Rr=284;
            int air=Round(MathF.Max(0,r.speed*Knots));
            Card_(L,296,w,"KT",Text);ValueFit(L+w-12,310,air,5,Speeding(r)?Fire:Green,w-70,1);
            Card_(Rr,296,w,r.imperial?"FT":"M",Text);ValueFit(Rr+w-12,310,Round(MathF.Max(0,Height_(r,r.msl))),5,Green,w-60,1);
            Card_(L,212,w,"MACH",Text);ValueFit(L+w-12,226,Round(r.mach*100),5,Speeding(r)?Fire:Green,w-104,1,3,2);
            Radio(r,Rr,212,w,5);
            Card_(L,128,w,"HDG",Text);ValueFit(L+w-12,142,Round(r.heading)%360,5,Green,w-84,1,3,0,false,true);
            Climb(r,Rr,128,w,5);
            Line(20,82,250,"GEAR",r.gear,2,GearTone(r));
            Line(290,82,250,"FLAP",FlapWord(r),2,FlapTone(r));
            Head(r.stall?"PFD ALPHA":"PFD",r);
            Tabs(WideTabs,1,Touch.Cam);
        }

        /// <summary>Standby horizon on the centre panel: attitude over the whole face, knots at the left, height at the right.</summary>
        void Standby(Readings r)
        {
            Attitude(r,160,176,108,5.6f,1,false);
            for(int side=0;side<2;side++)
            {
                int x=side==0?0:Width-116;
                Box(x,0,116,58,Ink);Frame(x,0,116,58,3,Edge);
            }
            ValueFit(106,14,Round(MathF.Max(0,r.speed*Knots)),3,Green,96,1);
            ValueFit(Width-10,14,Round(MathF.Max(0,Height_(r,r.msl))),3,Green,100,1);
            Label(121,16,"KT",2,Text,-1);Label(Width-121,16,r.imperial?"FT":"M",2,Text,1);
        }

        static bool Speeding(Readings r)=>r.mach>r.machLimit+.02f;
        static Color32 GearTone(Readings r)=>r.gear=="DOWN"||r.gear=="UP"?Green:White;

        /// <summary>Attitude ball with ladder, bank scale, flight path marker and flight director. type = cut of the ladder numbers.</summary>
        void Attitude(Readings r,int cx,int cy,float ball,float perDegree,int type,bool director=true,bool tail=false)
        {
            var px=Pixels;
            float sine=r.sine,cosine=r.cosine,lift=r.pitch*perDegree;
            for(int y=Math.Max(0,cy-(int)ball);y<=Math.Min(Height-1,cy+(int)ball);y++)
            {
                float half=MathF.Sqrt(MathF.Max(0,ball*ball-(y-cy)*(y-cy)));
                int x0=cx-(int)half,x1=cx+(int)half;
                float up=lift+(y-cy)*cosine+(x0-cx)*sine;
                for(int x=x0;x<=x1;x++,up+=sine)px[y*Width+x]=up>-1.3f && up<1.3f?White:up>=0?Sky:Ground;
            }
            // The rim changes colour where the horizon meets it.
            float dip=-lift/ball,zenith=MathF.Atan2(sine,cosine)/Rad;
            if(!(dip>-1 && dip<1))Arc(cx,cy,ball,0,360,2.6f,dip<=-1?SkyRim:GroundRim);
            else
            {
                float half=MathF.Acos(dip)/Rad;
                Arc(cx,cy,ball,zenith-half,zenith+half,2.6f,SkyRim);Arc(cx,cy,ball,zenith+half,zenith+360-half,2.6f,GroundRim);
            }
            // Pitch ladder: a rung every 5 degrees, numbers every 10, dashed below the horizon.
            float s=ball/152;
            for(int j=-18;j<=18;j++)
            {
                if(j==0)continue;
                float rise=(j*5-r.pitch)*perDegree;
                bool major=j%2==0;
                if(!(MathF.Abs(rise)<(major?108:140)*s))continue;
                float x=cx+sine*rise,y=cy+cosine*rise;
                for(int side=-1;side<=1;side+=2)
                {
                    int edge=Round((major?66:40)*s);
                    if(j>0)Stroke(x+side*22*cosine,y-side*22*sine,x+side*edge*cosine,y-side*edge*sine,2.8f,White);
                    else for(int k=22;k<edge;k+=17)Stroke(x+side*k*cosine,y-side*k*sine,x+side*(k+11)*cosine,y-side*(k+11)*sine,2.8f,White);
                    if(!major)continue;
                    float u=x+side*edge*cosine,v=y-side*edge*sine;
                    Stroke(u,v,u-Math.Sign(j)*sine*9,v-Math.Sign(j)*cosine*9,2.8f,White);
                    int tx=Round(x+side*96*s*cosine),ty=Round(y-side*96*s*sine);
                    if(Math.Abs(ty-cy)>34*s)Value(tx,ty-caps[type]/2,Math.Abs(j*5),type,White);
                }
            }
            // Nose attitude at which the inner nozzles touch the runway, shown near the ground with the wheels down.
            if(tail && r.moving && r.gear!="UP" && r.agl<150)
            {
                float rise=(TailTouch-r.pitch)*perDegree;
                if(MathF.Abs(rise)<.86f*ball)
                {
                    float x=cx+sine*rise,y=cy+cosine*rise;var c=r.pitch>TailTouch-1.5f?Fire:Amber;
                    for(int side=-1;side<=1;side+=2)
                    {
                        float half=MathF.Sqrt(MathF.Max(0,ball*ball-rise*rise))-4;
                        Stroke(x+side*30*s*cosine,y-side*30*s*sine,x+side*half*cosine,y-side*half*sine,4.5f,c);
                    }
                }
            }
            // Bank scale and pointer. The own mark at the top stands still, the white pointer turns with the horizon.
            float R=ball*1.17f;
            Arc(cx,cy,R,-60,60,2.4f,Edge);
            for(int a=-60;a<=60;a+=10)
            {
                if(Math.Abs(a)==40||Math.Abs(a)==50)continue;
                Radial(cx,cy,a,R,R+(a%30==0?18:11)*s,a%30==0?3.8f:2.6f,Green);
            }
            Radial(cx,cy,45,R,R+11*s,2.6f,Green);Radial(cx,cy,-45,R,R+11*s,2.6f,Green);
            Arrow(cx,cy+R+2,180,13*s,20*s,Green);
            float bank=MathF.Atan2(-sine,cosine)/Rad;
            if(MathF.Abs(bank)<75)
            {
                float a=MathF.Sin(-bank*Rad),b=MathF.Cos(-bank*Rad);
                Arrow(cx+a*(R-3),cy+b*(R-3),-bank,14*s,19*s,MathF.Abs(bank)>45?Amber:White);
            }
            // Flight path marker, clamped to the ball.
            if(r.moving && director)
            {
                float dx=Clamp(r.drift*perDegree,-.8f*ball,.8f*ball),dy=Clamp((r.path-r.pitch)*perDegree,-.8f*ball,.8f*ball);
                float x=cx+dx*cosine+dy*sine,y=cy-dx*sine+dy*cosine;
                Arc(x,y,11*s,0,360,3.4f,Green);
                Stroke(x-26*s,y,x-12*s,y,3.4f,Green);Stroke(x+12*s,y,x+26*s,y,3.4f,Green);Stroke(x,y+12*s,x,y+24*s,3.4f,Green);
            }
            // Flight director: green bars show the bank and pitch still to be added.
            if(r.cue && director)
            {
                float roll=Clamp(r.bankCue*2.4f,-.7f*ball,.7f*ball),reach=.55f*ball;
                Stroke(cx+roll,cy-reach-1,cx+roll,cy+reach+1,6,Ink);Stroke(cx+roll,cy-reach,cx+roll,cy+reach,3.6f,Green);
                if(r.climbCue)
                {
                    float rise=Clamp(r.pitchCue*perDegree,-.75f*ball,.75f*ball);
                    Stroke(cx-reach-1,cy+rise,cx+reach+1,cy+rise,6,Ink);Stroke(cx-reach,cy+rise,cx+reach,cy+rise,3.6f,Green);
                }
            }
            // Own aircraft symbol.
            for(int pass=0;pass<2;pass++)
            {
                float w=(pass==0?12:7)*s;
                var c=pass==0?Ink:White;
                for(int side=-1;side<=1;side+=2)
                {
                    Stroke(cx+side*104*s,cy,cx+side*52*s,cy,w,c);
                    Stroke(cx+side*52*s,cy,cx+side*52*s,cy-15*s,w,c);
                }
                Box(cx-(int)w/2-1,cy-(int)w/2-1,(int)w+2,(int)w+2,c);
            }
        }

        /// <summary>What the flight director leads to, one line below the ball.</summary>
        void Steering(Readings r,int y,int cx,int w)
        {
            if(r.steer<=0)return;
            string kind=r.steer==1?"TGT":r.steer==2?"APPR":"BASE";
            int left=cx-w/2,used=Measure(kind.AsSpan(),2)+16;
            Label(left,y,kind,2,White,-1);
            Fit(left+used,y,r.steerName,2,Green,w-used);
        }

        /// <summary>One moving tape. inner = side towards the picture.</summary>
        void Tape(int x,int w,bool right,float value,float step,float perStep,int labelEvery,int max,Color32 tone)
        {
            int inner=right?x:x+w,low=SkyLow+40,high=Height-HeadH;
            Box(right?inner-1:inner,low,2,high-low,Rim);
            float mark=value/step;
            int span=(int)(200/perStep)+1;
            for(int i=(int)mark-span;i<=(int)mark+span;i++)
            {
                if(i<0)continue;
                int y=AY+Round((i-mark)*perStep);
                if(y<low || y>high-6)continue;
                bool major=i%labelEvery==0;
                int t=major?18:10;
                Box(right?inner:inner-t,y-1,t,major?4:2,major?Green:Edge);
                if(major && y<high-18 && y>low+14 && Math.Abs(y-AY)>54)
                    ValueFit(right?inner+22:inner-22,y-12,Round(i*step),2,Green,w-24,right?-1:1);
            }
            for(int pass=0;pass<2;pass++)
            {
                int h=pass==0?37:34;
                var c=pass==0?Edge:Ink;
                int e=pass==0?0:3;
                Box(x+(right?e:0),AY-h,w-e,2*h+1,c);
                Point(inner,AY-14+e);Point(inner,AY+14-e);Point(right?inner-13+e:inner+13-e,AY);Fill(c);
            }
            int n=Math.Min(max,Math.Max(0,Round(value)));
            ValueFit(right?x+w-8:x+w-10,AY-(right?19:23),n,right?4:5,tone,w-14,1);
        }

        void SpeedTape(Readings r)
        {
            // Red from the limit Mach number at this height upwards.
            float limit=r.machLimit*r.sound*Knots;int low=SkyLow+40,high=Height-HeadH;
            int from=AY+Round(Clamp((limit-r.speed*Knots)/10*24,low-AY,high-AY));
            Tape(0,136,false,MathF.Max(0,r.speed*Knots),10,24,2,9999,Speeding(r)?Fire:Green);
            if(from<high)Box(138,from,7,high-from,Fire);
            Label(68,SkyLow+8,"KT",2,Text);
        }

        void HeightTape(Readings r)
        {
            Tape(568,122,true,MathF.Max(0,Height_(r,r.msl)),r.imperial?100:50,27,2,99999,Green);
            Label(636,SkyLow+8,r.imperial?"FT":"M",2,Text);
            // Vertical speed bar on the outer edge, full scale 60 m/s.
            int low=SkyLow+40;
            Box(692,low,2,Height-HeadH-low,Rim);
            for(int i=-3;i<=3;i++)Box(692,AY-1+i*46,i==0?18:10,i==0?3:2,i==0?White:Dim);
            int len=Round(Clamp(r.climb/60f,-1,1)*138);
            Box(702,len<0?AY+len:AY,14,Math.Max(2,Math.Abs(len)),Green);
        }

        // ---- cards ----
        void Card_(int x,int y,int w,string label,Color32 tint)
        {
            Frame(x,y,w,78,2,Rim);
            Label(x+10,y+47,label,2,tint,-1);
        }
        void Radio(Readings r,int x,int y,int w,int size)
        {
            bool low=r.agl<60 && r.gear!="DOWN";
            Card_(x,y,w,"RALT",low?Amber:Text);
            int at=y+(size>4?14:5);
            if(r.agl>1500)Label(x+w-12,at,"---",size-1,Dim,1);
            else ValueFit(x+w-12,at,Round(Height_(r,r.agl)),size,low?Amber:Green,w-(size>4?104:20),1);
        }
        void Climb(Readings r,int x,int y,int w,int size)
        {
            Card_(x,y,w,"V/S",Text);
            ValueFit(x+w-12,y+(size>4?14:5),r.imperial?Round(r.climb*19.685f)*10:Round(r.climb),size,Green,w-(size>4?84:20),1,1,0,true);
        }
        static string FlapWord(Readings r)=>r.flaps<.02f?"UP":r.flaps>.98f?"FULL":"MOVE";
        static Color32 FlapTone(Readings r)=>r.flaps>.02f&&r.flaps<.98f?White:Green;
        static string DroopWord(Readings r)=>r.droop<.02f?"IN":r.droop>.98f?"OUT":"MOVE";
        static Color32 DroopTone(Readings r)=>r.droop>.02f&&r.droop<.98f?White:Green;
        /// <summary>Card with the limit of the value in its upper right corner.</summary>
        void Limited(int x,int y,int w,string name,int value,int places,int decimals,int limit,Color32 tone,bool degrees=false)
        {
            Card_(x,y,w,name,Text);ValueFit(x+w-12,y+48,limit,1,Dim,60,1,places,decimals);
            ValueFit(x+w-12,y+5,value,4,tone,w-24,1,places,decimals,false,degrees);
        }

        void Rose(Readings r)
        {
            const int cx=360,cy=146,R=168;
            // Front half of the compass card. It turns, the lubber line stays.
            Arc(cx,cy,R,-90,90,2.4f,Edge);
            for(int d=0;d<360;d+=5)
            {
                float a=(d-r.heading+540)%360-180;
                if(!(a>=-89 && a<=89))continue;
                Radial(cx,cy,a,R-(d%30==0?18:d%10==0?12:7),R,d%30==0?3.6f:2f,d%30==0?White:Dim);
                if(d%30!=0 || a<-76 || a>76)continue;
                int x=cx+Round((R-38)*MathF.Sin(a*Rad)),y=cy+Round((R-38)*MathF.Cos(a*Rad))-13;
                if(d%90==0)Label(x,y,d==0?"N":d==90?"E":d==180?"S":"W",2,White);
                else Value(x,y,d/10,2,Green);
            }
            Arrow(cx,cy+R-1,180,11,17,White);
            float Side(float a){a=(a%360+540)%360-180;return a>90?90:a<-90?-90:a;}      // what lies behind stands at the end of the arc
            if(r.moving)
            {
                float a=Side(r.track-r.heading);
                Radial(cx,cy,a,R-16,R+12,4,Green);
                Disc(cx+(R+8)*MathF.Sin(a*Rad),cy+(R+8)*MathF.Cos(a*Rad),6,Green);
            }
            if(r.steer==2)
            {
                // Course needle with the lateral deviation bar, full scale 2.5 degrees, and the glide path scale beside the ball.
                float a=Side(r.course-r.heading),s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                // With the course across the nose the scale stands upright: it is drawn closer together there, so that it ends above the words of the last line.
                float room=MathF.Min(1,36/(62*MathF.Abs(s)+.01f)),off=Clamp(r.localizer/2.5f,-1,1)*62*room;
                float back=Clamp((40-MathF.Max(0,s*off))/MathF.Max(c,.05f),6,34);
                Radial(cx,cy,a,66,R-66,5,White);
                Arrow(cx+s*(R-46),cy+c*(R-46),a,11,20,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,9,16,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(cx+c*31*room*k,cy-s*31*room*k,4,0,360,2,White);
                Stroke(cx+c*off-s*back,cy-s*off-c*back,cx+c*off+s*50,cy-s*off+c*50,5,White);
                for(int k=-2;k<=2;k++)if(k!=0)Arc(546,AY+k*40,4,0,360,2,White);
                Box(538,AY-1,17,3,White);
                int gy=AY+Round(Clamp(r.glide/.7f,-1,1)*84);
                Point(546,gy+11);Point(555,gy);Point(546,gy-11);Point(537,gy);Fill(White);
            }
            else if(r.steer>0)
            {
                float a=Side(r.bearing-r.heading),s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad);
                Radial(cx,cy,a,44,R-62,4,White);
                Arrow(cx+s*(R+2),cy+c*(R+2),a+180,10,18,White);
            }
            Own(cx,cy,1);
            Plate(cx-62,SkyLow-54,124,44,Ink,White);
            Value(cx,SkyLow-47,Round(r.heading)%360,3,Green,0,3,0,false,true);

            // Data cards left and right of the rose.
            const int L=8,Rr=542,w=170;
            Limited(L,290,w,"MACH",Round(r.mach*100),3,2,Round(r.machLimit*100),Speeding(r)?Fire:Green);
            Limited(L,206,w,"G",Round(r.g*10),2,1,Round(r.loadLimit*10),r.g>r.loadLimit?Fire:r.g>r.loadLimit-.3f||r.g<-.5f?Amber:Green);
            Limited(L,122,w,"AOA",r.moving?Round(r.alpha*10):int.MinValue,2,1,Round(r.alphaLimit*10),r.stall?Fire:Green);
            Radio(r,Rr,290,w,4);
            Climb(r,Rr,206,w,4);
            if(r.steer>0)
            {
                Card_(Rr,122,w,RangeUnit(r),White);
                float d=Range(r,r.range);
                ValueFit(Rr+w-12,127,d<100?Round(d*10):Round(d),4,White,w-20,1,d<100?2:1,d<100?1:0);
            }
            else{Card_(Rr,122,w,"GS KT",Text);ValueFit(Rr+w-12,127,Round(r.ground*Knots),4,Green,w-20,1);}
            Line(14,76,196,"FLAP",FlapWord(r),2,FlapTone(r));
            Line(252,76,216,"DROOP",DroopWord(r),2,DroopTone(r));
            Line(510,76,196,"GEAR",r.gear,2,GearTone(r));
        }
        /// <summary>Own aircraft from above on compass and map: long body, cranked delta, nose up.</summary>
        void Own(float x,float y,float k)
        {
            Stroke(x,y-26*k,x,y+32*k,5,White);
            for(int side=-1;side<=1;side+=2)
            {
                Stroke(x,y+16*k,x+side*9*k,y-6*k,3.5f,White);Stroke(x+side*9*k,y-6*k,x+side*18*k,y-13*k,3.5f,White);
                Stroke(x+side*18*k,y-13*k,x+side*18*k,y-17*k,3.5f,White);Stroke(x+side*18*k,y-17*k,x,y-16*k,3.5f,White);
            }
        }
    }
}
