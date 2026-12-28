using System;
using UnityEngine;

namespace F35A
{
    internal sealed partial class InstrumentPanel
    {
        // Aircraft drawing of the stores page: nose tip on SmsTop, SmsK pixels per metre.
        const int SmsTop=690;const float SmsK=21f;
        // Drawn size of the round of each set, pixels. 0 = not known yet, then the size of a bomb or a missile by the name of the set.
        readonly float[] roundLength=new float[12],roundWidth=new float[12];
        /// <summary>Main thread, between two pages. The game lists length and mass of a round, but no body: its diameter is that of a cylinder
        /// of 1800 kg per cubic metre (AAM-29 .18 m, PAB-250 .28 m, GPO-500 .32 m), drawn a quarter wider than to scale.</summary>
        internal void StoreShape(int set,float length,float mass)
        {
            bool known=length>.5f && mass>1;
            roundLength[set]=known?length*SmsK:0;
            roundWidth[set]=known?Clamp(MathF.Sqrt(mass/(1414f*length))*SmsK*1.25f,4,10):0;
        }
        /// <summary>Stores: the aircraft from above with both bays, their doors and six wing stations, and the weapon list.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            const int cx=264,W=142;
            Airplane(r,cx,SmsTop,SmsK,false,Ink,Dim);
            Doors(r,cx);
            for(int i=0,row=0;i<r.rackCount;i++)
            {
                ref var k=ref r.racks[i];
                if(IsGun(k.name))
                {
                    var tone=k.gone?Fire:k.active?White:Rim;
                    Frame(4,642,W,50,2,tone);Label(14,656,"GUN",1,Text,-1);
                    if(k.gone)Label(W-4,656,"LOST",1,Fire,1);
                    else ValueFit(W-4,653,k.left,2,k.left==0?Dim:Green,72,1);
                    // The gun lies in the left shoulder.
                    Stroke(cx-1.40f*SmsK,SmsTop-5.3f*SmsK,cx-1.40f*SmsK,SmsTop-7.6f*SmsK,4,k.gone?Fire:k.active?White:k.left>0?Green:Dim);
                    continue;
                }
                if(IsBay(k.name))
                {
                    bool ground=k.name.IndexOf("ground",StringComparison.OrdinalIgnoreCase)>=0;       // place in the bay; the round itself can be a bomb or a missile
                    float len=roundLength[i]>0?Clamp(roundLength[i],30,Math.Max(k.portFull,k.full-k.portFull)>1?70:86):ground?66:62,wide=roundWidth[i]>0?roundWidth[i]:ground?9:5;
                    for(int side=0;side<2;side++)
                    {
                        bool gone=side==0?k.portGone:k.starGone;int left=side==0?k.port:k.left-k.port,full=side==0?k.portFull:k.full-k.portFull;
                        if(full>0 && !gone)Round_(cx+(side*2-1)*(ground?1.11f:.58f)*SmsK,SmsTop-(ground?8.2f:8.0f)*SmsK,len,wide,left,k.active,3);
                    }
                    continue;
                }
                if(row>2)continue;
                float at=PylonX[row]*SmsK,s=SmsTop-PylonS[row]*SmsK;
                for(int side=0;side<2;side++)
                {
                    int d=side*2-1,x=side==0?4:Width-4-W,y=474-58*row,left=side==0?k.port:k.left-k.port,full=side==0?k.portFull:k.full-k.portFull;
                    bool gone=side==0?k.portGone:k.starGone;
                    var line=gone?Fire:k.active&&left>0?White:Rim;
                    Stroke(side==0?x+W:x,y+27,cx+d*at,s-10,1.6f,line);
                    Box(x,y,W,54,Ink);Frame(x,y,W,54,2,line);
                    Label(x+9,y+28,PylonNames[row],1,Text,-1);
                    if(gone){Label(x+9,y+6,"LOST",0,Fire,-1);continue;}
                    if(full==0){Label(x+9,y+6,"EMPTY",0,Dim,-1);continue;}
                    ValueFit(x+W-8,y+28,left,1,left==0?Dim:Green,48,1);
                    Fit(x+9,y+6,k.store,0,left==0?Dim:Green,W-16);
                    Round_(cx+d*at,s,roundLength[i]>0?Clamp(roundLength[i],30,90):58,roundWidth[i]>0?Math.Min(8,roundWidth[i]):6,left,k.active);
                }
                row++;
            }
            for(int side=0;side<2;side++)Bay(r,side,side==0?4:Width-4-W,W);
            // Weapon list, touch selects.
            Box(0,350,Width,2,Edge);
            Label(38,320,"WEAPON",1,Text,-1);Label(392,320,RangeUnit(r),1,Text,1);Label(516,320,"ROUNDS",1,Text,1);
            if(r.stationCount==0)Label(264,208,"NO STORES LOADED",2,Dim);
            const int rows=6,step=38;
            // More stations than rows: the list follows the selected one.
            int from=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active)from=Math.Max(0,Math.Min(i-2,r.stationCount-rows));
            for(int i=from;i<Math.Min(from+rows,r.stationCount);i++)
            {
                ref var s=ref r.stations[i];
                int y=276-(i-from)*step;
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
            Tabs(2);
        }
        // Metres of rulings F36 and Rig.g.cs, inner, mid, outer.
        static readonly float[] PylonX={3.10f,3.95f,4.65f},PylonS={9.55f,9.90f,10.22f};
        static readonly string[] PylonNames={"INNER","MID","OUTER"};
        // Set names of Fit.cs. Both bay sets reach into the left and the right bay.
        static bool IsBay(string set)=>set!=null && set.StartsWith("Bay",StringComparison.OrdinalIgnoreCase);
        static bool IsGun(string set)=>set!=null && set.StartsWith("Internal",StringComparison.OrdinalIgnoreCase);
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
        void Doors(Readings r,int cx)
        {
            for(int side=0;side<2;side++)
            {
                int d=side*2-1;float open=r.doors[side];
                bool lost=open<0,ajar=open>.02f;
                float a=cx+d*.34f*SmsK,b=cx+d*1.46f*SmsK,y0=SmsTop-10.4f*SmsK,y1=SmsTop-5.92f*SmsK;
                var c=lost?Fire:ajar?White:Edge;
                Stroke(a,y0,a,y1,1.8f,c);Stroke(b,y0,b,y1,1.8f,c);Stroke(a,y0,b,y0,1.8f,c);Stroke(a,y1,b,y1,1.8f,c);
                if(lost){Stroke(a,y0,b,y1,1.8f,c);Stroke(a,y1,b,y0,1.8f,c);continue;}
                if(!ajar)continue;
                float out_=2+4*Clamp(open,0,1);
                Stroke(a-d*(out_-1),y0+4,a-d*(out_-1),y1-4,2.6f,White);Stroke(b+d*out_,y0+4,b+d*out_,y1-4,2.6f,White);
            }
        }
        static readonly string[] BayNames={"L BAY","R BAY"};
        void Bay(Readings r,int bay,int x,int w)
        {
            const int y=536,h=102;
            float open=r.doors[bay];
            bool lost=open<0;
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,lost?Fire:open>.02f?White:Rim);
            Label(x+9,y+h-29,BayNames[bay],1,Text,-1);
            if(lost){Label(x+w/2,y+26,"LOST",1,Fire);return;}
            Label(x+w-8,y+h-27,open>.98f?"OPN":open>.02f?"MOV":"SHT",0,open>.02f?White:Dim,1);
            int line=0;
            for(int i=0;i<r.rackCount && line<2;i++)
            {
                ref var k=ref r.racks[i];
                int left=bay==0?k.port:k.left-k.port,full=bay==0?k.portFull:k.full-k.portFull;
                if(full==0 || !IsBay(k.name))continue;
                int at=y+42-31*line++;
                ValueFit(x+w-8,at,left,1,left==0?Dim:Green,34,1);
                Fit(x+9,at+2,k.store,0,left==0?Dim:k.active?White:Green,w-(left>9?53:37));
            }
            if(line==0)Label(x+w/2,y+26,"EMPTY",1,Dim);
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
            Tabs(4);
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
        static readonly string[] Feeds={"EOTS OFF","EOTS","EOTS TFLIR","EOTS LAND"};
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
            Tabs(3);
        }
    }
}
