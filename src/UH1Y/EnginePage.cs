using System;
using UnityEngine;

namespace UH1Y
{
    internal sealed partial class GlassCanvas
    {
        static Color32 Health(in GlassData.Engine e)=>e.gone||e.failed?Fire:e.damaged||e.off?Amber:Green;
        static string State(in GlassData.Engine e,out Color32 tone)
        {
            tone=Health(e);
            return e.gone?"LOST":e.failed?"FAIL":e.off?e.gas>.1f?"SPOOL":"OFF":e.share<.06f?"IDLE":"RUN";
        }
        /// <summary>Fuel flow for one hour, in steps of five.</summary>
        static int Hourly(GlassData r,float flow)=>Round(flow*720*(r.imperial?2.2046f:1))*5;
        /// <summary>Hit points of one part, by its name in the plan.</summary>
        internal static float Part(GlassData r,string part,bool right)
        {
            for(int i=0;i<Plan.Length;i++)if(Plan[i].part==part)return r.health[r.Health(i,right)];
            return 100;
        }
        static Color32 Tone(float hp,Color32 sound)=>hp<0?Fire:hp<GlassData.Weak?Amber:sound;

        /// <summary>Power: the two turboshafts, and the drive system that joins both rotors.</summary>
        internal void Engines(GlassData r)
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

        // Both gas generators drive a common gearbox and one anti-torque shaft.
        void Drive(GlassData r)
        {
            const int mid=264;
            ref var rotor=ref r.rotors[0];ref var tail=ref r.rotors[1];
            var main=rotor.gone?Fire:rotor.blades<.99f?Amber:Tone(Part(r,"rotorhub",false),Green);
            var anti=tail.gone?Fire:Tone(Part(r,"tailrotor",false),Green);
            if(rotor.gone)Dashes(124,435,404,435,3,8,6,Fire);
            else Stroke(124,435,404,435,4,main);
            Disc(mid,435,9,main);
            Stroke(mid,426,mid,380,4,main);
            Frame(mid-42,338,84,42,3,main);Label(mid,347,"MGB",1,main);
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];
                int cx=i==0?80:448,d=i==0?1:-1;
                var c=Health(e);
                Frame(cx-65,338,130,42,2,c);Label(cx,347,i==0?"ENG 1":"ENG 2",1,c);
                if(e.failed || e.gone)Dashes(cx+d*66,359,mid-d*42,359,3,8,6,Fire);
                else Stroke(cx+d*66,359,mid-d*42,359,3,c);
                if(e.power>0)Arrow(cx+d*104,359,d*90,7,12,White);
            }
            Stroke(mid,338,mid,295,3,anti);
            if(tail.gone)Dashes(mid,295,423,295,3,8,6,Fire);else Stroke(mid,295,423,295,3,anti);
            Arc(445,295,21,0,360,3,anti);
            for(int k=0;k<4;k++)Radial(445,295,k*90+45,0,19,3,anti);
            Label(14,287,"TAIL DRIVE",1,Text,-1);
            for(int k=0;k<2;k++)
            {
                ref var o=ref r.rotors[k];
                int x=4+k*262;
                var tone=o.gone || o.speed>1.15f || r.agl>1 && o.speed<.9f?Fire:Green;
                Frame(x,171,258,93,2,Rim);
                Label(x+11,230,k==0?"MAIN RPM":"TAIL RPM",1,Text,-1);
                ValueFit(x+245,184,o.gone?int.MinValue:Round(o.rpm),3,tone,160,1);
            }
            Frame(4,82,520,84,2,Rim);
            Label(16,130,"TOTAL KW",1,Text,-1);
            ValueFit(244,90,Round(r.power),3,Green,210,1);
            Label(276,130,"MIN SPAN %",1,Text,-1);
            ValueFit(510,90,rotor.gone?int.MinValue:Round(rotor.blades*100),3,main,220,1);
        }
    }
}
