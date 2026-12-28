using System;
using UnityEngine;

namespace MV75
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

        /// <summary>Power: the two turboshafts, and the drive system that joins both rotors.</summary>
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
                Dial(cx,cy,50,e.share/1.2f,.9f,tone,dead);
                ValueFit(cx,cy-13,Round(e.share*100),2,dead?Dim:Green,72);
                Label(cx,484,"POWER %",0,Text);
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
        /// Drive system from behind: engine, nacelle gearbox and rotor on each side, and the shaft through the wing with the gearbox in the middle.
        /// Everything takes the colour of the part that carries it. The arrow shows the power that crosses the wing.
        /// </summary>
        void Drive(Readings r)
        {
            const int mid=264,shaft=346,hub=434;
            float cross=r.rotors[0].power-r.engines[0].power;          // left rotor takes more than the left engine gives: power flows to the left
            var box=Tone(Part(r,"wingbox",false),Green);
            bool cut=false;
            for(int d=-1;d<=1;d+=2)
            {
                bool right=d>0;int side=right?1:0;
                ref var e=ref r.engines[side];ref var o=ref r.rotors[side];
                int cx=mid+d*204;
                float pylon=Part(r,"pylon_",right),outer=Part(r,"wing2_",right),inner=Part(r,"wing1_",right),carrier=Part(r,"engine_",right);
                bool broken=outer<0||inner<0||carrier<0;
                cut|=broken;
                var gear=Tone(carrier,Green);var mast=Tone(pylon,Green);
                var disc=o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:o.stopped?Dim:Green;
                // Rotor and mast.
                if(o.gone)Dashes(cx-56,hub,cx+56,hub,3,9,7,Fire);
                else
                {
                    float l=56*Clamp(o.blades,.15f,1);
                    Stroke(cx-l,hub,cx+l,hub,4.4f,disc);Disc(cx,hub,8,disc);
                }
                Stroke(cx-4,shaft+22,cx-4,hub-8,2.2f,mast);Stroke(cx+4,shaft+22,cx+4,hub-8,2.2f,mast);
                // Gearbox and the engine under it.
                Frame(cx-34,shaft-20,68,42,3,gear);Label(cx,shaft-9,"GBX",1,gear);
                var burn=Health(e);
                Stroke(cx,shaft-20,cx,shaft-34,3,e.gone?Fire:burn);
                Frame(cx-46,shaft-72,92,38,3,burn);
                if(e.power>5 && !e.gone)Box(cx-42,shaft-68,Round(Clamp(e.share/1.2f,0,1)*84),30,Mix(burn,Ink,120));
                Label(cx,shaft-64,right?"ENG 2":"ENG 1",0,e.gone?Fire:White);
                // Shaft: outer wing, inner wing.
                int a=cx-d*36,b=cx-d*92,c=mid+d*40;
                Shaft(a,b,shaft,outer);Shaft(b-d*8,c,shaft,inner);
                Stroke(b-d*4,shaft-9,b-d*4,shaft+9,3,Tone(MathF.Min(outer,inner),Text));
            }
            Frame(mid-38,shaft-20,76,42,3,box);Label(mid,shaft-9,"MID",1,box);
            // Power across the wing.
            float amount=MathF.Abs(cross);
            Label(mid,shaft+66,"SHAFT KW",0,Text);
            if(cut)Label(mid,shaft+36,"CUT",2,Fire);
            else
            {
                Value(mid,shaft+36,Round(amount/10)*10,2,amount>400?White:Green);
                if(amount>40)
                {
                    float to=cross>0?-1:1;
                    Stroke(mid-to*66,shaft+49,mid-to*46,shaft+49,3,White);Stroke(mid+to*46,shaft+49,mid+to*60,shaft+49,3,White);
                    Arrow(mid+to*76,shaft+49,to*90,8,16,White);
                }
            }
            // Figures of both rotors.
            void Line(int row,string label,float a,float b,Color32 ta,Color32 tb,int decimals=0,bool degrees=false,bool signed=false)
            {
                int y=236-row*38;
                Box(4,y-7,520,2,Rim);
                Label(mid,y,label,1,Text);
                ref var l=ref r.rotors[0];ref var g=ref r.rotors[1];
                if(l.gone)Label(122,y,"---",2,Fire);else Value(122,y-1,Round(a*(decimals>0?10:1)),2,ta,0,1+decimals,decimals,signed,degrees);
                if(g.gone)Label(406,y,"---",2,Fire);else Value(406,y-1,Round(b*(decimals>0?10:1)),2,tb,0,1+decimals,decimals,signed,degrees);
            }
            Color32 Speedy(in Readings.Rotor o)=>o.speed>1.15f||!r.cold && r.agl>1 && o.speed<r.governed*.9f?Fire:Green;
            Color32 Strain(in Readings.Rotor o)=>o.torque>1.05f?Amber:Green;
            ref var p=ref r.rotors[0];ref var q=ref r.rotors[1];
            Line(0,"ROTOR %",p.speed*100,q.speed*100,Speedy(p),Speedy(q));
            Line(1,"TORQUE %",p.torque*100,q.torque*100,Strain(p),Strain(q));
            Line(2,"KW",Round(p.power/10)*10,Round(q.power/10)*10,Green,Green);
            Line(3,"BLADE",p.blade,q.blade,Green,Green,1,true);
            Line(4,"DISC FWD",p.lean,q.lean,Green,Green,1,true,true);
        }
        void Shaft(int a,int b,int y,float hp)
        {
            if(hp<0){Dashes(a,y,b,y,3,6,6,Fire);return;}
            var c=Tone(hp,Green);
            Stroke(a,y-3,b,y-3,2.2f,c);Stroke(a,y+3,b,y+3,2.2f,c);
        }
    }
}
