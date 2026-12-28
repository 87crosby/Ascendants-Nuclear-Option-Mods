using System;
using System.IO;
using UnityEngine;

namespace XB70M
{
    internal sealed partial class InstrumentPanel
    {
        internal struct Engine
        {
            internal float rpm,kN,output;
            internal bool gone,fire,damaged;
        }
        internal enum Zone { Fore, Body, WingL, WingR, TailL, TailR, JetL, JetR, CanardL, CanardR, TipL, TipR, Count }
        const int Engines=6;
        const int StatusRows=4;
        static readonly string[] EngineNames={"ENG 1","ENG 2","ENG 3","ENG 4","ENG 5","ENG 6"};

        // Plan view traced from the exported airframe. One byte names the zone,
        // one the solid coverage and one the drawn edge.
        static int planW,planH;
        static readonly byte[] planZone,planBody,planEdge;
        static InstrumentPanel()
        {
            using var r=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("XB70M.Planform"));
            planW=r.ReadUInt16();planH=r.ReadUInt16();
            byte[] Plane()
            {
                var data=new byte[planW*planH];
                for(int i=0;i<data.Length;)
                {
                    int run=r.ReadByte();byte value=r.ReadByte();
                    for(int j=0;j<run;j++)data[i++]=value;
                }
                return data;
            }
            planZone=Plane();planBody=Plane();planEdge=Plane();
        }
        static readonly Color32 Body=Rgb(5,8,7),BodyAmber=Rgb(74,42,0),BodyRed=Rgb(84,8,4),Edge=Rgb(196,200,196);
        void Planform(float cx,float cy,byte[] zones)
        {
            int x0=Round(cx*S)-planW/2,y0=Round(cy*S)-planH/2;
            for(int y=0;y<planH;y++)
            {
                int dst=(y0+y)*Width+x0,src=(planH-1-y)*planW;
                for(int x=0;x<planW;x++)
                {
                    int i=src+x,zone=planZone[i];
                    if(zone==0)continue;
                    int state=zones[zone-1];
                    var p=Pixels[dst+x];
                    if(planBody[i]>0)p=Mix(p,state==2?BodyRed:state==1?BodyAmber:Body,planBody[i]);
                    if(planEdge[i]>0)p=Mix(p,state==2?Red:state==1?Amber:Edge,planEdge[i]);
                    Pixels[dst+x]=p;
                }
            }
        }

        const float Pitch=(715f-3)/Engines;
        static float Column(int i)=>3+Pitch*(i+.5f);
        Color32[] basePage;
        void Chassis()
        {
            Clear();
            Cell(4,4,254,226,Dim);
            Cell(262,154,454,76,Dim);
            Label(274,201,"FUEL",1,Text,-1);Label(704,201,"kg",1,Text,1);
            Cell(274,164,430,22,Line1);
            for(int i=0;i<Engines;i++)
            {
                float x=Column(i);
                Label(x,454,EngineNames[i],0,Green);
                Label(x,339,"RPM",0,Text);Label(x,243,"kN",0,Text);
            }
            basePage=(Color32[])Pixels.Clone();
        }

        void EngineColumn(int i,Engine e)
        {
            float x=Column(i),r=MathF.Min(33,Pitch*.5f-13);
            bool lost=e.gone || e.fire;
            var tone=lost?Red:e.damaged?Amber:Green;
            Cell(x-Pitch*.5f+1,235,Pitch-3,241,lost?Red:e.damaged?Amber:Dim);
            if(lost)Box(x-38,431,76,19,Red);
            Label(x,433,e.gone?"OUT":e.fire?"FIRE":e.damaged?"DAMAGE":"NORMAL",0,lost?White:tone);
            var needle=e.fire?Red:e.damaged?Amber:White;
            Gauge(x,391,r,e.gone?-1:e.rpm,needle,true);
            Gauge(x,295,r,e.gone?-1:e.output,needle,false);
            if(e.gone){Label(x+r+5,398,"--",0,Red,1);Label(x+r+5,302,"--",0,Red,1);return;}
            Value(x+r+5,398,Round(e.rpm*100),0,tone,1);
            Value(x+r+5,302,Round(e.kN),0,tone,1);
        }

