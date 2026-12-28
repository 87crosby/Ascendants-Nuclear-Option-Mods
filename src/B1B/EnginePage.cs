using System;
using UnityEngine;

namespace B1B
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;

        /// <summary>Vertical bar gauge with a printed scale. red = start of the red band, 0..1.</summary>
        void Column(int x,int y,int w,int h,float value,float red,Color32 c,bool dead)
        {
            Box(x,y,w,h,Well);
            if(red<1)Box(x,y+Round(h*red),w,h-Round(h*red),RedFill);
            if(!dead)
            {
                int v=Round(Clamp(value,0,1)*h);
                Box(x,y,w,v,value>red?Amber:c);
                Box(x-4,y+Math.Max(0,v-2),w+8,4,White);
            }
            for(int i=1;i<5;i++)Box(x,y+h*i/5,w/3,2,Ink);
        }

        /// <summary>Four F101 columns, left to right as they sit in the nacelles.</summary>
        internal void Engines(Readings r)
        {
            Clear(Ink);
            const int left=112,step=152;
            string[] names=EngineRows;
            // Row bands: name, thrust dial, rpm bar, temperature bar, nozzle, fuel flow.
            for(int row=0;row<5;row++)
            {
                int y=row==0?620:row==1?400:row==2?250:row==3?178:96;
                Label(12,y+(row==0?132:row<3?66:20),names[row],0,Text,-1);
                Label(12,y+(row==0?100:row<3?34:-8),names[row+5],0,Dim,-1);
                Box(0,y-14,Width,2,Rim);
            }
            for(int i=0;i<4;i++)
            {
                var e=r.engines[i];
                int x=left+i*step,cx=x+step/2;
                var tone=Health(e);
                bool dead=e.gone;
                if(i>0)Box(x,82,2,Height-HeadH-90,i==2?Edge:Rim);
                Plate(cx-34,850,68,50,Card,tone);
                Value(cx,860,i+1,3,tone);
                if(dead||e.fire||e.off)
                {
                    Label(cx,806,dead?"LOST":e.fire?"FIRE":"OFF",2,dead||e.fire?Fire:Amber);
                }
                // Thrust dial. The outer line is dim over the dry range and bright over the reheat range.
                const int R=58;int cy=718;
                Arc(cx,cy,R,-135,135,8,Well);
                Arc(cx,cy,R+8,-135,28,2,Edge);Arc(cx,cy,R+8,30,135,2,Green);
                if(!dead)
                {
                    float total=Clamp(e.total,0,1);
                    if(total>.005f)Arc(cx,cy,R,-135,-135+270*total,8,e.wet>.5f?Green:tone);
                    Radial(cx,cy,-135+270*total,52,R+3,4,White);   // starts at the ring: 137 kN stands beside it
                }
                ValueFit(cx,cy-60,Round(e.dry+e.wet),3,dead?Dim:Green,96);
                Label(cx,634,e.wet>.5f?"REHEAT":"DRY",0,e.wet>.5f?Text:Dim);
                // Spool speed and temperature.
                Column(x+30,400,24,170,e.rpm,1.001f,tone,dead);
                ValueFit(x+step-10,486,Round(e.rpm*1000),2,dead?Dim:Green,84,1,2,1);
                Label(x+step-10,452,"%",0,Dim,1);
                Column(x+30,250,24,126,(e.egt-300)/900f,.88f,tone,dead);
                ValueFit(x+step-10,308,Round(e.egt),2,dead?Dim:Green,84,1);
                Label(x+step-10,276,"°C",0,Dim,1);
                // Nozzle opening as a picture of the petals, and a number.
                int open=8+Round(16*Clamp(e.nozzle,0,1));
                int my=202;
                Point(x+18,my+24);Point(x+56,my+open);Point(x+56,my-open);Point(x+18,my-24);Fill(dead?Edge:Mix(tone,Ink,90));
                ValueFit(x+step-10,186,Round(e.nozzle*100),2,dead?Dim:Green,70,1);
                ValueFit(x+step-10,110,Round(e.flow*60),2,dead?Dim:Green,110,1);
            }
            Head("ENGINES",r);
            Tabs(TallTabs,2,Touch.Pfd);
        }
        static readonly string[] EngineRows={"THRUST","N2","EGT EST","NOZZLE","FUEL","KN","RPM","MODEL","%","KG/MIN"};
    }
}
