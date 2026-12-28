using System;
using UnityEngine;

namespace YF23
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Internal fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(Readings r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;

        /// <summary>Nine tanks in their places, flow to each engine, weights and time, the centre of gravity against its limits.</summary>
        internal void Fuel(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,690,TankScale,false,Ink,Rim);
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
            Cell(4,586,190,104,r.imperial?"FUEL KLB":"FUEL T",Text,Rim);
            ValueFit(184,604,Round(Load(r,r.fuelKg)*10),5,tone,170,1,2,1);
            Meter(14,592,170,7,r.fuel,tone);
            Cell(4,514,120,66,"%",Text,Rim);Value(114,520,Round(r.fuel*100),3,tone,1);
            Cell(334,624,190,66,r.imperial?"GROSS KLB":"GROSS T",Text,Rim);ValueFit(514,629,Round(Load(r,r.mass)*10),3,r.mass>r.massMax?Fire:Green,150,1,2,1);
            Cell(334,552,190,66,"TIME LEFT",Text,Rim);Clock(514,557,r.endurance,3);
            for(int side=0;side<2;side++)
            {
                ref var e=ref r.engines[side];int x=side==0?4:386;
                Cell(x,222,138,74,EngineNames[side],e.gone||e.fire?Fire:Text,e.gone||e.fire?Fire:Rim);
                if(e.gone)Label(x+128,228,"---",3,Fire,1);else ValueFit(x+128,228,Round(e.flow*60*(r.imperial?2.2046f:1)),3,Green,120,1);
            }
            Label(4,302,r.imperial?"LB/MIN":"KG/MIN",0,Dim,-1);Label(524,302,r.imperial?"LB/MIN":"KG/MIN",0,Dim,1);
            if(r.leak){Box(4,334,118,34,Fire);Label(63,340,"LEAK",1,Ink);}
            Balance(r,4,82,520,132);
            Head("FUEL",r);
            Tabs(5);
        }

        /// <summary>CG scale in % of the mean chord. The band is the allowed range.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Cell(x,y,w,h,"CG % MAC",Text,Rim);
            const float lo=25,hi=55;
            int X(float v)=>x+24+Round((Clamp(v,lo,hi)-lo)/(hi-lo)*(w-48));
            bool ok=r.cgMac>=r.cgFore && r.cgMac<=r.cgAft;
            var tone=ok?Green:Amber;
            ValueFit(x+w-12,y+h-38,Round(r.cgMac*10),3,tone,120,1,2,1);
            int bar=y+40;
            Box(x+24,bar,w-48,16,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,bar,Math.Max(2,b-a),16,Mix(Green,Ink,120));Box(a-1,bar-5,3,26,Green);Box(b-1,bar-5,3,26,Green);
            for(int v=25;v<=55;v+=5){Box(X(v)-1,bar-6,2,6,Text);if(v%10==0)Value(X(v),bar-32,v,1,Text);}
            Arrow(X(r.cgMac),bar+10,180,11,22,White);
        }

        internal const float TankScale=22f;
        /// <summary>Tank box on the fuel page. False for a part without a tank.</summary>
        internal static bool TankBox(string part,out int x,out int y,out int w,out int h)
        {
            // Pixels right of the centre line and metres aft of the nose. The wing tanks are spread a little so that every number fits.
            (int u,float s,int wide,int high)=part switch
            {
                "fuselage_F"=>(0,6.6f,48,58),"YF23"=>(0,10.25f,50,64),"fuselage_R"=>(0,14.6f,48,60),
                "wingRoot_L"=>(-54,11.4f,48,58),"wingRoot_R"=>(54,11.4f,48,58),
                "wing1_L"=>(-107,12.2f,48,52),"wing1_R"=>(107,12.2f,48,52),
                "wing2_L"=>(-160,12.6f,48,44),"wing2_R"=>(160,12.6f,48,44),
                _=>(0,0f,0,0)
            };
            w=wide;h=high;x=264+u-w/2;y=Round(690-s*TankScale)-h/2;
            return w>0;
        }

        /// <summary>Flight control page: every surface with its real angle, the pilot's stick, the limits.</summary>
        internal void Surfaces(Readings r)
        {
            Clear(Ink);
            const float k=16.8f;const int top=692;
            Airplane(r,264,top,k,true,Ink,Dim);
            for(int side=0;side<2;side++)
            {
                int x=side==0?4:398,d=side*2-1;
                for(int i=0;i<4;i++)
                {
                    int y=624-i*70;
                    Stroke(264+d*134,y+32,264+d*SurfaceX[i]*k,top-SurfaceS[i]*k,1.6f,Edge);
                    Deflection(x,y,SurfaceNames[i],r.surface[2*i+side],30);
                }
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
            // Throttle column with the dry power mark.
            const int tx=206;
            Frame(tx,98,34,220,2,Rim);
            int push=Round(Clamp(r.throttle,0,1)*212);
            Box(tx+4,102,26,push,r.throttle>.89f?White:Green);Box(tx,102+Round(212*.88f),34,2,White);

            void Data(int col,int row,string label,int number,Color32 tone,int places=1,int decimals=0)
            {
                int x=254+col*136,y=250-76*row;
                Cell(x,y,132,70,label,Text,Rim);ValueFit(x+124,y+6,number,3,tone,116,1,places,decimals);
            }
            Data(0,0,"G",Round(r.g*10),r.g>r.loadLimit?Fire:Green,2,1);Data(1,0,"MAX G",Round(r.loadLimit*10),Text,2,1);
            Data(0,1,"AOA",Round(r.alpha*10),r.stall?Amber:Green,2,1);Data(1,1,"MAX AOA",Round(r.alphaLimit),Text);
            Cell(254,98,132,70,"LIMITER",Text,r.assist?Rim:Amber);Label(378,104,r.assist?"ON":"OFF",3,r.assist?Green:Amber,1);
            Cell(390,98,132,70,"BRAKE",Text,Rim);
            if(r.brake>.02f)ValueFit(514,104,Round(r.brake*100),3,White,116,1);else Label(514,104,"IN",3,Green,1);
            Head("FCS",r);
            Tabs(7);
        }
        static readonly string[] SurfaceNames={"LEF","FLAP","AIL","TAIL"};
        static readonly float[] SurfaceX={4.6f,3.6f,5.1f,3.9f},SurfaceS={10.1f,14.3f,13.2f,18.4f};       // where the line of each box ends, metres
        /// <summary>One surface: angle in degrees and a pointer that goes down with the moving edge.</summary>
        void Deflection(int x,int y,string name,float angle,float full)
        {
            const int w=126,h=64;
            bool lost=float.IsNaN(angle);
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,lost?Fire:Rim);
            Label(x+8,y+37,name,1,Text,-1);
            if(lost){Label(x+8,y+8,"LOST",1,Fire,-1);return;}
            ValueFit(x+80,y+6,Round(MathF.Abs(angle)),2,Green,72,1,1,0,false,true);
            float k=Clamp(angle/full,-1,1);
            Box(x+100,y+8,2,48,Text);Box(x+94,y+31,14,2,Text);Arrow(x+102,y+32-k*22,270,6,13,White);
        }

        /// <summary>Systems and damage: each piece coloured by its own hit points, the state of the systems beside it, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,692,19f,true,Ink,Text);
            void Fact(int side,int row,string label,string text,Color32 c)
            {
                int x=side==0?10:518,y=638-row*62,a=side==0?-1:1;
                Label(x,y+26,label,1,Text,a);Label(x,y,text,1,c,a);
            }
            for(int side=0;side<2;side++){string s=State(r,side,out var tone);Fact(side,0,EngineNames[side],s,tone);}
            Fact(0,1,"GEAR",r.gear,r.gear=="MOVE"?White:Green);
            Fact(1,1,"RADAR",r.radarFitted?r.radar?r.jammed?"JAMMED":"ON":"OFF":"LOST",!r.radarFitted||r.radar&&r.jammed?Amber:Green);
            float main=MathF.Min(r.doors[1],r.doors[2])<0?-1:MathF.Max(r.doors[1],r.doors[2]);
            Fact(0,4,"FWD BAY",Door(r.doors[0],out var a),a);Fact(1,4,"MAIN BAY",Door(main,out var b),b);
            Fact(0,5,"FUEL",r.leak?"LEAK":"TIGHT",r.leak?Fire:Green);
            Fact(1,5,"LIMITER",r.assist?"ON":"OFF",r.assist?Green:Amber);
            Box(0,290,Width,2,Edge);
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var level=worst>1?Fire:worst>0?Amber:Green;
            Label(10,252,rows>0?"FAULTS":"NO FAULTS",2,level,-1);
            if(rows>0)Value(Width-10,252,rows+r.faultMore,2,level,1);
            else{Label(10,208,"ALL PARTS ATTACHED",1,Text,-1);Label(10,172,"TANKS TIGHT",1,Text,-1);Label(10,136,"CONTROLS NORMAL",1,Text,-1);}
            for(int i=0;i<rows;i++)
            {
                int x=i<4?10:268,v=206-(i%4)*38;
                Box(x,v-3,6,29,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+14,v,r.faults[i],1,r.faultLevel[i]>1?Fire:Amber,236);
            }
            Head("SYS",r);
            Tabs(6);
        }
        static string Door(float open,out Color32 tone)
        {
            tone=open<0?Fire:open>.02f?White:Green;
            return open<0?"LOST":open>.98f?"OPEN":open>.02f?"MOVE":"SHUT";
        }
    }
}
