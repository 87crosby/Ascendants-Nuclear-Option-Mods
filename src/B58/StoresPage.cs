using System;
using UnityEngine;

namespace B58
{
    internal sealed partial class InstrumentPanel
    {
        // Aircraft drawing of the stores page: nose tip on SmsTop, SmsK pixels per metre.
        const int SmsTop=690;const float SmsK=11.2f;
        // Drawn size of the round of each set, pixels. 0 = not known yet.
        readonly float[] roundLength=new float[Readings.MaxSets],roundWidth=new float[Readings.MaxSets];
        /// <summary>Main thread, between two pages. The game lists length and mass of a round, but no body: its diameter is that of a cylinder
        /// of 1800 kg per cubic metre, drawn a quarter wider than to scale.</summary>
        internal void StoreShape(int set,float length,float mass)
        {
            bool known=length>.5f && mass>1;
            roundLength[set]=known?length*SmsK:0;
            roundWidth[set]=known?Clamp(MathF.Sqrt(mass/(1414f*length))*SmsK*1.25f,4,12):0;
        }
        // Boxes beside the drawing, in the order of the sets of Fit.cs: column, row, and where the line ends (m right of the centre line, m aft of the nose).
        // A set on both sides has a box on each side.
        const int Pair_L=2;
        static readonly (string name,int column,int row,float x,float s)[] Places=
        {
            ("BAY A",0,0,-.7f,13.85f),("BAY B",0,1,-.7f,18.83f),("LONG",1,0,.7f,16.34f),("PYLON",Pair_L,3,1.95f,19.3f),("POD",1,1,1.0f,14.2f)
        };
        internal static int PlaceCount=>Places.Length;
        internal static string PlaceName(int set)=>Places[set].name;
        /// <summary>Stores: the five sets of the aircraft on its outline, the doors, the weight, and the weapon list.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            const int cx=264,W=152,H=61,Step=63,Top=636;
            Airplane(r,cx,SmsTop,SmsK,false,Ink,Dim);
            bool pod=Loaded(r,Readings.Pod),load=Loaded(r,Readings.Long);
            // The bays with their doors, the pod with its drone.
            void Hole(float from,float to,float door)
            {
                int y0=Round(SmsTop-to*SmsK),y1=Round(SmsTop-from*SmsK),half=Round(.72f*SmsK);
                bool open=door>.02f;
                Frame(cx-half,y0,2*half,y1-y0,open?2:1,float.IsNaN(door)?Fire:open?White:Edge);
            }
            Hole(BayA,load?BayB+BayLong:BayA+BayLong,r.door[0]);if(!load)Hole(BayB,BayB+BayLong,r.door[1]);
            if(pod)
            {
                ref var k=ref r.racks[Readings.Pod];
                var c=k.gone?Fire:k.active&&k.left>0?White:Text;
                Ellipse(cx,SmsTop-14.25f*SmsK,1.1f*SmsK+2,7.35f*SmsK,1.6f,c);
                if(k.left>0 && !k.gone)Drone(cx,SmsTop-9.6f*SmsK,SmsK,c);
            }
            for(int i=0;i<r.rackCount && i<Places.Length;i++)
            {
                ref var k=ref r.racks[i];
                ref readonly var p=ref Places[i];
                bool pair=p.column==Pair_L;
                for(int side=0;side<(pair?2:1);side++)
                {
                    int column=pair?side:p.column,x=column==0?4:Width-4-W,y=Top-p.row*Step,d=pair?side*2-1:1;
                    int left=!pair?k.left:side==0?k.port:k.left-k.port,full=!pair?k.full:side==0?k.portFull:k.full-k.portFull;
                    bool gone=k.gone||pair&&(side==0?k.portGone:k.starGone),none=full==0;
                    float u=cx+d*p.x*SmsK,v=SmsTop-p.s*SmsK;
                    var line=gone?Fire:k.active&&left>0?White:Rim;
                    Stroke(column==0?x+W:x,y+H/2,u,v,1.5f,line);
                    Box(x,y,W,H,Ink);Frame(x,y,W,H,2,line);
                    Label(x+6,y+33,p.name,1,Text,-1);
                    if(gone){Label(x+6,y+6,"LOST",1,Fire,-1);continue;}
                    // The pod covers both bays, a long store fills both.
                    if(none){Label(x+6,y+6,i<Readings.Pylons && pod?"UNDER POD":i<Readings.Long && load?"LONG LOAD":"EMPTY",1,Dim,-1);continue;}
                    if(full>1||left==0)ValueFit(x+W-6,y+33,left,1,left==0?Dim:Green,46,1);
                    Name(x+6,y+6,k.store,1,left==0?Dim:k.active?White:Green,W-10);
                }
            }
            Rounds(r,cx,SmsTop,SmsK,true);
            void Fact(int column,int row,string label,Color32 rim)
            {
                int x=column==0?4:Width-4-W,y=Top-row*Step;
                Box(x,y,W,H,Ink);Frame(x,y,W,H,2,rim);Label(x+6,y+33,label,1,Text,-1);
            }
            Fact(0,2,pod?"POD DOORS":"DOORS A",Rim);Label(10,Top-2*Step+6,Doors(r,pod?2:0),1,DoorTone(r,pod?2:0),-1);
            bool away=pod && r.racks[Readings.Pod].left==0;
            Fact(1,2,pod?"DRONE":load?"BAY PANEL":"DOORS B",Rim);
            Label(Width+2-W,Top-2*Step+6,pod?r.racks[Readings.Pod].gone?"LOST":away?"AWAY":"ABOARD":load?r.bulkhead>.97f?"OPEN":"MOVE":Doors(r,1),1,pod?r.racks[Readings.Pod].gone?Fire:away?White:Green:load?r.bulkhead>.97f?White:Amber:DoorTone(r,1),-1);
            var weight=r.mass>r.massMax?Fire:Green;
            Fact(1,4,r.imperial?"WGT KLB":"WGT T",r.mass>r.massMax?Fire:Rim);ValueFit(Width-10,Top-4*Step+6,Round(Load(r,r.mass)*10),1,weight,W-16,1,2,1);
            Fact(0,4,r.imperial?"LOAD KLB":"LOAD T",Rim);ValueFit(W-2,Top-4*Step+6,Round(Load(r,r.storesKg)*10),1,Green,W-16,1,2,1);
            // Weapon list, touch selects.
            Box(0,350,Width,2,Edge);
            Label(38,321,"WEAPON",1,Text,-1);Label(392,321,RangeUnit(r),1,Text,1);Label(516,321,"ROUNDS",1,Text,1);
            if(r.stationCount==0)Label(264,208,"NO WEAPONS LOADED",2,Dim);
            const int rows=6,step=39;
            // More stations than rows: the list follows the selected one.
            int first=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active)first=Math.Max(0,Math.Min(i-2,r.stationCount-rows));
            for(int i=first;i<Math.Min(first+rows,r.stationCount);i++)
            {
                ref var s=ref r.stations[i];
                int y=277-(i-first)*step;
                var touch=Touch.Station0+i;
                bool hot=touch==hover;
                if(hot)Box(4,y,Width-8,step-2,White);else Frame(4,y,Width-8,step-2,2,s.active?White:Rim);
                var c=hot?Ink:s.left==0?Dim:s.active?White:Green;
                if(s.active)Arrow(26,y+18,90,8,13,c);
                Fit(38,y+7,s.name,1,c,284);
                if(s.range>0)ValueFit(392,y+7,Round(Range(r,s.range)),1,c,64,1);
                ValueFit(452,y+7,s.left,1,hot?Ink:s.left==0?Dim:Green,54,1);Label(462,y+7,"/",1,c);ValueFit(518,y+7,s.full,1,c,48,1);
                Touchable(4,y,Width-8,step-2,touch);
            }
            Head("SMS",r);
            Tabs(Touch.Stores);
        }
        // One entry for each of Readings.places; H = half height.
        readonly float[] markX=new float[96],markY=new float[96],markH=new float[96];     // one for each entry of Readings.places; H = half height
        /// <summary>Every single round at its real place on the outline. shapes: a round with room around it is drawn in its true length, the others get
        /// a short mark. Marks that would lie on each other move outboard. A full bay of small bombs has no room for that: it gets a grid of its own.</summary>
        void Rounds(Readings r,float cx,float top,float scale,bool shapes)
        {
            int count=Math.Min(r.placeCount,markX.Length),bombsA=0,bombsB=0;
            for(int i=0;i<count;i++){if(r.places[i].set==0)bombsA++;else if(r.places[i].set==1)bombsB++;}
            for(int i=0;i<count;i++)
            {
                ref var p=ref r.places[i];
                markX[i]=markY[i]=-999;markH[i]=0;
                int crowd=p.set==0?bombsA:p.set==1?bombsB:0;
                if(crowd>BayMarks){Bomb(r,count,i,crowd,cx,top,scale);continue;}
                if(!(MathF.Abs(p.x)<9) || !(p.s>-2 && p.s<30) || p.set==Readings.Pod)continue;      // the drone in the pod has a picture of its own
                float x=cx+p.x*scale,y=top-p.s*scale,half=0;
                bool whole=shapes && !p.gun && !p.gone && !p.spent && p.length>.5f && p.length<9;
                if(whole)
                {
                    half=p.length*scale*.5f;
                    for(int j=0;j<count && whole;j++)
                    {
                        ref var q=ref r.places[j];
                        whole=j==i || q.gun || MathF.Abs(q.x-p.x)*scale>=9 || MathF.Abs(q.s-p.s)*scale>=half+(q.length<9?q.length*scale*.5f:0);
                    }
                }
                int d=p.x<-.05f?-1:p.x>.05f?1:0;
                if(!whole)
                {
                    half=8;
                    for(int pass=0;pass<8;pass++)
                    {
                        bool free=true;
                        for(int j=0;j<i;j++)
                        {
                            if(MathF.Abs(x-markX[j])>=8.5f || MathF.Abs(y-markY[j])>=half+markH[j])continue;
                            free=false;
                            float miss=half+markH[j]-MathF.Abs(y-markY[j]);
                            if(d==0)y=markY[j]-markH[j]-half-.5f;
                            else if(miss<5f)y+=(y<markY[j]?-1f:1f)*(miss+.5f);        // only the ends touch: a small step along the store keeps it on its place
                            else x=markX[j]+d*9;
                        }
                        if(free)break;
                    }
                    if(MathF.Abs(x-cx)>6.2f*scale)x=cx+p.x*scale;           // more than fit beside each other: they lie on one another
                }
                markX[i]=x;markY[i]=y;markH[i]=half;
                int u=Round(x),v=Round(y);
                if(p.gun){if(!p.gone)Stroke(x,y+12,x,y-8,3.2f,p.active?White:p.spent?Rim:Text);markH[i]=0;continue;}
                if(p.gone){Stroke(x-4,y-6,x+4,y+6,2,Fire);Stroke(x-4,y+6,x+4,y-6,2,Fire);continue;}
                if(whole){Round_(x,y,2*half,p.set<roundWidth.Length && roundWidth[p.set]>0?roundWidth[p.set]:5,1,p.active,3);continue;}
                Box(u-4,v-8,9,17,Ink);
                if(p.spent){Frame(u-2,v-6,5,13,1,Dim);continue;}
                var c=p.active?White:Green;
                Box(u-2,v-6,5,11,c);Box(u-1,v+5,3,2,c);
            }
        }
        const int BayMarks=4;                                       // more rounds than this in a bay would stand beside its doors
        const float BayA=11.45f,BayB=16.43f,BayLong=4.80f;          // front ends and length of the bays, m aft of the nose
        /// <summary>One of many bombs in a bay: four abreast inside the doors, in the order from the front and from the left.</summary>
        void Bomb(Readings r,int count,int i,int crowd,float cx,float top,float scale)
        {
            ref var p=ref r.places[i];
            int rank=0,row=Round(p.s*10);
            for(int j=0;j<count;j++)
            {
                ref var q=ref r.places[j];
                if(j==i || q.set!=p.set)continue;
                int other=Round(q.s*10);
                if(other<row || other==row && (q.x<p.x || q.x==p.x && j<i))rank++;
            }
            float pitch=(BayLong*scale-4)/((crowd+3)/4);
            int u=Round(cx)-6+rank%4*4,v=Round(top-(p.set==0?BayA:BayB)*scale-2-pitch*(rank/4+.5f)),high=Math.Max(2,(int)pitch-2);
            Box(u-1,v-high/2,3,high,p.gone?Fire:p.spent?Edge:p.active?White:Green);
        }
        /// <summary>The Q-6 with its wings folded back, nose at x,y.</summary>
        void Drone(float x,float y,float k,Color32 c)
        {
            float lx=0,ly=0;
            for(int d=-1;d<=1;d+=2)
                for(int i=0;i<Devilray.Length;i+=2)
                {
                    float u=x+d*Devilray[i]*k,v=y-Devilray[i+1]*k;
                    if(i>0)Stroke(lx,ly,u,v,1.6f,c);
                    lx=u;ly=v;
                }
        }
        static readonly float[] Devilray={0,0,.35f,1.1f,.62f,2.6f,.92f,4.6f,.94f,8.2f,.55f,9.6f,.3f,8.9f,0,10.2f};       // half width, metres aft of its nose
        /// <summary>One round from above, centre at x,y. Full = outline, selected = filled, spent = dim.</summary>
        void Round_(float x,float y,float len,float w,int left,bool active,float fin=5)
        {
            float a=len*.5f,b=w*.5f,f=b+fin;
            void Shape(float y)
            {
                Point(x,y+a);Point(x+b,y+a-w*1.6f);Point(x+b,y-a+11);Point(x+f,y-a+3);Point(x+f,y-a);Point(x-f,y-a);Point(x-f,y-a+3);Point(x-b,y-a+11);Point(x-b,y+a-w*1.6f);
            }
            if(left<=0){Stroke(x,y+a,x,y-a,1.4f,Rim);return;}
            var tone=active?White:Text;
            if(left>1){Shape(y+13);Fill(tone);Shape(y+4);Fill(Ink);}             // more than one round: a second one looks out ahead
            Shape(y);Fill(tone);
        }
        /// <summary>Selected targets, selected weapon, countermeasures.</summary>
        internal void Targets(Readings r)
        {
            Clear(Ink);
            if(r.targetCount==0)Label(264,520,"NO TARGET SELECTED",2,Dim);
            const int shown=5;
            for(int i=0;i<Math.Min(shown,r.targetCount);i++)
            {
                ref var t=ref r.targets[i];
                int y=626-i*72;
                Frame(4,y,Width-8,68,2,i==0?White:Rim);
                Value(16,y+38,i+1,1,i==0?White:Text,-1);
                Fit(48,y+38,t.name,1,i==0?White:t.hostile?Green:Text,300);
                Label(516,y+38,t.fresh?t.hostile?"HOSTILE":"FRIEND":"OLD FIX",0,!t.fresh?Dim:t.hostile?Fire:Green,1);
                Value(16,y+9,Round((t.bearing+360)%360)%360,1,Green,-1,3,0,false,true);
                float d=Range(r,t.range);
                Pair_(208,y+9,d<100?Round(d*10):Round(d),RangeUnit(r),d<100?1:0,92);
                Pair_(352,y+9,Round(Height_(r,t.height)),HeightUnit(r),0,92);
                Pair_(516,y+9,Round(Speed(r,t.speed)),SpeedUnit(r),0,72);
            }
            if(r.targetTotal>shown){Value(16,304,r.targetTotal-shown,1,Green,-1);Label(80,304,"MORE",1,Text,-1);}
            // Selected weapon.
            Cell(4,190,Width-8,104,"WEAPON",Text,Rim);
            Key(388,200,60,84,"<",null,r.stationCount>1?0:-1,Touch.WeaponPrev);Key(454,200,60,84,">",null,r.stationCount>1?0:-1,Touch.WeaponNext);
            bool any=false;
            for(int i=0;i<r.stationCount;i++)
            {
                ref var s=ref r.stations[i];
                if(!s.active)continue;
                any=true;
                Fit(14,236,s.name,2,Green,364);
                Value(14,202,s.left,2,s.left==0?Fire:Green,-1);
                if(s.range>0)
                {
                    float d=Range(r,s.range);
                    bool within=r.targetCount>0 && r.targets[0].range<=s.range;
                    Label(110,204,within?"IN RANGE":"MAX",1,within?White:Text,-1);Pair_(378,204,Round(d),RangeUnit(r),0,70);
                }
            }
            if(!any)Label(14,220,"NONE",2,Dim,-1);
            Cell(4,84,256,100,"COUNTER",Text,Rim);
            Fit(14,96,r.counter,2,Green,160);ValueFit(250,94,r.counterLeft,3,r.counterLeft>0?Green:Fire,74,1);
            Cell(268,84,256,100,"MISSILES",r.missiles>0?Fire:Text,r.missiles>0?Fire:Rim);
            if(r.missiles>0){Value(278,92,r.missiles,4,Fire,-1);if(r.threats>0)Pair_(514,96,Round(Range(r,r.threatRange[0])*10),RangeUnit(r),1,90);}
            else Label(278,98,"NONE",2,Dim,-1);
            Head("TGT",r);
            Tabs(Touch.Tgt);
        }
        /// <summary>Number with its unit behind it, right edge at x.</summary>
        void Pair_(int x,int y,int number,string unit,int decimals,int width)
        {
            Label(x,y,unit,1,Text,1);
            ValueFit(x-Measure(unit.AsSpan(),1)-7,y,number,1,Green,width,1,1+decimals,decimals);
        }

        // The camera picture is laid into this window on the graphics card, see VideoDisplay.Compose. Every box of Reticle then
        // comes back from the page, so the marks stay sharp and always have the same colour.
        internal const int ViewX=8,ViewY=246,ViewW=464,ViewH=416;
        internal static readonly int[] Reticle=
        {
            // x, y, w, h inside the window: open cross, four corners. Each box is a green line with a black edge.
            170,206,44,4, 250,206,44,4, 230,146,4,44, 230,226,4,44,
            40,46,36,4, 40,46,4,36, 388,46,36,4, 420,46,4,36,
            40,366,36,4, 40,334,4,36, 388,366,36,4, 420,334,4,36,
        };
        internal const float WideField=36f;                  // degrees of the own camera at its wide setting: MAG 1.0
        static readonly string[] Feeds={"EO OFF","EO TURRET","EO TARGET","EO LANDING"};
        /// <summary>Camera page: scales and data around the picture.</summary>
        internal void Sensor(Readings r)
        {
            Clear(Ink);
            Frame(ViewX-2,ViewY-2,ViewW+4,ViewH+4,2,Edge);
            if(r.feed==0)Label(ViewX+ViewW/2,ViewY+ViewH/2-60,"NO PICTURE",2,Dim);
            else
            {
                for(int i=0;i<Reticle.Length;i+=4)Box(ViewX+Reticle[i],ViewY+Reticle[i+1],Reticle[i+2],Reticle[i+3],Ink);
                for(int i=0;i<Reticle.Length;i+=4)
                {
                    bool flat=Reticle[i+2]>Reticle[i+3];
                    Box(ViewX+Reticle[i]+(flat?0:1),ViewY+Reticle[i+1]+(flat?1:0),Reticle[i+2]-(flat?0:2),Reticle[i+3]-(flat?2:0),Green);
                }
            }
            // Azimuth above the picture, 90 degrees to each side, elevation on the right from +30 to -90.
            int ax=ViewX+ViewW/2,ay=ViewY+ViewH+6;
            for(int a=-90;a<=90;a+=15)Box(ax+a*230/90-1,ay,2,a%45==0?16:9,a==0?White:Text);
            if(r.feed>0)Arrow(ax+Clamp(r.lookSide,-90,90)*230/90,ay+6,180,8,15,White);
            int ex=ViewX+ViewW+8;
            float per=(ViewH-20)/120f;
            for(int e=-90;e<=30;e+=15)
            {
                int y=ViewY+10+Round((e+90)*per);
                Box(ex,y-1,e%30==0?12:7,2,e==0?White:Text);
                if(e%30==0)Value(Width-6,y-9,Math.Abs(e),0,e==0?White:Text,1);
            }
            if(r.feed>0)Arrow(ex+1,ViewY+10+(Clamp(r.lookUp,-90,30)+90)*per,270,8,13,White);

            bool target=r.targetCount>0;
            ref var t=ref r.targets[0];
            if(target)Fit(10,212,t.name,1,White,330);else Label(10,212,"NO TARGET",1,Dim,-1);
            Label(Width-8,212,r.lased?"LASER":r.feed==0?"OFF":r.infrared?"IR":"TV",1,r.lased?White:Text,1);
            void Data(int col,int row,string label,int number,bool on,int places=1,int decimals=0,bool signed=false,bool degrees=false)
            {
                int x=4+col*131,y=145-63*row;
                Frame(x,y,127,59,2,Rim);Label(x+7,y+35,label,0,Text,-1);
                if(on)ValueFit(x+120,y+5,number,2,Green,112,1,places,decimals,signed,degrees);else Label(x+120,y+5,"---",2,Dim,1);
            }
            float d=Range(r,target?t.range:0);
            Data(0,0,r.imperial?"RNG NM":"RNG KM",d<100?Round(d*10):Round(d),target,d<100?2:1,d<100?1:0);
            Data(1,0,"BRG",Round(((target?t.bearing:0)+360)%360)%360,target,3,0,false,true);
            Data(2,0,r.imperial?"ALT FT":"ALT M",Round(Height_(r,target?t.height:0)),target);
            // Against the wide setting of the own camera. The landing camera has one fixed lens.
            Data(3,0,"MAG",r.feed==3?10:Round(10*WideField/MathF.Max(.1f,r.field)),r.feed>0,2,1);
            Data(0,1,r.imperial?"SPD KT":"SPD KMH",Round(Speed(r,target?t.speed:0)),target&&t.fresh);
            Data(1,1,"HDG",Round(target?t.heading:0)%360,target&&t.fresh,3,0,false,true);
            Data(2,1,"CLOSURE",Round(Speed(r,target?t.closure:0)),target,1,0,true);
            {
                bool hot=hover==Touch.Zoom;
                const int x=397,y=82;
                if(r.feed==2)
                {
                    Frame(x,y,127,59,2,Rim);Label(x+63,y+19,"AUTO FOV",0,Dim);
                }
                else
                {
                    if(hot)Box(x,y,127,59,White);else Frame(x,y,127,59,2,Edge);
                    Label(x+7,y+35,"FOV",0,hot?Ink:Text,-1);Label(x+120,y+5,r.narrow?"NARR":"WIDE",1,hot?Ink:Green,1);
                    Touchable(x,y,127,59,Touch.Zoom);
                }
            }
            Head(Feeds[r.feed],r);
            Tabs(Touch.Cam);
        }
    }
}
