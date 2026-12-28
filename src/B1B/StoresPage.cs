using System;
using UnityEngine;

namespace B1B
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Three bays with doors, external stations, and the selectable weapon list.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            // Bays drawn along the fuselage, nose up.
            for(int b=0;b<3;b++)
            {
                int y=754-b*138;
                float door=r.doors[b];
                bool lost=door<0;
                Plate(208,y,304,130,Bed,lost?Fire:door>.02f?White:Edge);
                Magazine(b,y,r,lost);
                if(lost||door<.02f)continue;
                // Doors hang along both sides, further out the more they are open.
                int gap=2+Round(Clamp(door,0,1)*6);
                Box(208-gap-6,y+8,6,114,White);Box(512+gap,y+8,6,114,White);
            }
            // One set of pylons per row, each side with its own rounds.
            int row=0;
            for(int i=0;i<r.rackCount && row<3;i++)
            {
                ref var k=ref r.racks[i];
                if(Bay(k.name)>=0)continue;
                for(int side=0;side<2;side++)
                {
                    int x=side==0?8:528,y=754-row*138,left=side==0?k.port:k.left-k.port,full=side==0?k.portFull:k.full-k.portFull;
                    bool gone=side==0?k.portGone:k.gone;
                    Plate(x,y,184,130,k.active?Well:Card,gone?Fire:k.active?Green:Well);
                    Fit(x+92,y+100,PylonName(k.name),0,Text,172,0);
                    if(gone){Label(x+92,y+44,"LOST",1,Fire);continue;}
                    if(full==0){Label(x+92,y+44,"EMPTY",0,Dim);continue;}
                    Fit(x+92,y+66,k.store,0,Green,172,0);
                    ValueFit(x+92,y+16,left,3,left==0?Dim:Green,120);
                }
                row++;
            }
            // Weapon list, touch selects.
            Label(16,440,"WEAPON",0,Text,-1);Label(500,440,r.imperial?"RNG NM":"RNG KM",0,Dim,1);Label(704,440,"LEFT",0,Dim,1);
            Box(8,430,Width-16,2,Edge);
            if(r.stationCount==0)Label(360,300,"NO STORES LOADED",2,Dim);
            for(int i=0;i<Math.Min(7,r.stationCount);i++)
            {
                ref var s=ref r.stations[i];
                int y=374-i*50;
                var touch=Touch.Station0+i;
                bool hot=touch==hover;
                if(hot||s.active)Plate(8,y,Width-16,48,hot?White:Well,hot?White:Green);
                var c=hot?Ink:s.left==0?Dim:s.active?White:Green;
                if(s.active)Arrow(34,y+24,90,10,16,hot?Ink:Green);
                Fit(48,y+15,s.name,1,c,340);
                if(s.range>0)ValueFit(500,y+15,Round(Range(r,s.range)),1,c,90,1);
                Value(620,y+15,s.left,1,hot?Ink:s.left==0?Fire:Green,1);Label(628,y+15,"/",1,c,-1);Value(704,y+15,s.full,1,c,1);
                Touchable(8,y,Width-16,48,touch);
            }
            Head("STORES",r);
            Tabs(TallTabs,5,Touch.Pfd);
        }
        static string PylonName(string set)=>set==null?null:set.StartsWith("Forward",StringComparison.OrdinalIgnoreCase)?"FWD PYLONS"
            :set.StartsWith("Mid",StringComparison.OrdinalIgnoreCase)?"MID PYLONS":set.StartsWith("Aft",StringComparison.OrdinalIgnoreCase)?"AFT PYLONS":set;
        /// <summary>0 to 2 for bays A to C, 3 for bays A and B joined into one, -1 for pylons.</summary>
        static int Bay(string name)
        {
            if(name==null || name.Length<5 || !name.StartsWith("Bay",StringComparison.OrdinalIgnoreCase))return -1;
            if(name.IndexOf('+')>0)return 3;
            int c=name[4]|32;
            return c>='a' && c<='c'?c-'a':-1;
        }
        static readonly string[] BayNames={"BAY A","BAY B","BAY C"};
        void Magazine(int bay,int y,Readings r,bool lost)
        {
            Label(224,y+100,BayNames[bay],0,Text,-1);
            string door=lost?"LOST":r.doors[bay]>.98f?"OPEN":r.doors[bay]>.02f?"MOVING":"CLOSED";
            Label(496,y+100,door,0,lost?Fire:door=="CLOSED"?Dim:White,1);
            if(lost)return;
            for(int i=0;i<r.rackCount;i++)
            {
                ref var k=ref r.racks[i];
                int where=Bay(k.name);
                if(k.full==0 || where!=bay && !(where==3 && bay<2))continue;
                if(where==3 && bay==1){Label(360,y+34,"JOINED WITH BAY A",0,Dim);return;}
                Fit(224,y+66,k.store,0,k.active?Green:Dim,274);
                ValueFit(498,y+16,k.left,3,k.left==0?Dim:Green,58,1);
                // One mark per round, at most 32 (Stormbreaker) in two rows.
                int n=Math.Min(32,k.full),per=n>14?(n+1)/2:n,w=Math.Min(26,212/Math.Max(1,per));
                for(int j=0;j<n;j++)
                {
                    int x=224+(j%per)*w,v=n>14?y+(j<per?30:12):y+14,h=n>14?14:28;
                    bool there=j<Round(k.left*(float)n/k.full);
                    if(there)Box(x,v,w-4,h,k.active?Green:Mix(Green,Ink,110));else Frame(x,v,w-4,h,1,Edge);
                }
                return;
            }
            Label(360,y+34,"EMPTY",1,Dim);
        }

        /// <summary>Landscape target and weapon page.</summary>
        internal void Targets(Readings r)
        {
            Clear(Ink);
            int top=Height-HeadH;
            Label(16,top-34,"TARGET",0,Text,-1);Label(500,top-34,"BRG",0,Dim,1);Label(610,top-34,RangeUnit(r),0,Dim,1);
            Label(744,top-34,HeightUnit(r),0,Dim,1);Label(886,top-34,SpeedUnit(r),0,Dim,1);
            Box(8,top-42,Width-16,2,Edge);
            if(r.targetCount==0)Label(450,370,"NO TARGET SELECTED",2,Dim);
            for(int i=0;i<Math.Min(6,r.targetCount);i++)
            {
                ref var t=ref r.targets[i];
                int y=top-92-i*48;
                if(i==0)Plate(8,y-2,Width-16,46,Well,White);
                var c=i==0?White:Dim;
                Fit(20,y+13,t.name,1,i==0?White:t.hostile?Green:Text,390);
                Value(500,y+13,Round((t.bearing+360)%360)%360,1,c,1,3);
                float d=Range(r,t.range);
                if(d<100)Value(610,y+13,Round(d*10),1,c,1,2,1);else Value(610,y+13,Round(d),1,c,1);
                ValueFit(744,y+13,Round(Height_(r,t.height)),1,c,126,1);
                ValueFit(886,y+13,Round(Speed(r,t.speed)),1,c,120,1);
            }
            if(r.targetTotal>6){Label(20,184,"MORE",0,Dim,-1);Value(110,184,r.targetTotal-6,0,Green,-1);}
            // Selected weapon.
            Plate(8,70,560,104,Card,Rim);
            Label(22,142,"SELECTED WEAPON",0,Text,-1);
            for(int i=0;i<r.stationCount;i++)
            {
                ref var s=ref r.stations[i];
                if(!s.active)continue;
                Fit(22,92,s.name,3,Green,300);
                Value(470,90,s.left,4,s.left==0?Fire:Green,1);Label(478,96,"/",2,Dim,-1);Value(554,96,s.full,2,Dim,1);
            }
            Plate(578,70,314,104,r.missiles>0?RedFill:Card,r.missiles>0?Fire:Well);
            Label(592,142,r.missiles>0?"MISSILE INBOUND":"COUNTERMEASURE",0,r.missiles>0?Fire:Text,-1);
            Fit(592,96,r.counter,1,Green,180);ValueFit(878,90,r.counterLeft,4,Green,96,1);
            Head("TARGETS",r);
            Tabs(WideTabs,2,Touch.Cam);
        }

        // The camera picture is laid into this window on the graphics card, see VideoDisplay.Compose. 16:9 like the game's own feed.
        internal const int ViewX=14,ViewY=TabH,ViewW=872,ViewH=490;
        /// <summary>Frame, legends and tabs around the camera picture.</summary>
        internal void Sensor(Readings r)
        {
            Clear(Ink);
            Box(ViewX,ViewY,ViewW,ViewH,Bed);
            Label(450,300,"NO PICTURE",2,Dim);
            int y=Height-HeadH;
            Box(0,y,Width,HeadH,Bed);
            Label(16,y+13,r.nativeFeed?"SENSOR":"CHIN CAM",1,Text,-1,2);
            Label(228,y+15,"HDG",0,Dim,-1);Value(350,y+13,Round(r.heading)%360,1,Green,1,3,0,false,true);
            Label(376,y+15,"RALT",0,Dim,-1);
            if(r.agl>3000)Label(540,y+15,"---",0,Dim,1);else ValueFit(540,y+13,Round(Height_(r,r.agl)),1,Green,90,1);
            if(r.alert!=null)
            {
                int w=Measure(r.alert.AsSpan(),1)+30,x=Width-w-10;
                Box(x,y+6,w,HeadH-10,r.alertLevel>1?Fire:Amber);Label(x+w/2,y+14,r.alert,1,Ink);
            }
            else if(r.targetCount>0)Fit(Width-16,y+15,r.targets[0].name,0,White,320,1);
            else Label(Width-16,y+13,r.clock,1,Dim,1);
            Tabs(WideTabs,0,Touch.Cam);
        }
    }
}
