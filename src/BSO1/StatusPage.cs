using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Airplane(r,192,746,10.7f,true,Ink,Green);
            const int x=384,w=324;
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var tone=worst>1?Fire:worst>0?Amber:Green;
            Line(x,704,w,"LOST",r.lost,0,null,4,r.lost>0?Fire:Green);
            Line(x,656,w,"DAMAGED",r.damaged,0,null,4,r.damaged>0?Amber:Green);
            Rule(x,642,w);
            Label(x,602,rows>0?"FAULTS":"NO FAULTS",3,tone,-1);
            if(rows>0)Value(x+w,602,rows+r.faultMore,3,tone,1);
            int cut=2;                                              // one size of type for the whole list
            for(int i=0;i<rows;i++)if(Measure(r.faults[i].AsSpan(),2)>w-18)cut=1;
            for(int i=0;i<rows;i++)
            {
                int y=562-i*33;
                Box(x,y-1,8,28,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+18,y+(cut==2?0:2),r.faults[i],cut,Green,w-18,-1,cut);
            }
            if(rows==0)
            {
                int run=Running(r);
                Label(x,556,"ENGINES",2,Text,-1);if(run==0&&r.cold)Label(x+w,556,"OFF",2,Dim,1);else Count(x+w,556,run,r.engines.Length,2,run==4?Green:Amber);
                Line(x,518,w,"FUEL","NO LEAK",2,Green);
                Line(x,480,w,"GEAR",r.gear,2,GearTone(r));
                Line(x,442,w,"RADAR FIN",FinWord(r),2,FinTone(r));
            }
            // Fin and rudder are thin lines from above, so the tail is shown from the side as well.
            Rule(x,288,w);
            Tail(r,x+14,72,17f,true,Ink,Green);
            Head("STATUS",r);
            Tabs(TallTabs,7,Touch.Pfd);
        }
    }
}
