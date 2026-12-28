using System;
using UnityEngine;

namespace MH47
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(in Readings.Engine e)=>e.gone||e.failed?Fire:e.damaged||e.off?Amber:Green;
        static string State(in Readings.Engine e,out Color32 tone)
        {
            tone=Health(e);
            return e.gone?"LOST":e.failed?"FAIL":e.off?e.gas>.1f?"SPOOL":"OFF":e.share<.06f?"IDLE":"RUN";
        }
        /// <summary>Fuel flow for one hour, in steps of five.</summary>
        static int Hourly(Readings r,float flow)=>Round(flow*720*(r.imperial?2.2046f:1))*5;
        /// <summary>Hit points of one part, by its name in the plan.</summary>
        static float Part(Readings r,string part,bool right)
        {
            for(int i=0;i<Plan.Length;i++)if(Plan[i].part==part)return r.health[r.Health(i,right)];
            return 100;
        }
        static Color32 Tone(float hp,Color32 sound)=>hp<0?Fire:hp<Readings.Weak?Amber:sound;

        /// <summary>Power: the two turboshafts, and the drive system that joins them and both rotors.</summary>
        internal void Engines(Readings r)
        {
            Clear(Ink);
            for(int side=0;side<2;side++)
            {
                ref var e=ref r.engines[side];
                int x=4+side*262;const int w=258;
                string state=State(e,out var tone);
                bool dead=e.gone;
                Frame(x,474,w,220,2,tone.r>200?tone:Rim);
                Label(x+9,662,side==0?"ENG 1":"ENG 2",1,Text,-1);Label(x+w-9,662,state,1,tone,1);
                const int cy=574;
                int cx=x+74;
                Dial(cx,cy,50,e.torque/1.4f,.91f,tone,dead);
                ValueFit(cx,cy-13,Round(e.torque*100),2,dead?Dim:Green,72);
                Label(cx,484,"TORQUE %",0,Text);
                void Row(int y,string label,int number,Color32 c)
                {
                    Label(x+150,y+31,label,0,Text,-1);ValueFit(x+w-9,y,number,2,dead?Dim:c,98,1);
                }
                Row(594,"GAS %",Round(e.gas*100),Green);
                Row(538,"EGT EST",Round(e.egt),e.egt>950?Amber:Green);
                Row(482,r.imperial?"LB/H":"KG/H",Hourly(r,e.flow),Green);
            }
            Drive(r);
            Head("PWR",r);
            Tabs(6);
        }

        /// <summary>
        /// Drive system from the left side, nose to the left: both engines work on the combining gearbox at the foot of the aft pylon, one shaft goes
        /// up to the aft gearbox, the synchronising shaft runs along the back to the forward one. Everything takes the colour of the part that carries it.
        /// </summary>
        void Drive(Readings r)
        {
            const int fx=84,ax=440,cx=338,shaft=372,upper=418,comb=338;
            float front=Part(r,"pylon_F",false),aft=Part(r,"pylon_A",false),body=Part(r,"MH47",false),cabin=Part(r,"cabin_F",false),rear=Part(r,"fuselage_R",false);
            var ft=Tone(front,Green);var at=Tone(aft,Green);var ct=Tone(rear,Green);
            // Rotors with the lean of their masts.
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                int x=i==0?fx:ax,foot=i==0?shaft+20:upper+18,hub=i==0?432:458;
                float lean=i==0?9:4,s=MathF.Sin(lean*Rad),c=MathF.Cos(lean*Rad),l=76*Clamp(o.gone?1:o.blades,.15f,1);
                float hx=x-s*(hub-foot);
                var disc=o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:o.stopped?Dim:Green;
                Stroke(x,foot,hx,hub,5,i==0?ft:at);
                if(o.gone)Dashes(hx-76*c,hub-76*s,hx+76*c,hub+76*s,3,9,7,Fire);
                else{Stroke(hx-l*c,hub-l*s,hx+l*c,hub+l*s,4.4f,disc);Disc(hx,hub,7,disc);}
            }
            void Gearbox(int x,int y,int w,string name,Color32 c){Box(x-w/2,y-20,w,40,Ink);Frame(x-w/2,y-20,w,40,3,c);Label(x,y-10,name,1,c);}
            // Synchronising shaft in the tunnel: forward pylon, cabin, centre body, aft body.
            Shaft(fx+34,fx+68,shaft,front);Shaft(fx+74,fx+124,shaft,cabin);Shaft(fx+130,cx-52,shaft,body);Shaft(cx-46,cx-4,shaft,rear);
            Stroke(cx-2,shaft,cx-2,comb+20,3,ct);
            foreach(int x in Bearings)Stroke(x,shaft-9,x,shaft+9,3,Text);
            Stroke(cx+30,comb+10,ax-10,upper-18,5,rear<0||aft<0?Fire:at);
            Gearbox(fx,shaft,68,"FWD",ft);Gearbox(ax,upper,68,"AFT",at);Gearbox(cx,comb,78,"COMB",ct);
            // Engines: they stand on both sides of the aft pylon, drawn one below the other.
            for(int side=1;side>=0;side--)
            {
                ref var e=ref r.engines[side];
                int y=300-side*36;var burn=Health(e);
                Stroke(cx+(side==0?14:-14),comb-20,cx+(side==0?14:-14),y+15,3,burn);
                Box(cx-39,y-15,150,30,Ink);Frame(cx-39,y-15,150,30,2,burn);
                if(e.power>5 && !e.gone)Box(cx-36,y-12,Round(Clamp(e.share,0,1)*144),24,Mix(burn,Ink,120));
                Label(cx+36,y-9,side==0?"ENG 1":"ENG 2",0,e.gone?Fire:White);
            }
            // What goes forward through the shaft.
            Label(10,322,"SYNC SHAFT",0,Text,-1);
            if(r.shaftCut)Label(10,288,"CUT",2,Fire,-1);else Pair_(176,290,Round(r.rotors[0].power/10)*10,"KW",0,120);
            Label(10,262,"GEARBOX LOAD",0,TorqueTone(r.torque).g>200?Text:TorqueTone(r.torque),-1);Pair_(262,260,Round(r.torque*100),"%",0,66);
            void Line(int row,string label,float a,float b,Color32 ta,Color32 tb,int decimals=0,bool degrees=false,bool signed=false)
            {
                int y=212-row*38;
                Box(4,y-7,520,2,Rim);
                Label(264,y,label,1,Text);
                if(r.rotors[0].gone)Label(100,y,"---",2,Fire);else Value(100,y-1,Round(a*(decimals>0?10:1)),2,ta,0,1+decimals,decimals,signed,degrees);
                if(r.rotors[1].gone)Label(428,y,"---",2,Fire);else Value(428,y-1,Round(b*(decimals>0?10:1)),2,tb,0,1+decimals,decimals,signed,degrees);
            }
            ref var p=ref r.rotors[0];ref var q=ref r.rotors[1];
            Line(0,"ROTOR %",p.speed*100,q.speed*100,RotorTone(r,p),RotorTone(r,q));
            Line(1,"KW",Round(p.power/10)*10,Round(q.power/10)*10,Green,Green);
            Line(2,"COLLECTIVE",p.blade,q.blade,Green,Green,1,true);
            Line(3,"DISC FWD",p.fore,q.fore,Green,Green,1,true,true);
        }
        static readonly int[] Bearings={155,211,289};
        void Shaft(int a,int b,int y,float hp)
        {
            if(hp<0){Dashes(a,y,b,y,3,6,6,Fire);return;}
            var c=Tone(hp,Green);
            Stroke(a,y-3,b,y-3,2.2f,c);Stroke(a,y+3,b,y+3,2.2f,c);
        }
    }
}
