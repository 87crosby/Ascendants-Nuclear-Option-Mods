using System;
using UnityEngine;

namespace YF23
{
    internal sealed partial class InstrumentPanel
    {
        const int MapFoot=62,MapKeys=82;                         // height of the data line, width of the range keys
        /// <summary>Tactical situation: heading-up map with everything the faction's own data link knows, the own radar field and the flown route.
        /// Red ring = reach of its weapons. Broken amber ring = from here its radar sees this aircraft with the echo it has now: it grows with
        /// every store under the wing, so the pilot can fly between the rings.</summary>
        internal void Map(Readings r)
        {
            Clear(Ink);
            const int cx=264,cy=268,reach=388;
            float k=reach/(r.mapRange*1000f);                       // pixels per metre
            float sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            int top=Height-HeadH,bar=Width-MapKeys,hy=top-46;
            // Places that no name may cover: own aircraft, data blocks, footer, range keys, heading box.
            kept=0;
            Keep(cx-30,cy-28,60,54);Keep(0,top-92,142,92);Keep(Width-150,top-66,150,66);
            Keep(0,0,bar,TabH+MapFoot);Keep(bar,0,MapKeys,TabH+134);Keep(cx-46,hy,92,40);
            // Range rings and the compass ring.
            for(int i=1;i<=4;i++)Arc(cx,cy,reach*i/4f,0,360,i==4?2:1.4f,i==4?Edge:Rim);
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,reach-(d%30==0?12:7),reach,d%30==0?3:1.6f,d%30==0?Dim:Edge);
                if(d%30!=0)continue;
                float x=cx+(reach-28)*MathF.Sin(a*Rad),y=cy+(reach-28)*MathF.Cos(a*Rad);
                if(x<20||x>Width-20||y<(x<bar?TabH+MapFoot+14:TabH+148)||y>(x<162?top-110:x>Width-170?top-84:top-20)||MathF.Abs(x-cx)<70&&y>hy-14)continue;
                Keep(Round(x)-16,Round(y)-10,32,23);
                if(d%90==0)Label(Round(x),Round(y)-10,d==0?"N":d==90?"E":d==180?"S":"W",1,White);
                else Value(Round(x),Round(y)-10,d/10,0,Text);
            }
            // Own radar: both edges of the scanned field and the arc at its longest range.
            if(r.radar && r.radarRange>0)
            {
                float far=r.radarRange*k,half=r.radarCone>0?MathF.Min(r.radarCone,180):180,s=MathF.Sin(half*Rad),c=MathF.Cos(half*Rad),end=MathF.Min(far,1200);
                var tone=r.jammed?Amber:Text;
                for(int side=-1;side<=1;side+=2)Dashes(cx+side*s*34,cy+c*34,cx+side*s*end,cy+c*end,2,14,8,tone);
                if(far<1200)Arc(cx,cy,far,-half,half,2.4f,tone);
            }
            Route(r,cx,cy,k,sn,cs,reach);
            // Threat rings first, then the names of the bases, symbols on top.
            for(int pass=0;pass<2;pass++)
            {
                if(pass==1)Names(r,cx,cy,k,sn,cs);
                for(int i=0;i<r.markCount;i++)
                {
                    ref var m=ref r.marks[i];
                    float x=cx+(m.x*cs-m.z*sn)*k,y=cy+(m.x*sn+m.z*cs)*k;
                    if(pass==0)
                    {
                        if(m.weapon>0)Arc(x,y,m.weapon*k,0,360,2.4f,m.stale?Mix(Fire,Ink,110):Fire);
                        if(m.radar>0 && m.radar*k<3*reach)Broken(x,y,m.radar*k,m.stale?Mix(Amber,Ink,120):Amber);
                        continue;
                    }
                    if(Shown(x,y))Symbol(m,x,y,m.heading-r.heading);
                }
            }
            // Track line and own aircraft.
            if(r.moving)Radial(cx,cy,r.track-r.heading,30,150,1.8f,Green);
            if(r.steer>0)
            {
                float a=r.bearing-r.heading,d=MathF.Min(reach-36,r.range*k);
                if(d>30)Radial(cx,cy,a,28,d,2.2f,White);
            }
            for(int i=0;i<r.threats;i++)
            {
                float a=r.threat[i]-r.heading,d=Clamp(r.threatRange[i]*k,40,reach);
                Radial(cx,cy,a,30,d,3.4f,Fire);
            }
            Own(cx,cy);
            // Data blocks.
            Box(0,top-92,142,92,Ink);
            Value(10,top-36,Round(r.imperial?r.mapRange/1.852f:r.mapRange),2,Green,-1);Label(10+Digits3(r.imperial?r.mapRange/1.852f:r.mapRange)*18+8,top-36,RangeUnit(r),1,Text,-1);
            Label(10,top-62,r.radarFitted?r.radar?r.jammed?"RDR JAM":"RDR ON":"RDR OFF":"NO RDR",0,r.jammed?Amber:r.radar?Green:Dim,-1);
            // Own radar echo against the clean aircraft, and how many hostile radars can see it from where it is.
            bool seen=r.seen>0;
            Label(10,top-88,seen?"SEEN BY":"SIG",0,seen?Amber:Text,-1);
            if(seen)ValueFit(136,top-88,r.seen,0,Amber,28,1);
            else{ValueFit(110,top-88,Round(r.signature*10),0,r.signature>3?Amber:Green,58,1,2,1);Label(114,top-88,"X",0,Text,-1);}
            Box(Width-150,top-66,150,66,Ink);
            Label(Width-144,top-34,"GS",1,Text,-1);ValueFit(Width-10,top-34,Round(Speed(r,r.ground)),1,Green,96,1);
            Label(Width-144,top-62,"TRK",1,Text,-1);Value(Width-10,top-62,Round(r.track)%360,1,Green,1,3,0,false,true);
            Key(bar+4,TabH+68,MapKeys-8,60,"+",null,0,Touch.RangeDown);
            Key(bar+4,TabH+4,MapKeys-8,60,"-",null,0,Touch.RangeUp);
            Box(0,TabH+1,bar,MapFoot-1,Ink);Box(0,TabH+MapFoot,bar,2,Rim);
            if(r.steer>0)
            {
                Fit(10,TabH+34,r.steerName,1,White,284);
                Value(10,TabH+7,Round((r.bearing+360)%360)%360,1,Green,-1,3,0,false,true);
                float d=Range(r,r.range);
                ValueFit(170,TabH+7,d<100?Round(d*10):Round(d),1,Green,84,1,d<100?2:1,d<100?1:0);Label(176,TabH+7,RangeUnit(r),1,Text,-1);
                if(r.ground>20){int m=Round(r.range/r.ground/60f);if(m<1000&&m>=0){Value(268,TabH+7,m,1,Green,1);Label(273,TabH+8,"MIN",0,Text,-1);}}
            }
            else Label(10,TabH+20,"NO STEERPOINT",1,Dim,-1);
            Label(bar-6,TabH+34,"HOST",1,Fire,1);ValueFit(bar-78,TabH+34,r.hostiles,1,Green,48,1);
            Label(bar-6,TabH+7,"FRND",1,Text,1);ValueFit(bar-78,TabH+7,r.friends,1,Green,48,1);
            // Heading box on the ring.
            Plate(cx-46,hy,92,40,Card,White);Value(cx,hy+7,Round(r.heading)%360,2,Green,0,3,0,false,true);
            Head("TSD",r);
            Tabs(1);
        }
        /// <summary>Flown route as dots, the leg to the steering point and from there home.</summary>
        void Route(Readings r,float cx,float cy,float k,float sn,float cs,float reach)
        {
            for(int i=0;i<r.trail;i++)
            {
                float u=(r.trailX[i]*cs-r.trailZ[i]*sn)*k,v=(r.trailX[i]*sn+r.trailZ[i]*cs)*k;
                if(u*u+v*v<reach*reach && u*u+v*v>26*26)Dot2(cx+u,cy+v,Dim);
            }
            if(r.steer<1 || r.steer>2 || !r.home)return;
            float a=(r.bearing-r.heading)*Rad,d=r.range*k,x=MathF.Sin(a)*d,y=MathF.Cos(a)*d,hx=(r.homeX*cs-r.homeZ*sn)*k,hy=(r.homeX*sn+r.homeZ*cs)*k;
            if(d<reach)Dashes(cx+x,cy+y,cx+hx,cy+hy,1.6f,10,8,Text);
        }
        void Dot2(float x,float y,Color32 c){if(x>1 && y>1)Box((int)x-1,(int)y-1,3,3,c);}
        /// <summary>Ring of short strokes. Its number grows with the size, so the pattern looks the same on every range.</summary>
        void Broken(float x,float y,float radius,Color32 c)
        {
            if(!(radius>4 && radius<4000))return;
            int n=(int)Clamp(radius*.32f,12,160);float step=2*MathF.PI/n;
            for(int i=0;i<n;i++)
            {
                float a=i*step,b=a+step*.5f,ax=x+radius*MathF.Sin(a),ay=y+radius*MathF.Cos(a);
                if(ax<-30||ax>Width+30||ay<-30||ay>Height+30)continue;
                Stroke(ax,ay,x+radius*MathF.Sin(b),y+radius*MathF.Cos(b),2,c);
            }
        }
        static int Digits3(float v){int n=Round(v);return n==int.MinValue?3:n>999?4:n>99?3:n>9?2:1;}
        static readonly float[] Shape23={0,24,4,14,6,5,22,-7,22,-11,9,-15,8,-17,17,-26,13,-28,5,-23,0,-25};
        /// <summary>Own aircraft on the maps: its outline, nose up.</summary>
        void Own(float cx,float cy,float k=1)
        {
            for(int side=-1;side<=1;side+=2)
            {
                for(int i=0;i<Shape23.Length;i+=2)Point(cx+side*Shape23[i]*k,cy+Shape23[i+1]*k);
                Fill(White);
            }
        }

        /// <summary>Clear of the edges, the data blocks, the footer and the range keys. A place that is not a number is not shown.</summary>
        bool Shown(float x,float y)
        {
            int top=Height-HeadH;
            return x>=10 && x<=Width-10 && y>=(x<Width-MapKeys?TabH+MapFoot+12:TabH+146) && y<=(x<154?top-104:x>Width-162?top-78:top-8);
        }

        // Boxes (x, y, w, h) that are taken on the map. A fixed list, so that drawing allocates nothing.
        readonly int[] taken=new int[4*96];
        int kept;
        void Keep(int x,int y,int w,int h)
        {
            if(kept+4>taken.Length)return;
            taken[kept++]=x;taken[kept++]=y;taken[kept++]=w;taken[kept++]=h;
        }
        /// <summary>Writes a name when its line is free, 2 px apart from everything else.</summary>
        bool Place(string name,int x,int y,int w,Color32 c,int align=0)
        {
            if(kept==taken.Length || x<4 || x+w>Width-4)return false;
            for(int i=0;i<kept;i+=4)
                if(x<taken[i]+taken[i+2]+2 && x+w+2>taken[i] && y<taken[i+1]+taken[i+3]+2 && y+caps[0]+2>taken[i+1])return false;
            Keep(x,y,w,caps[0]);
            Fit(align<0?x:align>0?x+w:x+w/2,y,name,0,c,w,align);      // a long name is cut: keep it at its symbol
            return true;
        }
        /// <summary>Base names: below the symbol, else above, right or left of it, else none. The steering base comes first, and when
        /// it lies under the own aircraft its name stands in the footer only.</summary>
        void Names(Readings r,int cx,int cy,float k,float sn,float cs)
        {
            for(int pass=0;pass<3;pass++)
                for(int i=0;i<r.markCount;i++)
                {
                    ref var m=ref r.marks[i];
                    if(m.kind!=Readings.Kind.Base && m.kind!=Readings.Kind.Field)continue;
                    float u=(m.x*cs-m.z*sn)*k,v=(m.x*sn+m.z*cs)*k;
                    if(!Shown(cx+u,cy+v))continue;
                    int x=Round(cx+u),y=Round(cy+v);
                    if(pass==0){Keep(x-15,y-15,30,30);continue;}
                    bool steer=r.steer>1 && m.kind==Readings.Kind.Base && m.name==r.steerName;
                    if(string.IsNullOrEmpty(m.name) || steer!=(pass==1) || steer && u*u+v*v<45*45)continue;
                    var c=m.kind==Readings.Kind.Base?Green:Dim;
                    int w=Math.Min(170,Measure(m.name.AsSpan(),0));
                    if(!Place(m.name,x-w/2,y-36,w,c) && !Place(m.name,x-w/2,y+18,w,c) && !Place(m.name,x+22,y-9,w,c,-1))Place(m.name,x-22-w,y-9,w,c,1);
                }
        }

        void Symbol(in Readings.Mark m,float x,float y,float heading)
        {
            var c=m.kind==Readings.Kind.Friend||m.kind==Readings.Kind.Base?Green:m.kind==Readings.Kind.Waypoint?White:
                m.kind==Readings.Kind.Field?Dim:Fire;
            if(m.stale)c=Mix(c,Ink,110);
            switch(m.kind)
            {
                case Readings.Kind.Friend:
                    Arrow(x+9*MathF.Sin(heading*Rad),y+9*MathF.Cos(heading*Rad),heading,8,18,c);break;
                case Readings.Kind.Air:
                    Arrow(x+12*MathF.Sin(heading*Rad),y+12*MathF.Cos(heading*Rad),heading,10,23,c);break;
                case Readings.Kind.Missile:
                    Point(x,y+9);Point(x+6,y);Point(x,y-9);Point(x-6,y);Fill(White);Arc(x,y,12,0,360,3,Fire);break;
                case Readings.Kind.Ground:
                    Point(x-8,y-8);Point(x+8,y-8);Point(x+8,y+8);Point(x-8,y+8);Fill(c);break;
                case Readings.Kind.Ship:
                    Point(x-12,y+5);Point(x+12,y+5);Point(x+7,y-7);Point(x-7,y-7);Fill(c);break;
                case Readings.Kind.Base:case Readings.Kind.Field:
                    Arc(x,y,11,0,360,3,c);Radial(x,y,heading,-17,17,5,c);break;
                case Readings.Kind.Waypoint:
                    Point(x,y+13);Point(x+13,y);Point(x,y-13);Point(x-13,y);Fill(Ink);
                    Stroke(x,y+13,x+13,y,3,c);Stroke(x+13,y,x,y-13,3,c);Stroke(x,y-13,x-13,y,3,c);Stroke(x-13,y,x,y+13,3,c);break;
            }
            if(m.selected)
            {
                Stroke(x-17,y+17,x-17,y+7,3,White);Stroke(x-17,y+17,x-7,y+17,3,White);
                Stroke(x+17,y+17,x+17,y+7,3,White);Stroke(x+17,y+17,x+7,y+17,3,White);
                Stroke(x-17,y-17,x-17,y-7,3,White);Stroke(x-17,y-17,x-7,y-17,3,White);
                Stroke(x+17,y-17,x+17,y-7,3,White);Stroke(x+17,y-17,x+7,y-17,3,White);
            }
        }

        // ---- centre display ----
        // The camera picture is laid into this window on the graphics card, see VideoDisplay.Compose. Every box of Reticle then
        // comes back from the page, so the marks stay sharp and always have the same colour.
        internal const int ViewX=8,ViewY=410,ViewW=560,ViewH=352;
        internal static readonly int[] Reticle=
        {
            // x, y, w, h inside the window: open cross, four corners. Each box is a green line with a black edge.
            222,174,44,4, 294,174,44,4, 278,114,4,44, 278,194,4,44,
            56,36,36,4, 56,36,4,36, 468,36,36,4, 500,36,4,36,
            56,312,36,4, 56,280,4,36, 468,312,36,4, 500,280,4,36,
        };
        internal const float WideField=36f;                  // degrees of the own camera at its wide setting: MAG 1.0
        static readonly string[] Feeds={"HSD","NOSE CAM","TGT CAM","LAND CAM"};
        const int Foot=314;                                  // upper edge of the damage picture
        /// <summary>Centre display: the picture of the targeting camera, or the horizontal situation while there is none, over the damage picture.</summary>
        internal void Centre(Readings r)
        {
            Clear(Ink);
            if(r.feed>0)Sensor(r);else Situation(r);
            Condition(r);
            // Keys: what the display shows, then range or field of view.
            const int y=4,h=44;
            Choice(4,y,118,h,"AUTO",r.view==0,Touch.ViewAuto);Choice(126,y,118,h,"CAM",r.view==1,Touch.ViewCam);Choice(248,y,118,h,"HSD",r.view==2,Touch.ViewMap);
            if(r.feed==0){Choice(380,y,118,h,"RNG -",false,Touch.RangeDown);Choice(502,y,118,h,"RNG +",false,Touch.RangeUp);}
            else if(r.feed==1)Choice(380,y,240,h,r.narrow?"FOV NARROW":"FOV WIDE",r.narrow,Touch.Zoom);
            else{Frame(380,y,240,h,2,Rim);Label(500,y+13,r.feed==3?"FIXED LENS":"AUTO ZOOM",0,Dim);}
            Head(Feeds[r.feed],r);
        }
        void Choice(int x,int y,int w,int h,string name,bool on,Touch touch)
        {
            bool hot=touch==hover;
            Plate(x,y,w,h,hot?White:Ink,hot||on?White:Edge);
            Label(x+w/2,y+(h-caps[1])/2,name,1,hot?Ink:on?White:Text);
            Touchable(x,y,w,h,touch);
        }
        /// <summary>Scales and data around the picture.</summary>
        void Sensor(Readings r)
        {
            Frame(ViewX-2,ViewY-2,ViewW+4,ViewH+4,2,Edge);
            for(int i=0;i<Reticle.Length;i+=4)Box(ViewX+Reticle[i],ViewY+Reticle[i+1],Reticle[i+2],Reticle[i+3],Ink);
            for(int i=0;i<Reticle.Length;i+=4)
            {
                bool flat=Reticle[i+2]>Reticle[i+3];
                Box(ViewX+Reticle[i]+(flat?0:1),ViewY+Reticle[i+1]+(flat?1:0),Reticle[i+2]-(flat?0:2),Reticle[i+3]-(flat?2:0),Green);
            }
            // Azimuth above the picture, 90 degrees to each side, elevation on the right from +30 to -90.
            int ax=ViewX+ViewW/2,ay=ViewY+ViewH+6;
            for(int a=-90;a<=90;a+=15)Box(ax+a*276/90-1,ay,2,a%45==0?16:9,a==0?White:Text);
            Arrow(ax+Clamp(r.lookSide,-90,90)*276/90,ay+4,180,8,15,White);
            int ex=ViewX+ViewW+8;
            float per=(ViewH-20)/120f;
            for(int e=-90;e<=30;e+=15)
            {
                int y=ViewY+10+Round((e+90)*per);
                Box(ex,y-1,e%30==0?12:7,2,e==0?White:Text);
                if(e%30==0)Value(Width-6,y-9,Math.Abs(e),0,e==0?White:Text,1);
            }
            Arrow(ex+1,ViewY+10+(Clamp(r.lookUp,-90,30)+90)*per,270,8,13,White);

            bool target=r.targetCount>0;
            ref var t=ref r.targets[0];
            if(target)Fit(10,380,t.name,1,White,420);else Label(10,380,"NO TARGET",1,Dim,-1);
            Label(Width-8,380,r.lased?"LASER":r.infrared?"IR":"TV",1,r.lased?White:Text,1);
            void Data(int col,string label,int number,bool on,int places=1,int decimals=0,bool degrees=false)
            {
                int x=4+col*124,w=120;
                Frame(x,318,w,56,2,Rim);Label(x+7,350,label,0,Text,-1);
                if(on)ValueFit(x+w-7,323,number,2,Green,w-14,1,places,decimals,false,degrees);else Label(x+w-7,323,"---",2,Dim,1);
            }
            float d=Range(r,target?t.range:0);
            Data(0,r.imperial?"RNG NM":"RNG KM",d<100?Round(d*10):Round(d),target,d<100?2:1,d<100?1:0);
            Data(1,"BRG",Round(((target?t.bearing:0)+360)%360)%360,target,3,0,true);
            Data(2,r.imperial?"ALT FT":"ALT M",Round(Height_(r,target?t.height:0)),target);
            Data(3,r.imperial?"SPD KT":"SPD KMH",Round(Speed(r,target?t.speed:0)),target&&t.fresh);
            // Against the wide setting of the own camera. The landing camera has one fixed lens.
            Data(4,"MAG",r.feed==3?10:Round(10*WideField/MathF.Max(.1f,r.field)),true,2,1);
        }

        /// <summary>Horizontal situation: the compass around the own aircraft with route, bases, runway course and what is near.</summary>
        void Situation(Readings r)
        {
            const int cx=312,cy=548,R=196,low=Foot+4,top=WideH-HeadH;
            float k=R/(r.mapRange*500f),sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            kept=0;
            Keep(cx-30,cy-28,60,54);
            Arc(cx,cy,R*.5f,0,360,1.4f,Rim);
            Route(r,cx,cy,k,sn,cs,R-34);
            for(int pass=0;pass<2;pass++)
            {
                if(pass==1)Bases(r,cx,cy,k,sn,cs,R-24);
                for(int i=0;i<r.markCount;i++)
                {
                    ref var m=ref r.marks[i];
                    float u=(m.x*cs-m.z*sn)*k,v=(m.x*sn+m.z*cs)*k,far=u*u+v*v;
                    if(pass==0)
                    {
                        // Only the part of a weapon ring inside the compass.
                        if(m.weapon>0 && !m.stale)Ring(cx,cy,R-8,cx+u,cy+v,m.weapon*k,Fire);
                        continue;
                    }
                    if(far<(R-22)*(R-22))Symbol(m,cx+u,cy+v,m.heading-r.heading);
                }
            }
            // Compass card, steering and home pointers on its rim.
            Arc(cx,cy,R,0,360,2.4f,Edge);
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,R-(d%30==0?14:8),R,d%30==0?3:1.7f,d%30==0?Green:Dim);
                if(d%30!=0)continue;
                int x=cx+Round((R+20)*MathF.Sin(a*Rad)),y=cy+Round((R+18)*MathF.Cos(a*Rad))-10;
                if(MathF.Abs(x-cx)<62 && y>cy+R-30)continue;            // under the heading box
                if(d%90==0)Label(x,y-1,d==0?"N":d==90?"E":d==180?"S":"W",1,White);else Value(x,y,d/10,0,Text);
            }
            if(r.home)
            {
                float a=MathF.Atan2(r.homeX,r.homeZ)/Rad-r.heading;
                Radial(cx,cy,a-1.4f,R-34,R-2,2,Green);Radial(cx,cy,a+1.4f,R-34,R-2,2,Green);
            }
            if(r.steer==2)
            {
                float a=r.course-r.heading,s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad),off=Clamp(r.localizer/2.5f,-1,1)*80;
                Radial(cx,cy,a,74,R-16,4,White);Radial(cx,cy,a,-(R-16),-74,4,White);Arrow(cx+s*(R-4),cy+c*(R-4),a,10,20,White);
                for(int i=-2;i<=2;i++)if(i!=0)Arc(cx+c*40*i,cy-s*40*i,4,0,360,2,White);
                Stroke(cx+c*off-s*66,cy-s*off-c*66,cx+c*off+s*66,cy-s*off+c*66,4,White);
            }
            else if(r.steer>0)
            {
                float a=r.bearing-r.heading,d=MathF.Min(R-20,r.range*k);
                if(d>34)Radial(cx,cy,a,32,d,2.4f,White);
                Arrow(cx+MathF.Sin(a*Rad)*(R+1),cy+MathF.Cos(a*Rad)*(R+1),a+180,10,17,White);
            }
            if(r.moving)
            {
                float a=r.track-r.heading;
                Disc(cx+(R+1)*MathF.Sin(a*Rad),cy+(R+1)*MathF.Cos(a*Rad),6,Green);
            }
            for(int i=0;i<r.threats;i++)Radial(cx,cy,r.threat[i]-r.heading,34,R+8,5,Fire);
            Own(cx,cy,1.1f);
            Plate(cx-50,top-44,100,42,Ink,White);Value(cx,top-36,Round(r.heading)%360,2,Green,0,3,0,false,true);

            // Four corners: destination, speed, home, range.
            string to=r.steer==1?"TGT":r.steer==2?"APP":r.steer==3?"BASE":"NO STEER";
            Label(8,top-32,to,1,r.steer>0?White:Dim,-1);
            if(r.steer>0)
            {
                Fit(8,top-60,r.steerName,0,Green,150);
                Value(8,top-92,Round((r.bearing+360)%360)%360,2,Green,-1,3,0,false,true);
                float d=Range(r,r.range);
                ValueFit(62,top-124,d<100?Round(d*10):Round(d),1,Green,54,1,d<100?2:1,d<100?1:0);Label(68,top-124,RangeUnit(r),0,Text,-1);
            }
            Label(Width-8,top-32,"GS",1,Text,1);ValueFit(Width-8,top-66,Round(Speed(r,r.ground)),2,Green,110,1);
            Label(Width-8,top-94,"TRK",0,Text,1);Value(Width-8,top-124,Round(r.track)%360,1,Green,1,3,0,false,true);
            Label(8,low+34,"TIME",0,Text,-1);
            if(r.steer>0 && r.ground>20){int m=Round(r.range/r.ground/60f);if(m<1000&&m>=0){ValueFit(52,low+4,m,1,Green,46,1);Label(58,low+4,"MIN",0,Text,-1);}else Label(8,low+4,"---",1,Dim,-1);}
            else Label(8,low+4,"---",1,Dim,-1);
            Label(Width-8,low+34,"RANGE",0,Text,1);
            float ring=r.mapRange*.5f/(r.imperial?1.852f:1);
            Label(Width-8,low+4,RangeUnit(r),0,Text,1);ValueFit(Width-42,low+4,Round(ring),1,Green,60,1);
        }
        /// <summary>Part of a circle that lies inside the round window of the compass.</summary>
        void Ring(float cx,float cy,float limit,float x,float y,float radius,Color32 c)
        {
            if(!(radius>3 && radius<4000))return;
            float dx=x-cx,dy=y-cy,d=MathF.Sqrt(dx*dx+dy*dy);
            if(!(d-radius<limit) || d+limit<radius)return;
            int n=(int)Clamp(radius*.5f,16,220);float step=2*MathF.PI/n,ax=x,ay=y+radius;
            for(int i=1;i<=n;i++)
            {
                float bx=x+radius*MathF.Sin(i*step),by=y+radius*MathF.Cos(i*step);
                if((ax-cx)*(ax-cx)+(ay-cy)*(ay-cy)<limit*limit && (bx-cx)*(bx-cx)+(by-cy)*(by-cy)<limit*limit)Stroke(ax,ay,bx,by,2,c);
                ax=bx;ay=by;
            }
        }
        void Bases(Readings r,int cx,int cy,float k,float sn,float cs,float limit)
        {
            for(int i=0;i<r.markCount;i++)
            {
                ref var m=ref r.marks[i];
                if(m.kind!=Readings.Kind.Base && m.kind!=Readings.Kind.Field || string.IsNullOrEmpty(m.name))continue;
                float u=(m.x*cs-m.z*sn)*k,v=(m.x*sn+m.z*cs)*k;
                if(u*u+v*v>limit*limit)continue;
                int w=Math.Min(150,Measure(m.name.AsSpan(),0)),x=Round(cx+u)-w/2,y=Round(cy+v)-36;
                // The whole name stands inside the compass.
                float ex=MathF.Max(MathF.Abs(x-cx),MathF.Abs(x+w-cx));
                if(ex*ex+(y-cy)*(y-cy)<limit*limit)Place(m.name,x,y,w,m.kind==Readings.Kind.Base?Green:Dim);
            }
        }

        /// <summary>Foot of the centre display: damage picture between the state of the systems and the list of faults.</summary>
        void Condition(Readings r)
        {
            Box(0,Foot,Width,2,Edge);
            Airplane(r,312,308,12.2f,true,Ink,Text,1.6f);
            void Row(int row,string label,string text,Color32 c)
            {
                int y=280-row*37;
                Label(10,y,label,1,Text,-1);Label(218,y,text,1,c,1);
            }
            for(int side=0;side<2;side++){string s=State(r,side,out var tone);Row(side,EngineNames[side],s,tone);}
            Row(2,"GEAR",r.gear,r.gear=="MOVE"?White:Green);
            Row(3,"FWD BAY",Door(r.doors[0],out var a),a);
            float main=MathF.Min(r.doors[1],r.doors[2])<0?-1:MathF.Max(r.doors[1],r.doors[2]);
            Row(4,"MAIN BAY",Door(main,out var b),b);
            Row(5,"RADAR",r.radarFitted?r.radar?r.jammed?"JAM":"ON":"OFF":"LOST",!r.radarFitted||r.radar&&r.jammed?Amber:Green);
            Row(6,"FUEL",r.leak?"LEAK":"TIGHT",r.leak?Fire:Green);
            int rows=Math.Min(8,r.faultCount);
            if(rows==0){Label(614,280,"NO FAULTS",1,Green,1);return;}
            for(int i=0;i<Math.Min(rows,7);i++)
            {
                int y=280-i*37;var c=r.faultLevel[i]>1?Fire:Amber;
                bool more=i==6&&rows==8;
                Box(406,y-3,5,29,c);
                if(more){Value(420,y,r.faultCount+r.faultMore-6,1,c,-1);Label(614,y,"MORE",1,c,1);}
                else Fit(418,y,r.faults[i],1,c,200);
            }
        }
    }
}
