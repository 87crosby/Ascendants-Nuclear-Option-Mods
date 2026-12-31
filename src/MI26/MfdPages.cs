using System;
using UnityEngine;

namespace Mi26
{
    // Five portrait displays. 432 x 576 units.
    internal sealed partial class InstrumentPanel
    {
        internal void Page(string page,MfdData d,int index)
        {
            Clear();
            string title;
            switch(page)
            {
                case "PFD":title="FLIGHT";FlightPage(d);break;
                case "ND":title="NAV";Navigation(d);break;
                case "TARGET":case "LANDING":title=page;Target(d);break;
                case "EICAS":title="ENGINES";Engines(d);break;
                case "CARGO":title="CARGO";Cargo(d);break;
                default:title=page??"---";break;
            }
            int n=d.Annunciations.Count,i=n>1?((index+(int)MathF.Floor(d.TimeS/2.2f))%n+n)%n:0;
            bool alert=Strip(title,n>0?d.Annunciations[i]:null,n>0 && i<d.AnnunciationCritical.Count && d.AnnunciationCritical[i],n-1);
            if(!alert)switch(page)
            {
                case "PFD":Item(246,"GS",Round(d.GsKmh),"km/h",Green);break;
                case "ND":case "TARGET":case "LANDING":Item(292,"HDG",Round(d.HeadingDeg)%360,null,Green,0,false,3);break;
                case "EICAS":Item(276,"FUEL",Round(d.FuelRatio*100),"%",d.FuelLow?Amber:Green);break;
                case "CARGO":
                    bool lost=d.RampState=="lost",shut=d.RampState=="closed";
                    Label(Wide-16,Tall-38,lost?"RAMP LOST":shut?"RAMP CLOSED":"RAMP OPEN",1,lost?Red:shut?Green:Amber,1);break;
            }
            if(d.Nvg)Goggles();
        }

        // Goggle-compatible picture: green for data, amber for cautions, no blue or red.
        void Goggles()
        {
            for(int i=0;i<Pixels.Length;i++)
            {
                var c=Pixels[i];
                int level=Math.Max(c.g,Math.Max(c.r*7/8,c.b*5/8));
                bool warm=c.r>c.g+24 && c.r>c.b+24;
                Pixels[i]=warm?Rgb((byte)(level*9/10),(byte)(level*11/20),(byte)(level/12)):Rgb((byte)(level*3/10),(byte)(level*5/6),(byte)(level*3/10));
            }
        }

        // One small named value.
        void Tile(float x,float y,float w,string name,string unit,ReadOnlySpan<char> value,Color32 tone)
        {
            Cell(x,y,w,54,tone.Equals(Amber) || tone.Equals(Red)?tone:Dim);
            Label(x+10,y+31,name,0,Text,-1);
            if(unit!=null)Label(x+w-10,y+31,unit,0,Text,1);
            Type(x+w-10,y+7,value,1,tone,1);
        }
        // Reading with a long scale and its normal band.
        void Scale(float x,float y,float w,float h,string name,float percent,float from,float to,Color32 tone)
        {
            Cell(x,y,w,h,tone.Equals(Green)?Dim:tone);
            Label(x+12,y+h*.5f-9,name,1,Text,-1);
            Value(x+114,y+h*.5f-11,Round(percent),2,tone,1);Label(x+120,y+h*.5f-10,"%",0,Text,-1);
            float u=x+146,v=w-160,full=v/115;
            Cell(u,y+h*.5f-9,v,18,Line1);
            Box(u+3,y+h*.5f-6,(v-6)*Math.Clamp(percent/115,0f,1f),12,tone);
            if(to>from)Box(u+from*full,y+h*.5f+13,(to-from)*full,4,Green);
            Box(u+to*full,y+h*.5f-15,3,30,Red);
        }

