using System;
using UnityEngine;

namespace C17
{
    // The hold on the glass: load page, hold side window, the loadmaster's plan. Every item is drawn where it stands and as large as it is.
    internal sealed partial class InstrumentPanel
    {
        const float RampEnd=Hinge+RampLength;
        /// <summary>Hold from above. x, y = pixel of the middle line at the front wall, k = pixels per metre.
        /// across: nose to the left, right side up; else nose up.</summary>
        readonly struct Bay
        {
            readonly float x,y;internal readonly float k;internal readonly bool across;
            internal Bay(float x,float y,float k,bool across){this.x=x;this.y=y;this.k=k;this.across=across;}
            internal int X(float side,float s)=>Round(across?x+(s-FloorFrom)*k:x+side*k);
            internal int Y(float side,float s)=>Round(across?y+side*k:y-(s-FloorFrom)*k);
            /// <summary>Pixel box of a rectangle on the floor.</summary>
            internal void Box(float side,float s,float breadth,float length,out int px,out int py,out int w,out int h)
            {
                float a=Clamp(breadth,.2f,12)*.5f,b=Clamp(length,.2f,60)*.5f;
                px=X(side-a,s-b);py=across?Y(side-a,s):Y(side,s+b);
                w=Round(2*(across?b:a)*k);h=Round(2*(across?a:b)*k);
            }
        }

        static string RampWord(Readings r)=>r.holdFitted?r.rampState:"NONE";
        static Color32 RampTone(Readings r)=>!r.holdFitted?Dim:r.rampState=="LOST"?Fire:r.ramp>.02f?White:Green;
        static string DoorWord(Readings r)=>!r.holdFitted?"NONE":r.aftDoor>.98f?"OPEN":r.aftDoor>.02f?"MOVING":"SHUT";
        static string LoadWord(Readings r)=>r.load=='P'?"MISSILE PALLETS":r.load=='C'?"CARGO":"EMPTY";

        void Dashed(int x,int y,int w,int h,Color32 c)
        {
            for(int i=0;i<w;i+=12){int n=Math.Min(6,w-i);Box(x+i,y,n,2,c);Box(x+i,y+h-2,n,2,c);}
            for(int i=0;i<h;i+=12){int n=Math.Min(6,h-i);Box(x,y+i,2,n,c);Box(x+w-2,y+i,2,n,c);}
        }

