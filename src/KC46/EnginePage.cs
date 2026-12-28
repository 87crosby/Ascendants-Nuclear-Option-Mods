using System;
using UnityEngine;

namespace KC46
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;

        // Two PW4062 as their crew sees them. The game knows thrust, speed of rotation and fuel flow. The rest follows from the share of
        // the thrust that is available at this height and speed (0 idle .. 1 full), so every needle moves with the engine and with each other.
        // Limits: N1 117.5 %, N2 105.5 %, EGT 650 C at take-off.
        const float N1Red=117.5f,N2Red=105.5f,EgtRed=650,EgtAmber=625,OilLow=70;
        static float Share(Readings.Engine e)=>Clamp(e.total,0,1);
        static float Epr(Readings.Engine e)=>e.gone||e.off?1:1+.72f*Share(e);
        static float N1(Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*24:24+83*MathF.Pow(Share(e),.55f);
        static float N2(Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*60:60+42*MathF.Pow(Share(e),.6f);
        static float OilPress(Readings.Engine e)=>e.gone?0:e.damaged||e.fire?.4f*OilBase(e):OilBase(e);      // psi
        static float OilBase(Readings.Engine e)=>N2(e)*(e.off?1.4f:1.9f);
        static float OilTemp(Readings.Engine e)=>e.gone?0:e.off?48:92+34*Share(e)+(e.damaged||e.fire?38:0);   // C
        static float OilQuantity(Readings.Engine e)=>e.gone?0:e.damaged||e.fire?7:20-3*(e.off?0:Share(e));    // quarts

        /// <summary>Engine page in the manner of the type: three pairs of round gauges above, the other readings in rows below.</summary>
        internal void Engines(Readings r)
        {
            Gauges(r,175,515,360,88,176);
            // Rows: number of engine 1, name and unit, number of engine 2.
            int y=286;const int step=45;
            Box(0,y+38,Width,2,Rim);
            Row(r,ref y,step,0,"N2 %");
            Row(r,ref y,step,1,r.imperial?"FF KLB/H":"FF T/H");
            Row(r,ref y,step,2,"OIL PRESS");
            Row(r,ref y,step,3,"OIL TEMP");
            Row(r,ref y,step,4,"OIL QTY");
            Head("ENGINES",r);
            Tabs(TallTabs,2,Touch.Pfd);
        }
        /// <summary>Small second engine display for a side window.</summary>
        void EngineStrip(Readings r)
        {
            Gauges(r,122,396,272,84,176);
            int y=276;const int step=53;
            Box(0,y+48,Width,2,Rim);
            Row(r,ref y,step,0,"N2 %");
            Row(r,ref y,step,1,r.imperial?"KLB/H":"T/H");
            Row(r,ref y,step,2,"OIL P");
            Row(r,ref y,step,3,"OIL T");
            Head("ENG",r);
            Tabs(WideTabs,5,Touch.Cam);
        }

        void Gauges(Readings r,int left,int right,int middle,int R,int step)
        {
            int top=Height-HeadH;
            for(int i=0;i<r.engines.Length;i++)
            {
                var e=r.engines[i];
                int cx=i==0?left:right;
                var tone=Health(e);
                Plate(cx-R,top-48,44,42,Ink,tone);Value(cx-R+22,top-40,i+1,2,tone);
                string word=e.gone?"LOST":e.fire?"FIRE":e.off?"OFF":e.damaged?"DAMAGE":"RUN";
                Label(cx-R+58,top-40,word,2,e.gone||e.fire?Fire:e.off||e.damaged?Amber:Text,-1);
                int cy=top-54-R;
                float n1=N1(e),egt=e.gone?0:e.egt;
                Dial(cx,cy,R,(Epr(e)-.9f)/.95f,2,Round(Epr(e)*100),3,2,e,Green);
                Dial(cx,cy-step,R,n1/125,N1Red/125,Round(n1*10),2,1,e,n1>N1Red?Fire:Green);
                Dial(cx,cy-2*step,R,egt/750,EgtRed/750,Round(egt),1,0,e,egt>EgtRed?Fire:egt>EgtAmber?Amber:Green);
            }
            for(int row=0;row<3;row++)
            {
                int y=top-54-R-row*step;
                Label(middle,y-36,row==0?"EPR":row==1?"N1":"EGT",3,Text);
                if(row>0)Label(middle,y-70,row==1?"%":"°C",2,Dim);
            }
        }
        /// <summary>Round gauge: the scale runs clockwise from the right to the upper left, the number stands in the free quarter.</summary>
        void Dial(int cx,int cy,int R,float value,float red,int number,int places,int decimals,Readings.Engine e,Color32 tone)
        {
            const float From=90,Sweep=225;
            float v=Clamp(value,0,1);
            if(!e.gone && v>.004f)Arc(cx,cy,R*.5f,From,From+Sweep*v,R-4,Well);
            Arc(cx,cy,R,From,From+Sweep,3,Edge);
            for(int i=0;i<=5;i++)Radial(cx,cy,From+Sweep*i/5,R-12,R,3,Green);
            if(red<1)Radial(cx,cy,From+Sweep*red,R-6,R+12,5,Fire);
            if(!e.gone)Radial(cx,cy,From+Sweep*v,0,R-3,5,tone.g>200?White:tone);
            int x=cx+2,w=R+32;
            Box(x,cy+10,w,52,Ink);Frame(x,cy+10,w,52,2,tone.g>200?Edge:tone);
            if(e.gone)Label(x+w-10,cy+17,"---",4,Dim,1);
            else ValueFit(x+w-10,cy+17,number,4,tone,w-16,1,places,decimals);
        }
        void Row(Readings r,ref int y,int step,int kind,string name)
        {
            int size=step>50?4:3;
            Label(Width/2-(Width==SideW?8:0),y+(size>3?6:3),name,2,Text);
            for(int i=0;i<r.engines.Length;i++)
            {
                var e=r.engines[i];
                int x=i==0?Width/4-20:Width*3/4+20;
                if(e.gone){Label(x,y,"---",size,Dim);continue;}
                float v=kind==0?N2(e):kind==1?e.flow*3.6f*(r.imperial?2.20462f:1):kind==2?OilPress(e):kind==3?OilTemp(e):OilQuantity(e);
                var c=kind==0?v>N2Red?Fire:Green:kind==1?Lime:kind==2?v<OilLow?e.off?Dim:Amber:Green:kind==3?v>160?Amber:Green:v<10?Amber:Green;
                bool tenth=kind<2;
                ValueFit(x,y,Round(tenth?v*10:v),size,c,Width/4,0,tenth?2:1,tenth?1:0);
            }
            y-=step;
        }
    }
}
