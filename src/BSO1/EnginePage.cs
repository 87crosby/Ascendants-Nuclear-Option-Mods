using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        static bool Dead(in Readings.Engine e)=>e.gone||e.fire||e.dead;
        static Color32 Health(in Readings.Engine e)=>Dead(e)?Fire:e.damaged?Amber:Green;
        static string EngineWord(in Readings.Engine e)=>e.gone?"LOST":e.fire?"FIRE":e.dead?"DEAD":e.off?"OFF":e.damaged?"WEAK":"RUN";
        static int Running(Readings r){int n=0;foreach(var e in r.engines)if(!e.gone&&!e.off&&!e.dead)n++;return n;}

        /// <summary>Engine page: a column for each engine. Only what the game computes: speed of rotation, thrust, fuel flow and the condition
        /// of core, inlet and nozzle. It has no gas temperature, so none is shown.</summary>
        internal void Engines(Readings r)
        {
            Gauges(r,62,170,3);
            int y=316;const int step=42;
            Box(0,y+40,Width,2,Rim);
            Row(r,ref y,step,3,0,r.imperial?"FLOW KLB/H":"FLOW T/H");
            Row(r,ref y,step,3,1,"CORE %");
            Row(r,ref y,step,3,2,"INLET %");
            Row(r,ref y,step,3,3,"NOZZLE %");
            Rule(8,176,Width-16);
            int run=Running(r);
            Line(16,124,320,"THRUST",Round(r.thrust),0,"KN",4,Green);
            Line(384,124,320,"FLOW",Round(r.flow*60),0,"KG/MIN",4,Lime);
            Label(16,82,"RUNNING",2,Text,-1);Count(336,76,run,r.engines.Length,4,run==4?Green:r.cold?Dim:Amber);
            Label(384,82,"MASTER",2,Text,-1);Fit(704,76,r.ignition?"ON":"OFF",4,r.ignition?Green:Dim,180,1);
            Head("ENGINES",r);
            Tabs(TallTabs,3,Touch.Pfd);
        }
        /// <summary>Engine display for a side window.</summary>
        void EngineStrip(Readings r)
        {
            Gauges(r,50,152,2);
            int y=344;const int step=42;
            Box(0,y+40,Width,2,Rim);
            Row(r,ref y,step,2,0,r.imperial?"KLB/H":"T/H");
            Row(r,ref y,step,2,1,"CORE %");
            Row(r,ref y,step,2,2,"INLET %");
            Row(r,ref y,step,2,3,"NOZZLE %");
            Rule(12,204,Width-24);
            int run=Running(r);
            Line(20,146,520,"THRUST",Round(r.thrust),0,"KN",4,Green);
            Label(20,92,"RUNNING",2,Text,-1);Count(540,86,run,r.engines.Length,4,run==4?Green:r.cold?Dim:Amber);
            Head("ENG",r);
            Tabs(WideTabs,3,Touch.Cam);
        }
        void Count(int x,int y,int left,int full,int size,Color32 c)
        {
            int step=letters[Index('0',size)].advance+1,n=full>99?3:full>9?2:1;
            Value(x,y,full,size,c,1);Label(x-n*step,y,"/",size,Dim,1);Value(x-(n+1)*step,y,left,size,c,1);
        }

        void Gauges(Readings r,int R,int step,int cut)
        {
            int top=Height-HeadH,column=Width/r.engines.Length;
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int cx=column*i+R+(Width==SideW?10:16);
                var tone=Health(e);
                Plate(cx-R,top-46,36,40,Ink,tone);Value(cx-R+18,top-39,i+1,2,tone);
                Label(cx-R+44,top-39,EngineWord(e),2,Dead(e)?Fire:e.damaged||e.off&&!r.cold?Amber:Text,-1);
                int cy=top-88-R;
                float n1=e.rpm*100;
                Dial(cx,cy,R,cut,n1/110,Round(n1),1,0,e,Green);
                Dial(cx,cy-step,R,cut,e.total/1.1f,Round(e.thrust),1,0,e,Green);
            }
            // The name of a row stands above it in the middle of the page, between the lines that part the rows.
            for(int row=0;row<2;row++)
            {
                int y=top-80-row*step;
                string name=row==0?"N1 %":"THRUST KN";
                int w=Measure(name.AsSpan(),2)/2+10;
                Label(Width/2,y,name,2,Text);
                Box(8,y+12,Width/2-w-8,2,Rim);Box(Width/2+w,y+12,Width/2-w-8,2,Rim);
            }
        }
        /// <summary>Round gauge: the scale runs clockwise from the right to the upper left, the number stands in the free quarter.</summary>
        void Dial(int cx,int cy,int R,int cut,float value,int number,int places,int decimals,in Readings.Engine e,Color32 tone)
        {
            const float From=90,Sweep=225;
            float v=Clamp(value,0,1);
            if(!e.gone && v>.004f)Arc(cx,cy,R*.5f,From,From+Sweep*v,R-4,Well);
            Arc(cx,cy,R,From,From+Sweep,3,e.gone?Rim:Edge);
            for(int i=0;i<=11;i++)Radial(cx,cy,From+Sweep*i/11,R-(i%5==0?12:6),R,i%5==0?3.4f:2,e.gone?Rim:Green);
            if(!e.gone)Radial(cx,cy,From+Sweep*v,0,R-3,5,White);
            int x=cut>2?cx-9:cx-1,w=(cut>2?4:3)*(letters[Index('0',cut)].advance+1)+10,h=caps[cut]+14;
            Box(x,cy+8,w,h,Ink);Frame(x,cy+8,w,h,2,e.gone?Rim:Edge);
            if(e.gone)Label(x+w-7,cy+15,"---",cut,Dim,1);
            else ValueFit(x+w-7,cy+15,number,cut,tone,w-10,1,places,decimals);
        }
        void Row(Readings r,ref int y,int step,int size,int kind,string name)
        {
            Label(Width/2,y+(size>2?3:0),name,2,Text);
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int half=Width==SideW?44:52,x=Width==SideW?i==0?48:i==1?142:i==2?418:512:i==0?64:i==1?196:i==2?524:656;
                float v=kind==0?e.flow*3.6f*(r.imperial?2.20462f:1):kind==1?e.core:kind==2?e.inlet:e.nozzle;
                if(kind==0 && e.gone || v<0){Label(x,y,"---",size,kind==0?Dim:Fire);continue;}
                var c=kind==0?Lime:v<Readings.Weak?v<30?Fire:Amber:Green;
                ValueFit(x,y,Round(kind==0?v*10:v),size,c,2*half,0,kind==0?2:1,kind==0?1:0);
            }
            y-=step;
        }
    }
}
