using System;
using UnityEngine;

namespace AH1Z
{
    // Mission console and low-speed symbology. All positions are in the same 600-unit
    // space as printed keys on the MFDs. Drawing uses only the completed sample.
    internal sealed partial class InstrumentPanel
    {
        static string KeyTitle(Touch key) => key switch
        {
            Touch.Flight=>"PAGE FLIGHT",Touch.Engine=>"PAGE POWER",Touch.Map=>"PAGE MAP",
            Touch.Target=>"PAGE TARGET LIST",Touch.Weapons=>"PAGE STORES",Touch.Systems=>"PAGE SYSTEMS",
            Touch.Comm=>"PAGE LINK",Touch.Video=>"PAGE TSS",Touch.Hover=>"PAGE HOVER",Touch.Controls=>"PAGE CONTROLS",
            Touch.Dimmer=>"DIM",Touch.Brighter=>"BRIGHTEN",Touch.Reset=>"RESET PAGES",
            Touch.RangeUp=>"RANGE +",Touch.RangeDown=>"RANGE -",Touch.WeaponPrev=>"PREVIOUS WEAPON",
            Touch.WeaponNext=>"NEXT WEAPON",Touch.Counter=>"NEXT COUNTERMEASURE",
            Touch.NavLights=>"NAV LIGHTS",Touch.Hold=>"HOVER HOLD",Touch.Standby=>"DFD STANDBY",_=>""
        };

        void Button(float x,float y,float w,float h,string name,string state,Touch action,bool active)
        {
            bool on=hot==action;
            if(on)Box(x,y,w,h,White);
            var ink=on?Black:active?White:Green;
            Cell(x,y,w,h,on?White:active?Green:Line1,2);
            Label(x+w*.5f,y+h-27,name,1,on?Black:Text);
            Label(x+w*.5f,y+12,state,2,ink);
            softs[softCount++]=new Soft{row='S',n=softCount,x=x,y=y,w=w,h=h,touch=action};
        }

        // The two skids mark the present position. Rings show horizontal displacement
        // in one second at constant velocity. The wind arrow points into the display.
        void Drift(Readings r,float x,float y,float radius)
        {
            for(int i=1;i<=3;i++)Arc(x,y,radius*i/3,0,360,i==3?2.8f:1.8f,i==3?Line1:Dim);
            for(int i=0;i<24;i++)Radial(x,y,15*i,radius-(i%6==0?20:9),radius,i%6==0?3.2f:2,Green);
            for(int sign=-1;sign<=1;sign+=2)
            {
                Line(x+sign*10,y-17,x+sign*10,y+22,3.5f,White);
                Line(x-10,y+sign*9,x+10,y+sign*9,2.4f,White);
                Line(x,y+29,x+sign*6,y+22,2.5f,White);
            }
            float speed=MathF.Sqrt(r.right*r.right+r.ahead*r.ahead);
            if(speed>.03f && speed<1e6f)
            {
                float k=radius*MathF.Min(1,speed/6)/speed;
                float u=x+k*r.right,v=y+k*r.ahead;
                Line(x,y,u,v,4.5f,Green);
                Disc(u,v,10,Green);Disc(u,v,6,Black);
                if(speed>6)Arc(x,y,radius+5,MathF.Atan2(r.right,r.ahead)/Rad-8,MathF.Atan2(r.right,r.ahead)/Rad+8,3,White);
            }
            float wind=r.windFrom-r.heading;
            if(r.wind>.1f && r.wind<1e6f && MathF.Abs(wind)<1000)
            {
                float a=wind*Rad,s=MathF.Sin(a),c=MathF.Cos(a),u=x+s*(radius+2),v=y+c*(radius+2);
                Radial(x,y,wind,radius+2,radius+23,4,White);
                for(int n=-1;n<=1;n+=2)Line(u,v,u+10*s+n*7*c,v+10*c-n*7*s,3,White);
            }
        }

