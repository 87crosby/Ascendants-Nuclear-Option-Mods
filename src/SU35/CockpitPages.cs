using System;
using UnityEngine;

namespace SU35.Runtime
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

        // Left console page.
        void Console(in FlightState d)
        {
            Cell(3,326,408,46,Dim);Label(16,340,"SYSTEMS",1,Green,-1);
            Level(254,"RPM L",d.rpmL,d.LostL?Red:Green);
            Level(192,"RPM R",d.rpmR,d.LostR?Red:Green);
            Level(130,"BRAKE",d.brake,d.brake>.05f?Amber:Green);
            Level(68,"FUEL",d.fuel,FuelTone(d.fuel));
            Cell(3,4,408,54,Dim);
            Label(16,22,"FUEL MASS",1,Text,-1);Value(356,18,Round(d.fuelKg),2,FuelTone(d.fuel),1);Label(398,22,"kg",1,Text,1);
        }
        void Annunciators(in FlightState d)
        {
            bool low=d.fuel<.15f,critical=d.fuel<.05f;
            Lamp(0,0,"L ENG",d.LostL,2);Lamp(1,0,"R ENG",d.LostR,2);Lamp(2,0,"FUEL",low,critical?2:1);Lamp(3,0,"G LIM",d.Stress,2);
            Lamp(0,1,"L LEG",!d.left,1);Lamp(1,1,"N LEG",!d.nose,1);Lamp(2,1,"R LEG",!d.right,1);Lamp(3,1,"BRK",d.brake>.05f,1);
            Lamp(4,0,"UP",d.up,0);Lamp(5,0,"MOVE",d.moving,1);Lamp(6,0,"DOWN",d.down && d.Legs,0);Lamp(7,0,"CLB",d.climb>2,0);
            Lamp(4,1,"L RUN",!d.LostL && d.rpmL>.05f,0);Lamp(5,1,"R RUN",!d.LostR && d.rpmR>.05f,0);
            Lamp(6,1,"F LOW",critical,2);Lamp(7,1,"DES",d.climb< -2,0);
        }
        void Level(float y,string name,float part,Color32 tone)
        {
            Cell(3,y,408,56,Dim);
            Label(16,y+20,name,1,Text,-1);
            Bar(108,y+16,190,24,part,tone);
            Value(368,y+17,Round(part*100),2,tone,1);Label(398,y+20,"%",1,Text,1);
        }
        static Color32 Tone(int level)=>level==2?Red:level==1?Amber:Green;
        void Lamp(int column,int row,string name,bool lit,int level)
            =>Plate(column/4*420+column%4*102+2,LampY+(1-row)*35.25f+2,98,31,name,lit,level);
        // Engraved caption that lights up behind its filter.
        void Plate(float x,float y,float w,float h,string name,bool lit,int level)
        {
            var tone=Tone(level);
            Box(x,y,w,h,lit?level==2?RedFill:level==1?AmberFill:Fill1:Black);
            Cell(x,y,w,h,lit?tone:Dim,lit?2.4f:1.4f);
            Label(x+w*.5f,y+h*.5f-8.7f,name,1,lit?tone:Unlit);
        }
        static readonly Color32 Unlit=Rgb(44,52,46);
        void Bar(float x,float y,float w,float h,float part,Color32 tone)
        {
            Cell(x,y,w,h,Line1);
            if(part>0)Box(x+3.5f,y+3.5f,(w-7)*Math.Clamp(part,0f,1f),h-7,tone);
            for(int i=1;i<4;i++)Box(x+w*i/4-.8f,y+3.5f,1.6f,h-7,Black);
        }

        // Annunciators, console page, data window, standby horizon and lamps.
        internal const int MonitorWidth=1232,MonitorHeight=604;
        internal const float LampY=382;
        internal void Monitors(in FlightState d)
        {
            Clear();
            Annunciators(d);
            Console(d);
            // Data window over the keypad.
            Label(434,64,"HDG",1,Text,-1);Value(550,60,Round(Course(d.heading))%360,2,Green,1,3);
            Value(800,60,Round(d.kmh),2,Green,1);Label(812,64,"km/h",1,Text,-1);
            Label(434,18,"ALT",1,Text,-1);Value(610,14,Round(d.altitude),2,Green,1);Label(618,18,"m",1,Text,-1);
            Label(690,18,"FUEL",1,Text,-1);Value(846,14,Round(d.fuel*100),2,FuelTone(d.fuel),1);Label(854,18,"%",1,Text,-1);
            // Standby horizon.
            CX=550.5f;CY=226;Ball=86;reach=68;PitchScale=4.4f;
            float sine=-MathF.Sin(d.bank*Rad),cosine=MathF.Cos(d.bank*Rad);
            Horizon(d.pitch,sine,cosine);Ladder(d.pitch,sine,cosine);Bank(sine,cosine);Datum();
            Label(428,140,"PIT",0,Text,-1);Value(428,118,Round(d.pitch),0,Green,-1,1,0,true);
            Label(676,140,"V/S",0,Text,1);Value(676,118,Round(d.climb),0,d.climb<Sink?Amber:Green,1,1,0,true);
            Plate(690,110,57,45,"WRN",d.Warning,2);Plate(752,110,57,45,"CAU",d.Caution,1);
            for(int i=0;i<3;i++)
            {
                bool ok=i==0?d.nose:i==1?d.left:d.right;
                Plate(690+i*40,164,30,30,i==0?"N":i==1?"L":"R",!ok || d.moving || d.down,!ok?2:d.moving?1:0);
            }
        }

        // Clock and the two engine tachometers.
        internal const int StandbyWidth=768,StandbyHeight=256;
        internal static readonly Dial[] StandbyScales={
            new Dial{title="",unit="",max=1},
            new Dial{title="L RPM",unit="%",min=0,max=100,steps=5,low=60,high=95},
            new Dial{title="R RPM",unit="%",min=0,max=100,steps=5,low=60,high=95}
        };
        internal void Standby(float[] values,float hour)
        {
            Dials(StandbyScales,values,3);
            ClockDial(DialSize*.5f,DialSize*.5f,hour);
        }
        void ClockDial(float cx,float cy,float hour)
        {
            Disc(cx,cy,88.6f,Enamel);
            for(int i=0;i<60;i++)Radial(cx,cy,i*6,i%5==0?73:79,86,i%5==0?3f:1.6f,i%5==0?Engraved:Faint);
            for(int i=1;i<=12;i++)
                Value(cx+58*MathF.Sin(i*30*Rad),cy+58*MathF.Cos(i*30*Rad)-7.2f,i,0,i%3==0?Engraved:Faint);
            if(float.IsNaN(hour) || float.IsInfinity(hour))return;
            float minute=hour*360;
            Radial(cx+1.6f,cy-2.6f,hour*30,0,42,6.4f,Well);Radial(cx+1.6f,cy-2.6f,minute,0,68,4.6f,Well);
            Radial(cx,cy,hour*30,0,42,5.6f,Lance);Radial(cx,cy,minute,0,68,3.8f,Lance);
            Radial(cx,cy,hour*21600%360,-16,74,1.7f,Limit);
            Disc(cx,cy,6,Weight);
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
