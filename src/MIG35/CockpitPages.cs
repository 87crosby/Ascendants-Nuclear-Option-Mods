using System;
using UnityEngine;

namespace MIG35.Runtime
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

        // Centre display, 231 by 219 mm.
        internal const int PrimaryWidth=924,PrimaryHeight=876;
        internal void Primary(in FlightState d)
        {
            Clear();
            CX=314;CY=402;Ball=160;Low=240;High=564;climbX=632;reach=117;PitchScale=7f;
            Heading(Course(d.heading),116,396,604,46);
            Attitude(d,96,12,516);
            Label(12,212,"PITCH",0,Text,-1);Value(134,212,Round(d.pitch),0,Green,1,1,0,true,true);
            Label(516,212,"V/S",0,Text,-1);Value(644,212,Round(d.climb),0,d.climb<Sink?Amber:Green,1,1,0,true);
            Engine(6,104,337,98,"ENG L",d.rpmL,d.LostL);
            Engine(350,104,337,98,"ENG R",d.rpmR,d.LostR);
            FuelCell(6,6,681,90,d.fuel,Round(d.fuelKg));
        }
        void Engine(float x,float y,float w,float h,string name,float part,bool lost)
        {
            bool dark=!lost && !(part>.05f);
            var tone=lost?Red:dark?Text:Green;
            if(lost)Box(x,y,w,h,RedFill);
            Cell(x,y,w,h,lost?Red:Dim,lost?2.4f:1.7f);
            Label(x+14,y+h-34,name,1,lost?White:Text,-1);
            if(lost || dark)Label(x+112,y+h-34,lost?"FAIL":"OFF",1,tone,-1);
            Value(x+w-42,y+h-38,Round(part*100),2,tone,1);Label(x+w-14,y+h-34,"%",1,Text,1);
            Bar(x+14,y+14,w-28,20,part,tone);
        }

        // Two annunciator blocks over the clock strip and the console page.
        internal const int MonitorWidth=1104,MonitorHeight=700;
        internal const float LampY=453,StripY=382;
        internal void Monitors(in FlightState d)
        {
            Clear();
            Annunciators(d);
            Plate(0,StripY+3,84,58,"WRN",d.Warning,2);Plate(528,StripY+3,84,58,"CAU",d.Caution,1);
            // Game time and load, no invented time when there is no clock.
            Clock(222,StripY+18,d.hour,3);
            Label(338,StripY+21,"G",1,Text,-1);
            Value(456,StripY+18,Round(d.load*10),3,d.Stress?Red:Green,1,1,1);
            Console(d);
        }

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

        // Captions cut into the caps and plates, painted once. White paint over
        // a clear sheet, rubbed thin where hands and cloths have been.
        internal const int PlacardWidth=1024,PlacardHeight=256;
        internal const float CapPixels=29.3f;
        internal void Placards(string[] words,Rect[] places)
        {
            Clear();
            float x=8,y=PlacardHeight-38;
            for(int i=0;i<words.Length;i++)
            {
                float w=Span(words[i],2);
                if(x+w+8>PlacardWidth){x=8;y-=41;}
                Label(x/S,y/S,words[i],2,White,-1);
                places[i]=new Rect(x-6,y-5,w+4,40);
                x+=w+12;
            }
            if(y<4)throw new InvalidOperationException("Too many panel captions");
            for(int py=0;py<Height;py++)
                for(int px=0;px<Width;px++)
                {
                    int i=py*Width+px,ink=Pixels[i].g;
                    if(ink<12){Pixels[i]=new Color32(255,255,255,0);continue;}
                    float broad=Grain(px*.045f+7,py*.06f),fine=Grain(px*.34f,py*.34f+90);
                    float worn=Math.Clamp((fine*.62f+broad*.62f-.70f)*3.1f,0f,.78f);
                    Pixels[i]=new Color32(255,255,255,(byte)(ink*(1-worn)*.94f));
                }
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
