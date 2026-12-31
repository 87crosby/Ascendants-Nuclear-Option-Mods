using System;
using UnityEngine;

namespace Ka52
{
    // Everything one drawing needs, copied on the main thread. The arrays
    // belong to the drawing until it has been collected.
    internal struct MfdState
    {
        internal Readings a;
        internal float lower,upper,lowerPart,upperPart,track,speedOverGround,right,forward,brightness,now;
        internal int page,slot,pressed,hot,head;
        internal bool selecting,focused,dimming,landing;
        internal string gear;
        internal string[] alerts;
        internal bool[] severe;
        internal int alertCount;
        internal Vector2[] trend;
        internal float[] stamps;
    }

    // Four landscape displays with one row of soft keys. 720 x 456 units.
    internal sealed partial class InstrumentPanel
    {
        internal static readonly string[] Keys={"FLT","NAV","ENG","HOV","SYS","TRD","DIM","BRT"};
        static readonly string[] Titles={"FLIGHT","NAVIGATION","POWER","HOVER","SYSTEMS","TREND 30 s","TARGET"};
        const float Floor=54,Roof=396;

        internal void Page(in MfdState s)
        {
            Clear();
            switch(s.page)
            {
                case 0:FlightPage(s.a,s.lowerPart);break;
                case 1:Navigation(s);break;
                case 2:Power(s);break;
                case 3:Hover(s);break;
                case 4:Systems(s);break;
                case 6:Target(s);break;
                default:Trends(s);break;
            }
            if(!Strip(s.page==6 && s.landing?"LANDING":Titles[s.page],s.a.alert,s.a.critical,s.a.extra))
            {
                Label(430,Tall-38,"MFD",1,Text,-1);Value(490,Tall-38,s.slot+1,1,Text,-1);
                if(s.selecting || s.dimming)Item(576,"BRT",Round(s.brightness*100),"%",Green);
                else Item(596,"HDG",Round(s.a.heading)%360,null,Green,0,false,3);
            }
            KeyRow(s);
            if(s.selecting && s.focused){Cell(0,0,Wide,Tall,White,4.4f);}
        }

        void KeyRow(in MfdState s)
        {
            for(int k=0;k<8;k++)
            {
                float x=90*k+2;
                bool on=k<6 && k==s.page,hit=k==s.pressed;
                if(on)Box(x,2,86,46,Green);
                else if(hit)Box(x,2,86,46,Fill1);
                Cell(x,2,86,46,hit || k==s.hot?White:on?Green:Line1,hit || k==s.hot?3f:1.7f);
                Label(x+43,17,Keys[k],1,on?Black:k<6?Green:Text);
            }
        }

        void FlightPage(in Readings a,float rotor)
        {
            CX=308;CY=232;Ball=124;Low=124;High=370;
            Cell(2,Floor,114,Roof-Floor,Dim);Cell(120,Floor,376,Roof-Floor,Dim);Cell(500,Floor,218,Roof-Floor,Dim);
            Horizon(a.pitch,a.sine,a.cosine);
            Ladder(a.pitch,a.sine,a.cosine);
            Bank(a.sine,a.cosine);
            Datum();
            Tape(false,8,96,MathF.Max(0,a.kph));
            Tape(true,510,110,MathF.Max(0,a.agl));
            Climb(a.climb);
            Heading(a.heading,132,352,63,46);
            Label(58,377,"km/h",0,Text);Label(567,377,"AGL m",0,Text);Label(684,377,"VSI",0,Text);
            Value(712,94,Round(a.climb*10),1,a.climb<Sink?Amber:Green,1,1,1,true);
            Label(710,64,"m/s",0,Text,1);
            Row(8,104,91,"NR");Value(104,93,Round(a.main),1,RotorTone(rotor),1);
            Row(8,104,61,"FUEL");Value(92,64,Round(a.fuel*100),0,a.fuel<.2f?Amber:Green,1);Label(104,64,"%",0,Text,1);
            Row(510,622,61,"MSL");Value(622,63,Round(a.msl),a.msl>=9999.5f?0:1,Green,1);
        }

