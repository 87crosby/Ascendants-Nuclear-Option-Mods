using System;
using UnityEngine;

namespace AN225
{
    internal sealed partial class InstrumentPanel
    {
        static bool Dead(in Readings.Engine e)=>e.gone||e.fire||e.dead;
        static Color32 Health(in Readings.Engine e)=>Dead(e)?Fire:e.damaged?Amber:Green;
        static string EngineWord(in Readings.Engine e)=>e.gone?"LOST":e.fire?"FIRE":e.dead?"DEAD":e.off?"OFF":e.damaged?"WEAK":"RUN";

        // Six D-18T, three shafts each: fan N1, middle N2, core N3. The game knows thrust, speed of rotation and fuel flow. The rest follows
        // from the share of the thrust that is available at this height and speed (0 idle .. 1 full), so every bar moves with the engine and
        // with the others. The red marks belong to this model: N1 106 %, EGT 650 C.
        const float ThrustFull=240,N1Red=106,EgtRed=650,EgtAmber=625,OilLow=2.2f;
        static float Share(in Readings.Engine e)=>Clamp(e.total,0,1);
        static float N1(in Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*24:24+76*MathF.Pow(Share(e),.55f);
        static float N2(in Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*46:46+52*MathF.Pow(Share(e),.55f);
        static float N3(in Readings.Engine e)=>e.gone?0:e.off?Clamp(e.rpm,0,1)*62:62+37*MathF.Pow(Share(e),.6f);
        static float OilPress(in Readings.Engine e)=>e.gone?0:(e.damaged||e.fire?.4f:1)*N3(e)*(e.off?.028f:.042f);   // bar
        static float OilTemp(in Readings.Engine e)=>e.gone?0:e.off?28:78+34*Share(e)+(e.damaged||e.fire?38:0);          // C

        /// <summary>Engine page: a column for each engine. Three rows of upright bars, where one engine out of line shows at once, and the other
        /// readings as numbers below.</summary>
        internal void Engines(Readings r)
        {
            Columns(r,90,104);
            BarRow(r,0,866,171,90,104,"THR","KN");
            BarRow(r,1,866-171,171,90,104,"N1","%");
            BarRow(r,2,866-342,171,90,104,"EGT","°C");
            Row(r,295,90,104,0,"N2","%",346);
            Row(r,240,90,104,1,"N3","%",0);
            Row(r,185,90,104,2,"FUEL",r.imperial?"KLB/H":"T/H",0);
            Row(r,130,90,104,3,"OIL","BAR",0);
            Row(r,75,90,104,4,"OIL","°C",0);
            Head("ENGINES",r);
            Tabs(TallTabs,2,Touch.Pfd);
        }
        /// <summary>Second engine display for a side window.</summary>
        void EngineStrip(Readings r)
        {
            Columns(r,64,82);
            BarRow(r,0,842,152,64,82,"THR","KN");
            BarRow(r,1,842-152,152,64,82,"N1","%");
            BarRow(r,2,842-304,152,64,82,"EGT","°C");
            Row(r,328,64,82,1,"N3","%",380);
            Row(r,274,64,82,2,"FF",r.imperial?"KLB":"T/H",0);
            Row(r,220,64,82,3,"OIL","BAR",0);
            Row(r,166,64,82,4,"OIL","°C",0);
            // All six together.
            float thrust=0;int run=0;
            foreach(var e in r.engines){thrust+=e.thrust;if(!e.gone&&!e.off)run++;}
            Rule(12,144,Width-20);
            Label(20,96,"RUN",2,Text,-1);Count(190,90,run,r.engines.Length,4,run==r.engines.Length?Green:r.cold?Dim:Amber);
            Line(230,90,312,"THRUST",Round(thrust),0,"KN",4,Green);
            Head("ENG",r);
            Tabs(WideTabs,5,Touch.Cam);
        }

        /// <summary>Number and state of each engine over its column. x0 = left edge of the first one.</summary>
        void Columns(Readings r,int x0,int step)
        {
            int top=Height-HeadH;bool wide=step>=100;
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                var tone=Health(e);bool dead=Dead(e);
                var word=dead?Ink:e.damaged||e.off&&!r.cold?Amber:Text;
                int x=x0+i*step,w=step-4,h=wide?40:64,y=top-h-5;
                Plate(x,y,w,h,dead?Fire:Ink,tone);
                if(wide){Value(x+16,y+5,i+1,3,dead?Ink:tone);Label(x+30,y+8,EngineWord(e),1,word,-1);}
                else{Value(x+w/2,y+29,i+1,3,dead?Ink:tone);Label(x+w/2,y+5,EngineWord(e),1,word);}
            }
        }
        /// <summary>Name and unit at the left edge of a row, one above the other. A percent sign stands behind the name.</summary>
        void Side_(int y,string name,string unit)
        {
            if(unit=="%"){Label(8,y+2,name,2,Text,-1);Label(46,y+2,unit,2,Dim,-1);return;}
            Label(8,y+15,name,2,Text,-1);Label(8,y-7,unit,0,Dim,-1);
        }
        /// <summary>One row of upright bars: number above, bar with scale, the red mark across all columns.</summary>
        void BarRow(Readings r,int kind,int top,int high,int x0,int step,string name,string unit)
        {
            int low=top-high+8,tall=high-54,y=low+tall+7;
            float full=kind==0?ThrustFull:kind==1?115:700,red=kind==1?N1Red:kind==2?EgtRed:0;
            Side_(y+4,name,unit);
            if(red>0)for(int x=x0-6;x<x0+6*step-6;x+=12)Box(x,low+Round(red/full*tall),6,2,Fire);
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int cx=x0+i*step+(step-4)/2,w=step>=100?40:34,x=cx-w/2;
                float v=kind==0?e.thrust:kind==1?N1(e):e.egt;
                var tone=kind==1&&v>N1Red||kind==2&&v>EgtRed?Fire:kind==2&&v>EgtAmber?Amber:Green;
                for(int t=0;t<=4;t++)Box(x-(t%2==0?9:6),low+tall*t/4-(t==4?2:0),t%2==0?9:6,2,e.gone?Rim:Edge);
                if(e.gone){Dashed(x,low,w,tall,Rim);Label(cx,y,"---",3,Dim);continue;}
                int at=Round(Clamp(v/full,0,1)*tall);
                Box(x,low,w,at,Mix(tone,Ink,150));Frame(x,low,w,tall,2,tone.g==234?Edge:tone);
                if(red>0)Box(x,low+Round(red/full*tall)-1,w,4,Fire);
                Box(x-4,low+Math.Max(0,at-3),w+8,5,tone.g==234?White:tone);
                bool tenth=kind==1 && step>=100 && v<99.95f;
                ValueFit(cx,y,Round(tenth?v*10:v),3,tone,step-6,0,tenth?2:1,tenth?1:0);
            }
        }
        /// <summary>One row of numbers. rule = height of a line over it, 0 none.</summary>
        void Row(Readings r,int y,int x0,int step,int kind,string name,string unit,int rule)
        {
            if(rule>0)Box(8,rule,Width-16,2,Rim);
            Side_(y,name,unit);
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                int x=x0+i*step+(step-4)/2;
                if(e.gone){Label(x,y,"---",3,Dim);continue;}
                float v=kind==0?N2(e):kind==1?N3(e):kind==2?e.flow*3.6f*(r.imperial?2.20462f:1):kind==3?OilPress(e):OilTemp(e);
                var c=kind<2?Green:kind==2?Lime:kind==3?v<OilLow?e.off&&!e.dead?Dim:Amber:Green:v>140?Amber:Green;
                bool tenth=(kind==2||kind==3||step>=100&&kind<2)&&v<99.95f;
                ValueFit(x,y,Round(tenth?v*10:v),3,c,step-6,0,tenth?2:1,tenth?1:0);
            }
        }
    }
}
