using System;
using UnityEngine;

namespace F15EX
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Internal fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(Readings r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;

        /// <summary>Eight tanks with the centre of gravity against its limits.</summary>
        internal void Fuel(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,690,TankScale,false,Ink,Edge);
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                if(!TankBox(t.name,out int x,out int y,out int w,out int h))continue;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x-2,y-2,w+4,h+4,Ink);
                Box(x+2,y+2,w-4,Round((h-4)*Clamp(level,0,1)),Mix(c,Ink,175));
                Frame(x,y,w,h,2,c);
                if(t.gone)Label(x+w/2,y+h/2-11,"X",1,Fire);
                else ValueFit(x+w/2,y+h/2-9,Round(Load(r,t.level)*10),0,White,w-4,0,2,1);
            }
            var tone=FuelTone(r.fuel);
            Cell(4,578,196,112,r.imperial?"FUEL KLB":"FUEL T",Text,Rim);
            ValueFit(190,600,Round(Load(r,r.fuelKg)*10),5,tone,176,1,2,1);
            Meter(14,586,176,8,r.fuel,tone);
            Cell(4,504,150,70,r.imperial?"LB/MIN":"KG/MIN",Text,Rim);ValueFit(146,510,Round(r.flow*60*(r.imperial?2.2046f:1)),3,Green,134,1);
            Cell(342,620,182,70,r.imperial?"GROSS KLB":"GROSS T",Text,Rim);ValueFit(514,626,Round(Load(r,r.mass)*10),3,r.mass>r.massMax?Fire:Green,156,1,2,1);
            Cell(342,546,182,70,"TIME LEFT",Text,Rim);
            if(!(r.endurance>0 && r.endurance<5999))Label(514,552,"--:--",3,Dim,1);
            else
            {
                int m=Round(r.endurance);
                Value(514,552,m%60,3,m<15?Amber:Green,1,2);Label(463,552,":",3,Green);Value(452,552,m/60,3,m<15?Amber:Green,1);
            }
            Cell(374,494,150,48,"%",Text,Rim);Value(514,502,Round(r.fuel*100),3,tone,1);
            if(r.leak){Frame(4,226,150,40,2,Fire);Label(79,235,"LEAK",1,Fire);}
            Balance(r,4,82,520,130);
            Head("FUEL",r);
            Tabs(7);
        }

        /// <summary>CG scale in % of the mean chord. The band is the allowed range.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Cell(x,y,w,h,"CG % MAC",Text,Rim);
            const float lo=10,hi=50;
            int X(float v)=>x+24+Round((Clamp(v,lo,hi)-lo)/(hi-lo)*(w-48));
            bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;
            var tone=ok?Green:Amber;
            ValueFit(x+w-12,y+h-38,Round(r.cg*10),3,tone,120,1,2,1);
            int bar=y+40;
            Box(x+24,bar,w-48,16,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,bar,Math.Max(2,b-a),16,Mix(Green,Ink,120));Box(a-1,bar-5,3,26,Green);Box(b-1,bar-5,3,26,Green);
            for(int v=10;v<=50;v+=5){Box(X(v)-1,bar-6,2,6,Text);if(v%10==0)Value(X(v),bar-32,v,1,Text);}
            Arrow(X(r.cg),bar+10,180,11,22,White);
        }

        internal const float TankScale=24f;
        /// <summary>Tank box on the fuel page. False for a part without a tank.</summary>
        internal static bool TankBox(string part,out int x,out int y,out int w,out int h)
        {
            // Pixels right of the centre line and metres aft of the nose. The wing pair is spread a little so that every number fits.
            (int u,float s,int wide,int high)=part switch
            {
                "fuselage_F"=>(0,8.6f,46,46),"F15EX"=>(0,11.3f,54,52),
                "cft_L"=>(-56,10.6f,48,60),"cft_R"=>(56,10.6f,48,60),
                "wing1_L"=>(-110,12.6f,50,44),"wing1_R"=>(110,12.6f,50,44),
                "wing2_L"=>(-166,13.6f,48,40),"wing2_R"=>(166,13.6f,48,40),
                _=>(0,0f,0,0)
            };
            w=wide;h=high;x=264+u-w/2;y=Round(690-s*TankScale)-h/2;
            return w>0;
        }

        /// <summary>Flight control page: every surface with its real angle, the pilot's stick, the limits.</summary>
        internal void Surfaces(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,690,18f,true,Ink,Dim);
            for(int side=0;side<2;side++)
            {
                int x=side==0?4:398;
                Deflection(x,570,"FLAP",r.surface[side],-30,false);
                Deflection(x,502,"AIL",r.surface[2+side],-30,false);
                Deflection(x,366,"STAB",r.surface[4+side],30,false);
                Deflection(x,434,"RUD",r.surface[6+side],30,true);
            }
            // What moves by itself: both intakes (mean of the two) and the speed brake.
            void Pair2(int x,string a,int va,string ua,string b,int vb,string ub)
            {
                Frame(x,638,126,56,2,Rim);
                Label(x+8,668,a,0,Text,-1);ValueFit(x+102,668,va,0,Green,40,1);Label(x+106,668,ua,0,Text,-1);
                Label(x+8,645,b,0,Text,-1);ValueFit(x+102,645,vb,0,Green,40,1);Label(x+106,645,ub,0,Text,-1);
            }
            Pair2(4,"RAMP",Round(Clamp(r.ramp,0,1)*100),"%","LIP",Round(r.cowl),"°");
            Pair2(398,"BRK",Round(Clamp(r.brake,0,1)*100),"%","FLAP",Round(Clamp(r.flaps,0,1)*100),"%");
            // Lines from the boxes to the surfaces.
            for(int d=-1;d<=1;d+=2)
            {
                float X(float m)=>264+d*m*18;
                float Y(float s)=>690-s*18;
                Stroke(264+d*134,602,X(3f),Y(14.5f),1.6f,Edge);Stroke(264+d*134,534,X(4.8f),Y(14.8f),1.6f,Edge);
                Stroke(264+d*134,466,X(1.8f),Y(17.7f),1.6f,Edge);Stroke(264+d*134,398,X(3.4f),Y(18.4f),1.6f,Edge);
            }
            Box(0,334,Width,2,Edge);
            // Stick and pedals as the pilot holds them.
            const int bx=8,by=134,bs=184,mid=bs/2;
            Frame(bx,by,bs,bs,2,Rim);
            Stroke(bx+mid,by+6,bx+mid,by+bs-6,1.4f,Rim);Stroke(bx+6,by+mid,bx+bs-6,by+mid,1.4f,Rim);
            float sx=bx+mid+Clamp(r.stickRoll,-1,1)*(mid-14),sy=by+mid-Clamp(r.stickPitch,-1,1)*(mid-14);
            Arc(sx,sy,9,0,360,3,White);Disc(sx,sy,3,White);
            Label(bx+9,by+bs-29,"STICK",1,Text,-1);
            Frame(bx,98,bs,28,2,Rim);Box(bx+mid-1,98,2,28,Rim);Box(bx+mid-4+Round(Clamp(r.pedal,-1,1)*(mid-10)),102,9,20,White);
            // Throttle column.
            const int tx=206;
            Frame(tx,98,34,220,2,Rim);
            int push=Round(Clamp(r.throttle,0,1)*212);
            Box(tx+4,102,26,push,r.throttle>.89f?White:Green);Box(tx,102+Round(212*.88f),34,2,White);

            void Data(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0)
            {
                int x=254+col*136,y=250-76*row;
                Cell(x,y,132,70,label,Text,Rim);ValueFit(x+124,y+6,number,3,tone,116,1,places,decimals);
            }
            Data(0,0,"G",Round(r.g*10),r.g>r.loadLimit?Fire:Green,2,1);Data(1,0,"G LIMIT",Round(r.loadLimit*10),Text,2,1);
            Data(0,1,"AOA",Round(r.alpha*10),r.stall?Amber:Green,2,1);Data(1,1,"MACH",Round(r.mach*100),r.mach>r.machLimit+.02f?Fire:Green,3,2);
            Cell(254,98,132,70,"LIMITER",Text,r.assist?Rim:Amber);Label(378,104,r.assist?"ON":"OFF",3,r.assist?Green:Amber,1);
            Data(1,2,"M LIMIT",Round(r.machLimit*100),Text,3,2);
            Head("FCS",r);
            Tabs(9);
        }
        /// <summary>One surface: angle in degrees and a pointer on a scale, turned round by a negative full angle (flap and aileron count down as plus). flat = left and right instead of up and down.</summary>
        void Deflection(int x,int y,string name,float angle,float full,bool flat)
        {
            const int w=126,h=64;
            bool lost=float.IsNaN(angle);
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,lost?Fire:Rim);
            Label(x+8,y+37,name,1,Text,-1);
            if(lost){Label(x+8,y+8,"LOST",1,Fire,-1);return;}
            ValueFit(x+80,y+6,Round(MathF.Abs(angle)),2,Green,72,1,1,0,false,true);
            float k=Clamp(angle/full,-1,1);
            if(flat){Box(x+84,y+18,36,2,Text);Box(x+101,y+12,2,14,Text);Arrow(x+102+k*17,y+20,180,6,12,White);}
            else{Box(x+100,y+8,2,48,Text);Box(x+94,y+31,14,2,Text);Arrow(x+102,y+32+k*22,270,6,13,White);}
        }

        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,692,20f,true,Ink,Text);
            void Fact(int x,int y,string label,string text,Color32 c)
            {
                Label(x,y+26,label,1,Text,-1);Label(x,y,text,1,c,-1);
            }
            Fact(10,640,"GEAR",r.gear,r.gear=="MOVE"?White:Green);
            for(int i=0;i<2;i++){string engine=State(r.engines[i],out var tone);Fact(10,576-64*i,i==0?"ENGINE 1":"ENGINE 2",engine,tone);}
            Fact(10,448,"FUEL",r.leak?"LEAK":"TIGHT",r.leak?Fire:Green);
            Fact(408,640,"BRAKE",r.brake>.02f?"OUT":"IN",r.brake>.02f?White:Green);
            Fact(408,576,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"LOST",r.radarFitted?Green:Amber);
            Fact(408,512,"LIMITER",r.assist?"ON":"OFF",r.assist?Green:Amber);
            Box(0,278,Width,2,Edge);
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var level=worst>1?Fire:worst>0?Amber:Green;
            Label(10,240,rows>0?"FAULTS":"NO FAULTS",2,level,-1);
            if(rows>0)Value(Width-10,240,rows+r.faultMore,2,level,1);
            else{Label(10,196,"ALL PARTS ATTACHED",1,Text,-1);Label(10,164,"TANKS TIGHT",1,Text,-1);Label(10,132,"CONTROLS NORMAL",1,Text,-1);}
            for(int i=0;i<rows;i++)
            {
                int x=i<4?10:268,v=198-(i%4)*36;
                Box(x,v-3,6,29,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+14,v,r.faults[i],1,r.faultLevel[i]>1?Fire:Amber,236);
            }
            Head("SYS",r);
            Tabs(8);
        }
    }
}
