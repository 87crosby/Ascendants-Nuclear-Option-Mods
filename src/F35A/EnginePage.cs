using System;
using UnityEngine;

namespace F35A
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;
        static string State(Readings.Engine e,out Color32 tone)
        {
            tone=e.gone||e.fire?Fire:e.off||e.damaged?Amber:Green;
            return e.gone?"LOST":e.fire?"FIRE":e.off?"OFF":e.wet>.5f?"REHEAT":e.rpm<.35f?"IDLE":"DRY";
        }
        const float Military=125f/191f;                       // dry share of the full thrust, rulings F39

        /// <summary>The F135: thrust, speed, temperature, nozzle, fuel flow, and a section with the live nozzle.</summary>
        internal void Engines(Readings r)
        {
            Clear(Ink);
            var e=r.engines[0];
            var tone=Health(e);
            bool dead=e.gone;
            // Thrust. The mark on the scale is full dry power.
            const int cx=140,cy=566;
            Dial(cx,cy,100,e.total,1.1f,tone,dead);
            Radial(cx,cy,-135+270*Military,106,122,4,White);
            ValueFit(cx,cy-16,Round(e.dry+e.wet),5,dead?Dim:Green,140);
            Label(cx,cy-52,"KN",1,Text);
            Label(cx,cy-96,"THRUST",1,Text);

            const int X=282,W=240;
            string state=State(e,out var light);
            Cell(X,620,W,70,"F135",Text,light.r>200?light:Rim);Label(X+W-10,627,state,3,light,1);
            Cell(X,546,W,70,"REHEAT",Text,Rim);
            if(e.wet>.5f)ValueFit(X+W-10,552,Round(e.wet),3,White,110,1);else Label(X+W-10,552,"OFF",3,Dim,1);
            Cell(X,472,W,70,r.imperial?"LB/MIN":"KG/MIN",Text,Rim);
            ValueFit(X+W-10,478,Round(e.flow*60*(r.imperial?2.2046f:1)),3,dead?Dim:Green,120,1);
            Box(0,452,Width,2,Rim);

            const int gy=372;
            Dial(94,gy,58,e.rpm/1.1f,.955f,tone,dead);ValueFit(94,gy-13,Round(e.rpm*100),2,dead?Dim:Green,84);Label(94,284,"RPM %",1,Text);
            Dial(264,gy,58,e.egt/1200f,.88f,tone,dead);ValueFit(264,gy-13,Round(e.egt),2,dead?Dim:Green,84);Label(264,284,"EGT EST °C",1,Text);
            Dial(434,gy,58,e.nozzle,1.1f,tone,dead);ValueFit(434,gy-13,Round(e.nozzle*100),2,dead?Dim:Green,84);Label(434,284,"NOZZLE %",1,Text);
            Box(0,270,Width,2,Rim);
            Section(e,tone);
            Head("ENG",r);
            Tabs(5);
        }

        /// <summary>Side section of the engine, air from the left. 88 pixels per metre.</summary>
        void Section(Readings.Engine e,Color32 tone)
        {
            const int y=182;
            var line=e.gone?Fire:Text;
            for(int side=-1;side<=1;side+=2)
            {
                void L(float a,float b,float c,float d,float w,Color32 k)=>Stroke(a,y+side*b,c,y+side*d,w,k);
                L(14,60,42,58,2.2f,line);L(42,58,138,50,2.2f,line);L(138,50,290,46,2.2f,line);L(290,46,398,46,2.2f,line);   // case
                L(140,38,196,30,1.6f,Dim);L(196,30,284,34,1.6f,Dim);L(284,34,300,34,1.6f,Dim);                          // core inside the bypass
                L(66,12,200,17,1.6f,Dim);L(200,17,270,14,1.6f,Dim);L(270,14,318,3,1.6f,Dim);                            // shaft and tail cone
                L(300,40,394,40,1.4f,Edge);                                                                             // screech liner
                float exit=18+22*Clamp(e.nozzle,0,1);
                L(398,46,414,46,2.2f,line);L(414,45,462,exit,3.4f,e.gone?Fire:White);
                // Blades: three fan stages, six compressor, the turbine.
                for(int i=0;i<3;i++)L(56+i*24,15,60+i*24,55-i*2,3.4f,tone);
                for(int i=0;i<6;i++)L(144+i*9,18,145+i*9,34-i*1.2f,2.4f,tone);
                for(int i=0;i<3;i++)L(246+i*12,17,246+i*12,31+i,2.6f,tone);
                L(210,20,238,20,1.6f,line);L(210,28,238,28,1.6f,line);L(210,20,210,28,1.6f,line);L(238,20,238,28,1.6f,line);
                if(!e.gone && !e.off)for(int i=0;i<3;i++)L(214+i*7,24,220+i*7,24,4,e.fire?Fire:Lime);
                if(e.wet>.5f && !e.gone)
                {
                    float k=Clamp(e.wet/66f,.15f,1);
                    for(int i=0;i<4;i++)L(324,5+i*9,324+70*k,4+i*9,2.2f,Lime);
                    for(int i=0;i<3;i++)L(468,(i+.5f)*exit/3,468+52*k*(1-i*.24f),(i+.3f)*exit/3,2.6f,Lime);
                }
            }
            Stroke(42,y,58,y+11,2,line);Stroke(42,y,58,y-11,2,line);
            Label(82,92,"FAN",1,Text);Label(210,92,"CORE",1,Text);Label(346,92,"AUG",1,Text);Label(452,92,"NOZ",1,Text);
            if(e.gone){Box(150,166,228,34,Ink);Frame(150,166,228,34,2,Fire);Label(264,172,"ENGINE LOST",1,Fire);}
        }
    }
}
