using System;
using UnityEngine;

namespace C17
{
    internal sealed partial class InstrumentPanel
    {
        static bool Dead(in Readings.Engine e)=>e.gone||e.fire||e.dead;
        static Color32 Health(in Readings.Engine e)=>Dead(e)?Fire:e.damaged?Amber:Green;
        static string EngineWord(in Readings.Engine e)=>e.gone?"LOST":e.fire?"FIRE":e.dead?"DEAD":e.off?"OFF":e.damaged?"WEAK":"RUN";

        // Four F117-PW-100 as their crew sees them. The game knows thrust, speed of rotation and fuel flow. The rest follows from the share of
        // the thrust that is available at this height and speed (0 idle .. 1 full), so every needle moves with the engine and with each other.
        // Red marks of the page: N1 111 %, N2 106 %, EGT 650 C.
        const float N1Red=111,N2Red=106,EgtRed=650,EgtAmber=625,OilLow=70;
        static float Share(in Readings.Engine e)=>Clamp(e.total,0,1);
        static float Epr(in Readings.Engine e)=>e.gone||e.off?1:1+.58f*Share(e);
        static float N1(in Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*24:24+79*MathF.Pow(Share(e),.55f);
        static float N2(in Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*60:60+40*MathF.Pow(Share(e),.6f);
        static float OilPress(in Readings.Engine e)=>e.gone?0:e.damaged||e.fire?.4f*OilBase(e):OilBase(e);      // psi
        static float OilBase(in Readings.Engine e)=>N2(e)*(e.off?1.4f:1.9f);
        static float OilTemp(in Readings.Engine e)=>e.gone?0:e.off?48:92+34*Share(e)+(e.damaged||e.fire?38:0);   // C
        static float OilQuantity(in Readings.Engine e)=>e.gone?0:e.damaged||e.fire?7:20-3*(e.off?0:Share(e));    // quarts

        /// <summary>Engine page: a column for each engine, three round gauges above, the other readings in rows below.</summary>
        internal void Engines(Readings r)
        {
            Gauges(r,66,176,3);
            int y=270;const int step=42;
            Box(0,y+38,Width,2,Rim);
            Row(r,ref y,step,3,0,"N2 %");
            Row(r,ref y,step,3,1,r.imperial?"FF KLB/H":"FF T/H");
            Row(r,ref y,step,3,2,"OIL PSI");
            Row(r,ref y,step,3,3,"OIL °C");
            Row(r,ref y,step,3,4,"OIL QT");
            Head("ENGINES",r);
            Tabs(TallTabs,2,Touch.Pfd);
        }
        /// <summary>Second engine display for a side window.</summary>
        void EngineStrip(Readings r)
        {
            Gauges(r,49,152,2);
            int y=340;const int step=48;
            Box(0,y+40,Width,2,Rim);
            Row(r,ref y,step,2,0,"N2 %");
            Row(r,ref y,step,2,1,r.imperial?"KLB/H":"T/H");
            Row(r,ref y,step,2,2,"OIL P");
            Row(r,ref y,step,2,3,"OIL T");
            Row(r,ref y,step,2,4,"OIL Q");
            // All four together.
            float thrust=0;int run=0;
            foreach(var e in r.engines){thrust+=e.thrust;if(!e.gone&&!e.off)run++;}
            Rule(12,136,Width-20);
            Line(20,90,240,"RUN",run,0,null,4,run==4?Green:r.cold?Dim:Amber);
            Line(296,90,246,"THRUST",Round(thrust),0,"KN",3,Green);
            Head("ENG",r);
            Tabs(WideTabs,5,Touch.Cam);
        }

        void Gauges(Readings r,int R,int step,int cut)
        {
            int top=Height-HeadH,column=Width/r.engines.Length;
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int cx=column*i+R+(Width==SideW?10:8);
                var tone=Health(e);
                Plate(cx-R,top-46,36,40,Ink,tone);Value(cx-R+18,top-39,i+1,2,tone);
                Label(cx-R+44,top-39,EngineWord(e),2,Dead(e)?Fire:e.damaged||e.off&&!r.cold?Amber:Text,-1);
                int cy=top-86-R;
                float n1=N1(e),egt=e.gone?0:e.egt;
                Dial(cx,cy,R,cut,(Epr(e)-.9f)/.8f,2,Round(Epr(e)*100),3,2,e,Green);
                // The side window has no room for the tenth.
                Dial(cx,cy-step,R,cut,n1/118,N1Red/118,Round(cut>2?n1*10:n1),cut>2?2:1,cut>2?1:0,e,n1>N1Red?Fire:Green);
                Dial(cx,cy-2*step,R,cut,egt/750,EgtRed/750,Round(egt),1,0,e,egt>EgtRed?Fire:egt>EgtAmber?Amber:Green);
            }
            // The name of a row stands above it in the middle of the page, between the lines that part the rows.
            for(int row=0;row<3;row++)
            {
                int y=top-78-row*step;
                string name=row==0?"EPR":row==1?"N1 %":"EGT °C";
                int w=Measure(name.AsSpan(),2)/2+10;
                Label(Width/2,y,name,2,Text);
                Box(8,y+12,Width/2-w-8,2,Rim);Box(Width/2+w,y+12,Width/2-w-8,2,Rim);
            }
        }
        /// <summary>Round gauge: the scale runs clockwise from the right to the upper left, the number stands in the free quarter.</summary>
        void Dial(int cx,int cy,int R,int cut,float value,float red,int number,int places,int decimals,in Readings.Engine e,Color32 tone)
        {
            const float From=90,Sweep=225;
            float v=Clamp(value,0,1);
            if(!e.gone && v>.004f)Arc(cx,cy,R*.5f,From,From+Sweep*v,R-4,Well);
            Arc(cx,cy,R,From,From+Sweep,3,e.gone?Rim:Edge);
            for(int i=0;i<=5;i++)Radial(cx,cy,From+Sweep*i/5,R-10,R,3,e.gone?Rim:Green);
            if(red<1)Radial(cx,cy,From+Sweep*red,R-6,R+(cut>2?9:5),5,Fire);
            if(!e.gone)Radial(cx,cy,From+Sweep*v,0,R-3,5,tone.g>200?White:tone);
            int x=cut>2?cx-9:cx-1,w=(cut>2?5:4)*(letters[Index('0',cut)].advance+1)+8,h=caps[cut]+14;
            Box(x,cy+8,w,h,Ink);Frame(x,cy+8,w,h,2,e.gone?Rim:tone.g>200?Edge:tone);
            if(e.gone)Label(x+w-7,cy+15,"---",cut,Dim,1);
            else ValueFit(x+w-7,cy+15,number,cut,tone,w-10,1,places,decimals);
        }
        void Row(Readings r,ref int y,int step,int size,int kind,string name)
        {
            Label(Width/2,y+(size>2?3:0),name,2,Text);
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int half=Width==SideW?44:52,x=Width==SideW?i==0?48:i==1?142:i==2?418:512:i==0?64:i==1?200:i==2?520:656;
                if(e.gone){Label(x,y,"---",size,Dim);continue;}
                float v=kind==0?N2(e):kind==1?e.flow*3.6f*(r.imperial?2.20462f:1):kind==2?OilPress(e):kind==3?OilTemp(e):OilQuantity(e);
                var c=kind==0?v>N2Red?Fire:Green:kind==1?Lime:kind==2?v<OilLow?e.off&&!e.dead?Dim:Amber:Green:kind==3?v>160?Amber:Green:v<10?Amber:Green;
                bool tenth=kind<2;
                ValueFit(x,y,Round(tenth?v*10:v),size,c,2*half,0,tenth?2:1,tenth?1:0);
            }
            y-=step;
        }
    }
}
