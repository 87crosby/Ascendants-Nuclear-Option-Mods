using System;
using UnityEngine;

namespace Z11
{
    internal sealed partial class InstrumentPanel
    {
        internal void Flight(in Readings a)
        {
            // Portrait page before each seat, 540 by 720 units: attitude and tapes above, drive and fuel below.
            Clear();
            Cell(2,236,102,424,Dim);Cell(108,236,320,424,Dim);Cell(432,236,106,424,Dim);
            Horizon(a.pitch,a.sine,a.cosine);
            Ladder(a.pitch,a.sine,a.cosine);
            Bank(a.sine,a.cosine);
            Datum();
            Tape(false,8,92,MathF.Max(0,a.kph));
            Tape(true,437,97,MathF.Max(0,a.agl));
            Heading(a.heading,118,300,240,46);
            Label(53,634,"km/h",0,Text);Label(485,634,"AGL m",0,Text);
            Cell(2,2,102,230,Dim);
            Climb(a.climb);
            Label(12,212,"VSI",0,Text,-1);Label(98,212,"m/s",0,Text,1);
            Value(94,8,Round(a.climb*10),1,a.climb<Sink?Amber:Green,1,1,1,true);
            float rotor=a.main/Airframe.MainRpm;
            DialCell(108,2,158,230,"ENGINE",a.running?null:"OUT",EngineTone(a.running,a.turbine),a.running?a.turbine:-1,Round(a.turbine*100),"RPM %",.70f,1);
            DialCell(270,2,158,230,"ROTOR",rotor<.8f?"LOW":null,RotorTone(rotor),rotor/1.2f,Round(a.main),"RPM",.8f/1.2f,1.1f/1.2f);
            var tint=a.fuel<.10f?Red:a.fuel<.20f?Amber:Green;
            Cell(432,2,106,230,a.fuel<.20f?tint:Dim);
            Label(485,207,"FUEL",1,a.fuel<.20f?White:Text);
            Cell(470,68,30,130,Line1);Box(473.5f,71.5f,23,123*Math.Clamp(a.fuel,0f,1f),a.fuel<.20f?tint:Fuel);
            Value(498,38,Round(a.fuel*100),1,tint,1);Label(503,39,"%",0,Text,-1);
            Value(498,12,a.kg,1,tint,1);Label(503,13,"kg",0,Text,-1);
            if(!Strip("FLIGHT",a.alert,a.critical,a.extra))Item(300,"MSL",Round(a.msl),"m",Green);
        }

        internal void Systems(in Readings a)
        {
            Clear();
            const float w=177,top=248,h=230;
            var drive=EngineTone(a.running,a.turbine);
            float main=a.main/Airframe.MainRpm,tail=a.tail/Airframe.TailVisualRpm;
            var hub=RotorTone(main);var fan=RotorTone(tail);
            // Rotor scales end at 120 percent, so normal speed has room above it.
            DialCell(2,top,w,h,"ENGINE",a.running?null:"OUT",drive,a.running?a.turbine:-1,Round(a.turbine*100),"RPM %",.70f,1);
            DialCell(2+w+3,top,w,h,"POWER",null,Green,a.power,Round(a.power*100),"OF 632 kW",0,0);
            DialCell(2+2*(w+3),top,w,h,"MAIN",main<.8f?"LOW":null,hub,main/1.2f,Round(a.main),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            DialCell(2+3*(w+3),top,w,h,"TAIL",tail<.8f?"LOW":null,fan,tail/1.2f,Round(a.tail),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            Cell(2,2,186,242,Dim);
            Planform(95,123,a.zones);
            FuelCell(192,168,526,76,a.fuel,a.kg);
            const float row=36.5f,gap=5.3f;
            float Y(int i)=>2+(3-i)*(row+gap);
            bool slow=a.running && a.turbine<.7f;
            StatusRow(192,Y(0),526,row,"ENGINE",!a.running?2:slow?1:0);
            State(!a.running?"OUT":slow?"LOW":"NORMAL",0,drive);
            float worst=MathF.Min(main,tail);
            StatusRow(192,Y(1),526,row,"ROTORS",worst<.55f?2:worst<.8f?1:0);
            State(worst<.8f?"LOW":"NORMAL",0,RotorTone(worst));
            StatusRow(192,Y(2),526,row,"AIRFRAME",a.lost+a.low>0?2:a.damaged>0?1:0);
            if(a.lost+a.low+a.damaged==0)State("NORMAL",0,Green);
            if(a.damaged>0)State("DMG",a.damaged,Amber);
            if(a.low>0)State("LOW",a.low,Red);
            if(a.lost>0)State("LOST",a.lost,Red);
            Cell(192,Y(3),526,row,Dim);
            Label(204,Y(3)+10,"V/S",1,Text,-1);Value(344,Y(3)+10,Round(a.climb*10),1,Green,1,1,1,true);Label(350,Y(3)+10,"m/s",0,Text,-1);
            Label(470,Y(3)+10,"AGL",1,Text,-1);Value(680,Y(3)+10,Round(MathF.Max(0,a.agl)),1,Green,1);Label(706,Y(3)+10,"m",0,Text,1);
            if(Strip("SYSTEMS",a.alert,a.critical,a.extra))return;
            Item(596,"HDG",Round(a.heading)%360,null,Green,0,false,3);
        }

        // The live picture keeps its own shape inside the space below the strip.
        internal void VideoRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            const float room=712,span=468,pixel=720f/540*Dims.CentreHeight/Dims.CentreWidth;
            float aspect=Math.Max(1,width)/(float)Math.Max(1,height)*pixel;
            w=MathF.Min(room,span*aspect);h=w/aspect;
            x=(720-w)*.5f;y=6+(span-h)*.5f;
        }

        internal void Camera(in Readings a)
        {
            Clear();
            VideoRect(a.camW,a.camH,out float x,out float y,out float w,out float h);
            Cell(x-4,y-4,w+8,h+8,Dim);
            for(int i=0;i<4;i++)
            {
                float u=(i&1)==0?x-3:x+w+3,v=i<2?y-3:y+h+3,du=(i&1)==0?18:-18,dv=i<2?18:-18;
                Line(u,v,u+du,v,2.4f,Green);Line(u,v,u,v+dv,2.4f,Green);
            }
            if(Strip("TARGET",a.alert,a.critical,a.extra))return;
            Power(a);
        }
        void Power(in Readings a)
        {
            float rotor=a.main/Airframe.MainRpm;
            Item(222,"ENG",Round(a.turbine*100),"%",EngineTone(a.running,a.turbine));
            Item(396,"PWR",Round(a.power*100),"%",Green);
            Item(570,"NR",Round(rotor*100),"%",RotorTone(rotor));
        }
    }
}
