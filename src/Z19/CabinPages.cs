using System;
using UnityEngine;

namespace Z19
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

        // The game's fan speed is a load figure far above what blades of this length can do. The page shows the speed of the
        // drawn blades (TailSpin), which keeps the same ratio.
        internal static float TailRotorRpm(float fan)=>fan*(Airframe.TailVisualRpm/Airframe.TailRpm);

        internal void Systems(in Readings a)
        {
            Clear();
            const float w=177,top=248,h=230;
            var one=EngineTone(a.run1,a.e1);var two=EngineTone(a.run2,a.e2);
            float main=a.main/Airframe.MainRpm,tail=a.tail/Airframe.TailRpm;
            var hub=RotorTone(main);var fan=RotorTone(tail);
            // Rotor scales end at 120 percent, so normal speed has room above it.
            DialCell(2,top,w,h,"ENG 1",a.run1?null:"OUT",one,a.run1?a.e1:-1,Round(a.e1*100),"RPM %",.70f,1);
            DialCell(2+w+3,top,w,h,"ENG 2",a.run2?null:"OUT",two,a.run2?a.e2:-1,Round(a.e2*100),"RPM %",.70f,1);
            DialCell(2+2*(w+3),top,w,h,"MAIN",main<.8f?"LOW":null,hub,main/1.2f,Round(a.main),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            DialCell(2+3*(w+3),top,w,h,"TAIL",tail<.8f?"LOW":null,fan,tail/1.2f,Round(TailRotorRpm(a.tail)),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            Cell(2,2,186,242,Dim);
            Planform(95,123,a.zones);
            FuelCell(192,180,526,64,a.fuel,a.kg);
            const float row=31,gap=4,stores=68;
            float Y(int i)=>stores+gap+2+(2-i)*(row+gap);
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
            if(a.low>0)State("CRIT",a.low,Red);
            if(a.lost>0)State("LOST",a.lost,Red);
            Stores(192,2,526,stores,a.stores,a.rounds,a.selected);
            if(Strip("SYSTEMS",a.alert,a.critical,a.extra))return;
            Item(596,"HDG",Round(a.heading)%360,null,Green,0,false,3);
        }

        // Two pylons under each stub wing, as the pilot would count them from port
        // to starboard: outer left, inner left, inner right, outer right.
        void Stores(float x,float y,float w,float h,string[] names,int[] rounds,int selected)
        {
            const int count=4;const float gap=4;
            float cell=(w-gap*(count-1))/count;
            for(int i=0;i<count;i++)
            {
                float left=x+i*(cell+gap),mid=left+cell*.5f;
                int n=rounds!=null && i<rounds.Length?rounds[i]:-1;
                bool active=(selected>>i&1)!=0;
                Cell(left,y,cell,h,n==-2?Red:active?Green:Dim,active?2.4f:1.7f);
                string name=n==-2?"LOST":n<0?"EMPTY":names!=null && i<names.Length && !string.IsNullOrEmpty(names[i])?names[i]:"STORE";
                Label(mid,y+h-23,name,0,n==-2?Red:n<0?Line1:active?Green:Text);
                if(n>=0)Value(mid,y+10,n,2,n==0?Amber:Green);
                else {Box(mid-14,y+18,28,2,n==-2?Red:Line1);}
                Box(left+6,y+7,2,10,Line1);Box(left+cell-8,y+7,2,10,Line1);
            }
        }

        // The live picture keeps its own shape inside the space below the strip.
        internal void VideoRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            const float room=712,span=468,pixel=720f/540*182/244;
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
            Item(206,"ENG 1",Round(a.e1*100),"%",EngineTone(a.run1,a.e1));
            Item(388,"ENG 2",Round(a.e2*100),"%",EngineTone(a.run2,a.e2));
            Item(570,"NR",Round(rotor*100),"%",RotorTone(rotor));
        }
    }
}
