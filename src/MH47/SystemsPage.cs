using System;
using UnityEngine;

namespace MH47
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(Readings r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;
        // The four tanks, left side then right side. Part names of Flight.cs.
        static readonly string[] TankOrder={"tank_L","sponson_L","tank_R","sponson_R"},TankNames_={"FWD L","AFT L","FWD R","AFT R"};
        /// <summary>Place of a tank in the row of the systems page, -1 for a part without a box there.</summary>
        internal static int TankPlace(string part)=>Array.IndexOf(TankOrder,part);
        internal static int TankPlaces=>TankOrder.Length;
        static string RampText(float open)=>open<0?"LOST":open>.98f?"OPEN":open>.02f?"MOVE":"SHUT";
        static Color32 RampTone(float open)=>open<0?Fire:open>.02f?White:Green;

        /// <summary>Systems: damage outline of every part with both rotors, fuel in four tanks, weights, ramp, faults.</summary>
        internal void Systems(Readings r)
        {
            Clear(Ink);
            Airplane(r,541,124,16.6f,true,Ink,Text,true,true);
            // The open ramp reaches out behind the tail.
            if(r.ramp>.02f){float x=124+15.6f*16.6f,l=30*Clamp(r.ramp,0,1);Stroke(x,541-9,x+l,541-9,2,White);Stroke(x,541+9,x+l,541+9,2,White);Stroke(x+l,541-9,x+l,541+9,2,White);}

            // Fuel.
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                int at=TankPlace(t.name);
                if(at<0)continue;
                int x=4+at*131,y=294;const int w=127,h=86;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x+2,y+2,w-4,Round((h-28)*Clamp(level,0,1)),Mix(c,Ink,175));
                Frame(x,y,w,h-24,2,c);
                Label(x+w/2,y+h-20,TankNames_[at],0,t.gone?Fire:Text);
                if(t.gone)Label(x+w/2,y+20,"LEAK",1,Fire);
                else ValueFit(x+w/2,y+18,Round(Load(r,t.level)*100),2,White,w-8,0,3,2);
            }
            var tone=FuelTone(r.fuel);
            void Data(int i,string label,int number,Color32 c,int places=1,int decimals=0,bool signed=false)
            {
                int x=4+i*87;
                Cell(x,226,84,62,label,Text,Rim);ValueFit(x+78,231,number,2,c,72,1,places,decimals,signed);
            }
            Data(0,r.imperial?"KLB":"FUEL",Round(Load(r,r.fuelKg)*100),tone,3,2);
            Data(1,r.imperial?"PPH":"KG/H",Hourly(r,r.flow),Green);
            Cell(178,226,84,62,"TIME",Text,Rim);
            if(!(r.endurance>0 && r.endurance<5999))Label(256,232,"-:--",2,Dim,1);
            else
            {
                int m=Round(r.endurance);var c=m<15?Amber:Green;
                Value(256,234,m%60,1,c,1,2);Label(217,234,":",1,c);Value(208,234,m/60,1,c,1);
            }
            Data(3,"GRS",Round(Load(r,r.mass)*10),r.mass>r.massMax?Fire:Green,2,1);
            Data(4,"CG",Round(r.cg),r.cg<r.cgAft||r.cg>r.cgFore?Amber:Green,1,0,true);
            Cell(439,226,84,62,"RAMP",Text,r.ramp<0?Fire:Rim);Label(517,232,RampText(r.ramp),1,RampTone(r.ramp),1);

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

        /// <summary>Place of the centre of gravity, cm ahead of the middle between the rotors. The band is the allowed range at the weight of now.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Cell(x,y,w,h,"CG CM",Text,Rim);
            const float reach=120;
            int X(float v)=>x+w/2+Round(Clamp(v,-reach,reach)/reach*(w/2-16));     // the nose is to the left
            bool ok=r.cg<=r.cgFore && r.cg>=r.cgAft;
            ValueFit(x+w-9,y+h-28,Round(r.cg),1,ok?Green:Amber,90,1,1,0,true);
            int bar=y+8,a=X(-r.cgFore),b=X(-r.cgAft);
            Box(x+14,bar,w-28,8,Well);Box(a,bar,Math.Max(2,b-a),8,Mix(Green,Ink,120));Box(a-1,bar-3,3,14,Green);Box(b-1,bar-3,3,14,Green);
            Arrow(X(-r.cg),bar+4,180,7,14,White);
        }

        /// <summary>Rotors: both discs from above with their lean, blade angles and power, the pilot's hands, the limits.
        /// Pitch comes from the difference of the two collectives, roll from both discs together, yaw from discs that lean to opposite sides.</summary>
        internal void Rotors(Readings r)
        {
            Clear(Ink);
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                int cy=i==0?592:404;const int cx=106,R=88;const float full=14;           // degrees of lean at the rim
                var tone=o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:o.stopped?Dim:Green;
                Arc(cx,cy,R,0,360,2.4f,tone);Arc(cx,cy,R*.5f,0,360,1.4f,Rim);
                Stroke(cx-R,cy,cx+R,cy,1.3f,Rim);Stroke(cx,cy-R,cx,cy+R,1.3f,Rim);
                Label(cx,cy+R-24,i==0?"FWD":"AFT",0,Text);
                void Data(int col,int row,string label,int number,Color32 c,int places=1,int decimals=0,bool signed=false,bool degrees=false)
                {
                    int x=206+col*107,y=cy+28-row*62;
                    Cell(x,y,103,58,label,Text,Rim);ValueFit(x+96,y+4,number,2,c,90,1,places,decimals,signed,degrees);
                }
                if(o.gone){Label(cx,cy-12,"LOST",2,Fire);Frame(206,cy-34,317,120,2,Fire);Label(364,cy+14,"ROTOR LOST",2,Fire);continue;}
                float px=Clamp(o.side/full,-1,1)*(R-8),py=Clamp(o.fore/full,-1,1)*(R-8),l=MathF.Sqrt(px*px+py*py);
                if(l>R-8){px*=(R-8)/l;py*=(R-8)/l;}
                Stroke(cx,cy,cx+px,cy+py,6,Ink);Stroke(cx,cy,cx+px,cy+py,3.4f,White);Disc(cx+px,cy+py,8,White);
                Data(0,0,"BLADE",Round(o.blade*10),Green,2,1,false,true);Data(1,0,"FORE",Round(o.fore*10),Green,2,1,true,true);Data(2,0,"SIDE",Round(o.side*10),Green,2,1,true,true);
                Data(0,1,"NR %",Round(o.speed*100),RotorTone(r,o));Data(1,1,"KW",Round(o.power/10)*10,Green);Data(2,1,"VORTEX",Round(o.vortex*100),o.vortex>.35f?Amber:Dim);
            }
            Box(0,306,Width,2,Edge);
            // Stick, pedals and thrust lever as the pilot holds them.
            const int bx=8,by=122,bs=172,mid=bs/2;
            Frame(bx,by,bs,bs,2,Rim);
            Stroke(bx+mid,by+6,bx+mid,by+bs-6,1.4f,Rim);Stroke(bx+6,by+mid,bx+bs-6,by+mid,1.4f,Rim);
            float sx=bx+mid+Clamp(r.stickRoll,-1,1)*(mid-14),sy=by+mid-Clamp(r.stickPitch,-1,1)*(mid-14);
            Arc(sx,sy,9,0,360,3,White);Disc(sx,sy,3,White);
            Label(bx+9,by+bs-29,"STICK",1,Text,-1);
            Frame(bx,84,bs,30,2,Rim);Box(bx+mid-1,84,2,30,Rim);Box(bx+mid-4+Round(Clamp(r.pedal,-1,1)*(mid-10)),88,9,22,White);
            const int tx=188;
            Frame(tx,84,32,210,2,Rim);Box(tx+4,88,24,Round(Clamp(r.throttle,0,1)*202),Green);
            void Limit(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0)
            {
                int x=228+col*149,y=236-row*60;
                Cell(x,y,145,56,label,Text,Rim);ValueFit(x+137,y+4,number,2,tone,100,1,places,decimals);
            }
            Limit(0,0,"G",Round(r.g*10),r.g>r.loadLimit?Fire:Green,2,1);Limit(1,0,"MAX G",Round(r.loadLimit*10),Text,2,1);
            Limit(0,1,"MAX",Round(Speed(r,r.speedLimit)),r.speed>r.speedLimit+1?Fire:Text);
            Cell(377,176,145,56,"HOLD",Text,Rim);Label(514,180,r.hold?"ON":"OFF",2,r.hold?White:Dim,1);
            Balance(r,228,84,294,88);
            Head("ROT",r);
            Tabs(8);
        }
    }
}
