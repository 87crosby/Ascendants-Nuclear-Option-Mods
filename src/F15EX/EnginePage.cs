using System;
using UnityEngine;

namespace F15EX
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;
        static string State(Readings.Engine e,out Color32 tone)
        {
            tone=e.gone||e.fire?Fire:e.off||e.damaged?Amber:Green;
            return e.gone?"LOST":e.fire?"FIRE":e.off?"OFF":e.wet>.5f?"REHEAT":e.rpm<.35f?"IDLE":"DRY";
        }
        const float Military=76.3f/131f;                      // dry share of the full thrust, rulings R28

        /// <summary>Both F110, left engine left: thrust, then speed, temperature, nozzle, reheat and fuel flow as pairs around the names.</summary>
        internal void Engines(Readings r)
        {
            Clear(Ink);
            Box(Width/2-1,452,2,238,Rim);
            for(int i=0;i<2;i++)
            {
                var e=r.engines[i];
                var tone=Health(e);
                int cx=i==0?132:396;
                string state=State(e,out var light);
                Label(cx-122,664,i==0?"F110 1":"F110 2",1,Text,-1);Label(cx+122,658,state,2,light,1);
                // The mark on the scale is full dry power.
                Dial(cx,558,86,e.total,1.1f,tone,e.gone);
                Radial(cx,558,-135+270*Military,91,105,4,White);
                ValueFit(cx,542,e.gone?int.MinValue:Round(e.dry+e.wet),4,e.gone?Dim:Green,120);
                Label(cx,512,"KN",1,Text);
                Label(cx,462,"THRUST",1,Text);
            }
            Box(0,450,Width,2,Rim);
            void Row(int y,string label,string unit,float a,float b,bool lit)
            {
                Label(264,y+14,label,2,Text);Label(264,y-12,unit,0,Text);
                for(int i=0;i<2;i++)ValueFit(i==0?150:508,y,r.engines[i].gone?int.MinValue:Round(i==0?a:b),4,lit?Health(r.engines[i]):Dim,140,1);
                Box(10,y-22,508,1,Rim);
            }
            ref var p=ref r.engines[0];ref var q=ref r.engines[1];
            float flow=60*(r.imperial?2.2046f:1);
            Row(398,"RPM","%",p.rpm*100,q.rpm*100,true);
            Row(334,"EGT","EST °C",p.egt,q.egt,true);
            Row(270,"NOZZLE","%",p.nozzle*100,q.nozzle*100,true);
            Row(206,"REHEAT","KN",p.wet,q.wet,p.wet+q.wet>.5f);
            Row(142,"FLOW",r.imperial?"LB/MIN":"KG/MIN",p.flow*flow,q.flow*flow,true);
            Head("ENG",r);
            Tabs(6);
        }
    }
}