        /// <summary>Floor, ramp and load. names: the name stands in the box when there is room.</summary>
        void Deck(Readings r,in Bay b,bool names)
        {
            // Floor with its four roller tracks, the ramp behind it.
            b.Box(0,(FloorFrom+Hinge)*.5f,2*HalfFloor,Hinge-FloorFrom,out int x,out int y,out int w,out int h);
            foreach(float side in Tracks)
            {
                if(b.across)Box(x,b.Y(side,FloorFrom),w,2,Well);else Box(b.X(side,FloorFrom),y,2,h,Well);
            }
            b.Box(0,Hinge+RampLength*.5f,2*HalfFloor-.2f,RampLength,out int rx,out int ry,out int rw,out int rh);
            var tone=RampTone(r);
            if(r.rampState=="LOST"){Dashed(rx,ry,rw,rh,Fire);Stroke(rx+6,ry+6,rx+rw-7,ry+rh-7,2,Fire);Stroke(rx+6,ry+rh-7,rx+rw-7,ry+6,2,Fire);}
            else
            {
                float open=Clamp(r.ramp,0,1);
                if(b.across)Box(rx,ry,Round(rw*open),rh,Well);else{int n=Round(rh*open);Box(rx,ry+rh-n,rw,n,Well);}
                Frame(rx,ry,rw,rh,2,tone);
                // Chevrons point the way out when the ramp is open.
                if(r.ramp>.02f)for(int i=0;i<3;i++)
                {
                    float s=Hinge+1.7f+i*1.5f;
                    Stroke(b.X(-.8f,s),b.Y(-.8f,s),b.X(0,s+.8f),b.Y(0,s+.8f),2.4f,White);Stroke(b.X(0,s+.8f),b.Y(0,s+.8f),b.X(.8f,s),b.Y(.8f,s),2.4f,White);
                }
            }
            Frame(x,y,w,h,3,Text);
            for(int i=0;i<Math.Min(r.itemCount,r.items.Length);i++)
            {
                ref var it=ref r.items[i];
                b.Box(it.x,it.station,it.width,it.length,out x,out y,out w,out h);
                x++;y++;w-=2;h-=2;
                if(it.gone){Dashed(x,y,w,h,Rim);continue;}
                bool next=i==r.nextItem;
                var c=next?White:Green;
                Box(x,y,w,h,Ink);
                Inside(it.kind,b,it,Edge);
                Frame(x,y,w,h,next?3:2,c);
                int least=Math.Min(w,h),cut=least>=36?2:least>=26?1:0;
                if(least<20)continue;
                int cx=x+w/2,cy=y+h/2,tw=(i>8?2:1)*(cut==2?18:cut==1?16:13);
                bool named=names && w>150 && h>58;
                if(named)
                {
                    int free=Math.Min(w-12,Measure(it.name.AsSpan(),1));
                    Box(cx-free/2-4,cy-27,free+8,29,Ink);Fit(cx,cy-24,it.name,1,c,w-12,0);cy+=16;
                }
                Box(cx-tw/2-4,cy-caps[cut]/2-3,tw+8,caps[cut]+6,Ink);
                Value(cx,cy-caps[cut]/2,i+1,cut,c);
            }
            if(r.itemCount<=0)
            {
                int cx=b.X(0,(FloorFrom+Hinge)*.5f),cy=b.Y(0,(FloorFrom+Hinge)*.5f);
                Box(cx-52,cy-20,104,40,Ink);Label(cx,cy-13,"EMPTY",2,Dim);
            }
        }
        static readonly float[] Tracks={-1.9f,-.55f,.55f,1.9f};
        /// <summary>What marks the kind of load: axles and cab of a vehicle, cross of a container, missiles on a pallet.</summary>
        void Inside(char kind,in Bay b,in Readings.Item it,Color32 c)
        {
            float a=Clamp(it.width,.2f,12)*.5f-.12f,l=Clamp(it.length,.2f,60)*.5f-.12f,x=it.x,s=it.station;
            if(kind=='V')
            {
                float cab=s-l*.45f;
                Stroke(b.X(x-a,cab),b.Y(x-a,cab),b.X(x+a,cab),b.Y(x+a,cab),2,c);
                for(int i=-1;i<=1;i+=2)
                    for(int e=-1;e<=1;e+=2)
                    {
                        float t=s+e*l*.62f,o=x+i*(a-.16f);
                        Stroke(b.X(o,t-.45f),b.Y(o,t-.45f),b.X(o,t+.45f),b.Y(o,t+.45f),5,c);
                    }
            }
            else if(kind=='P')
                for(int i=-1;i<=1;i++)
                {
                    float o=x+i*a*.62f;
                    Stroke(b.X(o,s-l*.6f),b.Y(o,s-l*.6f),b.X(o,s+l*.85f),b.Y(o,s+l*.85f),3,c);
                    Stroke(b.X(o-.12f,s+l*.7f),b.Y(o-.12f,s+l*.7f),b.X(o+.12f,s+l*.7f),b.Y(o+.12f,s+l*.7f),2,c);
                }
            else
            {
                Stroke(b.X(x-a,s-l),b.Y(x-a,s-l),b.X(x+a,s+l),b.Y(x+a,s+l),2,c);Stroke(b.X(x-a,s+l),b.Y(x-a,s+l),b.X(x+a,s-l),b.Y(x+a,s-l),2,c);
            }
        }
        /// <summary>Allowed range of the centre of gravity of the whole aircraft beside the floor, with the pointer where it is now.</summary>
        void CgBand(Readings r,in Bay b,int gap)
        {
            bool ok=r.cgS>=r.cgForeS && r.cgS<=r.cgAftS;
            var c=ok?White:Fire;
            float lo=FloorFrom,hi=Hinge,f=Clamp(r.cgForeS,lo,hi),a=Clamp(r.cgAftS,lo,hi),at=Clamp(r.cgS,lo,hi);
            if(b.across)
            {
                int y=b.Y(-HalfFloor,lo)-gap;
                Box(b.X(0,lo),y,b.X(0,hi)-b.X(0,lo),3,Rim);Box(b.X(0,f),y-4,Math.Max(3,b.X(0,a)-b.X(0,f)),11,Green);
                Arrow(b.X(0,at),y+7,0,11,22,c);Label(b.X(0,at),y-46,"CG",2,c);
            }
            else
            {
                int x=b.X(-HalfFloor,lo)-gap;
                Box(x,b.Y(0,hi),3,b.Y(0,lo)-b.Y(0,hi),Rim);Box(x-4,b.Y(0,a),11,Math.Max(3,b.Y(0,f)-b.Y(0,a)),Green);
                Arrow(x+9,b.Y(0,at),90,10,20,c);Label(x-3,b.Y(0,a)-34,"CG",1,c);
            }
        }