        void HoverPage(Readings a)
        {
            DriveLine(a,"HOVER");
            Cell(4,116,396,412,Dim);
            Label(18,496,"DRIFT M/S",1,Text,-1);Label(384,496,"RINGS 2 4 6",1,Text,1);
            Drift(a,202,316,148);MfdPlot(202,184,149,490);
            Label(18,131,"WIND",1,Text,-1);
            Value(159,131,Whole(a.wind*10),1,Green,1,1,1);
            Label(388,131,a.ground>6?"OFF SCALE":"1 SEC",1,a.ground>6?White:Text,1);
            Cell(406,116,190,412,Dim);
            Line_(410,592,494,"RALT",Whole(Feet(a,a.agl)),HeightUnit(a),Green);
            Line_(410,592,460,"VSI",Whole(a.climb*10),"M/S",a.climb< -3?Amber:Green,1,1);
            Line_(410,592,426,"FWD",Whole(a.ahead*10),"M/S",Green,1,1);
            Line_(410,592,392,"RGT",Whole(a.right*10),"M/S",Green,1,1);
            // Low range radar height. The ghost bar is a one second projection, not a second sensor.
            const float y=135,scale=4.5f;
            Label(499,350,"AGL M",1,Text);
            float height=Math.Clamp(a.agl,0f,40f),future=Math.Clamp(a.agl+a.climb,0f,40f);
            if(height>=0)Box(438,y,24,height*scale,Green);
            if(future>=0)Cell(466,y,17,MathF.Max(2,future*scale),White,2);
            for(int i=0;i<=4;i++)
            {
                Line(490,y+i*45,506,y+i*45,2,Line1);
                Value(526,y-7+i*45,i*10,1,Text,-1);
            }
            Button(4,Foot,194,74,"HOVER HOLD",a.hoverHold?"ON":"OFF",Touch.Hold,a.hoverHold);
            Heading(a.heading,210,376,50,54);
        }

        void Controls(Readings a)
        {
            DriveLine(a,"CONTROLS");
            Cell(4,232,312,296,Dim);Label(160,495,"CYCLIC",1,Text);
            const float cx=160,cy=365,r=100;
            Line(cx-r,cy,cx+r,cy,2,Dim);Line(cx,cy-r,cx,cy+r,2,Dim);
            Cell(cx-r,cy-r,2*r,2*r,Line1);Arc(cx,cy,50,0,360,1.6f,Line1);
            float x=cx+r*Math.Clamp(a.cyclicX,-1f,1f),y=cy+r*Math.Clamp(a.cyclicY,-1f,1f);
            if(x>=0 && y>=0){Disc(x,y,11,White);Disc(x,y,6,Black);}
            MfdPlot(cx,120,248,485);
            Cell(322,232,274,296,Dim);Label(459,495,"COLLECTIVE",1,Text);
            Value(459,421,Whole(100*a.collective),3,Green);Label(535,425,"%",1,Text);
            float col=Math.Clamp(a.collective,0f,1f);
            Cell(345,373,228,28,Line1);if(col>=0)Box(348,376,222*col,22,Green);
            Label(459,329,"PEDALS",1,Text);Line(346,287,572,287,2.5f,Line1);Line(459,273,459,301,2.5f,Line1);
            float ped=Math.Clamp(a.pedal,-1f,1f);
            if(ped>=-1)Box(455+ped*109,277,8,20,White);
            Button(4,135,194,89,"HOVER HOLD",a.hoverHold?"ON":"OFF",Touch.Hold,a.hoverHold);
            Button(203,135,194,89,"NAV LIGHTS",a.navLights?"ON":"OFF",Touch.NavLights,a.navLights);
            Button(402,135,194,89,"DFD",a.standby?"STBY":"DRIFT",Touch.Standby,a.standby);
            Button(4,Foot,194,91,"WEAPON","PREV",Touch.WeaponPrev,false);
            Button(203,Foot,194,91,"WEAPON","NEXT",Touch.WeaponNext,false);
            Button(402,Foot,194,91,"CM","NEXT",Touch.Counter,false);
        }

        // Continuously lit 4.2-inch auxiliary display. The pilot may choose standby
        // symbology at any time. Losing the forward electronics selects it automatically.
        void Auxiliary(Readings a)
        {
            Cell(4,4,592,592,Line1,3);
            if(a.standby)
            {
                CX=300;CY=296;Ball=156;reach=117;PitchScale=6f;
                Horizon(a.pitch,a.sine,a.cosine);Ladder(a.pitch,a.sine,a.cosine);Bank(a.sine,a.cosine);Datum();
                Label(300,528,"STANDBY",3,White);
                Value(34,526,Whole(a.heading)%360,3,Green,-1,3);
                Label(32,80,SpeedUnit(a),2,Text,-1);Label(566,80,a.imperial?"RALT FT":"RALT M",2,Text,1);
                Value(32,32,Whole(Speed(a,a.speed)),3,Green,-1);
                Value(566,32,Whole(Feet(a,a.agl)),3,Green,1);
            }
            else
            {
                Label(32,532,"DRIFT",3,White,-1);Label(564,532,a.hoverHold?"HOLD":"M/S",3,Green,1);
                Drift(a,300,322,171);
                Label(28,76,"VSI M/S",2,Text,-1);Label(570,76,a.imperial?"RALT FT":"RALT M",2,Text,1);
                Value(28,27,Whole(a.climb*10),3,a.climb< -3?Amber:Green,-1,1,1,true);
                Value(570,27,Whole(Feet(a,a.agl)),3,Green,1);
                Label(300,42,"2 4 6",2,Text);
            }
        }
    }
}
