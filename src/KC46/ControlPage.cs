using System;
using UnityEngine;

namespace KC46
{
    internal sealed partial class InstrumentPanel
    {
        // The two control displays on the pedestal. Six lines each, beside the six line keys on either side of the glass (cabin.py): a line
        // key presses what stands next to it. Lines from the top, pixels: middle of line i = 352.8 - i * 59.5 (key pitch 12.4 mm of 85 mm).
        // The display is the smallest of the front row, about 72 screen pixels high from the seat: names in the 31 px cut, states in the 38 px cut.
        const float LineTop=352.8f,LinePitch=59.5f;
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

        /// <summary>Left control display: boom order, track, limit for each receiver, fuel given and left.</summary>
        internal void Offload(Readings r)
        {
            var k=tanker;
            // Line 1: state of the boom in the largest type, for both crew members.
            var tone=k.state=="BREAKAWAY"?Fire:Tone(k.level);              // red as on the other pages
            if(k.level>=2){Box(4,LineY(0)-26,Width-8,54,tone);tone=Ink;}
            Label(16,LineY(0)-15,"BOOM",3,k.level>=2?Ink:Text,-1);
            Fit(Width-16,LineY(0)-21,k.state,5,tone,330,1);
            bool can=k.fitted && (k.wantOut || k.refusal==null);
            Line(1,false,null,k.wantOut?"STOW BOOM":"LOWER BOOM",can?0:-1,can?Touch.Boom:Touch.None);      // an order, so that it cannot be read as the state above it
            Line(1,true,"BREAK",k.contact?"OFF":"---",k.contact?2:-1,k.contact?Touch.BreakOff:Touch.None);
            Line(2,false,"TRACK",k.trackHold?"ON":"OFF",!k.fitted?-1:k.trackHold?1:0,k.fitted?Touch.TrackHold:Touch.None);
            if(k.limit<=0)Line(2,true,"LIM","FULL",0,Touch.Limit);
            else
            {
                Line(2,true,"LIM",null,1,Touch.Limit);
                bool hot=hover==Touch.Limit;
                Label(465,LineY(2)-18,"T",4,hot?Ink:White,1);Value(430,LineY(2)-18,Round(k.limit*.001f),4,hot?Ink:White,1);
            }
            Split(2);
            LineValue(3,false,"LEFT",Round(k.givable*.01f),1,k.givable<1000?Amber:Lime);
            LineValue(3,true,"GIVEN",Round(k.given*.01f),1,Lime);
            Split(3);
            // Line 5: the receiver. Line 6: why the boom stays in, why the last contact ended, or how the transfer runs.
            if(k.receiver)
            {
                Fit(16,LineY(4)-15,k.name,3,k.contact?White:Green,262);
                Fit(Width-16,LineY(4)-15,k.phase,3,k.contact?White:Text,178,1);
            }
            else Label(16,LineY(4)-15,k.queued>0?"RECEIVER CALLED":"NO RECEIVER",3,Dim,-1);
            string note=k.refusal??k.why;
            if(k.contact)
            {
                LineValue(5,false,"TAKEN",Round(k.taken*.01f),1,Lime);
                LineValue(5,true,"RATE",Round(k.rate*60),0,Green);                      // kg per minute, as on the other pages
            }
            else if(note!=null)Label(16,LineY(5)-15,note,3,k.level>2?Fire:k.wantOut||k.refusal==null?Amber:Dim,-1);
            else if(k.receiver)
            {
                Label(16,LineY(5)-15,"RANGE M",3,Text,-1);ValueFit(Width-16,LineY(5)-19,Round(k.range),4,Green,220,1);
            }
            else Label(16,LineY(5)-15,k.wantOut?"WAITING":"READY TO DEPLOY",3,Dim,-1);
        }

        /// <summary>Right control display: everything else the crew can switch. Every key is one native action of the player's own aircraft.</summary>
        internal void Control(Readings r)
        {
            Line(0,false,"GEAR",r.gear,r.gear=="DOWN"?1:r.gear=="UP"?0:2,Touch.Gear);
            Line(0,true,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            bool armed=r.ignitionArmed>0;
            Line(1,false,armed?null:"ENG",armed?"CONFIRM":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
            Line(1,true,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);
            Line(2,false,"DOOR",!r.doorFitted?"NONE":r.door>.98f?"OPEN":r.door>.02f?"MOVE":"SHUT",!r.doorFitted?-1:r.door>.02f?r.moving?3:2:r.parked?0:-1,Touch.CargoDoor);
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
                Label(15,LineY(5)-15,"GROSS T",3,Text,-1);ValueFit(316,LineY(5)-18,Round(r.mass*.01f),4,r.mass>MaxMass?Fire:Green,134,1,2,1);
                Label(Width-15,LineY(5)-15,r.clock,3,Text,1);
            }
        }
        static Color32 Tone(int level)=>level<=0?Green:level==1?White:level==2?Amber:Fire;
    }
}
