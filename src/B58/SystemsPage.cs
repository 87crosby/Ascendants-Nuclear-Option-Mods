using System;
using UnityEngine;

namespace B58
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        /// <summary>Internal fuel and weights in the unit of the player: tonnes or 1000 lb.</summary>
        static float Load(Readings r,float kg)=>r.imperial?kg*.0022046f:kg*.001f;

        /// <summary>Seven tanks, how long the fuel lasts at this power, dry and in reheat, and the centre of gravity against its limits.</summary>
        internal void Fuel(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,TankTop,TankScale,false,Ink,Edge);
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
            Cell(4,578,176,112,r.imperial?"FUEL KLB":"FUEL T",Text,Rim);
            ValueFit(170,600,Round(Load(r,r.fuelKg)*10),5,tone,156,1,2,1);
            Meter(14,586,156,8,r.fuel,tone);
            Cell(4,502,150,70,r.imperial?"LB/MIN":"KG/MIN",Text,Rim);ValueFit(146,508,Round(r.flow*60*(r.imperial?2.2046f:1)),3,Green,134,1);
            Cell(348,620,176,70,r.imperial?"GROSS KLB":"GROSS T",Text,Rim);ValueFit(514,626,Round(Load(r,r.mass)*10),3,r.mass>r.massMax?Fire:Green,156,1,2,1);
            Cell(348,544,176,70,"TIME LEFT",Text,Rim);Time(514,550,r.endurance);
            Cell(374,490,150,48,"%",Text,Rim);Value(514,498,Round(r.fuel*100),3,tone,1);
            Cell(4,222,124,66,"DRY",Text,Rim);Time(120,228,r.flowDry>0?r.fuelKg/r.flowDry/60:0);
            Cell(400,222,124,66,"REHEAT",Text,Rim);Time(516,228,r.flowWet>0?r.fuelKg/r.flowWet/60:0);
            if(r.leak){Box(4,292,124,34,Fire);Label(66,298,"LEAK",1,Ink);}
            Balance(r,4,82,520,134);
            Head("FUEL",r);
            Tabs(Touch.Fuel);
        }
        /// <summary>Minutes as hours and minutes, right edge at x.</summary>
        void Time(int x,int y,float minutes)
        {
            if(!(minutes>0 && minutes<5999)){Label(x,y,"--:--",3,Dim,1);return;}
            int m=Round(minutes);
            var c=m<15?Amber:Green;
            Value(x,y,m%60,3,c,1,2);Label(x-43,y,":",3,c,1);ValueFit(x-62,y,m/60,3,c,46,1);
        }

        /// <summary>CG scale in % of the mean chord. The band is the allowed range.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Cell(x,y,w,h,"CG % MAC",Text,Rim);
            int X(float v)=>x+24+Round((Clamp(v,CgLow,CgHigh)-CgLow)/(CgHigh-CgLow)*(w-48));
            bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;
            var tone=ok?Green:Amber;
            ValueFit(x+w-12,y+h-40,Round(r.cg*10),3,tone,120,1,2,1);
            Label(x+190,y+h-26,ok?"IN LIMITS":r.cg<r.cgFore?"NOSE HEAVY":"TAIL HEAVY",1,ok?Dim:Amber,-1);
            int bar=y+40;
            Box(x+24,bar,w-48,16,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,bar,Math.Max(2,b-a),16,Mix(Green,Ink,120));Box(a-1,bar-5,3,26,Green);Box(b-1,bar-5,3,26,Green);
            for(int v=(int)CgLow;v<=(int)CgHigh;v+=2){Box(X(v)-1,bar-6,2,6,Text);if(v%4==0)Value(X(v),bar-32,v,1,Text);}
            Arrow(X(r.cg),bar+10,180,11,22,White);
        }

        internal const float TankScale=16f; const int TankTop=692;
        /// <summary>Tank box on the fuel page. False for a part without a tank.</summary>
        internal static bool TankBox(string part,out int x,out int y,out int w,out int h)
        {
            // Pixels right of the centre line and metres aft of the nose. The wing tanks are spread a little so that every number fits.
            (int u,float s,int wide,int high)=part switch
            {
                "fuselage_F"=>(0,9.2f,46,46),"B58"=>(0,15.2f,58,72),"fuselage_R"=>(0,22.7f,46,40),
                "wing1_L"=>(-62,16.8f,56,56),"wing1_R"=>(62,16.8f,56,56),
                "wing2_L"=>(-119,20.0f,48,42),"wing2_R"=>(119,20.0f,48,42),
                _=>(0,0f,0,0)
            };
            w=wide;h=high;x=264+u-w/2;y=Round(TankTop-s*TankScale)-h/2;
            return w>0;
        }

        /// <summary>Flight control page: five surfaces with their real angles, what the four elevons do together in pitch and against each other in roll,
        /// the pilot's stick, the limits. The delta has no flaps, no tailplane and no speed brake.</summary>
        internal void Surfaces(Readings r)
        {
            Clear(Ink);
            const float k=12.2f;const int top=692;
            Airplane(r,264,top,k,true,Ink,Dim);
            // Pitch and roll share of the elevons. A lost one takes no part.
            float pitch=0,roll=0;int left=0,right=0;float l=0,q=0;
            for(int i=0;i<4;i++)if(!float.IsNaN(r.surface[i])){if(i%2==0){l+=r.surface[i];left++;}else{q+=r.surface[i];right++;}}
            if(left>0)l/=left;if(right>0)q/=right;
            pitch=left+right>0?left==0?q:right==0?l:(l+q)*.5f:float.NaN;roll=left>0 && right>0?(l-q)*.5f:float.NaN;
            Deflection(4,632,"PITCH",pitch,23,false,"UP","DN");
            Deflection(398,632,"ROLL",roll,23,true,"L","R",-1);
            Deflection(4,564,"INN L",r.surface[0],23,false,"UP","DN");Deflection(398,564,"INN R",r.surface[1],23,false,"UP","DN");
            Deflection(4,496,"OUT L",r.surface[2],23,false,"UP","DN");Deflection(398,496,"OUT R",r.surface[3],23,false,"UP","DN");
            Deflection(4,346,"RUDDER",r.surface[4],30,true,"L","R");
            Cell(398,346,126,64,"LIMITER",Text,r.assist?Rim:Amber);Label(516,354,r.assist?"ON":"OFF",2,r.assist?Green:Amber,1);
            // Lines from the boxes to the surfaces.
            for(int d=-1;d<=1;d+=2)
            {
                float X(float m)=>264+d*m*k;
                float Y(float s)=>top-s*k;
                Stroke(264+d*134,590,X(2.4f),Y(22.4f),1.4f,Edge);Stroke(264+d*134,520,X(5.2f),Y(22f),1.4f,Edge);
            }
            Stroke(130,378,262,top-28.6f*k,1.4f,Edge);
            Box(0,330,Width,2,Edge);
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
            Data(0,2,SpeedUnit(r),Round(Speed(r,r.speed)),Green);Data(1,2,"M LIMIT",Round(r.machLimit*100),Text,3,2);
            Head("FCS",r);
            Tabs(Touch.Surfaces);
        }
        /// <summary>One surface: angle in degrees, the way it points and a pointer on a scale. flat = left and right instead of up and down, sign turns the pointer round.</summary>
        void Deflection(int x,int y,string name,float angle,float full,bool flat,string plus,string minus,int sign=1)
        {
            const int w=126,h=64;
            bool lost=float.IsNaN(angle);
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,lost?Fire:Rim);
            Label(x+8,y+37,name,1,Text,-1);
            if(lost){Label(x+8,y+8,"LOST",1,Fire,-1);return;}
            int n=Round(MathF.Abs(angle));
            if(flat){var swap=plus;plus=minus;minus=swap;}
            ValueFit(x+52,y+6,n,2,Green,44,1);if(n>0)Label(x+58,y+8,angle*sign>0?plus:minus,0,Text,-1,0);
            float k=Clamp(angle*sign/full,-1,1);
            if(flat){Box(x+84,y+14,36,2,Text);Box(x+101,y+8,2,14,Text);Arrow(x+102+k*17,y+16,180,6,12,White);}
            else{Box(x+104,y+6,2,30,Text);Box(x+99,y+20,12,2,Text);Arrow(x+106,y+21+k*13,270,5,12,White);}
        }

        static string Doors(Readings r,int i)=>float.IsNaN(r.door[i])?"---":r.door[i]>.97f?"OPEN":r.door[i]>.02f?"MOVE":"SHUT";
        static Color32 DoorTone(Readings r,int i)=>float.IsNaN(r.door[i])?Dim:r.door[i]>.02f?White:Green;
        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Clear(Ink);
            Airplane(r,264,692,13.6f,true,Ink,Text);
            void Fact(int x,int y,string label,string text,Color32 c)
            {
                Label(x,y+26,label,1,Text,-1);Label(x,y,text,1,c,-1);
            }
            Fact(10,640,"GEAR",r.gear,r.gear=="MOVE"?White:Green);
            for(int i=0;i<Readings.Jets;i++)
            {
                string engine=State(r.engines[i],out var tone);
                Fact(i<2?10:410,i==0||i==3?512:576,Engine_[i],engine,tone);
            }
            Fact(410,640,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"LOST",r.radarFitted?Green:Amber);
            Fact(10,448,"FUEL",r.leak?"LEAK":"TIGHT",r.leak?Fire:Green);
            Fact(410,448,"LIMITER",r.assist?"ON":"OFF",r.assist?Green:Amber);
            Fact(10,296,"BAY A",Doors(r,0),DoorTone(r,0));Fact(410,296,"BAY B",Doors(r,1),DoorTone(r,1));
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
            Tabs(Touch.Systems);
        }
        static readonly string[] Engine_={"ENG 1","ENG 2","ENG 3","ENG 4"};
    }
}
