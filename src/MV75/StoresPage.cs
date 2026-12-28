using System;
using UnityEngine;

namespace MV75
{
    internal sealed partial class InstrumentPanel
    {
        // Aircraft drawing of the stores page: nose tip on SmsTop, SmsK pixels per metre.
        const int SmsTop=690;const float SmsK=30f;
        // Drawn size of the round of each set, pixels. 0 = not known yet.
        readonly float[] roundLength=new float[8],roundWidth=new float[8];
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
            ("NOSE",0,0,0,1.1f),("STUB L",0,1,-1.62f,4.71f),("STUB R",1,1,1.62f,4.71f),("TUBES",Pair_L,3,1.02f,10.07f),
            ("DR GUN",Pair_L,2,1.17f,6.7f),("CABIN",1,0,0,8.2f),("HOOK",0,4,0,6.75f)
        };
        /// <summary>Stores: the seven stations of the aircraft on its outline, sling load and weights, and the weapon list.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            const int cx=264,W=182,H=62,Step=66,Top=632;
            Airplane(r,cx,SmsTop,SmsK,false,Ink,Dim,Extent.Body,false);
            // Doors: the leaf slides aft outside of the opening.
            for(int d=-1;d<=1;d+=2)
            {
                float open=r.doors[d<0?0:1],x=cx+d*1.22f*SmsK,from=5.63f+1.7f*Clamp(open,0,1);
                Stroke(x-d*5,SmsTop-5.63f*SmsK,x-d*5,SmsTop-7.74f*SmsK,1.6f,open>.02f?White:Rim);
                if(open>=0)Stroke(x+d*3,SmsTop-from*SmsK,x+d*3,SmsTop-(from+2.11f)*SmsK,3.4f,open>.02f?White:Edge);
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
                    if(!none && !gone)Load_(i,u,v,d,left,k.active);
                    Box(x,y,W,H,Ink);Frame(x,y,W,H,2,line);
                    // "HOOK" keeps its place for the state of the sling.
                    Label(x+8,y+36,p.name,1,Text,-1);
                    if(gone){Label(x+8,y+9,"LOST",1,Fire,-1);continue;}
                    if(i==6 && r.hook>0)
                    {
                        Label(x+W-7,y+37,r.hook==3?"LOAD":r.hook==2?"DOWN":"UP",0,r.hook==1?Dim:White,1);
                        if(r.hook==3)Pair_(x+W-7,y+8,Round(r.imperial?r.hookLoad*2.2046f:r.hookLoad),r.imperial?"LB":"KG",0,82);
                        else if(r.hook==2)Pair_(x+W-7,y+8,Round(Height_(r,r.hookLine)),HeightUnit(r),0,82);
                        else Label(x+8,y+9,"SLING",1,Dim,-1);
                        continue;
                    }
                    if(none){Label(x+8,y+9,"EMPTY",0,Dim,-1);continue;}
                    if(full>1||left==0)ValueFit(x+W-7,y+34,left,1,left==0?Dim:Green,46,1);
                    Fit(x+8,y+9,k.store,0,left==0?Dim:k.active?White:Green,W-14);
                }
            }
            Cell(Width-4-W,Top-4*Step,W,H,"GROSS",Text,r.mass>r.massMax?Fire:Rim);
            ValueFit(Width-11,Top-4*Step+6,Round(Load(r,r.mass)*10),2,r.mass>r.massMax?Fire:Green,150,1,2,1);
            // Weapon list, touch selects.
            Box(0,360,Width,2,Edge);
            Label(38,328,"WEAPON",1,Text,-1);Label(392,328,RangeUnit(r),1,Text,1);Label(516,328,"ROUNDS",1,Text,1);
            if(r.stationCount==0)Label(264,208,"NO WEAPONS LOADED",2,Dim);
            const int rows=6,step=40;
            // More stations than rows: the list follows the selected one.
            int first=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active)first=Math.Max(0,Math.Min(i-2,r.stationCount-rows));
            for(int i=first;i<Math.Min(first+rows,r.stationCount);i++)
            {
                ref var s=ref r.stations[i];
                int y=284-(i-first)*step;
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
            Tabs(3);
        }
        /// <summary>What hangs or stands at a station, drawn at its place on the outline.</summary>
        void Load_(int set,float u,float v,int d,int left,bool active)
        {
            var c=left<=0?Rim:active?White:Text;
            switch(set)
            {
                case 0:Arc(u,v,9,0,360,2.6f,c);Stroke(u,v,u,v+30,3.4f,c);break;
                case 1:case 2:Round_(u,v-6,roundLength[set]>0?Clamp(roundLength[set],34,120):54,roundWidth[set]>0?roundWidth[set]:6,left,active);break;
                case 3:for(int i=0;i<2;i++)Stroke(u-d*(6+i*7),v-12,u-d*(6+i*7),v+14,3.4f,i<left?c:Rim);break;
                case 4:Disc(u-d*4,v,5,c);Stroke(u,v,u+d*20,v+4,3.4f,c);break;
                case 5:for(int i=0;i<14;i++){float x=u+(i%2==0?-11:11),y=v+36-(i/2)*11;Arc(x,y,3.4f,0,360,2,i<left?c:Rim);}break;
                case 6:Stroke(u,v+8,u,v-2,2.6f,c);Arc(u,v-9,7,60,330,2.6f,c);break;
            }
        }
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
            Tabs(5);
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
            if(r.feed>0)Arrow(ax+Clamp(r.lookSide,-90,90)*230/90,ay+4,180,8,15,White);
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
            Tabs(4);
        }
    }
}
