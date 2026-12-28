using System;
using UnityEngine;

namespace AN225
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Heading-up moving map with everything the faction's own data link knows.</summary>
        internal void Map(Readings r)
        {
            Map(r,360,340,510);
            Head("NAV",r);
            Tabs(TallTabs,1,Touch.Pfd);
        }
        /// <summary>The same map in a side window, without the counts of friends and hostiles.</summary>
        void MapStrip(Readings r)
        {
            Map(r,280,400,340);
            Head("NAV",r);
            Tabs(WideTabs,4,Touch.Cam);
        }
        const int Foot=72;                               // two lines of steering above the page keys

        void Map(Readings r,int cx,int cy,int reach)
        {
            float k=reach/(r.mapRange*1000f);                       // pixels per metre
            float sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            bool slim=Width==SideW;
            int top=Height-HeadH,bar=Width-104,hy=Math.Min(top-44,cy+reach-20);
            // Places that no name may cover: own aircraft, data blocks, footer, range keys, heading box.
            kept=0;
            Keep(cx-36,cy-32,72,62);Keep(0,top-84,150,84);Keep(Width-160,top-84,160,84);
            Keep(0,0,bar,TabH+Foot);Keep(bar,0,104,TabH+168);Keep(cx-60,hy,120,46);
            // Range rings and the compass ring.
            for(int i=1;i<=4;i++)Arc(cx,cy,reach*i/4f,0,360,i==4?2:1.4f,i==4?Edge:Rgb(0,62,10));
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,reach-(d%30==0?14:7),reach,d%30==0?3:1.6f,d%30==0?Dim:Edge);
                if(d%30!=0)continue;
                float x=cx+(reach-36)*MathF.Sin(a*Rad),y=cy+(reach-36)*MathF.Cos(a*Rad);
                if(x<24||x>Width-24||y<(x<bar?TabH+Foot+16:TabH+184)||y>(x<166||x>Width-176?top-104:top-26))continue;
                Keep(Round(x)-18,Round(y)-13,36,26);
                if(d%90==0)Label(Round(x),Round(y)-13,d==0?"N":d==90?"E":d==180?"S":"W",2,White);
                else Value(Round(x),Round(y)-13,d/10,2,Dim);
            }
            // Threat rings first, then the names of the bases, symbols on top. Red = weapon reach, amber = radar reach.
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
                        if(m.radar>0 && m.radar*k<3*reach)for(int a=0;a<360;a+=12)Arc(x,y,m.radar*k,a,a+5,1.6f,Edge);
                        continue;
                    }
                    if(Shown(x,y))Symbol(m,x,y,m.heading-r.heading);
                }
            }
            // Track line and own aircraft.
            if(r.moving)Radial(cx,cy,r.track-r.heading,34,reach-66,2.2f,Green);
            if(r.steer>0)
            {
                float a=r.bearing-r.heading,d=MathF.Min(reach-66,r.range*k);
                if(d>30)Radial(cx,cy,a,30,d,2.6f,White);
            }
            Stroke(cx,cy-24,cx,cy+26,6,White);
            const float t=(90+32)*Rad;                  // leading edge of the wing
            for(int side=-1;side<=1;side+=2)
            {
                Stroke(cx,cy+4,cx+side*30*MathF.Sin(t),cy+4+30*MathF.Cos(t),5,White);
                Stroke(cx,cy-20,cx+side*11,cy-25,4,White);
            }
            // Data blocks.
            Shade(0,top-84,150,84,Ink,190);
            Label(12,top-36,"RANGE",2,Text,-1);
            Value(12,top-76,Round(r.imperial?r.mapRange/1.852f:r.mapRange),3,Green,-1);Label(140,top-74,RangeUnit(r),2,Dim,1);
            Shade(Width-160,top-84,160,84,Ink,190);
            Label(Width-150,top-36,"GS",2,Text,-1);ValueFit(Width-12,top-36,Round(r.ground*Knots),2,Green,76,1);
            Label(Width-150,top-74,"TRK",2,Text,-1);Value(Width-12,top-74,Round(r.track)%360,2,Green,1,3,0,false,true);
            for(int i=0;i<2;i++)
            {
                var key=i==0?Touch.RangeUp:Touch.RangeDown;
                int kx=Width-47,ky=TabH+48+80*i;
                Key(kx-39,ky-36,78,72,"",null,0,key);
                var c=hover==key?Ink:Green;
                Box(kx-14,ky-2,28,5,c);if(i==1)Box(kx-2,ky-14,5,28,c);
            }
            Shade(0,TabH,bar,Foot,Ink,236);
            if(r.steer>0)
            {
                Fit(12,TabH+40,r.steerName,2,White,slim?bar-24:bar-230);
                Value(12,TabH+7,Round((r.bearing+360)%360)%360,2,Green,-1,3,0,false,true);
                float d=Range(r,r.range);
                ValueFit(188,TabH+7,d<100?Round(d*10):Round(d),2,Green,92,1,d<100?2:1,d<100?1:0);Label(196,TabH+7,RangeUnit(r),2,Dim,-1);
                if(r.ground>20){ValueFit(312,TabH+7,Round(r.range/r.ground/60f),2,Green,66,1);Label(320,TabH+7,"MIN",2,Dim,-1);}
            }
            else Label(12,TabH+24,"NO STEERPOINT",2,Dim,-1);
            if(!slim)
            {
                Label(bar-12,TabH+40,"HOSTILE",2,r.hostiles>0?Fire:Text,1);ValueFit(bar-148,TabH+40,r.hostiles,2,Green,60,1);
                Label(bar-12,TabH+7,"FRIEND",2,Text,1);ValueFit(bar-148,TabH+7,r.friends,2,Green,60,1);
            }
            // Heading box on the ring.
            Plate(cx-60,hy,120,46,Ink,White);Value(cx,hy+8,Round(r.heading)%360,3,Green,0,3,0,false,true);
        }

        /// <summary>Clear of the edges, the data blocks, the footer and the range keys. A place that is not a number is not shown.</summary>
        bool Shown(float x,float y)
        {
            int top=Height-HeadH;
            return x>=10 && x<=Width-10 && y>=(x<Width-104?TabH+Foot+14:TabH+182) && y<=(x<150||x>Width-160?top-84:top-8);
        }

        // Boxes (x, y, w, h) that are taken on the map. A fixed list, so that drawing allocates nothing.
        readonly int[] taken=new int[4*96];
        int kept;
        void Keep(int x,int y,int w,int h)
        {
            if(kept+4>taken.Length)return;
            taken[kept++]=x;taken[kept++]=y;taken[kept++]=w;taken[kept++]=h;
        }
        const int NameCut=1;
        /// <summary>Writes a name when its line is free, 2 px apart from everything else.</summary>
        bool Place(string name,int x,int y,int w,Color32 c,int align=0)
        {
            if(kept==taken.Length || x<4 || x+w>Width-4)return false;
            for(int i=0;i<kept;i+=4)
                if(x<taken[i]+taken[i+2]+2 && x+w+2>taken[i] && y<taken[i+1]+taken[i+3]+2 && y+caps[NameCut]+2>taken[i+1])return false;
            Keep(x,y,w,caps[NameCut]);
            Fit(align<0?x:align>0?x+w:x+w/2,y,name,NameCut,c,w,align);      // a long name is cut: keep it at its symbol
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
                    int w=Math.Min(190,Measure(m.name.AsSpan(),NameCut));
                    if(!Place(m.name,x-w/2,y-40,w,c) && !Place(m.name,x-w/2,y+18,w,c) && !Place(m.name,x+22,y-11,w,c,-1))Place(m.name,x-22-w,y-11,w,c,1);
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
    }
}
