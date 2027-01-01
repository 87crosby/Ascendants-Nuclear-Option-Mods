using System;
using UnityEngine;

namespace B58
{
    // ENG: four J79 in four columns as they hang under the wing, below them the fuel by tank and the centre of gravity. It is the page of the
    // engine display, a small one toed in beside the right main display: no type below cut 1.
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(in Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;
        static string State(in Readings.Engine e,out Color32 tone)
        {
            tone=e.gone||e.fire?Fire:e.off||e.damaged?Amber:Green;
            return e.gone?"LOST":e.fire?"FIRE":e.off?"OFF":e.wet>.5f?"REHEAT":e.rpm<.35f?"IDLE":"DRY";
        }
        const float Military=46.3f/69.4f;                     // dry share of the full thrust: Flight.DryThrust and ReheatThrust
        static readonly string[] EngineRows={"THR","RPM","EGT","FF","NOZ","SPK"};

        internal void Engines(Readings r)
        {
            Clear(Ink);
            const int left=88,step=110,w=106;
            float flow=60*(r.imperial?2.2046f:1);
            Label(4,662,"ENG",1,Text,-1);Label(4,592,"KN",1,Text,-1);Label(4,520,"SPIKE",1,Dim,-1);
            for(int i=0;i<Readings.Jets;i++)
            {
                ref var e=ref r.engines[i];
                int x=left+i*step;
                var tone=Health(e);
                string state=State(e,out var light);if(state=="REHEAT")state="A/B";        // room for four letters
                Value(x+14,663,i+1,3,White);
                if(e.gone||e.fire){Box(x+28,660,w-28,34,Fire);Fit(x+28+(w-28)/2,666,state,1,Ink,w-32,0);}
                else Fit(x+w-2,666,state,1,light,w-30,1);
                // Thrust as a column, white mark = full dry power. Beside it the inlet from above with its cone.
                const int by=512,bh=140;
                Frame(x+2,by,34,bh,2,e.gone?Fire:Rim);
                if(!e.gone){Box(x+6,by+4,26,Round(Clamp(e.total,0,1)*(bh-8)),e.wet>.5f && tone.r<100?White:tone);}
                Box(x+1,by+4+Round(Military*(bh-8)),38,3,White);
                Inlet(x+74,by,bh,e);
            }
            for(int k=0;k<EngineRows.Length;k++)
            {
                int y=462-44*k;
                Box(4,y+38,Width-8,1,Rim);
                Label(4,y+4,EngineRows[k],1,Text,-1);
                Label(84,y+4,k==0?"KN":k==2?"°C":k==3?r.imperial?"LB/M":"KG/M":"%",0,Text,1,0);
                for(int i=0;i<Readings.Jets;i++)
                {
                    ref var e=ref r.engines[i];
                    float v=k switch{0=>e.dry+e.wet,1=>e.rpm*100,2=>e.egt,3=>e.flow*flow,4=>e.nozzle*100,_=>e.spike*100};
                    ValueFit(left+i*step+w-4,y,e.gone?int.MinValue:Round(v),3,e.gone?Dim:k==5?Green:Health(e),w-8,1);
                }
            }
            Box(4,236,Width-8,2,Edge);
            // Fuel by tank from left to right as the tanks lie in the aircraft.
            var fuel=FuelTone(r.fuel);
            Label(4,206,"FUEL",1,Text,-1);Label(148,206,r.imperial?"KLB":"T",1,Text,1);
            ValueFit(148,160,Round(Load(r,r.fuelKg)*10),4,fuel,142,1,2,1);
            Label(148,136,"%",1,Text,1);ValueFit(126,136,Round(r.fuel*100),1,fuel,60,1);
            for(int i=0;i<r.tankCount;i++)
            {
                int slot=TankSlot(r.tanks[i].name);
                if(slot<0)continue;
                ref var t=ref r.tanks[i];
                float level=t.capacity>0?t.level/t.capacity:0;
                int x=164+slot*52;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Frame(x,162,44,66,2,c);
                if(t.gone)Label(x+22,184,"X",1,Fire);else Box(x+4,166,36,Round(Clamp(level,0,1)*58),c);
                Label(x+22,136,Slots_[slot],1,Text,0,0);
            }
            Gravity(r,4,84,Width-8,44);
            Head("ENG",r);
            Tabs(Touch.Eng);
        }
        /// <summary>Front of an engine pod seen from above, air from the top: lip, spike and the way it can go.</summary>
        void Inlet(int cx,int y,int h,in Readings.Engine e)
        {
            var c=e.gone?Fire:Text;
            const int half=25;
            int lip=y+h-62;
            for(int d=-1;d<=1;d+=2){Stroke(cx+d*half*.72f,lip,cx+d*half,lip-26,2,c);Stroke(cx+d*half,lip-26,cx+d*half,y,2,c);}
            if(e.gone){Stroke(cx-18,y+10,cx+18,y+60,3,Fire);Stroke(cx-18,y+60,cx+18,y+10,3,Fire);return;}
            float out_=Clamp(e.spike,0,1)*28,tip=lip+30+out_;
            // Scale of the travel, 0 and full.
            Box(cx+half+2,lip+30,5,2,Dim);Box(cx+half+2,lip+58,5,2,Dim);
            Point(cx,tip);Point(cx+13,tip-34);Point(cx+15,lip-16);Point(cx-15,lip-16);Point(cx-13,tip-34);Fill(e.spike>.02f?White:Green);
            // Fan face behind it: it lights up with the speed of the engine.
            Box(cx-half+4,y+20,2*half-8,8,Mix(Ink,Green,(int)(230*Clamp(e.rpm,0,1))));
            for(int k=0;k<3;k++)Box(cx-half+4,y+4+k*5,2*half-8,2,e.wet>.5f?White:Well);
        }
        static readonly string[] Slots_={"LO","LI","FWD","CTR","AFT","RI","RO"};
        /// <summary>Place of a tank in the row of bars, -1 = no tank.</summary>
        internal static int TankSlot(string part)=>part switch{"wing2_L"=>0,"wing1_L"=>1,"fuselage_F"=>2,"B58"=>3,"fuselage_R"=>4,"wing1_R"=>5,"wing2_R"=>6,_=>-1};
        const float CgLow=20,CgHigh=32;                       // ends of the scale, % of the mean chord
        /// <summary>Centre of gravity on one line: name, value, scale with the allowed band.</summary>
        void Gravity(Readings r,int x,int y,int w,int h)
        {
            bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;
            var tone=ok?Green:Amber;
            Label(x,y+10,"CG",1,Text,-1);ValueFit(x+124,y+6,Round(r.cg*10),3,tone,86,1,2,1);Label(x+144,y+10,"%",1,Text,1);
            int from=x+168,to=x+w-10;
            int X(float v)=>from+Round((Clamp(v,CgLow,CgHigh)-CgLow)/(CgHigh-CgLow)*(to-from));
            Box(from,y+6,to-from,14,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,y+6,Math.Max(2,b-a),14,Mix(Green,Ink,120));Box(a-1,y+2,3,22,Green);Box(b-1,y+2,3,22,Green);
            Arrow(X(r.cg),y+16,180,10,20,ok?White:Amber);
        }
    }
}