        void Navigation(in MfdState s)
        {
            const float x=182,y=225,r=120;
            Cell(2,Floor,360,Roof-Floor,Dim);
            Rose(x,y,r,s.a.heading);
            Arc(x,y,r*.5f,0,360,1.7f,Dim);
            bool moving=s.speedOverGround>1;
            if(moving)
            {
                float a=s.track-s.a.heading;
                for(int i=0;i<4;i++)Radial(x,y,a,30+i*22,30+i*22+12,2.8f,Green);
                float u=x+(r+1)*MathF.Sin(a*Rad),v=y+(r+1)*MathF.Cos(a*Rad);
                Disc(u,v,9,Black);Arc(u,v,7.5f,0,360,2.8f,Green);
            }
            Span<float> lubber=stackalloc float[]{x,y+r-2,x-8,y+r+13,x+8,y+r+13};
            Fill(lubber,White);
            Ownship(x,y,0);
            const float w=350,h=111.5f,gap=3.75f;
            float drift=s.track-s.a.heading;
            drift=(drift%360+540)%360-180;
            Readout(368,Floor+2*(h+gap),w,h,"TRACK",null,moving?Digits(Round(s.track)%360,3,0,false,true):"---".AsSpan(),4,moving?Green:Text);
            Readout(368,Floor+h+gap,w,h,"GROUND SPEED","km/h",Digits(Round(s.speedOverGround)),4,Green);
            Readout(368,Floor,w,h,"DRIFT",null,moving?Digits(Round(drift),1,0,true,true):"---".AsSpan(),4,moving?Green:Text);
        }

        // The live picture keeps its own shape between the title and the keys.
        static void TargetRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            const float room=700,span=Roof-Floor-8;
            float aspect=Math.Max(1,width)/(float)Math.Max(1,height);
            w=MathF.Min(room,span*aspect);h=w/aspect;
            x=6;y=Floor+4+(span-h)*.5f;
        }
        internal static RectInt TargetPixels(int width,int height,int across)
        {
            TargetRect(width,height,out float x,out float y,out float w,out float h);
            float s=across/720f;
            return new RectInt(Round(x*s),Round(y*s),Round(w*s),Round(h*s));
        }
        void Target(in MfdState s)
        {
            TargetRect(s.a.camW,s.a.camH,out float x,out float y,out float w,out float h);
            Cell(x-4,y-4,w+8,h+8,Dim);
            for(int i=0;i<4;i++)
            {
                float u=(i&1)==0?x-3:x+w+3,v=i<2?y-3:y+h+3,du=(i&1)==0?18:-18,dv=i<2?18:-18;
                Line(u,v,u+du,v,2.4f,Green);Line(u,v,u,v+dv,2.4f,Green);
            }
            float left=x+w+8,wide=718-left;
            if(wide<150)return;
            const float gap=3.75f,tall=(Roof-Floor-2*gap)/3;
            Readout(left,Floor+2*(tall+gap),wide,tall,"HEADING",null,Digits(Round(s.a.heading)%360,3,0,false,true),3,Green);
            Readout(left,Floor+tall+gap,wide,tall,"SPEED","km/h",Digits(Round(MathF.Max(0,s.a.kph))),3,Green);
            Readout(left,Floor,wide,tall,"AGL","m",Digits(Round(MathF.Max(0,s.a.agl))),3,Green);
        }

