using System;
using UnityEngine;

namespace AN225
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Airdrop: the run-in from above, the release cue, the limits of the release and what is still to go.</summary>
        internal void Drop(Readings r)
        {
            bool pallets=r.load=='P',place=r.dropKind>0;
            RunIn(r,8,424,462,480,pallets);
            const int X=488,W=224;
            Label(X,872,r.dropKind==1?"TARGET":r.dropKind==2?"WAYPOINT":"DROP POINT",2,Text,-1);
            if(place)Fit(X,836,r.dropName,2,White,W);else Label(X,836,"NOT SET",2,Dim,-1);
            Rule(X,822,W);
            Label(X,786,"RANGE",2,Text,-1);Label(X+W,788,RangeUnit(r),1,Dim,1);
            if(place){float d=Range(r,r.dropRange);ValueFit(X+W,738,d<100?Round(d*10):Round(d),4,White,W,1,d<100?2:1,d<100?1:0);}else Label(X+W,738,"---",4,Dim,1);
            if(pallets)
            {
                Label(X,692,"REACH",2,Text,-1);Label(X+W,694,RangeUnit(r),1,Dim,1);ValueFit(X+W,644,Round(Range(r,r.reachMax)),4,Green,W,1);
                Label(X,598,"TARGETS",2,Text,-1);ValueFit(X+W,550,r.targetTotal,4,r.targetTotal>0?Green:Dim,W,1);
            }
            else
            {
                Label(X,692,"OFF TRACK",2,Text,-1);Label(X+W,694,r.imperial?"FT":"M",1,Dim,1);
                if(place)
                {
                    bool ok=MathF.Abs(r.across)<2*Readings.Zone;
                    ValueFit(X+W,644,Round(Height_(r,MathF.Abs(r.across))),4,ok?Green:White,W-40,1);
                    if(!ok)Label(X,650,r.across>0?"R":"L",3,White,-1);
                }
                else Label(X+W,644,"---",4,Dim,1);
                Label(X,598,"FALL",2,Text,-1);Label(X+W,600,"S",1,Dim,1);
                if(r.fallTime>0)ValueFit(X+W,550,Round(r.fallTime*10),4,Green,W,1,2,1);else Label(X+W,550,"---",4,Dim,1);
            }
            Label(X,504,"WIND",2,Text,-1);Label(X+W,506,"KT",1,Dim,1);
            if(r.wind>.5f)Value(X,456,(Round(r.windFrom)%360+360)%360,3,Green,-1,3,0,false,true);else Label(X,456,"---",3,Dim,-1);ValueFit(X+W,452,Round(r.wind*Knots),4,Green,110,1);

            Cue(r,8,352,Width-16,60,5);

            // Limits of the release: the dark green band is allowed, the pointer is now. On the ground there is only a top speed. A value outside is
            // a fault only while the hold is armed.
            bool down=r.agl<1.5f;var bad=r.holdSelected?Amber:Text;
            float bank=MathF.Abs(MathF.Atan2(-r.sine,r.cosine)/Rad);
            Limit(8,276,"SPEED",r.speed,down?0:r.dropSlow,down?Readings.GroundFast:r.dropFast,200,bad,Round(r.speed*Knots),"KT");
            Limit(8,190,"HEIGHT",r.agl,down?0:r.dropLow,float.MaxValue,3000,bad,Round(Height_(r,r.agl)),HeightUnit(r));
            Limit(8,104,"BANK",bank,0,r.dropBank,60,bad,Round(bank),"°");
            // Stick: what leaves next, in its order.
            const int S=392,T=320;
            Box(378,72,2,268,Rim);
            Label(S,310,"STICK",2,Text,-1);Count(S+T,306,r.itemsLeft,r.itemCount,3,r.itemsLeft>0?Green:Dim);
            int row=0,next=Math.Max(0,r.nextItem),cut=2;
            for(int i=0;i<r.itemCount;i++)if(!r.items[i].gone && Measure(r.items[i].name.AsSpan(),2)>T-50)cut=1;
            for(int i=0;i<r.itemCount && row<4;i++)
            {
                int k=(next+i)%r.itemCount;
                if(r.items[k].gone)continue;
                var c=row==0&&r.nextItem>=0?White:Green;
                Value(S+34,266-row*36,k+1,2,c,1);Fit(S+50,266-row*36+(cut<2?1:0),r.items[k].name,cut,c,T-50,-1,cut);
                row++;
            }
            if(row==0)Label(S,266,"NOTHING LEFT",2,Dim,-1);
            Rule(S,146,T);
            if(r.nextReady>.05f && r.itemsLeft>0){Label(S,108,"NEXT IN",2,Text,-1);ValueFit(S+T-24,106,Round(r.nextReady*10),3,White,110,1,2,1);Label(S+T,108,"S",2,Dim,1);}
            else Line(S,108,T,"NEXT",r.itemsLeft>0?"READY":"---",3,r.itemsLeft>0?Green:Dim);
            Line(S,70,T,"RAMP",RampWord(r),3,RampTone(r));
            Head("DROP",r);
            Tabs(TallTabs,5,Touch.Pfd);
        }

        /// <summary>One limit: name, number, and the allowed band with a pointer.</summary>
        void Limit(int x,int y,string name,float value,float low,float high,float full,Color32 bad,int number,string unit)
        {
            const int w=352;
            bool ok=value>=low && value<=high;
            var c=ok?Green:bad;
            Label(x,y+34,name,2,Text,-1);Label(x+w,y+34,unit,2,Dim,1);ValueFit(x+w-42,y+30,number,3,c,150,1);
            Box(x,y+6,w,12,Well);
            int a=Round(low/full*w),b=Round(Clamp(high/full,0,1)*w);
            Box(x+a,y+6,b-a,12,Mix(Green,Ink,130));
            if(low>0)Box(x+a-2,y,4,24,Green);
            if(high<full)Box(x+b-2,y,4,24,Green);
            Arrow(x+Clamp(Clamp(value/full,0,1)*w,8,w-8),y+4,180,10,22,ok?White:bad);
        }

        static readonly float[] Reaches={1000,1500,2000,3000,5000,7500,10000,15000,20000,30000,50000,75000,100000,150000,200000,300000,500000};
        /// <summary>Run-in from above, the own track upwards. The ring is where the load has to leave, the cross where it would land if it
        /// left now, the diamond the drop point. With missile pallets the arcs are the reach of the missiles.</summary>
        void RunIn(Readings r,int x,int y,int w,int h,bool pallets)
        {
            int cx=x+w/2,oy=y+64,up=h-64-36;
            bool place=r.dropKind>0;
            float far=pallets?MathF.Max(place?r.dropRange:0,r.reachMax):place?MathF.Max(MathF.Abs(r.pointAlong),1.9f*MathF.Abs(r.pointAcross)):4000;
            int step=0;while(step<Reaches.Length-1 && Reaches[step]<far*1.05f)step++;
            float full=Reaches[step],k=up/full;
            void Arcs(float radius,float weight,Color32 c,int dash)
            {
                for(int a=-75;a<75;a+=dash>0?2*dash:150)Ring(cx,oy,radius,a,a+(dash>0?dash:150),weight,c,x,y,w,h);
            }
            Arcs(up,1.6f,Edge,0);Arcs(up*.5f,1.6f,Rim,0);
            // Track line and the lane that ends inside the drop zone.
            for(int i=30;i<up+20;i+=20)Box(cx-1,oy+i,2,10,Text);
            if(!pallets)
            {
                int lane=Math.Max(16,Round(2*Readings.Zone*k));
                for(int side=-1;side<=1;side+=2)for(int i=0;i<up+20;i+=28)Box(cx+side*lane-1,oy+i,2,8,Edge);
            }
            else if(r.reachMax>0){Arcs(r.reachMax*k,3,Green,0);if(r.reachMin>0)Arcs(r.reachMin*k,2,Text,4);}
            Label(x+10,y+h-34,"SCALE",1,Dim,-1);
            float shown=Range(r,full);
            ValueFit(x+10+134,y+h-36,Round(shown*(shown<20?10:1)),2,Green,60,1,shown<20?2:1,shown<20?1:0);Label(x+150,y+h-34,RangeUnit(r),1,Dim,-1);
            // Wind blows along the arrow.
            if(r.wind>.5f)
            {
                float a=r.windFrom+180-r.track;
                float s=MathF.Sin(a*Rad),c=MathF.Cos(a*Rad),wx=x+w-44,wy=y+h-48;
                Stroke(wx-s*26,wy-c*26,wx+s*14,wy+c*14,3,Text);Arrow(wx+s*28,wy+c*28,a,9,18,Text);
            }
            bool In(float px,float py)=>px>x+16 && px<x+w-16 && py>y+16 && py<y+h-44;
            if(place)
            {
                float tx=cx+r.pointAcross*k,ty=oy+r.pointAlong*k;
                if(!pallets)
                {
                    float ix=tx-r.across*k,iy=ty-r.along*k,ox=cx+r.across*k,py=oy+r.along*k;
                    if(In(ix,iy)){Stroke(ix-11,iy,ix+11,iy,3,Green);Stroke(ix,iy-11,ix,iy+11,3,Green);}
                    if(In(ox,py) && In(tx,ty))Stroke(ox,py,tx,ty,2,Text);
                    if(In(ox,py)){Arc(ox,py,14,0,360,3.4f,White);Label(Round(ox)+(ox>cx+90?-22:22),Round(py)-11,"RELEASE",1,White,ox>cx+90?1:-1);}
                    if(Readings.Zone*k>16 && In(tx,ty))Arc(tx,ty,Readings.Zone*k,0,360,2,Text);
                }
                bool seen=In(tx,ty);
                tx=Clamp(tx,x+18,x+w-18);ty=Clamp(ty,y+18,y+h-46);
                var tone=!seen?Dim:r.dropHostile?Fire:White;
                if(r.dropHostile){Point(tx-8,ty-8);Point(tx+8,ty-8);Point(tx+8,ty+8);Point(tx-8,ty+8);Fill(tone);}
                else
                {
                    Point(tx,ty+12);Point(tx+12,ty);Point(tx,ty-12);Point(tx-12,ty);Fill(Ink);
                    Stroke(tx,ty+12,tx+12,ty,3,tone);Stroke(tx+12,ty,tx,ty-12,3,tone);Stroke(tx,ty-12,tx-12,ty,3,tone);Stroke(tx-12,ty,tx,ty+12,3,tone);
                }
            }
            // Own aircraft.
            Stroke(cx,oy-24,cx,oy+26,6,White);
            const float t=(90+25)*Rad;
            for(int side=-1;side<=1;side+=2)
            {
                Stroke(cx,oy+8,cx+side*30*MathF.Sin(t),oy+8+30*MathF.Cos(t),5,White);Stroke(cx,oy-20,cx+side*11,oy-25,4,White);
            }
            Frame(x,y,w,h,2,Rim);
        }
        /// <summary>Arc cut at a window.</summary>
        void Ring(float cx,float cy,float radius,float from,float to,float weight,Color32 c,int x,int y,int w,int h)
        {
            float step=MathF.Max(.4f,340/MathF.Max(60,radius));float px=0,py=0;bool had=false;
            if(!(radius<20000))return;
            for(float a=from;;a=MathF.Min(to,a+step))
            {
                float u=cx+radius*MathF.Sin(a*Rad),v=cy+radius*MathF.Cos(a*Rad);
                bool ok=u>x+3 && u<x+w-3 && v>y+3 && v<y+h-3;
                if(ok && had)Stroke(px,py,u,v,weight,c);
                px=u;py=v;had=ok;
                if(a>=to)break;
            }
        }
    }
}
