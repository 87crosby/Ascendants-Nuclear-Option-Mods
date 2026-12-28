using System;
using UnityEngine;

namespace J15.Runtime
{
    // Values copied from the aircraft on the main thread.
    internal struct FlightState
    {
        internal float heading,kmh,altitude,pitch,bank,climb,fuel,mach;
        internal float load,brake,fuelKg,rpmL,rpmR,hour;
        internal bool failL,failR,down,up,moving,nose,left,right;
        internal bool LostL=>failL || float.IsNaN(rpmL);
        internal bool LostR=>failR || float.IsNaN(rpmR);
        internal bool Stress=>load>8 || load< -3;
        internal bool Legs=>nose && left && right;
        internal bool Warning=>fuel<.05f || Stress || LostL && LostR;
        internal bool Caution=>fuel<.15f || !Legs || LostL || LostR;
    }

    // Pages of the centre display, the two monitors and the small repeaters.
    internal sealed partial class InstrumentPanel
    {
        static float Course(float heading)=>float.IsNaN(heading) || float.IsInfinity(heading)?0:(heading%360+360)%360;
        static Color32 FuelTone(float part)=>part<.05f?Red:part<.15f?Amber:Green;

        void Attitude(in FlightState d,float tape,float left,float right)
        {
            float sine=-MathF.Sin(d.bank*Rad),cosine=MathF.Cos(d.bank*Rad);
            Horizon(d.pitch,sine,cosine);
            Ladder(d.pitch,sine,cosine);
            Bank(sine,cosine);
            Datum();
            Label(left,High+13,"km/h",0,Text,-1);Label(right,High+13,"ALT m",0,Text,-1);
            Tape(false,left,tape,d.kmh);
            Tape(true,right,tape,d.altitude);
            Climb(d.climb);
            Label(climbX,High+13,"m/s",0,Text,-1);
        }
        void Reading(float x,float w,float y,float h,string name,string unit,float value,int decimals,bool signed,Color32 tone)
            =>Readout(x,y,w,h,name,unit,Digits(Round(value*(decimals==0?1:10)),1,decimals,signed),3,tone);

        // Centre display, 196 by 180 mm.
        internal const int PrimaryWidth=848,PrimaryHeight=780;
        internal void Primary(in FlightState d)
        {
            Clear();
            CX=286;CY=322;Ball=146;Low=170;High=474;climbX=580;reach=106;PitchScale=6.6f;
            Heading(Course(d.heading),108,356,532,46);
            Attitude(d,92,10,470);
            const float w=153,gap=7;
            Reading(4,w,6,104,"LOAD","G",d.load,1,true,d.Stress?Red:Green);
            Reading(4+w+gap,w,6,104,"BRAKE","%",d.brake*100,0,false,d.brake>.05f?Amber:Green);
            Reading(4+2*(w+gap),w,6,104,"BANK",MathF.Abs(d.bank)<.5f?null:d.bank<0?"L":"R",MathF.Abs(d.bank),0,false,Green);
            Reading(4+3*(w+gap),w,6,104,"V/S","m/s",d.climb,0,true,d.climb<Sink?Amber:Green);
        }

        // Port and starboard monitors side by side over the clock repeater.
        internal const int MonitorWidth=1200,MonitorHeight=448;
        internal const float MonitorLift=66;
        internal void Monitors(in FlightState d)
        {
            Clear();
            // Undercarriage and fuel.
            const float b=MonitorLift;
            bool fault=!d.Legs;
            string word=fault?"FAULT":d.moving?"TRANSIT":d.down?"DOWN":d.up?"UP":"CHECK";
            var tone=fault?Red:d.moving?Amber:d.down?Green:d.up?White:Amber;
            Cell(4,b+216,442,46,fault?Red:Dim,fault?2.4f:1.7f);
            Label(18,b+230,"GEAR",1,Text,-1);Label(432,b+230,word,1,tone,1);
            for(int i=0;i<3;i++)
            {
                bool ok=i==0?d.left:i==1?d.nose:d.right;
                Leg(4+i*149.5f,b+112,143,98,i==0?"L":i==1?"N":"R",ok,d.down,d.moving);
            }
            FuelCell(4,b+4,442,102,d.fuel,Round(d.fuelKg));
            // Both engines.
            Engine(454,b+4,217,258,"ENG L",d.rpmL,d.LostL);
            Engine(677,b+4,219,258,"ENG R",d.rpmR,d.LostR);
            // Heading and game time.
            Label(12,24,"HDG",1,Text,-1);Value(166,19,Round(Course(d.heading))%360,3,Green,1,3);
            Box(183,12,1.6f,42,Dim);
            Clock(270,19,d.hour,3);
        }
        void Leg(float x,float y,float w,float h,string name,bool ok,bool down,bool moving)
        {
            var tone=!ok?Red:down?Green:moving?Amber:Dim;
            if(!ok)Box(x,y,w,h,RedFill);
            Cell(x,y,w,h,tone,ok && !down && !moving?1.7f:2.4f);
            Label(x+w*.5f,y+44,name,3,!ok?Red:down || moving?tone:Text);
            Label(x+w*.5f,y+14,!ok?"FAULT":down?"DOWN":moving?"MOVE":"UP",1,!ok?Red:down || moving?tone:Text);
        }
        void Engine(float x,float y,float w,float h,string name,float part,bool lost)
        {
            bool dark=!lost && !(part>.05f);
            DialCell(x,y,w,h,name,lost?"FAIL":dark?"OFF":null,lost?Red:dark?Text:Green,float.IsNaN(part)?-1:part,Round(part*100),"RPM %",.62f,1);
        }

