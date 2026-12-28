using System;
using UnityEngine;

namespace FS72
{
    // The two pages of the centre display. Both use the lower 720 x 405 units
    // of the panel, which is the shape of the centre glass.
    internal sealed partial class InstrumentPanel
    {
        internal const int ScopeHeight=540;
        const float ScopeX=360,ScopeY=196,ScopeR=158;

        // Shape and colour both name the side, so either one is enough.
        void Contact(float x,float y,RadarScope.Affiliation group)
        {
            if(group==RadarScope.Affiliation.Friend)
            {
                Disc(x,y,10,Black);
                Arc(x,y,6.5f,0,360,2.6f,Green);
            }
            else if(group==RadarScope.Affiliation.Other)
            {
                Span<float> back=stackalloc float[]{x,y+13,x+13,y,x,y-13,x-13,y};
                Fill(back,Black);
                Span<float> mark=stackalloc float[]{x,y+9,x+9,y,x,y-9,x-9,y};
                Outline(mark,2.6f,Red);
            }
            else
            {
                Box(x-9,y-9,18,18,Black);
                Cell(x-6.5f,y-6.5f,13,13,Fuel,2.4f);
            }
        }

        // Compass rose, rings and side panels shared by both pages.
        void Rose(float reference)
        {
            Clear();
            Cell(2,2,146,401,Dim);Cell(152,2,416,401,Dim);Cell(572,2,146,401,Dim);
            Box(2,366,146,1.5f,Dim);Box(572,366,146,1.5f,Dim);
            Line(ScopeX-ScopeR,ScopeY,ScopeX+ScopeR,ScopeY,1.8f,Dim);
            Line(ScopeX,ScopeY-ScopeR,ScopeX,ScopeY+ScopeR,1.8f,Dim);
            Arc(ScopeX,ScopeY,ScopeR,0,360,2.2f,Line1);
            for(int i=0;i<360;i+=10)
                Radial(ScopeX,ScopeY,i-reference,ScopeR,ScopeR+(i%30==0?11:6),i%30==0?2.4f:1.8f,i%30==0?Green:Line1);
            for(int i=0;i<4;i++)
            {
                float a=(i*90-reference)*Rad;
                Label(ScopeX+(ScopeR+23)*MathF.Sin(a),ScopeY+(ScopeR+23)*MathF.Cos(a)-7.2f,
                    i==0?"N":i==1?"E":i==2?"S":"W",0,i==0?White:Text);
            }
        }

        // The aircraft in plan, turned to its heading on the plot.
        void Ownship(float angle)
        {
            float f=MathF.Sin(angle*Rad),g=MathF.Cos(angle*Rad);
            void Bar(float ax,float ay,float bx,float by)=>
                Line(ScopeX+ax*g+ay*f,ScopeY+ay*g-ax*f,ScopeX+bx*g+by*f,ScopeY+by*g-bx*f,3f,White);
            Bar(0,-14,0,16);Bar(-15,0,15,0);Bar(-6,-12,6,-12);
        }

        void Reading(float y,string name,int number,Color32 tone,int places=1,bool degrees=false)
        {
            Label(14,y+2,name,1,Text,-1);
            Value(138,y,number,2,tone,1,places,0,false,degrees);
        }
        void Distance(float y,string name,int km)
        {
            Label(645,y+40,name,1,Text);
            Value(664,y,km,3,Green,1);Label(672,y+1,"km",1,Text,-1);
        }
        void Note(float x,string text,Color32 tone,Color32 back)
        {
            Box(x+6,10,134,34,back);Cell(x+6,10,134,34,tone.Equals(Amber)?Amber:Line1);
            Label(x+73,18.5f,text,1,tone);
        }

