using System;
using UnityEngine;

namespace MIG31.Runtime
{
    // Values copied from the aircraft on the main thread.
    internal struct FlightState
    {
        internal float heading,kmh,altitude,pitch,bank,climb,fuel,mach;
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

        // Pilot's auxiliary flight page, 181 by 178 mm.
        internal const int PageSize=640;
        internal void Flight(in FlightState d)
        {
            Clear();
            CX=237;CY=258;Ball=112;Low=122;High=394;reach=92;PitchScale=5.2f;
            Heading(Course(d.heading),84,312,430,46);
            if(float.IsNaN(d.pitch) || float.IsNaN(d.bank))Label(CX,CY-10,"ATT",3,Amber);
            else
            {
                float sine=-MathF.Sin(d.bank*Rad),cosine=MathF.Cos(d.bank*Rad);
                Horizon(d.pitch,sine,cosine);Ladder(d.pitch,sine,cosine);Bank(sine,cosine);Datum();
            }
            Label(6,High+13,"km/h",0,Text,-1);Label(474,High+13,"ALT m",0,Text,1);
            Tape(false,6,84,d.kmh);Tape(true,380,94,d.altitude);
            Readout(5,6,132,98,"MACH",null,Digits(Round(d.mach*100),1,2,false),3,Green);
            Readout(143,6,132,98,"V/S","m/s",Digits(Round(d.climb),1,0,true),3,d.climb<Sink?Amber:Green);
            var tone=d.fuel<.05f?Red:d.fuel<.15f?Amber:Green;
            Cell(281,6,194,98,tone.Equals(Green)?Dim:tone,tone.Equals(Green)?1.7f:2.4f);
            Label(293,78,"FUEL",1,Text,-1);Label(463,80,"%",0,Text,1);
            Value(461,44,Round(d.fuel*100),2,tone,1);
            Cell(293,16,170,20,Line1);
            if(d.fuel>0)Box(296.5f,19.5f,163*Math.Clamp(d.fuel,0f,1f),13,tone.Equals(Green)?Fuel:tone);
        }

    }
}
