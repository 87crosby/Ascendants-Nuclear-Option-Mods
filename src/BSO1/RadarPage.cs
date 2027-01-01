using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        static string FinWord(Readings r)=>r.finState==0?"NOT FITTED":r.finState==1?"FITTED":r.finState==2?"ACTIVE":r.finState==3?"JAMMED":"LOST";
        static Color32 FinTone(Readings r)=>r.finState==0?Dim:r.finState==3?Amber:r.finState==4?Fire:Green;
        /// <summary>State of the radar that is in use: the fin, else the one in the nose.</summary>
        static string RadarWord(Readings r)=>r.finState==4?"LOST":!r.radarFitted?"NONE":r.jammed?"JAMMED":r.radar?"ACTIVE":"OFF";
        static Color32 RadarTone(Readings r)=>r.finState==4?Fire:!r.radarFitted?Dim:r.jammed?Amber:r.radar?Green:Dim;

        /// <summary>Long-range picture of air and surface, heading up. Bright and filled = seen by the own radar now, outline = reported by the data
        /// link, dim = old. Works with the radar fin and with the nose radar alone.</summary>
        internal void Radar(Readings r)
        {
            const int cx=360,cy=402,R=318;
            float k=R/(r.radarRange*1000f);
            float sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            kept=0;                                                 // places that no number may cover: heading box, corner blocks, range keys
            Keep(cx-54,TabH+6,108,48);Keep(0,TabH,206,112);Keep(576,TabH,144,72);Keep(0,636,112,116);Keep(580,636,140,116);
            // Reach of the radar: a soft field inside its ring, all round with the fin, a sector with the nose radar.
            float reach=r.radarReach*k,cone=r.finState==2||r.finState==3||r.radarCone>=179?180:r.radarCone;
            bool live=r.radarFitted && r.radar;
            if(live && reach>4)
            {
                float edge=MathF.Min(reach,R);
                if(cone>=180)Disc(cx,cy,edge,Rgb(0,20,4));else Arc(cx,cy,edge*.5f,-cone,cone,edge,Rgb(0,20,4));
            }
            for(int i=1;i<=4;i++)Arc(cx,cy,R*i/4f,0,360,i==4?2.4f:1.6f,i==4?Edge:Rgb(0,66,11));
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,R-(d%30==0?14:7),R,d%30==0?3:1.6f,d%30==0?Dim:Edge);
                if(d%90!=0)continue;
                int x=cx+Round((R-32)*MathF.Sin(a*Rad)),y=cy+Round((R-32)*MathF.Cos(a*Rad))-13;
                if(y<180&&(x<206||x>566) || y<150&&x>268&&x<452)continue;                    // corner text and heading box
                Label(x,y,d==0?"N":d==90?"E":d==180?"S":"W",2,Dim);Keep(x-12,y-2,24,30);
            }
            if(live && reach>4 && reach<R*1.5f)
            {
                var c=r.jammed?Amber:Green;
                if(reach<=R+1)Arc(cx,cy,reach,cone>=180?0:-cone,cone>=180?360:cone,3.2f,c);
                if(cone<180)for(int side=-1;side<=1;side+=2)Radial(cx,cy,side*cone,16,MathF.Min(reach,R),2.4f,c);
            }
            // The surface search reaches less far.
            float low=r.surfaceReach*k;
            if(live && low>40 && low<R)
            {
                int x=cx-Round(low*.707f),y=cy-Round(low*.707f)-9;
                Arc(cx,cy,low,0,360,1.6f,Dim);Box(x-28,y-3,56,25,Ink);Label(x,y,"SURF",1,Dim);Keep(x-28,y-3,56,25);
            }
            // Distance on the rings, along the line to the lower right where few names stand.
            for(int i=1;i<4;i++)
            {
                float d=R*i/4f;int x=cx+Round(d*.707f),y=cy-Round(d*.707f)-9;
                float units=(r.imperial?r.radarRange/1.852f:r.radarRange)*i/4f;
                Box(x-22,y-3,44,25,Ink);ValueFit(x,y,Round(units),1,Dim,48);Keep(x-22,y-3,44,25);
            }
            Keep(cx-20,cy-34,40,62);
            // Friends first, then the rest, near ones on top. Names are numbers: the list beside this page has the rest.
            for(int pass=0;pass<3;pass++)
                for(int i=r.contactCount-1;i>=0;i--)
                {
                    ref var c=ref r.contacts[i];
                    if(c.friend!=(pass==0))continue;
                    float u=(c.x*cs-c.z*sn)*k,v=(c.x*sn+c.z*cs)*k;
                    if(!(u*u+v*v<(R-9)*(R-9)))continue;
                    float x=cx+u,y=cy+v;
                    if(pass==2)
                    {
                        if(c.number==0)continue;
                        int w=c.number>9?33:16,nx=Round(x),ny=Round(y);
                        var tone=c.selected?White:c.seen==0?Dim:Text;
                        for(int side=0;side<4;side++)
                        {
                            int bx=side==0?nx+16:side==1?nx-16-w:nx-w/2,by=side<2?ny-11:side==2?ny+15:ny-38;
                            if(!Free(bx,by,w,23))continue;
                            Keep(bx,by,w,23);Value(bx,by,c.number,1,tone,-1);break;
                        }
                        continue;
                    }
                    Blip(c,x,y,r.heading);
                    if(c.number>0)Keep(Round(x)-11,Round(y)-11,22,22);
                }
            if(r.moving)Radial(cx,cy,r.track-r.heading,34,R-16,1.8f,Dim);
            if(r.steer==1)Radial(cx,cy,r.bearing-r.heading,34,Clamp(r.range*k,34,R),2.4f,White);
            Own(cx,cy,.8f);
            // Corners: range and radar at the left, counts and range keys at the right.
            Label(12,714,"RANGE",2,Text,-1);
            Value(12,672,Round(r.imperial?r.radarRange/1.852f:r.radarRange),3,Green,-1);Label(12,646,RangeUnit(r),1,Dim,-1);
            Label(708,714,"HOSTILE",2,Text,1);
            Label(588,676,"AIR",1,Dim,-1);Value(708,674,r.hostileAir,2,r.hostileAir>0?Fire:Green,1);
            Label(588,646,"SURF",1,Dim,-1);Value(708,644,r.hostileSurface,2,r.hostileSurface>0?Fire:Green,1);
            Label(12,140,r.finState>0?"RADAR FIN":"NOSE RADAR",2,Text,-1);
            Fit(12,106,r.finState>0?FinWord(r):RadarWord(r),2,r.finState>0?FinTone(r):RadarTone(r),150,-1);
            if(live){ValueFit(12,72,Round(Range(r,r.radarReach)),2,Green,72,-1);Label(88,74,RangeUnit(r),1,Dim,-1);}
            for(int i=0;i<2;i++)
            {
                var key=i==0?Touch.RadarUp:Touch.RadarDown;
                int kx=610+i*56,ky=96;
                Key(kx-26,ky-28,52,56,"",null,0,key);
                var c=hover==key?Ink:Green;
                Box(kx-11,ky-2,23,5,c);if(i==1)Box(kx-2,ky-11,5,23,c);
            }
            Plate(cx-50,TabH+10,100,40,Ink,White);Value(cx,TabH+17,Round(r.heading)%360,2,Green,0,3,0,false,true);
            Head("RADAR",r);
            Tabs(TallTabs,2,Touch.Pfd);
        }
        bool Free(int x,int y,int w,int h)
        {
            if(kept==taken.Length)return false;
            for(int i=0;i<kept;i+=4)if(x<taken[i]+taken[i+2]+1 && x+w+1>taken[i] && y<taken[i+1]+taken[i+3]+1 && y+h+1>taken[i+1])return false;
            return true;
        }
        /// <summary>Contact symbol: arrow = aircraft, square = ground, hull = ship, diamond = missile. The line ahead of it is one minute of flight.</summary>
        void Blip(in Readings.Contact c,float x,float y,float heading)
        {
            var tone=c.friend?Mix(Green,Ink,c.seen==2?0:90):c.seen==0?Mix(Fire,Ink,150):Fire;
            bool solid=c.seen==2;float a=c.heading-heading,s=MathF.Sin(a*Rad),t=MathF.Cos(a*Rad);
            float far=Clamp(c.speed*.075f,0,34);
            if(far>5 && c.seen>0)Stroke(x+s*9,y+t*9,x+s*(9+far),y+t*(9+far),2,tone);
            float z=c.friend?.8f:1;
            switch(c.kind)
            {
                case Readings.Kind.Air:
                    Shape(solid,tone,x+s*11*z,y+t*11*z,x-s*9*z+t*8*z,y-t*9*z-s*8*z,x-s*4*z,y-t*4*z,x-s*9*z-t*8*z,y-t*9*z+s*8*z);break;
                case Readings.Kind.Missile:
                    Shape(true,c.friend?tone:White,x,y+8,x+5,y,x,y-8,x-5,y);if(!c.friend)Arc(x,y,11,0,360,2.4f,Fire);break;
                case Readings.Kind.Ship:
                    Shape(solid,tone,x-10*z,y+4*z,x+10*z,y+4*z,x+6*z,y-6*z,x-6*z,y-6*z);break;
                default:
                    Shape(solid,tone,x-6*z,y-6*z,x+6*z,y-6*z,x+6*z,y+6*z,x-6*z,y+6*z);break;
            }
            if(c.selected)for(int i=0;i<4;i++)
            {
                int dx=i%2==0?-1:1,dy=i<2?-1:1;
                Stroke(x+dx*16,y+dy*16,x+dx*7,y+dy*16,2.6f,White);Stroke(x+dx*16,y+dy*16,x+dx*16,y+dy*7,2.6f,White);
            }
        }
        void Shape(bool solid,Color32 c,float ax,float ay,float bx,float by,float dx,float dy,float ex,float ey)
        {
            Point(ax,ay);Point(bx,by);Point(dx,dy);Point(ex,ey);Fill(solid?c:Ink);
            if(solid)return;
            Stroke(ax,ay,bx,by,2.2f,c);Stroke(bx,by,dx,dy,2.2f,c);Stroke(dx,dy,ex,ey,2.2f,c);Stroke(ex,ey,ax,ay,2.2f,c);
        }

        /// <summary>List of the nearest hostile contacts with the numbers of the radar page.</summary>
        void Tracks(Readings r)
        {
            Label(20,718,"NO",1,Dim,-1);Label(100,718,"TYPE",1,Dim,-1);Label(354,718,"BRG",1,Dim,1);Label(444,718,RangeUnit(r),1,Dim,1);Label(546,718,r.imperial?"FT":"M",1,Dim,1);
            Rule(12,710,Width-24);
            int row=0;
            for(int i=0;i<r.contactCount && row<12;i++)
            {
                ref var c=ref r.contacts[i];
                if(c.number==0)continue;
                int y=674-row*47;row++;
                var tone=c.selected?White:c.seen==0?Dim:Green;
                Value(46,y,c.number,2,tone,1);
                var still=c;still.speed=0;Blip(still,74,y+13,c.heading);
                Fit(100,y+(c.name!=null&&Measure(c.name.AsSpan(),2)>188?2:0),c.name,2,tone,188,-1,1);
                float bearing=MathF.Atan2(c.x,c.z)/Rad;
                Value(354,y,Round((bearing+360)%360)%360,2,tone,1,3);
                float d=Range(r,c.range);
                ValueFit(444,y,d<10?Round(d*10):Round(d),2,tone,76,1,d<10?2:1,d<10?1:0);
                if(c.kind==Readings.Kind.Air||c.kind==Readings.Kind.Missile)ValueFit(546,y,Round(Height_(r,c.height)/100)*100,2,tone,96,1);
                else Label(546,y,"-",2,Dim,1);
            }
            if(row==0)Label(Width/2,420,"NO HOSTILE CONTACT",2,Dim);
            Rule(12,144,Width-24);
            Line(20,106,250,"HOSTILE",r.hostileAir+r.hostileSurface,0,null,2,r.hostileAir+r.hostileSurface>0?Fire:Green);
            Line(294,106,246,"OWN RADAR",r.ownTracks,0,null,2,Green);
            Line(20,72,250,"FRIEND",r.friends,0,null,2,Green);
            Line(294,72,246,"RADAR",RadarWord(r),2,RadarTone(r));
            Head("TRACKS",r);
            Tabs(WideTabs,5,Touch.Cam);
        }
    }
}
