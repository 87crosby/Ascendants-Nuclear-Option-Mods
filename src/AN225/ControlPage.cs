using System;
using UnityEngine;

namespace AN225
{
    internal sealed partial class InstrumentPanel
    {
        // The two control displays on the pedestal. Six lines each, beside the six line keys on either side of the glass (cabin.py): a line
        // key presses what stands next to it. Lines from the top, pixels: middle of line i = 352.8 - i * 59.5 (key pitch 12.4 mm of 85 mm).
        // The display is the smallest of the front row, about 72 screen pixels high from the seat: names in the 31 px cut, states in the 38 px cut.
        const float LineTop=354f,LinePitch=59.25f;
        static int LineY(int line)=>Round(LineTop-line*LinePitch);

        /// <summary>One half of a line: name at the outer edge, state towards the middle. state as in Key: 0 off, 1 on, 2 caution, -1 not available.</summary>
        void Line(int line,bool right,string name,string state,int level,Touch touch)
        {
            int x=right?244:4,w=232,y=LineY(line)-27,h=54;
            bool hot=touch!=Touch.None && touch==hover;
            var tint=level==1?White:level==2?Amber:level==3?Fire:level<0?Dim:Green;
            if(touch!=Touch.None)
            {
                Plate(x,y,w,h,hot?White:Ink,hot?White:level<0?Rim:level==0?Edge:tint);
                if(level>=0)Touchable(x,y,w,h,touch);
            }
            int name_=name==null?0:Measure(name.AsSpan(),3);
            if(name!=null)Label(x+11,y+12,name,3,hot?Ink:level<0?Rim:Text,-1);
            if(state!=null)Fit(x+w-11,y+(Measure(state.AsSpan(),4)>w-30-name_?13:9),state,4,hot?Ink:tint,w-30-name_,1);
        }
        /// <summary>Number in one half of a line.</summary>
        void LineValue(int line,bool right,string name,int number,int decimals,Color32 tone)
        {
            int x=right?244:4,w=232,y=LineY(line)-27;
            Label(x+11,y+12,name,3,Text,-1);
            ValueFit(x+w-11,y+9,number,4,tone,w-30-Measure(name.AsSpan(),3),1,decimals+1,decimals);
        }
        void Split(int line)=>Box(4,LineY(line)-31,Width-8,2,Rim);

        /// <summary>The nose in words of four letters: the display is small.</summary>
        static string NoseShort(Readings r)=>r.noseState=="LOCKED"?"LOCK":NoseMoving(r)?"MOVE":r.noseState;
        /// <summary>Key of the lifting nose: its state, dead while the nose may not move.</summary>
        void NoseKey(Readings r,int line,bool right)
        {
            bool free=NoseFree(r),bad=r.noseState=="LOST"||r.noseState!="LOCKED"&&r.moving;
            Line(line,right,"NOSE",NoseShort(r),bad?3:!free&&r.noseState=="LOCKED"?-1:r.noseState=="LOCKED"?0:1,free||bad?Touch.Nose:Touch.None);
        }

        /// <summary>Left control display: ramp, nose, hold as weapon, what is on board, what goes next and whether it may.</summary>
        internal void CargoControl(Readings r)
        {
            // Line 1: state of the ramp in the largest type, for both pilots. Red as on the other pages when it is gone.
            bool lost=r.rampState=="LOST" && r.holdFitted;
            if(lost)Box(4,LineY(0)-26,Width-8,54,Fire);
            Label(16,LineY(0)-15,"RAMP",3,lost?Ink:Text,-1);
            Fit(Width-16,LineY(0)-21,RampWord(r),5,lost?Ink:RampTone(r),330,1);
            bool can=r.holdFitted && !lost,shut=r.rampState=="OPEN"||r.rampState=="OPENING";
            Line(1,false,null,shut?"SHUT RAMP":"OPEN RAMP",can?0:-1,can?Touch.Ramp:Touch.None);       // an order, so that it cannot be read as the state above it
            NoseKey(r,1,true);
            bool load=r.itemsLeft>0;
            Line(2,false,"HOLD",r.holdSelected?"ARMED":load?"SELECT":"---",!load?-1:r.holdSelected?1:0,load?Touch.SelectHold:Touch.None);
            Label(248,LineY(2)-15,"LEFT",3,Text,-1);Count(470,LineY(2)-18,r.itemsLeft,r.itemCount,4,load?Green:Dim);
            Split(2);
            Label(15,LineY(3)-15,"NEXT",3,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)Fit(465,LineY(3)-15,r.items[r.nextItem].name,3,White,340,1);else Label(465,LineY(3)-15,"---",3,Dim,1);
            bool whole=r.cargo>=99950;               // no room for a tenth beside three figures
            LineValue(4,false,"MASS T",Round(r.cargo*(whole?.001f:.01f)),whole?0:1,r.cargo>r.cargoLimit?Fire:Green);
            Line(4,true,"SPEED",null,0,Touch.None);ValueFit(465,LineY(4)-18,Round(r.speed*Knots),4,r.speed>r.dropFast&&r.holdSelected?Amber:Green,88,1);
            Cue(r,4,LineY(5)-27,Width-8,54,4);
        }

        /// <summary>Right control display: everything else the crew can switch. Every key is one native action of the player's own aircraft.</summary>
        internal void Control(Readings r)
        {
            Line(0,false,"GEAR",r.gear,r.gear=="UP"?0:1,Touch.Gear);
            Line(0,true,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            bool armed=r.ignitionArmed>0;
            Line(1,false,armed?null:"ENG",armed?"CONFIRM":null,armed?2:r.ignition?1:0,Touch.Ignition);
            Line(1,true,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);
            // The six engines in the same key: green while they run, dim when off, on red when dead.
            if(!armed)for(int i=0;i<r.engines.Length;i++)
            {
                var e=r.engines[i];
                int x=94+i*24,y=LineY(1)-15;
                bool dead=e.gone||e.fire||e.dead,hot=hover==Touch.Ignition;
                if(dead)Box(x-11,y-6,23,43,Fire);
                Value(x,y,i+1,3,dead||hot?Ink:e.damaged||e.off&&!r.cold?Amber:e.off?Dim:Green);
            }
            NoseKey(r,2,false);
            Line(2,true,"ASSIST",r.assist?"ON":"OFF",r.assist?1:2,Touch.Assist);
            Line(3,false,"CM",r.counter,0,Touch.Counter);
            LineValue(3,true,"QTY",r.counterLeft,0,Green);
            Line(4,false,"DIM","-",r.dimmer>0?0:-1,Touch.Dimmer);
            Line(4,true,"BRIGHT","+",r.dimmer<4?0:-1,Touch.Brighter);
            Split(4);
            // Line 6: alert, else gross mass and time.
            if(r.alert!=null)
            {
                var c=r.alertLevel>1?Fire:Amber;
                Box(4,LineY(5)-27,Width-8,54,c);Fit(Width/2,LineY(5)-19,r.alert,4,Ink,Width-24,0);
            }
            else
            {
                Label(15,LineY(5)-15,"GROSS T",3,Text,-1);ValueFit(316,LineY(5)-18,Round(r.mass*.01f),4,r.mass>Placard.MaxKg?Fire:Green,134,1,2,1);
                Label(Width-15,LineY(5)-15,r.clock,3,Text,1);
            }
        }
    }
}