        void FlightPage(MfdData d)
        {
            CX=207;CY=372;Ball=95;Low=212;High=494;reach=107;
            Cell(2,196,86,322,Dim);Cell(92,196,230,322,Dim);Cell(326,196,104,322,Dim);
            float a=d.BankDeg*Rad,sine=-MathF.Sin(a),cosine=MathF.Cos(a);
            Horizon(d.PitchDeg,sine,cosine);
            Ladder(d.PitchDeg,sine,cosine);
            Bank(sine,cosine);
            Datum();
            Tape(false,6,76,MathF.Max(0,d.IasKmh));
            Tape(true,334,92,MathF.Max(0,d.BaroAltM));
            Label(45,500,"km/h",0,Text);Label(378,500,"MSL m",0,Text);
            Heading(d.HeadingDeg,100,214,203,46);
            bool low=d.RadarAltM<15,steep=MathF.Abs(d.VsMps)>8;
            Cell(2,132,212,60,low?Amber:Dim);
            Label(14,154,"RA",1,Text,-1);Value(178,148,Round(d.RadarAltM),3,low?Amber:Green,1);Label(202,154,"m",0,Text,1);
            Cell(218,132,212,60,steep?Amber:Dim);
            Label(230,154,"V/S",1,Text,-1);Value(376,148,Round(d.VsMps*10),2,steep?Amber:Green,1,1,1,true);Label(420,154,"m/s",0,Text,1);
            Scale(2,67,428,61,"NR",d.RotorPct,95,105,d.RotorPct<95 || d.RotorPct>105?Amber:Green);
            Scale(2,2,428,61,"TQ",d.TorquePct,0,100,d.TorquePct>100?Red:Green);
        }

        void Navigation(MfdData d)
        {
            const float x=216,y=346,r=122;
            Cell(2,176,428,342,Dim);
            Rose(x,y,r,d.HeadingDeg);
            Arc(x,y,r*.5f,0,360,1.7f,Dim);
            bool moving=d.GsKmh>2;
            if(moving)
            {
                float a=d.TrackDeg-d.HeadingDeg;
                for(int i=0;i<4;i++)Radial(x,y,a,30+i*22,42+i*22,2.8f,Green);
                float u=x+(r+1)*MathF.Sin(a*Rad),v=y+(r+1)*MathF.Cos(a*Rad);
                Disc(u,v,9,Black);Arc(u,v,7.5f,0,360,2.8f,Green);
            }
            if(d.HasHome)
            {
                // Open pointer to the nearest friendly airbase.
                float a=(d.HomeBearingDeg-d.HeadingDeg)*Rad,sx=MathF.Sin(a),cx=MathF.Cos(a);
                void At(float across,float along,float across2,float along2)=>
                    Line(x+across*cx+along*sx,y-across*sx+along*cx,x+across2*cx+along2*sx,y-across2*sx+along2*cx,2.4f,White);
                for(int side=-1;side<=1;side+=2){At(side*4,30,side*4,r-30);At(side*4,r-30,side*12,r-30);At(side*12,r-30,0,r-8);At(side*4,-30,side*4,-(r-10));}
                At(-4,-(r-10),4,-(r-10));
            }
            Span<float> lubber=stackalloc float[]{x,y+r-2,x-8,y+r+13,x+8,y+r+13};
            Fill(lubber,White);
            Ownship(x,y,0);
            Position(d,moving);
        }
        void Position(MfdData d,bool moving)
        {
            Tile(2,118,140,"TRACK",null,moving?Digits(Round(d.TrackDeg)%360,3,0,false,true):"---".AsSpan(),moving?Green:Text);
            Tile(146,118,140,"GS","km/h",Digits(Round(d.GsKmh)),Green);
            Tile(290,118,140,"RA","m",Digits(Round(d.RadarAltM)),d.RadarAltM<15?Amber:Green);
            Cell(2,60,428,54,Dim);
            Label(14,78,"HOME",1,Text,-1);Label(418,78,d.HasHome?d.HomeName:"NONE",1,d.HasHome?White:Text,1);
            Tile(2,2,212,"BEARING",null,d.HasHome?Digits(Round(d.HomeBearingDeg)%360,3,0,false,true):"---".AsSpan(),d.HasHome?Green:Text);
            Tile(218,2,212,"DISTANCE","km",d.HasHome?(d.HomeKm<10?Digits(Round(d.HomeKm*10),1,1):Digits(Round(d.HomeKm))):"---".AsSpan(),d.HasHome?Green:Text);
        }

        // The live picture over the full width, the heading below it and the position as on the navigation page.
        static void TargetRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            float aspect=Math.Max(1,width)/(float)Math.Max(1,height);
            w=MathF.Min(420,278*aspect);h=w/aspect;x=(432-w)*.5f;y=514-h;
        }
        internal static RectInt TargetPixels(int width,int height,int across)
        {
            TargetRect(width,height,out float x,out float y,out float w,out float h);
            float s=across/432f;
            return new RectInt(Round(x*s),Round(y*s),Round(w*s),Round(h*s));
        }
        void Target(MfdData d)
        {
            TargetRect(d.CamW,d.CamH,out float x,out float y,out float w,out float h);
            Cell(x-4,y-4,w+8,h+8,Dim);
            for(int i=0;i<4;i++)
            {
                float u=(i&1)==0?x-3:x+w+3,v=i<2?y-3:y+h+3,du=(i&1)==0?18:-18,dv=i<2?18:-18;
                Line(u,v,u+du,v,2.4f,Green);Line(u,v,u,v+dv,2.4f,Green);
            }
            Cell(2,176,428,52,Dim);
            Heading(d.HeadingDeg,10,412,180,44);
            Position(d,d.GsKmh>2);
        }

