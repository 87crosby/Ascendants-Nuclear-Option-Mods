using System;
using UnityEngine;

namespace MH47
{
    internal sealed partial class InstrumentPanel
    {
        // Aircraft drawing of the stores page: nose tip on SmsTop, SmsK pixels per metre.
        const int SmsTop=656;const float SmsK=17.6f;
        // Drawn size of the round of each set, pixels. 0 = not known yet.
        readonly float[] roundLength=new float[Readings.Racks],roundWidth=new float[Readings.Racks];
        /// <summary>Main thread, between two pages. The game lists length and mass of a round, but no body: its diameter is that of a cylinder
        /// of 1800 kg per cubic metre, drawn a quarter wider than to scale.</summary>
        internal void StoreShape(int set,float length,float mass)
        {
            bool known=length>.5f && mass>1;
            roundLength[set]=known?length*SmsK:0;
            roundWidth[set]=known?Clamp(MathF.Sqrt(mass/(1414f*length))*SmsK*1.25f,4,12):0;
        }
        const int BoxW=178,BoxH=50,BoxStep=54,BoxTop=644,BoxRows=6;
        /// <summary>Stores: guns, cabin, hooks and stub pylons on the outline of the aircraft at the places of their stations, weights, and the weapon list.
        /// A box stands on the side of its station; those on the centre line go to the side with fewer boxes. From the nose to the tail.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            const int cx=264;
            Airplane(r,cx,SmsTop,SmsK,false,Ink,Dim,false);
            if(r.ramp>.02f){float y=SmsTop-15.6f*SmsK,l=20*Clamp(r.ramp,0,1);Stroke(cx-9,y,cx-9,y-l,2,White);Stroke(cx+9,y,cx+9,y-l,2,White);Stroke(cx-9,y-l,cx+9,y-l,2,White);}
            Span<int> used=stackalloc int[2];
            // Side stations first, both halves of a pair at once, then what stands on the centre line.
            for(int pass=0;pass<2;pass++)
                for(int n=0;n<r.rackCount;n++)
                {
                    int i=Next(r,n);
                    ref var k=ref r.racks[i];
                    bool pair=k.twin,middle=!pair && MathF.Abs(k.x)<.6f;
                    if(middle!=(pass==1))continue;
                    if(middle && k.full==0 && !k.gone && k.name!=null && k.hook==0)continue;       // an empty floor needs no box
                    for(int side=0;side<(pair?2:1);side++)
                    {
                        int column=pair?side:middle?used[0]<=used[1]?0:1:k.x<0?0:1;
                        if(used[column]>=BoxRows)continue;
                        Rack_(r,i,pair,side,column,used[column]++);
                    }
                }
            if(used[1]<BoxRows)
            {
                int y=BoxTop-(BoxRows-1)*BoxStep;
                Cell(Width-4-BoxW,y,BoxW,BoxH,"GROSS",Text,r.mass>r.massMax?Fire:Rim);
                ValueFit(Width-11,y+6,Round(Load(r,r.mass)*10),2,r.mass>r.massMax?Fire:Green,84,1,2,1);
            }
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
                if(s.range>0)ValueFit(386,y+7,Round(Range(r,s.range)),1,c,64,1);
                ValueFit(448,y+7,s.left,1,hot?Ink:s.left==0?Dim:Green,54,1);Label(457,y+7,"/",1,c);ValueFit(518,y+7,s.full,1,c,52,1);
                Touchable(4,y,Width-8,step-2,touch);
            }
            Head("SMS",r);
            Tabs(3);
        }
        /// <summary>Set number n from nose to tail.</summary>
        static int Next(Readings r,int n)
        {
            for(int i=0;i<r.rackCount;i++)
            {
                int before=0;
                for(int j=0;j<r.rackCount;j++)if(r.racks[j].s<r.racks[i].s || r.racks[j].s==r.racks[i].s && j<i)before++;
                if(before==n)return i;
            }
            return n;                                               // a place that is not a number: any order will do
        }
        void Rack_(Readings r,int i,bool pair,int side,int column,int row)
        {
            ref var k=ref r.racks[i];
            const int cx=264;
            int x=column==0?4:Width-4-BoxW,y=BoxTop-row*BoxStep,d=pair?side*2-1:k.x<0?-1:1;
            int left=!pair?k.left:side==0?k.port:k.left-k.port,full=!pair?k.full:side==0?k.portFull:k.full-k.portFull;
            bool gone=k.gone||pair&&(side==0?k.portGone:k.starGone),none=full==0;
            float u=cx+(pair?d*MathF.Abs(k.x):k.x)*SmsK,v=SmsTop-k.s*SmsK;
            var line=gone?Fire:k.active&&left>0?White:Rim;
            Stroke(column==0?x+BoxW:x,y+BoxH/2,u,v,1.5f,line);
            if(!none && !gone || k.hook>0)Load_(i,u,v,d,left,k.active,k.hook,k.cargo,MathF.Abs(k.x),k.s);
            Box(x,y,BoxW,BoxH,Ink);Frame(x,y,BoxW,BoxH,2,line);
            Fit(x+8,y+27,k.name,0,Text,BoxW-(full>1?left>999?84:66:14));
            if(gone){Label(x+8,y+6,"LOST",0,Fire,-1);return;}
            if(k.hook>0)
            {
                ref var h=ref r.hooks[k.hook-1];
                if(h.state==3)Pair_(x+BoxW-7,y+5,Round(r.imperial?h.load*2.2046f:h.load),r.imperial?"LB":"KG",0,82);
                else Label(x+8,y+6,h.state==2?"DOWN":"UP",0,h.state==2?White:Dim,-1);
                return;
            }
            if(none){Label(x+8,y+6,"EMPTY",0,Dim,-1);return;}
            if(full>1||left==0)ValueFit(x+BoxW-7,y+(left>999?28:25),left,1,left==0?Dim:Green,64,1);
            Fit(x+8,y+6,k.store,0,left==0?Dim:k.active?White:Green,BoxW-14);
        }
        /// <summary>What hangs or stands at a station, drawn at its place on the outline: a hook, a round, a gun, or troops and cargo in the cabin.</summary>
        void Load_(int set,float u,float v,int d,int left,bool active,int hook,bool cargo,float x,float s)
        {
            var c=left<=0?Rim:active?White:Text;
            if(hook>0){Stroke(u,v+8,u,v-2,2.6f,Text);Arc(u,v-9,7,60,330,2.6f,Text);}
            else if(x>2)Round_(u,v-6,roundLength[set]>0?Clamp(roundLength[set],26,80):40,roundWidth[set]>0?roundWidth[set]:6,left,active);
            else if(x>.6f){Disc(u-d*4,v,5,c);Stroke(u,v,u+d*20,v+3,3.4f,c);}
            else if(s>13){Disc(u,v+5,5,c);Stroke(u,v+5,u,v-20,3.4f,c);}
            else if(cargo)for(int i=0;i<Math.Min(left,4);i++)Frame(Round(u)-15,Round(v)+44-i*34,30,28,2,c);
            else for(int i=0;i<14;i++){float a=u+(i%2==0?-11:11),b=v+36-(i/2)*11;Arc(a,b,3.4f,0,360,2,i<left?c:Rim);}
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