        /// <summary>"7/12", right end at x.</summary>
        void Count(int x,int y,int some,int all,int size,Color32 color)
        {
            int step=letters[Index('0',size)].advance+1,n=all>99?3:all>9?2:1;
            Value(x,y,Math.Min(all,999),size,Dim,1);Label(x-n*step,y,"/",size,Dim,1);Value(x-(n+1)*step,y,Math.Min(some,999),size,color,1);
        }
        /// <summary>The load by kinds: how many are left, name, tonnes of one. The kind that leaves next is white.</summary>
        void LoadList(Readings r,int x,int y,int w,int rows,int step)
        {
            int n=Math.Min(r.itemCount,r.items.Length),row=0,kinds=0;
            bool First(int i){for(int j=0;j<i;j++)if(r.items[j].name==r.items[i].name)return false;return true;}
            // One size of type for the whole list.
            int cut=2;
            for(int i=0;i<n;i++)if(First(i)){kinds++;if(Measure(r.items[i].name.AsSpan(),2)>w-130)cut=1;}
            for(int i=0;i<n;i++)
            {
                if(!First(i))continue;
                if(row==rows-1 && kinds>rows){Value(x+34,y-row*step,kinds-row,2,Dim,1);Label(x+48,y-row*step,"MORE KINDS",2,Dim,-1);return;}
                int left=0;bool next=false;
                for(int j=i;j<n;j++)if(r.items[j].name==r.items[i].name && !r.items[j].gone){left++;next|=j==r.nextItem;}
                var c=left==0?Dim:next?White:Green;
                int v=y-row*step;
                Value(x+34,v,left,2,c,1);
                Fit(x+48,v+(cut<2?1:0),r.items[i].name,cut,c,w-130,-1,cut);
                ValueFit(x+w,v,Round(r.items[i].mass*.01f),2,left==0?Dim:Text,74,1,2,1);
                row++;
            }
        }
        /// <summary>Tail from the left with the ramp and the aft door as they stand now. x = pixel of station from, y = ground.</summary>
        void RampSide(Readings r,int x,int y,float k,float from,int until)
        {
            float X(float s)=>x+(s-from)*k;
            float Y(float h)=>y+h*k;
            var tail=TailSide[0].xy;int half=tail.Length/4;
            // Skin above the hold and behind the door; the opening between them is the door's own.
            for(int i=1;i<half;i++)Stroke(X(tail[2*i-2]),Y(tail[2*i-1]),X(tail[2*i]),Y(tail[2*i+1]),2,Text);
            for(int i=half;i<2*half-1;i++)if(tail[2*i+2]>=DoorS-.5f)Stroke(X(tail[2*i]),Y(tail[2*i+1]),X(tail[2*i+2]),Y(tail[2*i+3]),2,Text);
            float top=tail[1],keel=tail[tail.Length-1];
            Stroke(X(from),Y(top),X(tail[0]),Y(top),2,Text);Stroke(X(from),Y(keel),X(Hinge),Y(keel),2,Text);
            Stroke(X(from),Y(FloorHeight),X(Hinge),Y(FloorHeight),3,Green);Stroke(X(Hinge),Y(keel),X(Hinge),Y(FloorHeight),2,Text);
            // Ground on the wheels.
            if(r.agl<8)for(int g=x;g<until-8;g+=22)Box(g,y-2,12,2,Dim);
            var c=RampTone(r);
            if(r.rampState!="LOST")
            {
                // Level with the floor in the air, down to the ground on the wheels.
                float a=(RampShut-(RampShut+(r.agl<5?RampGround:0))*Clamp(r.ramp,0,1))*Rad;
                float ex=X(Hinge+RampLength*MathF.Cos(a)),ey=Y(FloorHeight+RampLength*MathF.Sin(a));
                Stroke(X(Hinge),Y(FloorHeight),ex,ey,5,c);Disc(X(Hinge),Y(FloorHeight),5,c);
            }
            else Label(Round(X(Hinge+3)),Round(Y(FloorHeight))-10,"X",2,Fire);
            float d=Clamp(r.aftDoor,0,1);
            var door=r.aftDoor>.02f?White:Green;
            Stroke(X(DoorS),Y(DoorH),X(DoorShutS+(DoorOpenS-DoorShutS)*d),Y(DoorShutH+(DoorOpenH-DoorShutH)*d),5,door);Disc(X(DoorS),Y(DoorH),5,door);
        }