        static readonly string[] EngineRows={"PWR","N1","EGT","TQ"};
        void Engines(MfdData d)
        {
            const float w=140,h=186,y=332;
            bool slow=d.RotorPct<95,fast=d.RotorPct>105,tail=d.TailPct<90;
            DialCell(2,y,w,h,"NR",slow?"LOW":fast?"HIGH":null,slow || fast?Amber:Green,d.RotorPct/110,Round(d.RotorPct),"ROTOR %",95/110f,105/110f);
            DialCell(146,y,w,h,"TQ",d.TorquePct>100?"HIGH":null,d.TorquePct>100?Red:Green,d.TorquePct/110,Round(d.TorquePct),"TORQUE %",0,100/110f);
            DialCell(290,y,w,h,"NTR",tail?"LOW":null,tail?Amber:Green,d.TailPct/110,Round(d.TailPct),"TAIL %",90/110f,105/110f);
            for(int k=0;k<4;k++)Label(216,268-k*42,EngineRows[k],0,Text);
            for(int i=0;i<2;i++)
            {
                var e=d.Engines[i];bool fitted=i<d.EngineCount,run=fitted && e.Ok;
                float x=i==0?2:246;
                Cell(x,124,184,204,run?Dim:Red);
                Label(x+12,302,i==0?"E1":"E2",1,run?Green:White,-1);
                if(!run)Label(x+172,302,"OUT",1,Red,1);
                Box(x,295,184,1.5f,Dim);
                for(int k=0;k<4;k++)
                {
                    float value=k==0?e.PowerPct:k==1?e.N1Pct:k==2?e.EgtC:e.TorquePct,full=k==2?1000:110,limit=k==2?850:100,v=268-k*42;
                    var tone=!run?Red:value>limit?Amber:Green;
                    if(fitted){Value(x+154,v,Round(value),1,tone,1);Label(x+158,v,k==2?"°C":"%",0,Text,-1);}
                    else Label(x+154,v,"---",1,Text,1);
                    Box(x+12,v-11,160,6,Fill1);
                    if(fitted)Box(x+12,v-11,160*Math.Clamp(value/full,0f,1f),6,tone);
                    Box(x+12+160*limit/full,v-14,2.4f,12,run?Line1:Dim);
                }
            }
            var tint=d.FuelLow?Amber:Fuel;
            Cell(2,2,428,118,d.FuelLow?Amber:Dim);
            Label(14,92,"FUEL",1,Text,-1);Value(388,89,Round(d.FuelKg),2,d.FuelLow?Amber:Green,1);Label(418,91,"kg",0,Text,1);
            if(d.FuelLow)Label(216,92,"LOW",1,Amber);
            int n=Math.Max(1,d.TankCount);float pitch=404f/n;
            for(int i=0;i<d.TankCount;i++)
            {
                float f=Math.Clamp(d.TankFraction[i],0f,1f),x=14+i*pitch,wide=pitch-8;
                Cell(x,28,wide,50,Line1);
                Box(x+3,31,wide-6,44*f,f<.15f?Amber:tint);
                Value(x+wide*.5f,10,i+1,5,Text);
            }
        }