        internal void Radar(RadarScope scope)
        {
            Rose(scope.heading);
            Sector(ScopeX,ScopeY,ScopeR-2,-30,30,Line1);
            Arc(ScopeX,ScopeY,ScopeR/2,0,360,1.8f,Dim);
            Span<float> index=stackalloc float[]{ScopeX,ScopeY+ScopeR-2,ScopeX-7,ScopeY+ScopeR-14,ScopeX+7,ScopeY+ScopeR-14};
            Fill(index,White);
            // Ownship stays at the origin. Returns are drawn last so a close
            // formation is visible even in a busy part of the circle.
            Ownship(0);
            float px=ScopeR/(scope.range*1000f);
            foreach(var mark in scope.marks)
                Contact(ScopeX+mark.right*px,ScopeY+mark.ahead*px,mark.group);

            Label(14,378,"RADAR",1,Green,-1);
            Reading(328,"AIR",scope.marks.Count,Green);
            Box(14,314,124,1.5f,Dim);
            for(int i=0;i<3;i++)
            {
                float y=272-i*44;
                Contact(25,y+9,i==0?RadarScope.Affiliation.Friend:i==1?RadarScope.Affiliation.Other:RadarScope.Affiliation.Neutral);
                Label(42,y+2,i==0?"FRD":i==1?"OPP":"NEU",1,Text,-1);
                Value(138,y,i==0?scope.friends:i==1?scope.others:scope.neutral,2,i==0?Green:i==1?Red:Fuel,1);
            }
            Box(14,170,124,1.5f,Dim);
            Reading(128,"FAR",scope.outside,Text);
            bool fault=scope.waiting || !scope.linked;
            Note(2,scope.waiting?"CAM WAIT":scope.linked?"LINK":"NO LINK",fault?Amber:Green,fault?AmberFill:Fill1);

            Label(584,378,"HDG",1,Text,-1);
            Value(708,376,Round(scope.heading)%360,2,Green,1,3,0,false,true);
            Distance(284,"RANGE",scope.range);
            Label(645,262,"AUTO",0,Text);
            Box(584,242,122,1.5f,Dim);
            Distance(166,"RING",scope.range/2);
            Note(572,"HDG UP",Green,Fill1);
        }

        // Values and history copied out of the flight deck for one drawing.
        internal sealed class Plot
        {
            internal bool turning,knots;
            internal float heading,track,speed;
            internal int count;
            internal readonly float[] east=new float[160],north=new float[160];
        }

        // Only the player's own two-minute position history. It comes from
        // global coordinates, so shifts of the floating origin cancel.
        internal void Navigation(Plot plot)
        {
            const float scale=.026f;
            float reference=plot.turning?plot.track:0;
            Rose(reference);
            Arc(ScopeX,ScopeY,130,0,360,1.8f,Line1);Arc(ScopeX,ScopeY,65,0,360,1.8f,Dim);
            float sin=MathF.Sin(reference*Rad),cos=MathF.Cos(reference*Rad),lastX=ScopeX,lastY=ScopeY;
            bool Inside(float x,float y)=>x>158 && x<562 && y>8 && y<397;
            for(int i=0;i<plot.count;i++)
            {
                float x=ScopeX+(plot.east[i]*cos-plot.north[i]*sin)*scale,y=ScopeY+(plot.east[i]*sin+plot.north[i]*cos)*scale;
                if(Inside(x,y) && Inside(lastX,lastY) && MathF.Abs(x-lastX)<65 && MathF.Abs(y-lastY)<65)
                {
                    Line(lastX,lastY,x,y,2.6f,Fuel);
                    if((i&15)==0)Box(x-3,y-3,6,6,White);
                }
                lastX=x;lastY=y;
            }
            for(int i=0;i<8;i++)Radial(ScopeX,ScopeY,plot.track-reference,24+i*17,34+i*17,2.4f,Green);
            Ownship(plot.heading-reference);

            Label(14,378,plot.turning?"TRACK UP":"NORTH UP",1,Green,-1);
            Reading(328,"HDG",Round(plot.heading)%360,Green,3,true);
            Reading(284,"TRK",Round(plot.track)%360,Green,3,true);
            Box(14,268,124,1.5f,Dim);
            Reading(226,"GS",Round(plot.speed*(plot.knots?1.9438445f:3.6f)),Green);
            Label(138,204,plot.knots?"kt":"km/h",0,Text,1);
            Label(584,378,"PLOT",1,Green,-1);
            Distance(284,"RING",5);
            Box(584,242,122,1.5f,Dim);
            Label(645,206,"TRAIL",1,Text);
            Value(645,166,plot.count,3,Green);
            Label(645,146,"FIXES",0,Text);
        }
    }
}
