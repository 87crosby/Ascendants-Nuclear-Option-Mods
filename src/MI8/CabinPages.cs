using System;
using UnityEngine;

namespace Mi8
{
    internal sealed partial class InstrumentPanel
    {
        internal void Flight(in Readings a)
        {
            Clear();
            Cell(2,2,114,476,Dim);Cell(120,2,376,476,Dim);Cell(500,2,218,476,Dim);
            Horizon(a.pitch,a.sine,a.cosine);
            Ladder(a.pitch,a.sine,a.cosine);
            Bank(a.sine,a.cosine);
            Datum();
            Tape(false,8,96,MathF.Max(0,a.kph));
            Tape(true,510,110,MathF.Max(0,a.agl));
            Climb(a.climb);
            Value(712,44,Round(a.climb*10),1,a.climb<Sink?Amber:Green,1,1,1,true);
            Label(710,13,"m/s",0,Text,1);
            Heading(a.heading,132,352,14,50);
            Label(58,449,"km/h",0,Text);Label(567,449,"AGL m",0,Text);Label(684,449,"VSI",0,Text);
            float rotor=a.main/Airframe.MainRpm;
            Row(8,104,42,"NR");Value(104,44,Round(a.main),1,RotorTone(rotor),1);
            Row(8,104,10,"FUEL");Value(92,13,Round(a.fuel*100),0,a.fuel<.2f?Amber:Green,1);Label(104,13,"%",0,Text,1);
            Row(510,622,10,"MSL");Value(622,12,Round(a.msl),a.msl>=9999.5f?0:1,Green,1);
            if(!Strip("FLIGHT",a.alert,a.critical,a.extra))Power(a);
        }

        internal void Systems(in Readings a)
        {
            Clear();
            const float w=177,top=248,h=230;
            var one=EngineTone(a.run1,a.e1);var two=EngineTone(a.run2,a.e2);
            float main=a.main/Airframe.MainRpm,tail=a.tail/Airframe.TailVisualRpm;
            var hub=RotorTone(main);var fan=RotorTone(tail);
            // Rotor scales end at 120 percent, so normal speed has room above it.
            DialCell(2,top,w,h,"ENG 1",a.run1?null:"OUT",one,a.run1?a.e1:-1,Round(a.e1*100),"RPM %",.70f,1);
            DialCell(2+w+3,top,w,h,"ENG 2",a.run2?null:"OUT",two,a.run2?a.e2:-1,Round(a.e2*100),"RPM %",.70f,1);
            DialCell(2+2*(w+3),top,w,h,"MAIN",main<.8f?"LOW":null,hub,main/1.2f,Round(a.main),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            DialCell(2+3*(w+3),top,w,h,"TAIL",tail<.8f?"LOW":null,fan,tail/1.2f,Round(a.tail),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            Cell(2,2,186,242,Dim);
            Planform(95,123,a.zones);
            FuelCell(192,168,526,76,a.fuel,a.kg);
            const float row=36.5f,gap=5.3f;
            float Y(int i)=>2+(3-i)*(row+gap);
            int outs=(a.run1?0:1)+(a.run2?0:1),slow=(a.run1 && a.e1<.7f?1:0)+(a.run2 && a.e2<.7f?1:0);
            StatusRow(192,Y(0),526,row,"ENGINES",outs>0?2:slow>0?1:0);
            if(outs+slow==0)State("NORMAL",0,Green);
            if(slow>0)State("LOW",slow,Amber);
            if(outs>0)State("OUT",outs,Red);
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
        internal static void VideoRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            const float room=712,span=468,pixel=720f/540*182/244;
            float aspect=Math.Max(1,width)/(float)Math.Max(1,height)*pixel;
            w=MathF.Min(room,span*aspect);h=w/aspect;
            x=(720-w)*.5f;y=6+(span-h)*.5f;
        }

        // The same place in pixels of the whole sheet, above a foot of its own.
        internal static RectInt VideoPixels(int width,int height,int across,int up,int foot)
        {
            VideoRect(width,height,out float x,out float y,out float w,out float h);
            float s=across/720f;
            return new RectInt(Round(x*s),foot+Round(y*s),Round(w*s),Round(h*s));
        }

        internal void Camera(in Readings a,bool landing)
        {
            Clear();
            VideoRect(a.camW,a.camH,out float x,out float y,out float w,out float h);
            Cell(x-4,y-4,w+8,h+8,Dim);
            for(int i=0;i<4;i++)
            {
                float u=(i&1)==0?x-3:x+w+3,v=i<2?y-3:y+h+3,du=(i&1)==0?18:-18,dv=i<2?18:-18;
                Line(u,v,u+du,v,2.4f,Green);Line(u,v,u,v+dv,2.4f,Green);
            }
            if(Strip(landing?"LANDING":"TARGET",a.alert,a.critical,a.extra))return;
            Power(a);
        }
        void Power(in Readings a)
        {
            float rotor=a.main/Airframe.MainRpm;
            Item(206,"ENG 1",Round(a.e1*100),"%",EngineTone(a.run1,a.e1));
            Item(388,"ENG 2",Round(a.e2*100),"%",EngineTone(a.run2,a.e2));
            Item(570,"NR",Round(rotor*100),"%",RotorTone(rotor));
        }
    }
}
