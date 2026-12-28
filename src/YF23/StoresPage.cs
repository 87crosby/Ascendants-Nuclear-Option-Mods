using System;
using UnityEngine;

namespace YF23
{
    internal sealed partial class InstrumentPanel
    {
        // Aircraft drawing of the stores page: nose tip on SmsTop, SmsK pixels per metre. The bays keep their true length and are drawn
        // about four times too wide, the pylons stand further out, so that every single round can be seen from the seat.
        const int SmsTop=690,SmsW=146;const float SmsK=16f;
        static readonly int[] BayHalf={32,54,54},Column={0,16,13,38,68,92,0};         // pixels from the centre line: half width of the bays, columns by Readings.Place
        static readonly float[] ColumnS={6.5f,6.53f,10.27f,10.27f,11.6f,12.0f,0};
        // Drawn size of the round of each set, pixels. 0 = not known yet.
        readonly float[] roundLength=new float[12],roundWidth=new float[12];
        /// <summary>Main thread, between two pages. The game lists length and mass of a round, but no body: its diameter is that of a cylinder
        /// of 1800 kg per cubic metre, drawn twice as wide as to scale.</summary>
        internal void StoreShape(int set,float length,float mass)
        {
            bool known=length>.5f && mass>1;
            roundLength[set]=known?length*SmsK:0;
            roundWidth[set]=known?Clamp(MathF.Sqrt(mass/(1414f*length))*SmsK*2f,5,14):0;
        }
        /// <summary>Stores: the aircraft from above with the front bay, the main bay and four wing stations, each round in its place, and the weapon list.</summary>
        internal void Stores(Readings r)
        {
            Clear(Ink);
            const int cx=264,W=SmsW,right=Width_-4-W;
            Airplane(r,cx,SmsTop,SmsK,false,Ink,Edge);
            Bay(r,0,cx);Bay(r,1,cx);
            // Master arm: the interlock of the game, gear and ground.
            var arm=r.arm==2?White:r.arm==1?Text:Dim;
            Frame(4,648,W,44,2,r.arm==2?White:Rim);Label(14,660,"ARM",1,Text,-1);Label(W-4,660,r.arm==2?"HOT":r.arm==1?"SAFE":"---",1,arm,1);
            int front=0,main=0;
            for(int side=0;side<2;side++)
            {
                int x=side==0?4:right;
                front=Frame_(x,580,64,"FWD",r.doors[0]);main=Frame_(x,480,96,"MAIN",r.doors[1+side]);
            }
            for(int i=0;i<r.rackCount;i++)
            {
                ref var k=ref r.racks[i];
                if(k.place==Readings.Place.Gun)
                {
                    var tone=k.gone?Fire:k.active?White:Rim;
                    Frame(right,648,W,44,2,tone);Label(right+10,660,"GUN",1,Text,-1);
                    if(k.gone)Label(right+W-8,660,"LOST",1,Fire,1);
                    else ValueFit(right+W-8,658,k.left,2,k.left==0?Dim:Green,72,1);
                    // The gun lies in the right shoulder.
                    Stroke(cx+13,SmsTop-5.5f*SmsK,cx+13,SmsTop-7.6f*SmsK,4,k.gone?Fire:k.active?White:k.left>0?Green:Dim);
                    continue;
                }
                bool inside=k.place==Readings.Place.Front||k.place==Readings.Place.Ground||k.place==Readings.Place.Air,pylon=k.place==Readings.Place.Inner||k.place==Readings.Place.Outer;
                if(!inside && !pylon)continue;
                int bay=k.place==Readings.Place.Front?0:1;float s=SmsTop-ColumnS[(int)k.place]*SmsK;
                for(int side=0;side<2;side++)
                {
                    int d=side*2-1,x=side==0?4:right,left=side==0?k.port:k.left-k.port,full=side==0?k.portFull:k.full-k.portFull;
                    bool gone=side==0?k.portGone:k.starGone;
                    float at=cx+d*Column[(int)k.place],len=roundLength[i]>0?Clamp(roundLength[i],26,pylon?74:bay==0?42:62):bay==0&&inside?40:56,wide=roundWidth[i]>0?roundWidth[i]:7;
                    if(pylon)
                    {
                        int y=k.place==Readings.Place.Inner?420:360,h=56;
                        var line=gone?Fire:k.active&&left>0?White:Rim;
                        Stroke(side==0?x+W:x,y+h/2,at,s-20,1.6f,line);
                        Box(x,y,W,h,Ink);Frame(x,y,W,h,2,line);
                        Label(x+9,y+29,k.place==Readings.Place.Inner?"INNER":"OUTER",1,Text,-1);
                        if(gone){Label(x+9,y+7,"LOST",0,Fire,-1);continue;}
                        if(full==0){Label(x+9,y+7,"EMPTY",0,Dim,-1);continue;}
                        ValueFit(x+W-8,y+29,left,1,left==0?Dim:Green,46,1);
                        Short(x+9,y+7,k.store,left==0?Dim:k.active?White:Green,W-16);
                        Round_(at,s,len,Math.Min(10,wide),left,k.active);
                        continue;
                    }
                    if(gone || r.doors[bay==0?0:1+side]<0 || full==0)continue;
                    Round_(at,s,len,Math.Min(bay==0?8:k.place==Readings.Place.Ground?14:9,wide),left,k.active,4);
                    int row=bay==0?front:k.place==Readings.Place.Air?main:main-28;
                    ValueFit(x+W-8,row,left,1,left==0?Dim:Green,34,1);
                    Short(x+9,row+2,k.store,left==0?Dim:k.active?White:Green,W-(left>99?63:left>9?50:35));
                }
            }
            // Weapon list, touch selects.
            Box(0,352,Width,2,Edge);
            Label(38,322,"WEAPON",1,Text,-1);Label(392,322,RangeUnit(r),1,Text,1);Label(516,322,"ROUNDS",1,Text,1);
            if(r.stationCount==0)Label(264,208,"NO STORES LOADED",2,Dim);
            const int rows=6,step=39;
            // More stations than rows: the list follows the selected one.
            int from=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active)from=Math.Max(0,Math.Min(i-2,r.stationCount-rows));
            for(int i=from;i<Math.Min(from+rows,r.stationCount);i++)
            {
                ref var s=ref r.stations[i];
                int y=276-(i-from)*step;
                var touch=Touch.Station0+i;
                bool hot=touch==hover;
                if(hot)Box(4,y,Width-8,step-3,White);else Frame(4,y,Width-8,step-3,2,s.active?White:Rim);
                var c=hot?Ink:s.left==0?Dim:s.active?White:Green;
                if(s.active)Arrow(26,y+18,90,8,13,c);
                Fit(38,y+7,s.name,1,c,284);
                if(s.range>0)ValueFit(392,y+7,Round(Range(r,s.range)),1,c,64,1);
                ValueFit(452,y+7,s.left,1,hot?Ink:s.left==0?Dim:Green,54,1);Label(462,y+7,"/",1,c);ValueFit(518,y+7,s.full,1,c,48,1);
                Touchable(4,y,Width-8,step-3,touch);
            }
            Head("SMS",r);
            Tabs(2);
        }
        const int Width_=TallW;
        /// <summary>Data box of one bay with the state of its doors. Returns the row of its first store.</summary>
        int Frame_(int x,int y,int h,string name,float open)
        {
            bool lost=open<0;
            Box(x,y,SmsW,h,Ink);Frame(x,y,SmsW,h,2,lost?Fire:open>.02f?White:Rim);
            Label(x+9,y+h-29,name,1,Text,-1);
            string state=Door(open,out var tone);
            Label(x+SmsW-8,y+h-27,state,0,tone.r==Green.r?Dim:tone,1);
            return y+h-58;
        }
        /// <summary>Store name in the smallest cut. A long single word loses its vowels from the end, as on real stores pages: STRMBRKR.</summary>
        void Short(int x,int y,string text,Color32 c,int width)
        {
            if(text==null)return;
            Span<char> s=stackalloc char[Math.Min(text.Length,24)];
            int n=0;
            for(int i=0;i<s.Length && !(text[i]==' ' && n>=5);i++)s[n++]=char.ToUpperInvariant(text[i]);
            for(int i=n-1;i>0 && Measure(s.Slice(0,n),0)>width;i--)
            {
                if("AEIOU".IndexOf(s[i])<0)continue;
                s.Slice(i+1,n-i-1).CopyTo(s.Slice(i));n--;
            }
            while(n>1 && Measure(s.Slice(0,n),0)>width)n--;
            Type(x,y,s.Slice(0,n),0,c,-1,1);
        }
        /// <summary>Bay from above: leaves shut over the stores, or swung out to both sides. bay 0 front, 1 main with two halves of its own.</summary>
        void Bay(Readings r,int bay,int cx)
        {
            int half=BayHalf[bay];
            float y0=SmsTop-(bay==0?7.98f:12.42f)*SmsK,y1=SmsTop-(bay==0?5.08f:8.10f)*SmsK;
            Box(cx-half,Round(y0),2*half,Round(y1-y0),Ink);
            for(int side=0;side<2;side++)
            {
                int d=side*2-1;float open=r.doors[bay==0?0:1+side],b=cx+d*half;
                bool lost=open<0;var c=lost?Fire:open>.02f?White:Edge;
                Stroke(cx,y0,b,y0,2,c);Stroke(cx,y1,b,y1,2,c);Stroke(b,y0,b,y1,2,c);
                if(bay==1)Stroke(cx,y0,cx,y1,1.4f,Rim);
                if(lost){Stroke(cx,y0,b,y1,2,c);Stroke(cx,y1,b,y0,2,c);continue;}
                if(open>.02f){float o=3+5*Clamp(open,0,1);Stroke(b+d*o,y0+3,b+d*o,y1-3,3.4f,White);}
            }
        }
        /// <summary>One round from above, centre at x,y. Full = outline, selected = filled, spent = dim.</summary>
        void Round_(float x,float y,float len,float w,int left,bool active,float fin=5)
        {
            float a=len*.5f,b=w*.5f,f=b+fin;
            void Shape(float y,float g)
            {
                Point(x,y+a+g);Point(x+b+g,y+a-w*1.4f);Point(x+b+g,y-a+12);Point(x+f+g,y-a+4);Point(x+f+g,y-a-g);Point(x-f-g,y-a-g);Point(x-f-g,y-a+4);Point(x-b-g,y-a+12);Point(x-b-g,y+a-w*1.4f);
            }
            if(left<=0){Dashes(x,y+a,x,y-a,1.6f,5,4,Dim);return;}
            var tone=active?White:Text;
            if(left>1){Shape(y+8,0);Fill(tone);Shape(y,1.6f);Fill(Ink);Shape(y-1,0);Fill(tone);return;}      // more than one round: a second one looks out ahead
            Shape(y,0);Fill(tone);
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
            Tabs(3);
        }
        /// <summary>Number with its unit behind it, right edge at x.</summary>
        void Pair_(int x,int y,int number,string unit,int decimals,int width)
        {
            Label(x,y,unit,1,Text,1);
            ValueFit(x-Measure(unit.AsSpan(),1)-7,y,number,1,Green,width,1,1+decimals,decimals);
        }
    }
}
