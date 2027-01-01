using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        static readonly string[] FaceNames={"LEFT","CENTER","RIGHT","MSN L","MSN R"};

        /// <summary>Touch display on the pedestal, for both pilots: which page stands on which display, then every switch the crew has.
        /// Each switch is one native action of the player's own aircraft.</summary>
        internal void Control(Readings r)
        {
            // Upper block: pick a display, then its main page and its side page.
            for(int i=0;i<5;i++)Tile(8+i*177,512,170,56,FaceNames[i],r.chosen==i,Touch.Face0+i);
            for(int i=0;i<TallTabs.Length;i++)Tile(8+i*110+i*6/7,452,106,54,TallTabs[i],(int)r.chosenPage==i,Touch.Show0+i);
            for(int i=0;i<WideTabs.Length;i++)Tile(8+i*126,392,122,54,WideTabs[i],(int)r.chosenSide==i+(int)Page.Camera,Touch.ShowSide0+i);
            Box(8,383,Width-16,2,Rim);
            // Lower block: four rows of four.
            bool armed=r.ignitionArmed>0;
            Switch(0,0,"GEAR",r.gear,r.gear=="UP"?0:1,r.grounded?Touch.None:Touch.Gear);
            Switch(0,1,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            Switch(0,2,"RADAR",r.radarFitted?r.jammed?"JAMMED":r.radar?"ON":"OFF":"NONE",r.radarFitted?r.jammed?2:r.radar?1:0:-1,Touch.Radar);
            Switch(0,3,"ENGINES",armed?"CONFIRM":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
            bool weapon=r.activeStation>=0 && r.activeStation<r.stationCount;
            Switch(1,0,"ASSIST",r.assist?"ON":"OFF",r.assist?1:2,Touch.Assist);
            Switch(1,1,"COUNTER",r.counter,r.counter=="NONE"?-1:0,Touch.Counter,r.counter=="NONE"?-1:r.counterLeft);
            Switch(1,2,"WEAPON",weapon?r.stations[r.activeStation].name:"NONE",weapon?1:-1,Touch.WeaponNext,weapon?r.stations[r.activeStation].left:-1);
            Switch(1,3,"CAMERA",ViewKeys[Math.Min(3,Math.Max(0,r.viewMode))],0,Touch.ViewNext);
            // The doors can be run on the ground at rest only. In the air the weapons open them.
            for(int i=0;i<3;i++)
            {
                float d=r.doors[i];bool may=r.grounded && !r.moving && d>=0;
                Switch(2,i,BayKeys[i],DoorWord(d),d<0?3:r.doorTest[i]?1:may?0:-2,may?Touch.BayA+i:Touch.None);
            }
            Switch(2,3,"LAMPS",r.lampTest?"TEST":"NORMAL",r.lampTest?1:0,Touch.LampTest);
            Switch(3,0,"DIM",r.dimmer>0?"-":"MIN",r.dimmer>0?0:-1,Touch.Dimmer);
            Switch(3,1,"BRIGHT",r.dimmer<4?"+":"MAX",r.dimmer<4?0:-1,Touch.Brighter);
            Switch(3,2,"PAGES","RESET",0,Touch.Reset);
            // Last field: the alert, else the time and the four engines.
            const int x=8+3*221,y=8,w=217,h=86;
            if(r.alert!=null)
            {
                var c=r.alertLevel>1?Fire:Amber;
                Box(x,y,w,h,c);Fit(x+w/2,y+(h-26)/2,r.alert,3,Ink,w-14,0,1);
            }
            else
            {
                Label(x+w/2,y+50,r.clock,3,Text);
                for(int i=0;i<4;i++)
                {
                    ref var e=ref r.engines[i];int ex=x+22+i*46;
                    var c=Dead(e)?Fire:e.damaged||e.off&&!r.cold?Amber:e.off?Dim:Green;
                    Frame(ex,y+4,38,36,e.off?2:3,c);Value(ex+19,y+9,i+1,2,c);
                }
            }
        }
        static readonly string[] BayKeys={"BAY A","BAY B","BAY C"};
        /// <summary>Selector key with one name.</summary>
        void Tile(int x,int y,int w,int h,string name,bool on,Touch touch)
        {
            bool hot=touch==hover;
            Plate(x,y,w,h,hot||on?White:Ink,hot||on?White:Edge);
            Fit(x+w/2,y+(h-caps[3])/2,name,3,hot||on?Ink:Green,w-8,0,2);
            Touchable(x,y,w,h,touch);
        }
        /// <summary>Two-line switch: name above, state below. level as in Key, 3 = fault, -2 = shown but locked. number is written beside the name.</summary>
        void Switch(int row,int column,string name,string state,int level,Touch touch,int number=-1)
        {
            int x=8+column*221,y=8+(3-row)*92,w=217;const int h=86;
            bool hot=touch!=Touch.None && level>=0 && touch==hover;
            var tint=level==1?White:level==2?Amber:level==3?Fire:level<0?Dim:Green;
            Plate(x,y,w,h,hot?White:Ink,hot?White:level<0||touch==Touch.None?Rim:level==0?Edge:tint);
            Fit(x+12,y+48,name,3,hot?Ink:level==-1?Dim:Text,number>=0?w-24-66:w-24,-1,2);
            if(number>=0)ValueFit(x+w-12,y+48,number,3,hot?Ink:number>0?Green:Amber,64,1);
            Fit(x+w/2,y+(state.Length>7?10:6),state,4,hot?Ink:tint,w-20,0,1);
            if(level>=0 && touch!=Touch.None)Touchable(x,y,w,h,touch);
        }
    }
}
