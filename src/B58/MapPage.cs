using System;
using UnityEngine;

namespace B58
{
    internal sealed partial class InstrumentPanel
    {
        const int MapFoot=62,MapKeys=82;                         // height of the data line, width of the range keys
        /// <summary>Tactical situation: heading-up map with everything the faction's own data link knows, and the own radar field.</summary>
        internal void Map(Readings r)
        {
            Clear(Ink);
            const int cx=264,cy=268,reach=388;
            float k=reach/(r.mapRange*1000f);                       // pixels per metre
            float sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            int top=Height-HeadH,bar=Width-MapKeys,hy=top-46;
            // Places that no name may cover: own aircraft, data blocks, footer, range keys, heading box.
            kept=0;
            Keep(cx-30,cy-28,60,54);Keep(0,top-66,130,66);Keep(Width-150,top-66,150,66);
            Keep(0,0,bar,TabH+MapFoot);Keep(bar,0,MapKeys,TabH+134);Keep(cx-46,hy,92,40);
            // Range rings and the compass ring.
            for(int i=1;i<=4;i++)Arc(cx,cy,reach*i/4f,0,360,i==4?2:1.4f,i==4?Edge:Rim);
            for(int d=0;d<360;d+=10)
            {
                float a=d-r.heading;
                Radial(cx,cy,a,reach-(d%30==0?12:7),reach,d%30==0?3:1.6f,d%30==0?Dim:Edge);
                if(d%30!=0)continue;
                float x=cx+(reach-28)*MathF.Sin(a*Rad),y=cy+(reach-28)*MathF.Cos(a*Rad);
                if(x<20||x>Width-20||y<(x<bar?TabH+MapFoot+14:TabH+148)||y>(x<150||x>Width-170?top-84:top-20)||MathF.Abs(x-cx)<70&&y>hy-14)continue;
                Keep(Round(x)-16,Round(y)-10,32,23);
                if(d%90==0)Label(Round(x),Round(y)-10,d==0?"N":d==90?"E":d==180?"S":"W",1,White);
                else Value(Round(x),Round(y)-11,d/10,1,Text);
            }
            // Own radar: both edges of the scanned field and the arc at its longest range.
            if(r.radar && r.radarRange>0)
            {
                float far=r.radarRange*k,half=r.radarCone>0?MathF.Min(r.radarCone,180):180,s=MathF.Sin(half*Rad),c=MathF.Cos(half*Rad),end=MathF.Min(far,1200);
                var tone=r.jammed?Amber:Text;
                for(int side=-1;side<=1;side+=2)Dashes(cx+side*s*34,cy+c*34,cx+side*s*end,cy+c*end,2,14,8,tone);
                if(far<1200)Arc(cx,cy,far,-half,half,2.4f,tone);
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
            Box(0,top-66,130,66,Ink);
            Value(10,top-36,Round(r.imperial?r.mapRange/1.852f:r.mapRange),2,Green,-1);Label(10+Digits3(r.imperial?r.mapRange/1.852f:r.mapRange)*18+8,top-36,RangeUnit(r),1,Text,-1);
            Label(10,top-63,r.radarFitted?r.radar?r.jammed?"RDR JAM":"RDR ON":"RDR OFF":"NO RDR",1,r.jammed?Amber:r.radar?Green:Dim,-1);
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
            Label(bar-6,TabH+34,"HOST",1,r.hostiles>0?Fire:Text,1);ValueFit(bar-78,TabH+34,r.hostiles,1,Green,48,1);
            Label(bar-6,TabH+7,"FRND",1,Text,1);ValueFit(bar-78,TabH+7,r.friends,1,Green,48,1);
            // Heading box on the ring.
            Plate(cx-46,hy,92,40,Card,White);Value(cx,hy+7,Round(r.heading)%360,2,Green,0,3,0,false,true);
            Head("MAP",r);
            Tabs(Touch.Map);
        }
        static int Digits3(float v){int n=Round(v);return n==int.MinValue?3:n>999?4:n>99?3:n>9?2:1;}
        void Own(float cx,float cy)
        {
            Stroke(cx,cy-18,cx,cy+22,5,White);
            const float t=124*MathF.PI/180;
            for(int side=-1;side<=1;side+=2)
            {
                Stroke(cx,cy+5,cx+side*24*MathF.Sin(t),cy+5+24*MathF.Cos(t),4,White);
                Stroke(cx,cy-15,cx+side*10,cy-20,3.4f,White);
            }
        }

        /// <summary>Clear of the edges, the data blocks, the footer and the range keys. A place that is not a number is not shown.</summary>
        bool Shown(float x,float y)
        {
            int top=Height-HeadH;
            return x>=10 && x<=Width-10 && y>=(x<Width-MapKeys?TabH+MapFoot+12:TabH+146) && y<=(x<142||x>Width-162?top-78:top-8);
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
                    // The corners of a selected target stand free as well: over a base they cut its name in two. Only these few, the table is short.
                    if(m.kind!=Readings.Kind.Base && m.kind!=Readings.Kind.Field && !(pass==0 && m.selected))continue;
                    float u=(m.x*cs-m.z*sn)*k,v=(m.x*sn+m.z*cs)*k;
                    if(!Shown(cx+u,cy+v))continue;
                    int x=Round(cx+u),y=Round(cy+v);
                    if(pass==0){if(m.selected)Keep(x-19,y-19,38,38);else Keep(x-15,y-15,30,30);continue;}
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
    }
}
