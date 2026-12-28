using System;
using UnityEngine;

namespace MV75
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(Readings r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;
        // The six tanks from the left wing tip to the right one. Part names of Flight.cs.
        static readonly string[] TankOrder={"wing1_L","cabin_L","sponson_L","sponson_R","cabin_R","wing1_R"},
            TankNames_={"WNG L","CAB L","SPN L","SPN R","CAB R","WNG R"};
        /// <summary>Place of a tank in the row of the systems page, -1 for a part without a box there.</summary>
        internal static int TankPlace(string part)=>Array.IndexOf(TankOrder,part);
        internal static int TankPlaces=>TankOrder.Length;
        static string Door(float open)=>open<0?"LOST":open>.98f?"OPEN":open>.02f?"MOVE":"SHUT";
        static Color32 DoorTone(float open)=>open<0?Fire:open>.02f?White:Green;

        /// <summary>Systems: damage outline of every part with both rotors, gear, doors, fuel in six tanks, weights, faults.</summary>
        internal void Systems(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,692,19.4f,true,Ink,Text);
            Cell(4,388,196,54,"GEAR",Text,r.gear=="MOVE"?White:Rim);
            Label(190,396,r.gear,2,r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White,1);
            Cell(328,388,196,54,"DOORS",Text,r.doors[0]<0||r.doors[1]<0?Fire:Rim);
            for(int side=0;side<2;side++)
            {
                int y=side==0?417:394;
                Label(446,y,side==0?"L":"R",0,Text,1);Label(514,y,Door(r.doors[side]),0,DoorTone(r.doors[side]),1);
            }

            // Fuel.
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                int at=TankPlace(t.name);
                if(at<0)continue;
                int x=4+at*88,y=292;const int w=80,h=88;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x+2,y+2,w-4,Round((h-28)*Clamp(level,0,1)),Mix(c,Ink,175));
                Frame(x,y,w,h-24,2,c);
                Label(x+w/2,y+h-20,TankNames_[at],0,t.gone?Fire:Text);
                if(t.gone)Label(x+w/2,y+20,"LEAK",1,Fire);
                else ValueFit(x+w/2,y+20,Round(Load(r,t.level)*100),1,White,w-8,0,3,2);
            }
            var tone=FuelTone(r.fuel);
            void Data(int i,string label,int number,Color32 c,int places=1,int decimals=0)
            {
                int x=4+i*105;
                Cell(x,226,100,60,label,Text,Rim);ValueFit(x+93,230,number,2,c,86,1,places,decimals);
            }
            Data(0,r.imperial?"F KLB":"FUEL",Round(Load(r,r.fuelKg)*100),tone,3,2);
            Data(1,r.imperial?"LB/H":"KG/H",Hourly(r,r.flow),Green);
            Cell(214,226,100,60,"TIME",Text,Rim);
            if(!(r.endurance>0 && r.endurance<5999))Label(307,230,"--:--",2,Dim,1);
            else
            {
                int m=Round(r.endurance);var c=m<15?Amber:Green;
                Value(307,230,m%60,2,c,1,2);Label(262,230,":",2,c);Value(252,230,m/60,2,c,1);
            }
            Data(3,"GROSS",Round(Load(r,r.mass)*10),r.mass>r.massMax?Fire:Green,2,1);
            Data(4,"CG %",Round(r.cg*10),r.cg<r.cgFore||r.cg>r.cgAft?Amber:Green,2,1);

            // Faults.
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var level_=worst>1?Fire:worst>0?Amber:Green;
            Label(10,198,rows>0?"FAULTS":"NO FAULTS",1,level_,-1);
            if(rows>0)Value(Width-10,198,rows+r.faultMore,1,level_,1);
            else{Label(10,164,"ALL PARTS ATTACHED",1,Text,-1);Label(10,134,"TANKS TIGHT",1,Text,-1);Label(10,104,"DRIVE SYSTEM NORMAL",1,Text,-1);}
            for(int i=0;i<rows;i++)
            {
                int x=i<4?10:268,v=168-(i%4)*28;
                Box(x,v-1,6,24,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+14,v,r.faults[i],1,r.faultLevel[i]>1?Fire:Amber,236);
            }
            Head("SYS",r);
            Tabs(7);
        }

        /// <summary>Scale of the centre of gravity in % of the wing chord. The band is the allowed range at the weight of now.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Cell(x,y,w,h,"CG %",Text,Rim);
            const float lo=20,hi=70;
            int X(float v)=>x+14+Round((Clamp(v,lo,hi)-lo)/(hi-lo)*(w-28));
            bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;
            ValueFit(x+w-9,y+h-28,Round(r.cg*10),1,ok?Green:Amber,90,1,2,1);
            int bar=y+8,a=X(r.cgFore),b=X(r.cgAft);
            Box(x+14,bar,w-28,8,Well);Box(a,bar,Math.Max(2,b-a),8,Mix(Green,Ink,120));Box(a-1,bar-3,3,14,Green);Box(b-1,bar-3,3,14,Green);
            Arrow(X(r.cg),bar+4,180,7,14,White);
        }

        /// <summary>Flight controls: every surface with its real angle, both rotor discs and blades, the pilot's hands, the limits.</summary>
        internal void Surfaces(Readings r)
        {
            Clear(Ink);
            const float K=15f;
            // Lines from the boxes to the surfaces first: the drawing lies on them.
            for(int d=-1;d<=1;d+=2)
            {
                float X(float m)=>264+d*m*K;
                float Y(float s)=>690-s*K;
                int side=d<0?0:1,x=d<0?4:398;
                float ax=264+d*134;
                float hub=6.8f-HubArm*MathF.Sin(Clamp(r.pylon,-5,90)*Rad);
                Stroke(ax,662,X(HubX),Y(hub),1.6f,Edge);Stroke(ax,594,X(5f),Y(7.6f),1.6f,Edge);
                Stroke(ax,526,X(2.4f),Y(7.6f),1.6f,Edge);Stroke(ax,458,X(1.6f),Y(14.9f),1.6f,Edge);
                Deflection(x,630,"DISC",r.rotors[side].gone?float.NaN:r.rotors[side].lean,Rotors.CyclicMax,true);
                Deflection(x,562,"OUTER",r.surface[2+side],70,false);
                Deflection(x,494,"INNER",r.surface[side],70,false);
                Deflection(x,426,"TAIL",r.surface[4+side],30,true);
            }
            Airplane(r,264,690,K,true,Ink,Dim,Extent.Whole,false);
            Box(0,418,Width,2,Edge);
            void Data(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0,bool degrees=false)
            {
                int x=4+col*131,y=344-row*74;
                Cell(x,y,127,68,label,Text,Rim);ValueFit(x+119,y+7,number,2,tone,110,1,places,decimals,false,degrees);
            }
            Data(0,0,"PYLON",Round(r.pylon),Green,1,0,true);Data(1,0,"TO",Round(r.pylonWanted),MathF.Abs(r.pylon-r.pylonWanted)>1?White:Green,1,0,true);
            if(r.rotors[0].gone){Cell(266,344,127,68,"BLD L",Fire,Fire);Label(385,351,"LOST",2,Fire,1);}else Data(2,0,"BLD L",Round(r.rotors[0].blade*10),Green,2,1,true);
            if(r.rotors[1].gone){Cell(397,344,127,68,"BLD R",Fire,Fire);Label(516,351,"LOST",2,Fire,1);}else Data(3,0,"BLD R",Round(r.rotors[1].blade*10),Green,2,1,true);
            // Stick, pedals and power as the pilot holds them.
            const int bx=8,by=122,bs=212,mid=bs/2;
            Frame(bx,by,bs,bs,2,Rim);
            Stroke(bx+mid,by+6,bx+mid,by+bs-6,1.4f,Rim);Stroke(bx+6,by+mid,bx+bs-6,by+mid,1.4f,Rim);
            float sx=bx+mid+Clamp(r.stickRoll,-1,1)*(mid-14),sy=by+mid-Clamp(r.stickPitch,-1,1)*(mid-14);
            Arc(sx,sy,9,0,360,3,White);Disc(sx,sy,3,White);
            Label(bx+9,by+bs-29,"STICK",1,Text,-1);
            Frame(bx,84,bs,30,2,Rim);Box(bx+mid-1,84,2,30,Rim);Box(bx+mid-4+Round(Clamp(r.pedal,-1,1)*(mid-10)),88,9,22,White);
            const int tx=226;
            Frame(tx,84,32,250,2,Rim);Box(tx+4,88,24,Round(Clamp(r.throttle,0,1)*242),Green);
            void Limit(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0)
            {
                int x=266+col*131,y=270-row*62;
                Cell(x,y,127,58,label,Text,Rim);ValueFit(x+119,y+4,number,2,tone,110,1,places,decimals);
            }
            float slow=r.slowNow,fast=r.fastNow;
            Limit(0,0,"G",Round(r.g*10),r.g>r.loadLimit?Fire:Green,2,1);Limit(1,0,"MAX G",Round(r.loadLimit*10),Text,2,1);
            Limit(0,1,"MIN",Round(Speed(r,slow)),r.agl>3 && r.speed<slow-1?Amber:Text);Limit(1,1,"MAX",Round(Speed(r,fast)),r.speed>fast+2?Fire:Text);
            Cell(266,146,127,58,"TILT",Text,Rim);Label(385,150,r.hold?"HOLD":r.autoTilt?"AUTO":"MAN",2,r.autoTilt && !r.hold?Green:White,1);
            Cell(397,146,127,58,"HOLD",Text,Rim);Label(516,151,r.hold?"ON":"OFF",2,r.hold?White:Dim,1);
            Balance(r,266,84,258,58);
            Head("FCS",r);
            Tabs(8);
        }
        /// <summary>One surface: angle in degrees and a pointer on a scale, full = angle at its end. flat = fore and aft, or left and right.</summary>
        void Deflection(int x,int y,string name,float angle,float full,bool flat)
        {
            const int w=126,h=64;
            bool lost=float.IsNaN(angle);
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,lost?Fire:Rim);
            Label(x+8,y+35,name,1,Text,-1);
            if(lost){Label(x+8,y+7,"LOST",1,Fire,-1);return;}
            ValueFit(x+80,y+6,Round(angle),2,Green,72,1,1,0,false,true);
            float k=Clamp(angle/full,-1,1);
            Box(x+106,y+8,2,48,Text);Box(x+100,y+31,14,2,Text);Arrow(x+108,y+32+(flat?k:-k)*22,270,6,13,White);
        }
    }
}