        void Cargo(MfdData d)
        {
            bool shut=d.RampState=="closed",lost=d.RampState=="lost";
            var tone=lost?Red:shut?Green:Amber;
            // Hold from the side, tail to the right.
            Cell(2,346,232,172,shut?Dim:tone);
            Label(14,494,"RAMP",0,Text,-1);
            const float hx=142,hy=404,roof=74;
            Line(20,hy,hx,hy,2.6f,Line1);Line(20,hy+roof,hx+18,hy+roof,2f,Dim);Line(20,hy,20,hy+roof,2f,Dim);
            Disc(hx,hy,4,Line1);
            if(lost)Label(hx+44,hy+16,"LOST",1,Red);
            else
            {
                float a=(d.RampClosedInclinationDeg-d.RampOpenDeg*d.RampTravel)*Rad;
                Line(hx,hy,hx+74*MathF.Cos(a),hy+74*MathF.Sin(a),4.4f,tone);
            }
            Label(14,358,"TRAVEL",0,Text,-1);Value(142,358,Round(d.RampTravel*100),0,tone,1);Label(146,358,"%",0,Text,-1);
            // Tail doors from above, tail at the bottom.
            Cell(238,346,192,172,Dim);
            Label(250,494,"DOORS",0,Text,-1);
            const float px=334,py=446;
            Line(px-52,py,px-52,py+40,2.6f,Line1);Line(px+52,py,px+52,py+40,2.6f,Line1);
            for(int i=0;i<d.ClamCount;i++)
            {
                var leaf=d.Clam[i];bool left=leaf.Side=="L";
                float a=leaf.Travel*100*Rad,hinge=left?px-52:px+52,side=left?1:-1;
                var c=leaf.Lost?Red:leaf.Travel>.01f?Amber:Green;
                Disc(hinge,py,4,Line1);
                if(!leaf.Lost)Line(hinge,py,hinge+side*50*MathF.Cos(a),py-50*MathF.Abs(MathF.Sin(a)),4.4f,c);
                float u=left?250:418;
                Label(u,374,left?"LEFT":"RIGHT",0,Text,left?-1:1);
                if(leaf.Lost)Label(u,356,"LOST",0,Red,left?-1:1);
                else if(left){Value(u,356,Round(leaf.Travel*100),0,c,-1);Label(u+(leaf.Travel>=.995f?39:leaf.Travel>=.095f?27:15),356,"%",0,Text,-1);}
                else{Label(u,356,"%",0,Text,1);Value(u-14,356,Round(leaf.Travel*100),0,c,1);}
            }
            // Loads.
            Cell(2,176,428,166,Dim);
            int loaded=0;
            for(int i=0;i<d.StationCount;i++)if(d.Stations[i].Ammo>0)loaded++;
            Label(14,320,"LOADED",0,Text,-1);Value(98,320,loaded,0,Green,-1);Label(110,320,"/",0,Text,-1);Value(122,320,d.StationCount,0,Green,-1);
            if(d.ExitOccupied>0){Label(396,320,"EXIT OCCUPIED",0,Amber,1);Value(418,320,d.ExitOccupied,0,Amber,1);}
            else Label(418,320,"QTY",0,Text,1);
            Box(2,312,428,1.5f,Dim);
            for(int i=0;i<d.StationCount;i++)
            {
                var s=d.Stations[i];float v=290-i*21.5f;var c=s.Ammo>0?Green:Line1;
                Value(14,v,s.Number,0,Text,-1);Label(42,v,s.Label,0,c,-1);
                Value(418,v,s.Full,0,c,1);Label(s.Full>9?392:404,v,"/",0,Text,1);Value(s.Full>9?380:392,v,s.Ammo,0,c,1);
            }
            Tile(2,118,212,"HOOK",d.HookKg>1?"kg":null,d.HookKg>1?Digits(Round(d.HookKg)):(d.HookState??"---").AsSpan(),d.HookState==null?Text:Green);
            Tile(218,118,212,"GROSS","kg",Digits(Round(d.GrossKg)),Green);
            // Balance against the permitted band, nose to the right.
            float lo=d.CgMin,hi=d.CgMax,span=MathF.Max(.05f,hi-lo),pad=span*.5f,unit=404/(span+2*pad);
            bool within=d.CgY>=lo && d.CgY<=hi;var mark=within?Green:Red;
            float X(float v)=>14+(v-lo+pad)*unit;
            Cell(2,2,428,112,within?Dim:Red);
            Label(14,86,"CG",1,Text,-1);Label(216,86,within?"IN LIMITS":"OUT OF LIMITS",1,mark);
            Value(400,86,Round(d.CgY*100),1,mark,1,1,2,true);Label(418,86,"m",0,Text,1);
            Cell(14,36,404,22,Line1);Box(X(lo),39,X(hi)-X(lo),16,Fill1);Box(X(lo),32,2.4f,30,Line1);Box(X(hi)-2.4f,32,2.4f,30,Line1);
            float m=Math.Clamp(X(d.CgY),18,414);
            Span<float> arrow=stackalloc float[]{m,54,m-9,70,m+9,70};Fill(arrow,White);
            Box(m-1.6f,34,3.2f,26,White);
            Label(14,12,"AFT",0,Text,-1);Label(418,12,"FWD",0,Text,1);
        }
    }
}
