using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        const float BayScale=34.4f;                         // pixels per metre: bays A and B side by side
        const int BayLeft=17;
        static readonly float[] BayStart={BayA0,BayB0,BayC0},BayEnd={BayA1,BayB1,BayC1};

        /// <summary>The three bays from above, nose to the left. Every round is drawn at its own station and with its own length; the rounds of a
        /// drum are rolled out side by side. White = next to leave, outline only = gone.</summary>
        internal void Stores(Readings r)
        {
            BayDrawing(r,0,BayLeft,560,146);
            BayDrawing(r,1,BayLeft+Round((BayB0-BayA0)*BayScale),560,146);
            BayDrawing(r,2,BayLeft,316,104);
            for(int set=0;set<5;set++)Carried(r,set);

            // Selected weapon, right of bay C.
            const int x=236,w=468;
            Frame(x,250,w,198,2,Rim);
            if(r.activeStation>=0 && r.activeStation<r.stationCount)
            {
                ref var s=ref r.stations[r.activeStation];
                Label(x+14,410,"SELECTED",2,Text,-1);
                Fit(x+w-14,407,s.name,3,White,280,1);
                Label(x+14,352,"LEFT",2,Text,-1);Count(x+w-14,346,s.left,s.full,4,s.left>0?Green:Dim);
                Label(x+14,306,"RANGE",2,Text,-1);
                if(s.range>0){ValueFit(x+w-60,306,Round(Range(r,s.range)*10),2,Green,150,1,2,1);Label(x+w-14,308,RangeUnit(r),1,Dim,1);}else Label(x+w-14,306,"---",2,Dim,1);
                Label(x+14,266,"RELEASE",2,Text,-1);
                bool ready=r.nextReady<.05f;
                if(s.left<=0)Label(x+w-14,266,"EMPTY",2,Dim,1);
                else if(ready)Label(x+w-14,266,"READY",2,Green,1);
                else{Value(x+w-32,266,Round(r.nextReady*10),2,White,1,2,1);Label(x+w-14,268,"S",1,Dim,1);}
            }
            else Label(x+w/2,340,"NO WEAPON SELECTED",2,Dim);

            // Weapon keys, two columns.
            int shown=Math.Min(r.stationCount,6);
            for(int i=0;i<shown;i++)WeaponKey(r,i,12+(i%2)*352,184-(i/2)*57,344,51,false);
            if(shown==0)Label(Width/2,150,"NO STORES LOADED",2,Dim);
            Head("STORES",r);
            Tabs(TallTabs,5,Touch.Pfd);
        }
        void WeaponKey(Readings r,int i,int x,int y,int w,int h,bool range)
        {
            ref var s=ref r.stations[i];
            var touch=Touch.Station0+i;
            bool hot=touch==hover;
            var tint=s.active?White:s.left>0?Text:Dim;
            Plate(x,y,w,h,hot?White:Ink,hot?White:s.active?White:s.left>0?Edge:Rim);
            int mid=y+h/2-13,count=s.full>99?130:s.full>9?104:72;
            Fit(x+12,mid,s.name,2,hot?Ink:tint,w-count-22-(range?90:0),-1,0);
            if(hot){Value(x+w-12,mid,s.left,2,Ink,1);}
            else Count(x+w-12,mid,s.left,s.full,2,s.left>0?Green:Dim);
            if(range && s.range>0){ValueFit(x+w-count-52,mid,Round(Range(r,s.range)),2,hot?Ink:Dim,60,1);Label(x+w-count-46,mid+2,RangeUnit(r),1,hot?Ink:Dim,-1);}
            Touchable(x,y,w,h,touch);
        }

        void BayDrawing(Readings r,int bay,int x,int y,int h)
        {
            int w=Round((BayEnd[bay]-BayStart[bay])*BayScale);float door=r.doors[bay];
            bool lost=door<0;
            var c=lost?Fire:Edge;
            // Doors along both long sides: they lie on the edge when shut and stand off it when open.
            for(int side=0;side<2;side++)
            {
                int off=Round(MathF.Max(0,door)*6),dy=side==0?y-6-off:y+h+1+off;
                Box(x,dy,w,5,lost?Fire:door>.02f?White:Edge);
            }
            Box(x,y,2,h,c);Box(x+w-2,y,2,h,c);
            int cells=bay==2?1:2;
            if(cells==2)for(int v=0;v<h;v+=12)Box(x+w/2-1,y+v,2,5,Rim);
            Label(x+2,y+h+18,"BAY",1,Dim,-1);Label(x+54,y+h+16,BayNames[bay],2,Text,-1);
            Fit(x+w,y+h+16,DoorWord(door),2,DoorTone(door),120,1);
            if(lost){Stroke(x+4,y+4,x+w-4,y+h-4,3,Fire);Stroke(x+4,y+h-4,x+w-4,y+4,3,Fire);return;}
            for(int i=0;i<r.roundCount;i++)
            {
                ref var q=ref r.rounds[i];
                if(BayOf(q.rack)!=bay || q.lanes<=0)continue;
                float lane=(h-8f)/q.lanes,mid=y+4+(q.lanes-1-q.lane+.5f)*lane;
                float thick=Clamp(q.width*BayScale,4,MathF.Min(lane-2,30)),half=q.length*.5f*BayScale;
                float cx=x+(q.s-BayStart[bay])*BayScale;
                float a=MathF.Max(x+4,cx-half),b=MathF.Min(x+w-4,cx+half);
                Missile(a,b,mid,MathF.Max(3,thick),q.gone,q.next?White:q.active?Green:Dim);
            }
        }
        static int BayOf(int rack)=>rack==0||rack==1||rack==5?0:rack==2||rack==3||rack==6?1:rack==4?2:-1;
        /// <summary>Round from the side: pointed nose at the left, fins at the right.</summary>
        void Missile(float a,float b,float y,float t,bool gone,Color32 c)
        {
            float len=b-a,h=t*.5f,nose=MathF.Min(len*.22f,t*1.3f);
            if(!(len>4))return;
            if(gone)
            {
                Stroke(a,y,a+nose,y+h,1.3f,Rim);Stroke(a,y,a+nose,y-h,1.3f,Rim);Stroke(a+nose,y+h,b,y+h,1.3f,Rim);
                Stroke(a+nose,y-h,b,y-h,1.3f,Rim);Stroke(b,y-h,b,y+h,1.3f,Rim);return;
            }
            float body=h*.68f;
            Point(a,y);Point(a+nose,y+body);Point(b-t*.9f,y+body);Point(b-t*.2f,y+h);Point(b,y+h);Point(b,y-h);Point(b-t*.2f,y-h);Point(b-t*.9f,y-body);Point(a+nose,y-body);
            Fill(c);
        }
        /// <summary>What hangs at one station: name and rounds left below its place. A full-length load takes both stations of its bay.</summary>
        void Carried(Readings r,int set)
        {
            int bay=set<2?0:set<4?1:2,full=bay==0?5:6;
            bool wide=bay<2 && r.racks[full].store!=null;
            if(wide){if(set%2==1)return;set=full;}
            ref var k=ref r.racks[set];
            float from=BayStart[bay]+(!wide&&bay<2&&set%2==1?Cell+.25f:0),length=bay==2?BayC1-BayC0:wide?BayEnd[bay]-BayStart[bay]:Cell;
            int x=(bay==1?BayLeft+Round((BayB0-BayA0)*BayScale):BayLeft)+Round((from-BayStart[bay])*BayScale)+2,w=Round(length*BayScale)-6,y=bay==2?316:560;
            Label(x,y-44,wide?bay==0?"A1+A2":"B1+B2":Readings.RackCodes[set],1,Dim,-1);
            if(k.gone){Label(x+w,y-46,"LOST",2,Fire,1);return;}
            if(k.store==null){Label(x+w,y-46,"EMPTY",2,Dim,1);return;}
            Count(x+w,y-46,k.left,k.full,2,k.left>0?Green:Dim);
            Fit(x,y-72,k.store,1,k.active?White:Text,w,-1);
        }

        /// <summary>Weapon window: every kind of weapon on board as a key, then the target against the reach of the selected one.</summary>
        void Weapons(Readings r)
        {
            int shown=Math.Min(r.stationCount,7);
            for(int i=0;i<shown;i++)WeaponKey(r,i,12,690-i*62,Width-24,56,true);
            if(shown==0)Label(Width/2,560,"NO STORES LOADED",2,Dim);
            Rule(12,304,Width-24);
            if(r.targetCount>0)
            {
                ref var t=ref r.targets[0];
                Label(20,264,"TARGET",2,Text,-1);Count(540,264,Math.Min(1,r.targetTotal),r.targetTotal,2,Green);
                Fit(20,220,t.name,3,t.hostile?Fire:Green,520,-1);
                float d=Range(r,t.range);
                Line(20,176,250,"RANGE",d<100?Round(d*10):Round(d),d<100?1:0,RangeUnit(r),2,Green);
                Line(294,176,246,"BRG",Round(t.bearing)%360,0,"°",2,Green);
                Line(20,138,250,"HEIGHT",Round(Height_(r,t.height)),0,HeightUnit(r),2,Green);
                Line(294,138,246,"SPEED",Round(t.speed*Knots),0,"KT",2,Green);
                float reach=r.activeStation>=0?r.stations[r.activeStation].range:0;
                // Bar: distance of the target against the greatest reach of the selected weapon.
                Label(20,82,"REACH",2,Text,-1);
                if(reach>0)
                {
                    bool inside=t.range<=reach;
                    Box(130,86,250,18,Well);Box(130,86,Round(Clamp(t.range/reach/1.5f,0,1)*250),18,inside?Green:Dim);Box(130+167-1,80,3,30,White);
                    Label(540,82,inside?"INSIDE":"TOO FAR",2,inside?Green:White,1);
                }
                else Label(540,82,"---",2,Dim,1);
            }
            else Label(Width/2,190,"NO TARGET SELECTED",2,Dim);
            Head("WEAPONS",r);
            Tabs(WideTabs,6,Touch.Cam);
        }
    }
}
