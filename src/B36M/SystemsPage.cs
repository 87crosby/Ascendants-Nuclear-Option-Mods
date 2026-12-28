using System;
using System.IO;
using UnityEngine;

namespace B36M
{
    internal sealed partial class InstrumentPanel
    {
        internal struct Engine
        {
            internal float rpm,kN,output;
            internal bool gone,fire,damaged;
        }
        internal enum Zone { Fore, Body, WingL, WingR, TailL, TailR, JetL, JetR, L1, L2, L3, R1, R2, R3 }
        // Six pushers with a jet pair outboard on each wing, left to right.
        const int Engines=8;
        const int StatusRows=3;
        static readonly string[] EngineNames={"JET L","ENG 1","ENG 2","ENG 3","ENG 4","ENG 5","ENG 6","JET R"};

        // Plan view traced from the exported airframe. One byte names the zone,
        // one the solid coverage and one the drawn edge.
        static int planW,planH;
        static readonly byte[] planZone,planBody,planEdge;
        static InstrumentPanel()
        {
            using var r=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("B36M.Planform"));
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

        internal void Systems(Engine[] engines,byte[] zones,int lost,int damaged,float fuel,int kg,string gear)
            => Status(engines,zones,lost,damaged,fuel,kg,gear);

        // Full-height power page. Each channel pairs shaft speed with thrust.
        internal void Power(Engine[] engines)
        {
            Clear();
            float left=0,right=0;
            const float y0=136,y1=420;
            for(int i=0;i<Engines;i++)
            {
                var e=engines[i];
                float x=Column(i);
                bool dead=e.gone || e.fire;
                var tone=dead?Red:e.damaged?Amber:Green;
                Cell(x-Pitch*.5f+1,82,Pitch-3,394,dead?Red:e.damaged?Amber:Dim);
                Label(x,454,EngineNames[i],0,Green);
                if(dead)Box(x-38,431,76,19,Red);
                Label(x,433,e.gone?"OUT":e.fire?"FIRE":e.damaged?"DAMAGE":"NORMAL",0,dead?White:tone);
                if(i<Engines/2)left+=e.gone?0:e.kN;else right+=e.gone?0:e.kN;
                for(int bar=0;bar<2;bar++)
                {
                    float at=x+(bar==0?-20:20),part=Math.Clamp(bar==0?e.rpm:e.output,0f,1f);
                    Cell(at-11,y0,22,y1-y0,Line1);
                    // Quarter marks sit in the clear strip between the bars.
                    for(int k=1;k<4;k++)Box(bar==0?at+11:at-16,y0+k*(y1-y0)/4-1,5,2,Line1);
                    Label(at,89,bar==0?"%":"kN",0,Text);
                    if(e.gone){Label(at,111,"--",0,Red);continue;}
                    // A dark column under a bright cap keeps eight channels calm.
                    var lit=dead||e.damaged?tone:bar==0?Green:Fuel;
                    float top=(y1-y0-7)*part;
                    Box(at-7.5f,y0+3.5f,15,top,Mix(Black,lit,92));
                    Box(at-7.5f,y0+3.5f+MathF.Max(0,top-5),15,MathF.Min(5,top),lit);
                    Value(at,111,Round(bar==0?e.rpm*100:e.kN),0,tone);
                }
            }
            for(int i=0;i<3;i++)
            {
                float x=4+i*238.5f;
                Box(x,8,234,66,Fill1);Cell(x,8,234,66,Line1);
                Label(x+12,32,i==0?"LEFT":i==1?"RIGHT":"TOTAL",1,Text,-1);
                Value(x+188,30,Round(i==0?left:i==1?right:left+right),2,Green,1);
                Label(x+224,32,"kN",1,Text,1);
            }
        }
    }
}
