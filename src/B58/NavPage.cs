using System;
using UnityEngine;

namespace B58
{
    // NAV, for the navigator: own airfields and goals of the mission, the nearest first, with the way there and the fuel left on arrival. A touch steers to a place, a second one lets it go.
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Fuel on arrival at the flow and the ground speed of now. Not a number while standing.</summary>
        static float Arrival(Readings r,float metres)=>r.ground>20?r.fuelKg-r.flow*metres/r.ground:float.NaN;
        internal void Navigation(Readings r)
        {
            Clear(Ink);
            Label(10,670,"PLACE",0,Dim,-1);Label(300,670,"BRG",0,Dim,1);Label(384,670,RangeUnit(r),0,Dim,1);Label(444,670,"MIN",0,Dim,1);Label(520,670,r.imperial?"KLB":"T",0,Dim,1);
            Box(4,664,Width-8,2,Edge);
            if(r.wayCount==0)Label(264,440,"NO PLACES KNOWN",2,Dim);
            for(int i=0;i<r.wayCount;i++)
            {
                ref var p=ref r.ways[i];
                int y=618-i*46;
                var touch=Touch.Way0+i;bool hot=touch==hover;
                if(hot)Box(4,y,Width-8,42,White);else Frame(4,y,Width-8,42,2,p.chosen?White:Rim);
                var c=hot?Ink:p.chosen?White:p.base_?Green:Text;
                // Airfield: ring with its runway. Goal: square on its corner.
                if(p.base_){Arc(20,y+20,8,0,360,2,c);if(p.runway)Stroke(12,y+12,28,y+28,2.4f,c);}
                else{Stroke(20,y+30,30,y+20,2.4f,c);Stroke(30,y+20,20,y+10,2.4f,c);Stroke(20,y+10,10,y+20,2.4f,c);Stroke(10,y+20,20,y+30,2.4f,c);}
                Name(38,y+10,p.name??"GOAL",1,c,206);
                Value(300,y+10,Round((p.bearing+360)%360)%360,1,c,1,3);
                float d=Range(r,p.range);
                ValueFit(384,y+10,Round(d<100?d*10:d),1,c,76,1,d<100?2:1,d<100?1:0);
                ValueFit(444,y+10,r.ground>20?Round(p.range/r.ground/60):int.MinValue,1,c,52,1);
                float rest=Arrival(r,p.range);
                ValueFit(520,y+10,float.IsNaN(rest)?int.MinValue:Round(Load(r,rest)*10),1,hot?Ink:rest<r.fuelMax*.05f?Fire:c,66,1,2,1);
                Touchable(4,y,Width-8,42,touch);
            }
            // The steering in force.
            Box(0,246,Width,2,Edge);
            string kind=r.steer==1?"TARGET":r.steer==2?"APPROACH":r.steer==3?"BASE":"GOAL";
            if(r.steer==0)Label(10,214,"NO STEERPOINT",1,Dim,-1);
            else{Label(10,214,kind,1,Text,-1);Fit(150,214,r.steerName??"---",1,White,366);}
            const int w=127,h=66;
            void Data(int i,string label,int number,Color32 tone,int places=1,int decimals=0,bool degrees=false)
            {
                int x=4+i*131;
                Cell(x,140,w,h,label,Text,Rim);ValueFit(x+w-8,146,number,3,tone,w-14,1,places,decimals,false,degrees);
            }
            bool any=r.steer>0;
            float far=Range(r,r.range),left=Arrival(r,r.range);
            Data(0,"BEARING",any?Round((r.bearing+360)%360)%360:int.MinValue,Green,3,0,true);
            Data(1,RangeUnit(r),any?Round(far<100?far*10:far):int.MinValue,Green,far<100?2:1,far<100?1:0);
            Data(2,"MIN",any && r.ground>20?Round(r.range/r.ground/60):int.MinValue,Green);
            Data(3,"LEFT",any && !float.IsNaN(left)?Round(Load(r,left)*10):int.MinValue,left<r.fuelMax*.05f?Fire:Green,2,1);
            Label(516,182,r.imperial?"KLB":"T",0,Dim,1);
            Label(264,102,r.wayChosen?"TOUCH AGAIN TO LET GO":r.steer==1?"TARGET COMES FIRST":"TOUCH A PLACE TO STEER THERE",1,Dim);
            Head("NAV",r);
            Tabs(Touch.Nav);
        }
    }
}