        /// <summary>What the crew has to know about the release, in one box: allowed, now, in so many seconds, or why not.</summary>
        void Cue(Readings r,int x,int y,int w,int h,int size)
        {
            // level: 0 nothing to do, 1 allowed, 2 refused, 3 now
            string text;int level;bool clock=false;
            if(!r.holdFitted || r.itemsLeft<=0){text=r.itemCount>0?"HOLD EMPTY":"NO LOAD";level=0;}
            else if(r.refusal!=null){text=r.refusal;level=r.holdSelected?2:0;}
            else if(r.load=='P')
            {
                bool far=r.dropRange>r.reachMax,near=r.dropRange<r.reachMin;
                text=r.dropKind!=1?"NO TARGET":far?"OUT OF RANGE":near?"TOO CLOSE":"IN RANGE";level=r.dropKind!=1||far||near?1:3;
            }
            // Pallets bring the ramp down themselves. With cargo the first pull only opens it, the next one lets a load go.
            else if(r.rampState!="OPEN" && (r.parked || r.dropKind==0 || r.releaseIn>-3 && r.releaseIn<30)){text=r.rampState=="OPENING"?"RAMP OPENING":"OPEN RAMP";level=1;}
            else if(r.parked){text="CLEAR TO UNLOAD";level=1;}
            else if(r.dropKind==0){text="CLEAR TO DROP";level=1;}
            else if(r.OnPoint){text="RELEASE NOW";level=3;}
            else if(!(r.along>0)){text="PASSED";level=1;}
            else if(MathF.Abs(r.across)>MathF.Max(400,r.along)){text="OFF TRACK";level=1;}
            else{text="RELEASE IN";level=1;clock=r.releaseIn<3600;}
            var c=level==3?Green:level==2?Amber:level==1?White:Dim;
            if(level==3)Box(x,y,w,h,c);else Frame(x,y,w,h,level==0?2:3,level==0?Rim:c);
            var ink=level==3?Ink:c;
            int side=clock?5*(letters[Index('0',size)].advance+1)+26:0;
            while(size>0 && Measure(text.AsSpan(),size)>w-20-side)size--;
            int v=y+(h-caps[size])/2;
            if(clock && w<300){Label(x+w/2,y+h-34,text,2,ink);Clock(x+w/2+2*(letters[Index('0',4)].advance+1),y+8,r.releaseIn,4,ink);}
            else if(!clock)Fit(x+w/2,v,text,size,ink,w-16,0);
            else{Label(x+14,v,text,size,ink,-1);Clock(x+w-14,v,r.releaseIn,size,ink);}
        }

        /// <summary>Load page: hold plan with the centre of gravity, masses, the load by kinds, ramp and door.</summary>
        internal void Cargo(Readings r)
        {
            var b=new Bay(126,892,23f,false);
            Deck(r,b,false);CgBand(r,b,24);
            const int X=232,W=476;
            Label(X,872,LoadWord(r),2,Text,-1);Label(X+W,874,"T",1,Dim,1);
            ValueFit(X+W,816,Round(r.cargo*.01f),6,r.cargo>r.cargoLimit?Fire:Green,240,1,2,1);
            Label(X,826,"LEFT",2,Text,-1);Count(X+206,820,r.itemsLeft,r.itemCount,4,r.itemsLeft>0?Green:Dim);
            Meter(X,788,W,16,r.cargoLimit>0?r.cargo/r.cargoLimit:0,r.cargo>r.cargoLimit?Fire:Green);
            for(int j=1;j<10;j++)Box(X+j*W/10,788,3,16,Ink);
            Line(X,744,W,"LIMIT",Round(r.cargoLimit*.01f),1,"T",3,Green);
            Line(X,702,W,"GROSS",Round(r.mass*.01f),1,"T",3,r.mass>MaxMass?Fire:Green);
            Line(X,660,W,"MARGIN",Round((MaxMass-r.mass)*.01f),1,"T",3,r.mass>MaxMass?Fire:Green);
            Rule(X,646,W);
            Label(X,608,"ON BOARD",1,Dim,-1);Label(X+W,608,"T EACH",1,Dim,1);
            if(r.itemCount>0)LoadList(r,X,570,W,5,37);else Label(X,570,"NOTHING LOADED",2,Dim,-1);
            Rule(X,406,W);
            Line(X,364,220,"RAMP",RampWord(r),2,RampTone(r));
            Line(X+246,364,230,"DOOR",DoorWord(r),2,r.aftDoor>.02f?White:Green);
            bool can=r.holdFitted && r.rampState!="LOST";
            Key(X,262,220,84,"RAMP",r.rampState=="OPEN"||r.rampState=="OPENING"?"SHUT IT":"OPEN IT",can?0:-1,Touch.Ramp);
            Cue(r,X+236,262,240,84,3);
            Balance(r,24,76,672,166);
            Head("LOAD",r);
            Tabs(TallTabs,4,Touch.Pfd);
        }

