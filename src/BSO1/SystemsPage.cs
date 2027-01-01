using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Flight controls as they stand, wheels, bay doors, hydraulic pumps and electrics.</summary>
        internal void Systems(Readings r)
        {
            // Trailing edge from left to right as the pilot sees it, a scale for each surface.
            Label(16,720,"TRAILING EDGE",2,Text,-1);Label(704,722,"DEG",1,Dim,1);
            Deflection(r,64,Aileron);Deflection(r,150,ElevonMid);Deflection(r,236,FlapOut);Deflection(r,322,FlapIn);
            Deflection(r,398,FlapIn+1);Deflection(r,484,FlapOut+1);Deflection(r,570,ElevonMid+1);Deflection(r,656,Aileron+1);
            Rule(8,516,Width-16);
            // Leading edge, spoilers, tail.
            Label(16,476,"DROOP",2,Text,-1);
            for(int i=0;i<3;i++){int k=i==0?LeadOut:i==1?LeadMid:LeadIn;Bar(r,150+i*72,482,64,k);Bar(r,506+(2-i)*72,482,64,k+1);}
            Fit(430,476,DroopWord(r),2,DroopTone(r),120,0);
            Label(16,436,"SPOILER",2,Text,-1);
            Bar(r,222,442,64,Spoiler);Bar(r,294,442,64,Spoiler+2);Bar(r,506,442,64,Spoiler+3);Bar(r,578,442,64,Spoiler+1);
            ValueFit(438,436,Round(MathF.Max(0,r.speedbrake)*100),2,r.speedbrake>.02f?White:Green,60,1);Label(444,436,"%",2,Dim,-1);
            Rule(8,424,Width-16);
            Angle(r,16,384,216,"L TAIL",TailPlane);Angle(r,248,384,216,"R TAIL",TailPlane+1);
            Angle(r,16,346,216,"L ELEV",Elevator);Angle(r,248,346,216,"R ELEV",Elevator+1);
            Angle(r,480,384,224,"RUDDER",Rudder);
            Line(480,346,224,"ASSIST",r.assist?"ON":"OFF",2,r.assist?Green:White);
            Rule(8,332,Width-16);
            // Wheels: left, nose, right, each with its own leg.
            Label(16,292,"GEAR",2,Text,-1);Fit(224,292,r.gear,2,GearTone(r),120,1);
            for(int i=0;i<3;i++)
            {
                int cx=48+i*72,cy=i==1?250:228;float leg=r.legs[i];
                var c=leg<0?Fire:leg==0?Green:leg>=1?Dim:White;
                if(leg==0)Disc(cx,cy,15,c);else Arc(cx,cy,14,0,360,3,c);
                Label(cx,cy-45,leg<0?"LOST":leg==0?"DOWN":leg>=1?"UP":"MOVE",1,c);
            }
            // Bay doors with their opening in percent.
            Label(272,292,"BAY DOORS",2,Text,-1);
            for(int i=0;i<3;i++)
            {
                int y=254-i*36;float d=r.doors[i];
                Label(272,y,BayNames[i],2,Text,-1);Meter(302,y+5,250,16,d,d>.02f?White:Edge);
                Fit(704,y,DoorWord(d),2,DoorTone(d),140,1);
            }
            Rule(8,170,Width-16);
            // The game has no hydraulic pressure. What it knows is which engines turn, and each drives one pump.
            Label(16,130,"PUMPS",2,Text,-1);
            for(int i=0;i<4;i++)
            {
                ref var e=ref r.engines[i];bool on=!Dead(e)&&!e.off;var c=on?Green:Dead(e)?Fire:Dim;
                Frame(136+i*50,124,42,38,on?3:2,c);Value(157+i*50,130,i+1,2,c);
            }
            Line(384,130,320,"BATTERY",Round(r.charge*100),0,"%",2,r.charge<.2f?Amber:Green);
            Line(16,78,320,"CM",r.counterLeft,0,null,2,r.counterLeft>0?Green:Amber);Fit(76,78,r.counter,1,Dim,190,-1);
            Line(384,78,320,"RADAR",!r.radarFitted?"NONE":r.jammed?"JAMMED":r.radar?"ON":"OFF",2,r.jammed?Amber:r.radar?Green:Dim);
            Head("SYSTEMS",r);
            Tabs(TallTabs,6,Touch.Pfd);
        }
        static readonly string[] BayNames={"A","B","C"};
        static string DoorWord(float d)=>d<0?"LOST":d<.02f?"SHUT":d>.98f?"OPEN":"MOVE";
        static Color32 DoorTone(float d)=>d<0?Fire:d<.02f?Green:White;

        /// <summary>Upright scale of one trailing edge surface: zero in the middle, down is down, number below.</summary>
        void Deflection(Readings r,int x,int k)
        {
            const int mid=626,reach=54;float v=r.surfaces[k],full=Surfaces[k].full;
            Label(x,686,Surfaces[k].name,1,Text);
            Box(x-17,mid-reach,34,2*reach+1,Well);
            for(int i=-2;i<=2;i++)Box(x-24,mid+i*reach/2-1,i==0?48:7,2,i==0?Edge:Dim);
            if(float.IsNaN(v)){Label(x,mid-13,"X",2,Fire);Label(x,532,"LOST",1,Fire);return;}
            int to=Round(Clamp(v/full,-1,1)*reach);
            Box(x-13,to>0?mid-to:mid,26,Math.Max(1,Math.Abs(to)),Mix(Green,Ink,110));
            Box(x-20,mid-to-2,40,5,White);
            ValueFit(x,534,Round(v),2,Green,72,0,1,0,true);
        }
        void Bar(Readings r,int x,int y,int w,int k)
        {
            float v=r.surfaces[k];
            if(float.IsNaN(v)){Frame(x,y,w,16,2,Fire);return;}
            Meter(x,y,w,16,v/Surfaces[k].full,v/Surfaces[k].full>.02f?Green:Edge);
        }
        void Angle(Readings r,int x,int y,int w,string name,int k)
        {
            float v=r.surfaces[k];
            if(float.IsNaN(v))Line(x,y,w,name,"LOST",2,Fire);
            else{Label(x,y,name,2,Text,-1);ValueFit(x+w,y,Round(v*10),2,Green,96,1,2,1,true,true);}
        }
    }
}