        void Power(in MfdState s)
        {
            const float w=177,h=230;float top=Roof-h;
            float low=s.lowerPart,high=s.upperPart;
            DialCell(2,top,w,h,"ENG 1",s.a.run1?null:"OUT",EngineTone(s.a.run1,s.a.e1),s.a.run1?s.a.e1:-1,Round(s.a.e1*100),"RPM %",.70f,1);
            DialCell(2+w+3,top,w,h,"ENG 2",s.a.run2?null:"OUT",EngineTone(s.a.run2,s.a.e2),s.a.run2?s.a.e2:-1,Round(s.a.e2*100),"RPM %",.70f,1);
            DialCell(2+2*(w+3),top,w,h,"LOWER",low<.8f?"LOW":null,RotorTone(low),low/1.2f,Round(s.lower),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            DialCell(2+3*(w+3),top,w,h,"UPPER",high<.8f?"LOW":null,RotorTone(high),high/1.2f,Round(s.upper),"ROTOR RPM",.8f/1.2f,1.1f/1.2f);
            float b=top-3-Floor;
            Readout(2,Floor,236,b,"SPEED","km/h",Digits(Round(MathF.Max(0,s.a.kph))),3,Green);
            Readout(242,Floor,236,b,"V/S","m/s",Digits(Round(s.a.climb*10),1,1,true),3,Green);
            Readout(482,Floor,236,b,"FUEL","%",Digits(Round(s.a.fuel*100)),3,s.a.fuel<.1f?Red:s.a.fuel<.2f?Amber:Green);
        }

        void Hover(in MfdState s)
        {
            const float x=182,y=225,r=142;
            Cell(2,Floor,360,Roof-Floor,Dim);
            float speed=MathF.Sqrt(s.right*s.right+s.forward*s.forward),range=speed>10?40:speed>4?10:4;
            Line(x-r-8,y,x+r+8,y,1.8f,Line1);Line(x,y-r-8,x,y+r+8,1.8f,Line1);
            Arc(x,y,r,0,360,2f,Dim);Arc(x,y,r*.5f,0,360,2f,Dim);
            for(int i=-4;i<=4;i++)
            {
                if(i==0)continue;
                float d=i*r*.25f;
                Line(x+d,y-6,x+d,y+6,2f,Green);Line(x-6,y+d,x+6,y+d,2f,Green);
            }
            float k=MathF.Min(1,range/MathF.Max(.01f,speed))/range*r,u=x+s.right*k,v=y+s.forward*k;
            Ownship(x,y,0);
            Line(x,y,u,v,3.4f,Green);
            Disc(u,v,11,Black);Arc(u,v,9,0,360,3f,Green);
            Label(14,Roof-24,"RANGE",0,Text,-1);Value(14,Roof-48,(int)range,1,Green,-1);Label(range>9?46:32,Roof-48,"m/s",0,Text,-1);
            const float w=350,h=82.7f,gap=3.75f;
            Readout(368,Floor+3*(h+gap),w,h,"FORWARD","m/s",Digits(Round(s.forward*10),1,1,true),3,Green);
            Readout(368,Floor+2*(h+gap),w,h,"RIGHT","m/s",Digits(Round(s.right*10),1,1,true),3,Green);
            Readout(368,Floor+h+gap,w,h,"VERTICAL","m/s",Digits(Round(s.a.climb*10),1,1,true),3,s.a.climb<Sink?Amber:Green);
            Readout(368,Floor,w,h,"AGL","m",Digits(Round(MathF.Max(0,s.a.agl))),3,Green);
        }

        void Systems(in MfdState s)
        {
            Cell(2,Floor,186,242,Dim);
            Planform(95,Floor+121,s.a.zones);
            // Undercarriage state above the plan view.
            bool down=s.gear=="DOWN",up=s.gear=="UP",moving=s.gear=="MOVE";
            Cell(2,Floor+246,186,Roof-Floor-246,moving?Amber:Dim);
            Label(14,Roof-26,"GEAR",1,Text,-1);
            Label(95,Floor+258,down?"DOWN":up?"UP":moving?"TRANSIT":"---",moving?2:3,down?Green:up?Text:Amber);
            FuelCell(192,Roof-76,526,76,s.a.fuel,s.a.kg);
            const float row=36.5f,gap=4.4f;
            float Y(int i)=>Roof-76-(i+1)*(row+gap);
            int outs=(s.a.run1?0:1)+(s.a.run2?0:1),slow=(s.a.run1 && s.a.e1<.7f?1:0)+(s.a.run2 && s.a.e2<.7f?1:0);
            StatusRow(192,Y(0),526,row,"ENGINES",outs>0?2:slow>0?1:0);
            if(outs+slow==0)State("NORMAL",0,Green);
            if(slow>0)State("LOW",slow,Amber);
            if(outs>0)State("OUT",outs,Red);
            float worst=MathF.Min(s.lowerPart,s.upperPart);
            StatusRow(192,Y(1),526,row,"ROTORS",worst<.55f?2:worst<.8f?1:0);
            State(worst<.8f?"LOW":"NORMAL",0,RotorTone(worst));
            StatusRow(192,Y(2),526,row,"AIRFRAME",s.a.lost+s.a.low>0?2:s.a.damaged>0?1:0);
            if(s.a.lost+s.a.low+s.a.damaged==0)State("NORMAL",0,Green);
            if(s.a.damaged>0)State("DMG",s.a.damaged,Amber);
            if(s.a.low>0)State("LOW",s.a.low,Red);
            if(s.a.lost>0)State("LOST",s.a.lost,Red);
            float h=Y(2)-gap-Floor;
            Cell(192,Floor,526,h,Dim);
            if(s.alertCount==0){Label(455,Floor+h*.5f-9,"NO ACTIVE ALERTS",1,Text);return;}
            for(int i=0;i<Math.Min(3,s.alertCount);i++)
            {
                var tone=s.severe[i]?Red:Amber;
                float y=Floor+h-31-i*36;
                Box(204,y,5,20,tone);Label(220,y+1,s.alerts[i],1,tone,-1);
            }
            if(s.alertCount>3)Value(706,Floor+12,s.alertCount-3,1,Text,1,1,0,true);
        }

        // True simulation times are kept, so a pause or a spell outside the
        // cockpit never shows as an invented stretch of steady flight.
        void Trends(in MfdState s)
        {
            const float h=169,x0=196,x1=704,span=30;
            for(int channel=0;channel<2;channel++)
            {
                float y=channel==0?Roof-h:Floor,current=channel==0?MathF.Max(0,s.a.agl):MathF.Max(0,s.a.kph);
                Cell(2,y,716,h,Dim);
                Label(14,y+h-26,channel==0?"AGL":"SPEED",1,Text,-1);
                Label(14,y+18,channel==0?"m":"km/h",0,Text,-1);
                Value(14,y+h-82,Round(current),current>=9999?2:4,Green,-1);
                float peak=MathF.Max(current,channel==0?100:60);
                for(int i=0;i<s.stamps.Length;i++)
                    if(s.stamps[i]>0 && s.now-s.stamps[i]<=span)peak=MathF.Max(peak,s.trend[i][channel]);
                float top=MathF.Ceiling(peak/50)*50,b=y+30,t=y+h-16,scale=(t-b)/top;
                for(int i=0;i<=6;i++)Line(x0+(x1-x0)*i/6,b,x0+(x1-x0)*i/6,t,1.5f,Dim);
                for(int i=0;i<=2;i++)Line(x0,b+(t-b)*i/2,x1,b+(t-b)*i/2,1.5f,i==0?Line1:Dim);
                Value(x0-8,b-5,0,5,Text,1);Value(x0-8,t-9,Round(top),5,Text,1);
                Label(x0,y+11,"-30 s",5,Text,-1);Label(x1,y+11,"NOW",5,Text,1);
                float px=x1,py=b+current*scale,age=0;
                for(int i=0;i<s.stamps.Length;i++)
                {
                    int j=(s.head-i+s.stamps.Length)%s.stamps.Length;
                    float sec=s.now-s.stamps[j];
                    if(sec>span || s.stamps[j]<=0)break;
                    float u=x1-sec*(x1-x0)/span,v=b+s.trend[j][channel]*scale;
                    if(sec-age<1.1f)Line(px,py,u,v,3f,Green);
                    age=sec;px=u;py=v;
                }
                Disc(x1,b+current*scale,5,White);
            }
        }
    }
}