        // Status lines carry the system on the left and its state on the right.
        // A fault colours the whole line and lists what is wrong with counts.
        float statusRight;
        void StatusRow(int i,string name,int level)
        {
            const float gap=6;
            float h=(146-gap*(StatusRows-1))/StatusRows,y=4+(StatusRows-1-i)*(h+gap);
            var edge=level==2?Red:level==1?Amber:Line1;
            Box(262,y,454,h,level==2?RedFill:level==1?AmberFill:Fill1);
            Cell(262,y,454,h,edge);
            statusRight=704;statusY=y+(h-17.4f)*.5f;
            Label(274,statusY,name,1,level==0?Text:White,-1);
        }
        float statusY;
        void State(string text,int count,Color32 color)
        {
            Label(statusRight,statusY,text,1,color,1);
            statusRight-=text.Length*14.4f;
            if(count>0){Value(statusRight-6,statusY,count,1,color,1);statusRight-=count>9?50:36;}
        }

        void Status(Engine[] engines,byte[] zones,int lost,int damaged,float fuel,int kg,string gear)
        {
            if(basePage==null)Chassis();
            else Array.Copy(basePage,Pixels,Pixels.Length);
            int fire=0,gone=0,worn=0;
            for(int i=0;i<Engines;i++)
            {
                var e=engines[i];
                EngineColumn(i,e);
                if(e.gone)gone++;else if(e.fire)fire++;else if(e.damaged)worn++;
            }
            Planform(131,117,zones);
            var tint=fuel<.10f?Red:fuel<.20f?Amber:Fuel;
            Box(277.5f,167.5f,423*Math.Clamp(fuel,0f,1f),15,tint);
            Value(396,199,Round(fuel*100),2,fuel<.20f?tint:Green,1);Label(402,199,"%",2,fuel<.20f?tint:Green,-1);
            if(fuel<.20f)Label(456,201,"LOW",1,tint,-1);
            Value(668,199,kg,2,fuel<.20f?tint:Green,1);

            StatusRow(0,"ENGINES",fire+gone>0?2:worn>0?1:0);
            if(fire+gone+worn==0)State("NORMAL",0,Green);
            if(worn>0)State("DMG",worn,Amber);
            if(gone>0)State("OUT",gone,Red);
            if(fire>0)State("FIRE",fire,Red);
            StatusRow(1,"AIRFRAME",lost>0?2:damaged>0?1:0);
            if(lost+damaged==0)State("NORMAL",0,Green);
            if(damaged>0)State("DMG",damaged,Amber);
            if(lost>0)State("LOST",lost,Red);
            bool up=gear=="UP",down=gear=="DOWN";
            StatusRow(2,"GEAR",down||up?0:1);
            State(down?"DOWN":up?"UP":gear=="MOVE"?"TRANSIT":"---",0,down?Green:up?Text:Amber);
        }

        // The last line reports both hinge angles, left then right.
        internal void Systems(Engine[] engines,byte[] zones,int lost,int damaged,float leftAngle,float rightAngle,
                              float fuel,int kg,string gear)
        {
            Status(engines,zones,lost,damaged,fuel,kg,gear);
            StatusRow(3,"WINGTIPS",leftAngle<0 || rightAngle<0?2:0);
            for(int side=1;side>=0;side--)
            {
                float angle=side==0?leftAngle:rightAngle,x=side==0?600:704;
                if(angle<0)Label(x,statusY,"---",1,Red,1);
                else Value(x,statusY,Round(angle),1,Green,1,1,0,false,true);
                Label(x-62,statusY,side==0?"L":"R",1,Text,1);
            }
        }
    }
}