        /// <summary>HOLD side window: the same plan, what leaves next, state of ramp, door and release.</summary>
        internal void HoldStrip(Readings r)
        {
            var b=new Bay(114,892,22.6f,false);
            Deck(r,b,false);CgBand(r,b,24);
            const int X=200,W=348;
            Label(X,868,"ON BOARD",2,Text,-1);Count(X+W,852,r.itemsLeft,r.itemCount,5,r.itemsLeft>0?Green:Dim);
            Line(X,800,W,"MASS",Round(r.cargo*.01f),1,"T",4,r.cargo>r.cargoLimit?Fire:Green);
            Rule(X,786,W);
            Label(X,746,"NEXT",2,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)
            {
                ref var it=ref r.items[r.nextItem];
                Value(X+W,744,r.nextItem+1,3,White,1);Fit(X,706,it.name,2,White,W);
            }
            else Label(X+W,744,"---",3,Dim,1);
            Rule(X,690,W);
            Line(X,646,W,"RAMP",RampWord(r),3,RampTone(r));
            Line(X,602,W,"DOOR",DoorWord(r),3,r.aftDoor>.02f?White:Green);
            Line(X,558,W,"HOLD",r.holdSelected?"ARMED":"SAFE",3,r.holdSelected?White:Green);
            Rule(X,544,W);
            if(r.itemCount>0)LoadList(r,X,504,W,6,36);else Label(X,504,"NOTHING LOADED",2,Dim,-1);
            Rule(12,274,Width-20);
            Cue(r,14,206,Width-28,54,4);
            Label(20,160,"FALL",2,Text,-1);
            bool any=r.itemsLeft>0 && !r.parked && r.load!='P';
            if(any){ValueFit(270,156,Round(r.fallTime*10),3,Green,84,1,2,1);Label(278,160,"S",2,Dim,-1);}else Label(270,156,"---",3,Dim,1);
            Label(312,160,"THROW",2,Text,-1);
            if(any){ValueFit(520,156,Round(Height_(r,r.throwRange)),3,Green,106,1);Label(542,160,r.imperial?"F":"M",2,Dim,1);}else Label(542,156,"---",3,Dim,1);
            Line(20,112,250,"BELOW",Round(Height_(r,r.agl)),0,HeightUnit(r),3,r.holdSelected&&!r.parked&&r.agl<r.dropLow?Amber:Green);
            Line(312,112,230,"SPEED",Round(r.speed*Knots),0,"KT",3,r.holdSelected&&r.speed>r.dropFast?Amber:Green);
            Head("HOLD",r);
            Tabs(WideTabs,2,Touch.Cam);
        }

        /// <summary>Left screen of the loadmaster: the hold across the page, ramp, door and release below. Nothing to press.</summary>
        internal void LoadPlan(Readings r)
        {
            var b=new Bay(28,412,31f,true);
            Deck(r,b,true);CgBand(r,b,20);
            Label(b.X(0,Hinge+RampLength*.5f),b.Y(-HalfFloor,Hinge)-66,"RAMP",2,RampTone(r));
            Label(28,b.Y(-HalfFloor,Hinge)-66,"FWD",2,Dim,-1);
            Rule(8,252,Width-16);
            // Three columns: what is on board, what goes next, doors.
            Label(20,212,LoadWord(r),2,Text,-1);
            Count(280,152,r.itemsLeft,r.itemCount,5,r.itemsLeft>0?Green:Dim);Label(20,158,"LEFT",2,Text,-1);
            Line(20,98,260,"MASS",Round(r.cargo*.01f),1,"T",3,r.cargo>r.cargoLimit?Fire:Green);
            Box(298,92,2,150,Rim);
            Label(316,212,"NEXT",2,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)
            {
                ref var it=ref r.items[r.nextItem];
                Value(592,210,r.nextItem+1,3,White,1);Fit(316,164,it.name,3,White,276);
                Line(316,98,276,"MASS",Round(it.mass*.01f),1,"T",3,Green);
            }
            else Label(592,210,"---",3,Dim,1);
            Box(610,92,2,150,Rim);
            Line(628,210,252,"RAMP",RampWord(r),3,RampTone(r));Meter(628,194,252,8,r.ramp,White);
            Line(628,146,252,"DOOR",DoorWord(r),3,r.aftDoor>.02f?White:Green);Meter(628,130,252,8,r.aftDoor,White);
            Line(628,90,252,"HOLD",r.holdSelected?"ARMED":"SAFE",3,r.holdSelected?White:Green);
            Cue(r,16,14,Width-32,64,5);
            Head("HOLD",r);
        }
    }
}