        // Four round standby instruments. The first is the attitude ball.
        internal const int StandbyWidth=1024,StandbyHeight=256;
        internal static readonly Dial[] StandbyScales={
            new Dial{title="",unit="",max=1},
            new Dial{title="SPEED",unit="X 100",min=0,max=2400,per=100},
            new Dial{title="ALT",unit="km",min=0,max=18000,per=1000},
            new Dial{title="HDG",compass=true}
        };
        internal void Standby(float[] values,float pitch,float bank)
        {
            Dials(StandbyScales,values,4);
            BallDial(DialSize*.5f,DialSize*.5f,pitch,bank);
        }

        void Clock(float x,float y,float hour,int size)
        {
            bool valid=!float.IsNaN(hour) && !float.IsInfinity(hour);
            int minutes=valid?(int)MathF.Floor((hour%24+24)%24*60):0;
            if(!valid){Label(x,y,"--:--",size,Text);return;}
            Label(x,y,":",size,Green);
            Value(x-13,y,minutes/60,size,Green,1,2);Value(x+13,y,minutes%60,size,Green,-1,2);
        }

        static readonly Color32 PaintSky=Rgb(38,72,96),PaintEarth=Rgb(66,44,24);
        void BallDial(float cx,float cy,float pitch,float bank)
        {
            const float r=68,unit=1.7f;
            float sine=-MathF.Sin(bank*Rad),cosine=MathF.Cos(bank*Rad),lift=Math.Clamp(pitch*unit,-r+8,r-8);
            Disc(cx,cy,88.6f,Enamel);
            for(int y=Round((cy-r)*S);y<Round((cy+r)*S);y++)
                for(int x=Round((cx-r)*S);x<Round((cx+r)*S);x++)
                {
                    float u=(x+.5f)/S-cx,v=(y+.5f)/S-cy,from=u*u+v*v;
                    if(from>r*r)continue;
                    float up=lift+v*cosine+u*sine;
                    // Matt paint, darker toward the rim of the drum.
                    int shade=(int)(110*from/(r*r));
                    Pixels[y*Width+x]=MathF.Abs(up)<1.1f?Engraved:Mix(up>0?PaintSky:PaintEarth,Well,shade);
                }
            Arc(cx,cy,r,0,360,2.4f,Weight);
            for(int p=-20;p<=20;p+=10)
            {
                float rise=(p*unit)-lift,half=p%20==0?16:9;
                if(p==0 || MathF.Abs(rise)>r-14)continue;
                float x=cx+sine*rise,y=cy+cosine*rise;
                Line(x-half*cosine,y+half*sine,x+half*cosine,y-half*sine,1.8f,Engraved);
            }
            for(int k=-60;k<=60;k+=k>=-30 && k<30?10:30)Radial(cx,cy,k,k%30==0?72:75,84,k%30==0?2.8f:1.8f,k%30==0?Engraved:Faint);
            Span<float> t=stackalloc float[]{cx+sine*70,cy+cosine*70,cx+sine*58-cosine*6,cy+cosine*58+sine*6,cx+sine*58+cosine*6,cy+cosine*58-sine*6};
            Fill(t,Lance);
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?6.4f:3.4f;var c=pass==0?Well:Lance;
                Line(cx-46,cy,cx-18,cy,w,c);Line(cx+18,cy,cx+46,cy,w,c);Line(cx-18,cy,cx-18,cy-7,w,c);Line(cx+18,cy,cx+18,cy-7,w,c);
                Disc(cx,cy,pass==0?4:2.6f,c);
            }
        }
    }
}
