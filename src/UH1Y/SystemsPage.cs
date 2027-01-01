using System;
using UnityEngine;

namespace UH1Y
{
    internal sealed partial class GlassCanvas
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(GlassData r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;
        static readonly string[] TankOrder={"weaponbay_L","UH1Y","weaponbay_R"},TankNames_={"LEFT","CENTRE","RIGHT"};
        /// <summary>Place of a tank in the row of the systems page, -1 for a part without a box there.</summary>
        internal static int TankPlace(string part)=>Array.IndexOf(TankOrder,part);
        internal static int TankPlaces=>TankOrder.Length;
        static string Door(float open)=>open<0?"LOST":open>.98f?"OPEN":open>.02f?"JAM":"SHUT";
        static Color32 DoorTone(float open)=>open<0?Fire:open>.02f?White:Green;

        /// <summary>Systems: damage outline of every part with both rotors, mast, doors, fuel in three tanks, weights, faults.</summary>
        internal void Systems(GlassData r)
        {
            Clear(Ink);
            Airplane(r,264,636,17.5f,true,Ink,Text);
            Cell(4,388,196,54,"HOOK",Text,Rim);
            Label(190,396,r.hook==3?"LOAD":r.hook==2?"OUT":r.hook==1?"UP":"---",2,r.hook==0?Dim:Green,1);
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
                int x=4+at*175,y=292;const int w=170,h=88;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x+2,y+2,w-4,Round((h-28)*Clamp(level,0,1)),Mix(c,Ink,175));
                Frame(x,y,w,h-24,2,c);
                Label(x+w/2,y+h-20,TankNames_[at],0,t.gone?Fire:Text);
                if(t.gone)Label(x+w/2,y+20,"LOST",1,Fire);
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
            Data(4,"NR %",Round(r.rotors[0].speed*100),r.rotors[0].gone?Fire:Green);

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

        /// <summary>Native controls, four remaining blade spans and rotor speeds.</summary>
        internal void Surfaces(GlassData r)
        {
            Clear(Ink);
            Airplane(r,264,631,17.5f,true,Ink,Dim);
            for(int k=0;k<4;k++)
            {
                int x=k==0||k==3?4:398,y=k<2?604:442;
                Cell(x,y,126,68,k==0?"BLD 1 %":k==1?"BLD 2 %":k==2?"BLD 3 %":"BLD 4 %",Text,Rim);
                ValueFit(x+119,y+7,r.rotors[0].gone?int.MinValue:Round(r.span[k]*100),2,r.span[k]<.99f?Fire:Green,110,1);
            }
            Box(0,374,Width,2,Edge);
            Label(10,341,"STICK / PED",1,Text,-1);
            Label(518,341,"COLLECTIVE %",1,Text,1);
            ValueFit(290,341,Round(r.throttle*100),1,Green,68,1);
            // Stick, pedals and power as the pilot holds them.
            const int bx=8,by=122,bs=212,mid=bs/2;
            Frame(bx,by,bs,bs,2,Rim);
            Stroke(bx+mid,by+6,bx+mid,by+bs-6,1.4f,Rim);Stroke(bx+6,by+mid,bx+bs-6,by+mid,1.4f,Rim);
            float sx=bx+mid+Clamp(r.stickRoll,-1,1)*(mid-14),sy=by+mid-Clamp(r.stickPitch,-1,1)*(mid-14);
            Arc(sx,sy,9,0,360,3,White);Disc(sx,sy,3,White);
            
            Frame(bx,84,bs,30,2,Rim);Box(bx+mid-1,84,2,30,Rim);Box(bx+mid-4+Round(Clamp(r.pedal,-1,1)*(mid-10)),88,9,22,White);
            const int tx=226;
            Frame(tx,84,32,250,2,Rim);Box(tx+4,88,24,Round(Clamp(r.throttle,0,1)*242),Green);
            void Limit(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0)
            {
                int x=266+col*131,y=270-row*62;
                Cell(x,y,127,58,label,Text,Rim);ValueFit(x+119,y+4,number,2,tone,110,1,places,decimals);
            }
            Limit(0,0,"G",Round(r.g*10),r.g>r.loadLimit?Fire:Green,2,1);Limit(1,0,"MAX G",Round(r.loadLimit*10),Text,2,1);
            Limit(0,1,SpeedUnit(r),Round(Speed(r,r.speed)),Green);Limit(1,1,"MAX",Round(Speed(r,r.fastNow)),r.speed>r.fastNow?Fire:Text);
            Limit(0,2,"MAIN",r.rotors[0].gone?int.MinValue:Round(r.rotors[0].rpm),Green);
            Limit(1,2,"TAIL",r.rotors[1].gone?int.MinValue:Round(r.rotors[1].rpm),Green);
            Limit(0,3,"PED %",Round(r.pedal*100),Green);
            Cell(397,84,127,58,"HOLD",Text,Rim);Label(516,89,r.hold?"ON":"OFF",2,r.hold?White:Dim,1);
            Head("FCS",r);
            Tabs(8);
        }
    }
}
