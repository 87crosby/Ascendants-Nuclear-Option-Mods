using System;
using UnityEngine;

namespace B1B
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;

        /// <summary>Tank by tank fuel with the centre of gravity against the limits of the present sweep.</summary>
        internal void Fuel(Readings r)
        {
            Clear(Ink);
            const int cx=360,top=902;const float k=15.2f;
            Airplane(r,cx,top,k,r.wing,false,Ink,Grey);
            // Cells sit where the tanks sit in the airframe; the wing cells travel with the wings.
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                if(!TankBox(t.name,r.wing,out int x,out int y,out int w,out int h))continue;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x-2,y-2,w+4,h+4,Ink);
                Box(x,y,w,Round(h*Clamp(level,0,1)),Mix(c,Ink,170));
                Frame(x,y,w,h,2,c);
                if(t.gone)Label(x+w/2,y+h/2-9,"X",0,Fire);
                else ValueFit(x+w/2,y+h/2-10,Round(t.level*.01f),0,Green,w-4,0,2,1);
            }
            var tone=FuelTone(r.fuel);
            Frame(8,740,204,164,2,Rim);
            Label(20,874,"TOTAL",0,Text,-1);Label(200,874,"T",0,Dim,1);
            ValueFit(200,812,Round(r.fuelKg*.01f),6,tone,184,1,2,1);
            Meter(20,784,180,14,r.fuel,tone);
            for(int j=1;j<10;j++)Box(20+j*18,784,2,14,Ink);
            Value(166,752,Round(r.fuel*100),1,tone,1);Label(170,752,"%",1,tone,-1);
            Plate(8,628,204,104,Card,Rim);
            Label(20,702,"KG/MIN",0,Text,-1);ValueFit(200,646,Round(r.flow*60),4,Green,180,1);
            const int X=508;
            Plate(X,800,204,104,Card,Rim);
            Label(X+12,874,"GROSS T",0,Text,-1);ValueFit(X+192,818,Round(r.mass*.01f),4,r.mass>216400?Fire:Green,180,1,2,1);
            Plate(X,688,204,104,Card,Rim);
            Label(X+12,762,"ENDURANCE",0,Text,-1);
            if(r.endurance<=0||r.endurance>5999)Label(X+192,706,"--:--",4,Dim,1);
            else
            {
                int m=Round(r.endurance);
                Value(X+192,706,m%60,4,Green,1,2);Label(X+128,710,":",4,Green);Value(X+112,706,m/60,4,Green,1);
            }
            if(r.leak){Plate(X,628,204,52,Ink,Fire);Label(X+102,644,"FUEL LEAK",1,Fire);}
            Balance(r,24,76,672,150);
            Head("FUEL  CG",r);
            Tabs(TallTabs,3,Touch.Pfd);
        }

        /// <summary>CG scale in % MAC. The green band is the allowed range at the present wing angle.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Plate(x-8,y,w+16,h,Card,Rim);
            float lo=-20,hi=80;
            int X(float v)=>x+20+Round((Clamp(v,lo,hi)-lo)/(hi-lo)*(w-40));
            bool ok=r.cgMac>=r.cgFore && r.cgMac<=r.cgAft;
            var tone=ok?Green:Fire;
            Label(x+10,y+h-30,"CG  % MAC",0,Text,-1);
            Value(x+w/2+20,y+h-38,Round(r.cgMac*10),3,tone,1,2,1);
            Label(x+w-160,y+h-30,"WING",0,Dim,-1);Value(x+w-10,y+h-34,Round(r.wing),1,Green,1,1,0,false,true);
            int bar=y+44;
            Box(x+20,bar,w-40,18,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,bar,Math.Max(2,b-a),18,Mix(Green,Ink,120));Box(a-1,bar-6,3,30,Green);Box(b-1,bar-6,3,30,Green);
            for(int v=-20;v<=80;v+=10){Box(X(v)-1,bar-6,2,6,Dim);if(v%20==0)Value(X(v),bar-32,v,0,Dim);}
            Arrow(X(r.cgMac),bar+12,180,13,26,tone);
        }

        /// <summary>Tank box on the fuel page. The page test checks that no two of them touch at any wing angle.</summary>
        internal static bool TankBox(string part,float wing,out int x,out int y,out int w,out int h)
        {
            x=y=0;
            if(!Cell(part,out float u,out float s,out w,out h,out bool swept))return false;
            if(swept)
            {
                float turn=(wing-15f)*Rad,ca=MathF.Cos(turn),sa=MathF.Sin(turn),a=MathF.Abs(u)-PivotX,b=s-PivotS;
                s=PivotS+a*sa+b*ca;u=MathF.Sign(u)*(PivotX+a*ca-b*sa);
            }
            x=Round(360+u*15.2f)-w/2;y=Round(902-s*15.2f)-h/2;
            return true;
        }

        /// <summary>Cell centre in metres (x right, s aft of the nose tip) and its size on the page.</summary>
        static bool Cell(string part,out float x,out float s,out int w,out int h,out bool swept)
        {
            x=0;swept=false;w=56;h=64;s=0;
            switch(part)
            {
                case "fuselage_F":s=16.6f;h=100;return true;
                case "B1B":s=22.9f;h=64;return true;
                case "fuselage_R":s=31.8f;h=100;return true;
                case "tail":s=38;w=46;h=40;return true;
                case "wingRoot_L":x=-4f;s=20.7f;w=52;h=60;return true;     // the glove tank lies ahead of the pivot
                case "wingRoot_R":x=4f;s=20.7f;w=52;h=60;return true;
                case "gearbay_L":x=-1.9f;s=26.9f;w=44;h=40;return true;
                case "gearbay_R":x=1.9f;s=26.9f;w=44;h=40;return true;
                case "wing1_L":x=-9.2f;s=25;h=36;swept=true;return true;
                case "wing1_R":x=9.2f;s=25;h=36;swept=true;return true;
                case "wing2_L":x=-14.4f;s=26.6f;h=36;swept=true;return true;
                case "wing2_R":x=14.4f;s=26.6f;h=36;swept=true;return true;
            }
            return false;
        }

        /// <summary>Wing position display: the aircraft with the wings at the measured angle, the command as a ghost line.</summary>
        internal void Wing(Readings r)
        {
            Clear(Ink);
            const int cx=360,top=902;const float k=14.2f;
            // Range arcs of the leading edge, both sides.
            for(int side=-1;side<=1;side+=2)
            {
                float px=cx+side*PivotX*k,py=top-PivotS*k;
                float a0=side>0?90+15:270-67.5f,a1=side>0?90+67.5f:270-15;
                Arc(px,py,238,a0,a1,3,Edge);
                foreach(float mark in SweepMarks)Radial(px,py,side>0?90+mark:270-mark,232,mark==15||mark>60?256:248,3,Dim);
                float cmd=side>0?90+r.wingCommand:270-r.wingCommand,act=side>0?90+r.wing:270-r.wing;
                Radial(px,py,cmd,70,262,2.4f,Green);
                Arrow(px+240*MathF.Sin(act*Rad),py+240*MathF.Cos(act*Rad),act+180,11,-20,r.wingLost?Fire:White);
            }
            Airplane(r,cx,top,k,r.wing,false,Ink,White);
            Plate(8,790,176,112,Card,Rim);Label(20,872,"ACTUAL",0,Text,-1);
            ValueFit(174,808,Round(r.wing*10),5,r.wingLost?Fire:Green,158,1,2,1,false,true);
            Plate(536,790,176,112,Card,Rim);Label(548,872,"COMMAND",0,Text,-1);
            ValueFit(702,808,Round(r.wingCommand*10),5,Text,158,1,2,1,false,true);
            bool moving=MathF.Abs(r.wing-r.wingCommand)>.6f;
            string state=r.wingLost?"WING LOST":moving?"MOVING":r.wingHeld?"HELD":r.wingAuto?"AUTO":"MANUAL";
            // Lower block: speed against the schedule, keys, surfaces.
            Plate(8,196,Width-16,68,Card,Rim);
            Label(22,220,"MACH",0,Text,-1);Value(174,216,Round(r.mach*100),2,Green,1,3,2);
            int x0=196,x1=480;
            Box(x0,222,x1-x0,16,Well);
            float at(float m)=>x0+Clamp(m/1.3f,0,1)*(x1-x0);
            Box((int)at(r.machFrom),222,(int)(at(r.machFull)-at(r.machFrom)),16,Edge);
            Arrow(at(r.mach),232,180,9,18,White);
            Fit(Width-24,216,state,2,r.wingLost?Fire:moving||r.wingHeld?White:Green,200,1);
            int w=(Width-16-4*8)/5;
            Key(8,68,w,56,"AUTO",null,r.wingAuto?1:0,Touch.SweepAuto);
            Key(8+(w+8),68,w,56,"FWD",null,!r.wingAuto&&r.wingCommand<15.5f?1:0,Touch.SweepFwd);
            Key(8+2*(w+8),68,w,56,"AFT",null,!r.wingAuto&&r.wingCommand>67?1:0,Touch.SweepAft);
            Key(8+3*(w+8),68,w,56,"- 5",null,0,Touch.SweepLess);
            Key(8+4*(w+8),68,w,56,"+ 5",null,0,Touch.SweepMore);
            Surface(8,"FLAPS",r.flaps);Surface(244,"SLATS",r.slats);
            Plate(480,132,232,56,Card,Rim);Label(492,150,"SPAN M",0,Text,-1);
            float t=(r.wing-15)*Rad;
            Value(700,146,Round(20*(PivotX+MathF.Max(17.152f*MathF.Cos(t)-3.032f*MathF.Sin(t),16.86f*MathF.Cos(t)-2.526f*MathF.Sin(t)))),2,Green,1,2,1);
            Head("WING SWEEP",r);
            Tabs(TallTabs,4,Touch.Pfd);
        }
        static readonly float[] SweepMarks={15,25,35,45,55,67.5f};
        void Surface(int x,string name,float v)
        {
            Plate(x,132,228,56,Card,Rim);
            Label(x+12,150,name,0,Text,-1);
            if(v<.02f)Label(x+216,148,"UP",1,Green,1);
            else{Value(x+190,148,Round(v*100),1,v>.98f?Green:White,1);Label(x+194,148,"%",1,Dim,-1);}
        }

        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Clear(Ink);
            Airplane(r,360,902,13.3f,r.wing,true,Ink,White);     // the stabilator tips end above the divider
            int y=250;
            Box(0,y+50,Width,2,Rim);
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var tone=worst>1?Fire:worst>0?Amber:Green;
            Label(16,y+10,rows>0?"FAULTS":"AIRFRAME OK",2,tone,-1);
            if(rows>0)Value(Width-16,y+10,rows+r.faultMore,2,tone,1);
            else Label(Width-16,y+10,"ALL SYSTEMS NORMAL",0,Dim,1);
            if(r.faultCount==0)
            {
                Label(16,y-34,"GEAR",0,Dim,-1);Label(140,y-34,r.gear,0,Green,-1);
                Label(16,y-70,"FUEL",0,Dim,-1);Label(140,y-70,"NO LEAK",0,Green,-1);
                Label(16,y-106,"ENGINES",0,Dim,-1);int run=0;for(int i=0;i<4;i++)if(!r.engines[i].gone&&!r.engines[i].off)run++;
                Value(140,y-106,run,0,run==4?Green:Amber,-1);Label(166,y-106,"RUNNING",0,run==4?Green:Amber,-1);
            }
            for(int i=0;i<rows;i++)
            {
                int x=i<4?16:368,v=y-32-(i%4)*37;
                Box(x,v-4,8,28,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+18,v,r.faults[i],0,Green,316);
            }
            Head("STATUS",r);
            Tabs(TallTabs,6,Touch.Pfd);
        }

        /// <summary>Landscape systems summary for the centre screen: engines, fuel, wing, gear.</summary>
        internal void Overview(Readings r)
        {
            Clear(Ink);
            int top=Height-HeadH;
            for(int i=0;i<4;i++)
            {
                var e=r.engines[i];
                int x=10+i*138,cx=x+66;
                var tone=Health(e);
                Plate(x,268,132,top-276,Card,Rim);      // names in the 26 px cut or larger: this page is read from the far seat
                Plate(x+6,top-46,34,34,tone,tone);Value(x+23,top-39,i+1,1,Ink);
                if(e.gone||e.fire||e.off)Label(x+82,top-39,e.gone?"LOST":e.fire?"FIRE":"OFF",1,e.off&&!e.gone&&!e.fire?Amber:Fire);
                else Label(x+84,top-40,e.wet>.5f?"A/B":"DRY",2,e.wet>.5f?Text:Dim);
                Arc(cx,424,48,-135,135,8,Well);
                float t=Clamp(e.total,0,1);
                if(!e.gone&&t>.005f)Arc(cx,424,48,-135,-135+270*t,8,e.wet>.5f?Green:tone);
                if(!e.gone)Radial(cx,424,-135+270*t,34,51,4,White);
                ValueFit(cx,362,Round(e.dry+e.wet),2,e.gone?Dim:Green,70);
                Label(x+10,294,"N2",2,Text,-1);ValueFit(x+124,294,Round(e.rpm*100),3,Green,66,1);
            }
            // Fuel, balance and mass below the engines.
            var tint=FuelTone(r.fuel);
            Plate(10,72,546,188,Card,Rim);
            Label(24,216,"FUEL T",2,Text,-1);ValueFit(250,206,Round(r.fuelKg*.01f),4,tint,112,1,2,1);
            Meter(24,180,226,16,r.fuel,tint);
            for(int k=1;k<10;k++)Box(24+k*226/10,180,2,16,Ink);
            Label(24,134,"KG/MIN",2,Text,-1);ValueFit(250,134,Round(r.flow*60),2,Green,96,1);
            Label(24,88,"GROSS T",2,Text,-1);ValueFit(250,88,Round(r.mass*.01f),2,Green,96,1,2,1);
            Box(272,84,2,164,Rim);
            Label(290,216,"CG % MAC",2,Text,-1);
            bool ok=r.cgMac>=r.cgFore&&r.cgMac<=r.cgAft;
            ValueFit(542,214,Round(r.cgMac*10),3,ok?Green:Fire,100,1,2,1);
            int X(float v)=>290+Round((Clamp(v,-20,80)+20)/100*252);
            Box(290,182,252,14,Well);Box(X(r.cgFore),182,X(r.cgAft)-X(r.cgFore),14,Mix(Green,Ink,120));
            Arrow(X(r.cgMac),190,180,10,20,ok?Green:Fire);
            Label(290,134,"FLAPS",2,Text,-1);Label(542,134,r.flaps<.02f?"UP":r.flaps>.98f?"FULL":"MOVE",2,r.flaps<.02f||r.flaps>.98f?Green:White,1);
            Label(290,88,"SLATS",2,Text,-1);Label(542,88,r.slats<.02f?"UP":r.slats>.98f?"OUT":"MOVE",2,r.slats<.02f||r.slats>.98f?Green:White,1);
            // Wing and gear on the right.
            Plate(566,72,324,top-80,Card,Rim);
            Airplane(r,728,top-10,7.7f,r.wing,false,Ink,White);
            Label(580,top-42,"WING",2,Text,-1);ValueFit(580,top-90,Round(r.wing*10),3,r.wingLost?Fire:Green,110,-1,2,1,false,true);
            Label(878,top-42,r.wingHeld?"HELD":r.wingAuto?"AUTO":"MAN",2,r.wingHeld||!r.wingAuto?White:Green,1);
            ValueFit(880,top-86,Round(r.wingCommand*10),2,Text,100,1,2,1,false,true);
            var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
            Label(580,132,"GEAR",2,Text,-1);Fit(580,88,r.gear,3,gear,110);
            for(int i=0;i<3;i++)
            {
                int gx=i==0?846:i==1?822:870,gy=i==0?136:100;
                if(r.gear=="DOWN")Disc(gx,gy,11,Green);else Arc(gx,gy,9,0,360,3,gear);
            }
            Head("SYSTEMS",r);
            Tabs(WideTabs,1,Touch.Cam);
        }
    }
}
