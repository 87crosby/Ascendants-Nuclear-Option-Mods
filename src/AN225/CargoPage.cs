using System;
using UnityEngine;

namespace AN225
{
    // The hold on the glass: load page, hold side window, the loadmaster's plan. The whole length from the lifting nose to the end of the ramp
    // is drawn to scale, every item where it stands and as large as it is.
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Hold from above. x, y = pixel of the middle line at the nose tip (station 0), k = pixels per metre.
        /// across: nose to the left, right side up; else nose up.</summary>
        readonly struct Bay
        {
            readonly float x,y;internal readonly float k;internal readonly bool across;
            internal Bay(float x,float y,float k,bool across){this.x=x;this.y=y;this.k=k;this.across=across;}
            internal int X(float side,float s)=>Round(across?x+s*k:x+side*k);
            internal int Y(float side,float s)=>Round(across?y+side*k:y-s*k);
            /// <summary>Pixel box of a rectangle on the floor.</summary>
            internal void Box(float side,float s,float breadth,float length,out int px,out int py,out int w,out int h)
            {
                float a=Clamp(breadth,.2f,12)*.5f,b=Clamp(length,.2f,90)*.5f;
                px=X(side-a,s-b);py=across?Y(side-a,s):Y(side,s+b);
                w=Round(2*(across?b:a)*k);h=Round(2*(across?a:b)*k);
            }
        }

        static string RampWord(Readings r)=>r.holdFitted?r.rampState:"NONE";
        static Color32 RampTone(Readings r)=>!r.holdFitted?Dim:r.rampState=="LOST"?Fire:r.ramp>.02f?White:Green;
        static string DoorWord(Readings r)=>!r.holdFitted?"NONE":r.aftDoor>.98f?"OPEN":r.aftDoor>.02f?"MOVING":"SHUT";
        static string LoadWord(Readings r)=>r.load=='P'?"MISSILE PALLETS":r.load=='C'?"CARGO":"EMPTY";
        static bool NoseMoving(Readings r)=>r.noseState=="OPENING"||r.noseState=="CLOSING";
        static string NoseWord(Readings r)=>NoseMoving(r)?"MOVING":r.noseState;
        /// <summary>Red when it is gone or not locked while the aircraft rolls or flies.</summary>
        static Color32 NoseTone(Readings r)=>r.noseState=="LOST"||r.noseState!="LOCKED"&&r.moving?Fire:r.noseState=="LOCKED"?Green:White;
        static string FrontWord(Readings r)=>r.noseState=="LOST"?"LOST":r.noseRamp>.98f?"DOWN":r.noseRamp>.02f?"MOVING":"FOLDED";
        static Color32 FrontTone(Readings r)=>r.noseState=="LOST"?Fire:r.noseRamp>.02f?White:Green;
        /// <summary>The crew switch of the nose does something now.</summary>
        static bool NoseFree(Readings r)=>r.noseRefusal==null && r.noseState!="LOST";
        static bool NoseShuts(Readings r)=>r.noseState=="OPEN"||r.noseState=="OPENING";

        void Dashed(int x,int y,int w,int h,Color32 c)
        {
            for(int i=0;i<w;i+=12){int n=Math.Min(6,w-i);Box(x+i,y,n,2,c);Box(x+i,y+h-2,n,2,c);}
            for(int i=0;i<h;i+=12){int n=Math.Min(6,h-i);Box(x,y+i,2,n,c);Box(x+w-2,y+i,2,n,c);}
        }
        void Chevrons(in Bay b,float s,float step,int n)
        {
            float d=step>0?.8f:-.8f;
            for(int i=0;i<n;i++,s+=step){Stroke(b.X(-.9f,s),b.Y(-.9f,s),b.X(0,s+d),b.Y(0,s+d),2.4f,White);Stroke(b.X(0,s+d),b.Y(0,s+d),b.X(.9f,s),b.Y(.9f,s),2.4f,White);}
        }

        /// <summary>Lifting nose, front ramp, floor, load and rear ramp.</summary>
        void Deck(Readings r,in Bay b)
        {
            int x,y,w,h;
            // Nose from above. When it is up only its outline is left, and the front ramp lies in its place.
            var nose=Plan[0].xy;var tone=NoseTone(r);bool up=r.nose>.02f,lost=r.noseState=="LOST";
            for(int side=-1;side<=1;side+=2)
            {
                for(int i=1;i<nose.Length/2-2;i++)
                {
                    if((up||lost) && i%2==0 || up && !lost && nose[2*i]<HalfFront && r.noseRamp>.6f)continue;
                    Stroke(b.X(side*nose[2*i],nose[2*i+1]),b.Y(side*nose[2*i],nose[2*i+1]),b.X(side*nose[2*i+2],nose[2*i+3]),b.Y(side*nose[2*i+2],nose[2*i+3]),2,tone.g==234?Text:tone);
                }
                Stroke(b.X(side*3.75f,8.3f),b.Y(side*3.75f,8.3f),b.X(side*HalfFloor,FloorFrom),b.Y(side*HalfFloor,FloorFrom),2,Text);
            }
            if(r.noseRamp>.02f && !lost)
            {
                float out_=FrontLength*Clamp(r.noseRamp,0,1);
                b.Box(0,FrontS-out_*.5f,2*HalfFront,out_,out x,out y,out w,out h);Box(x,y,w,h,Well);Frame(x,y,w,h,2,White);
                if(r.noseRamp>.85f)Chevrons(b,FrontS-1.6f,-1.8f,3);
            }
            b.Box(0,(FloorFrom+Hinge)*.5f,2*HalfFloor,Hinge-FloorFrom,out x,out y,out w,out h);
            foreach(float side in Tracks)
            {
                if(b.across)Box(x,b.Y(side,FloorFrom),w,2,Well);else Box(b.X(side,FloorFrom),y,2,h,Well);
            }
            b.Box(0,Hinge+RampLength*.5f,2*HalfRamp-.2f,RampLength,out int rx,out int ry,out int rw,out int rh);
            tone=RampTone(r);
            if(r.rampState=="LOST"){Dashed(rx,ry,rw,rh,Fire);Stroke(rx+6,ry+6,rx+rw-7,ry+rh-7,2,Fire);Stroke(rx+6,ry+rh-7,rx+rw-7,ry+6,2,Fire);}
            else
            {
                float open=Clamp(r.ramp,0,1);
                if(b.across)Box(rx,ry,Round(rw*open),rh,Well);else{int n=Round(rh*open);Box(rx,ry+rh-n,rw,n,Well);}
                Frame(rx,ry,rw,rh,2,tone);
                if(r.ramp>.02f)Chevrons(b,Hinge+2.1f,1.9f,3);           // they point the way out
            }
            Frame(x,y,w,h,3,Text);
            for(int i=0;i<Math.Min(r.itemCount,r.items.Length);i++)Load(r,b,i);
            if(r.itemCount<=0)
            {
                int cx=b.X(0,(FloorFrom+Hinge)*.5f),cy=b.Y(0,(FloorFrom+Hinge)*.5f);
                Box(cx-34,cy-18,68,36,Ink);Label(cx,cy-13,"NONE",1,Dim);
            }
        }
        /// <summary>One item. Its number stands in the box, or beside it on the free floor when the box is too small.</summary>
        void Load(Readings r,in Bay b,int i)
        {
            ref var it=ref r.items[i];
            b.Box(it.x,it.station,it.width,it.length,out int x,out int y,out int w,out int h);
            x++;y++;w-=2;h-=2;
            if(it.gone){Dashed(x,y,w,h,Rim);return;}
            bool next=i==r.nextItem;
            var c=next?White:Green;
            int Wide(int cut)=>(i>8?2:1)*(letters[Index('0',cut)].advance+1)-1;
            int size=2;while(size>=0 && (Wide(size)>w-8 || caps[size]>h-6))size--;
            Box(x,y,w,h,Ink);
            if(size<0 || Math.Min(w,h)>44)Inside(it.kind,b,it,size<0&&next?White:Edge);
            int cx=x+w/2,cy=y+h/2;
            if(size>=0)Box(cx-Wide(size)/2-2,cy-caps[size]/2-2,Wide(size)+4,caps[size]+4,Ink);
            Frame(x,y,w,h,next?3:2,c);
            if(size>=0)
            {
                Value(cx,cy-caps[size]/2,i+1,size,c);
                return;
            }
            // Beside it: towards the wall that is nearer to the item, or to the right.
            bool plus=it.x>-.3f;
            if(b.across)
            {
                int room=plus?b.Y(HalfFloor,it.station)-y-h:y-b.Y(-HalfFloor,it.station),pitch=Wide(0)+2;
                if(room>caps[0]+3 && w+2>=pitch)Value(cx,plus?y+h+3:y-3-caps[0],i+1,0,c);
            }
            else
            {
                int room=plus?b.X(HalfFloor,it.station)-x-w:x-b.X(-HalfFloor,it.station),cut=room>Wide(1)+6 && h>=caps[1]?1:0;
                if(room>Wide(cut)+4 && h+2>=caps[cut])Value(plus?x+w+3:x-3,cy-caps[cut]/2,i+1,cut,c,plus?-1:1);
            }
        }
        static readonly float[] Tracks={-2.3f,-.8f,.8f,2.3f};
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
                        float t=s+e*l*.62f,o=x+i*(a-.2f);
                        Stroke(b.X(o,t-.5f),b.Y(o,t-.5f),b.X(o,t+.5f),b.Y(o,t+.5f),3,c);
                    }
            }
            else if(kind=='P')
                for(int i=-1;i<=1;i++)
                {
                    float o=x+i*a*.6f;
                    Stroke(b.X(o,s-l*.6f),b.Y(o,s-l*.6f),b.X(o,s+l*.7f),b.Y(o,s+l*.7f),2.4f,c);
                }
            else
            {
                Stroke(b.X(x-a,s-l),b.Y(x-a,s-l),b.X(x+a,s+l),b.Y(x+a,s+l),1.6f,c);Stroke(b.X(x-a,s+l),b.Y(x-a,s+l),b.X(x+a,s-l),b.Y(x+a,s-l),1.6f,c);
            }
        }
        /// <summary>Beside the floor: stations every ten metres, and the allowed range of the centre of gravity of the whole aircraft with the
        /// pointer where it is now.</summary>
        void Scale(Readings r,in Bay b)
        {
            bool ok=r.cgS>=r.cgForeS && r.cgS<=r.cgAftS;
            var c=ok?White:Fire;
            float lo=FloorFrom,hi=Hinge,f=Clamp(r.cgForeS,lo,hi),a=Clamp(r.cgAftS,lo,hi),at=Clamp(r.cgS,lo,hi);
            if(b.across)
            {
                int y=b.Y(-HalfFloor,lo)-8,z=b.Y(HalfFloor,lo)+8;
                for(int s=5;s<=65;s+=5){bool ten=s%10==0;Box(b.X(0,s)-1,y-(ten?9:5),2,ten?9:5,Dim);if(ten)Value(b.X(0,s),y-34,s,1,Dim);}
                Box(b.X(0,lo),z+3,b.X(0,hi)-b.X(0,lo),3,Rim);Box(b.X(0,f),z,Math.Max(3,b.X(0,a)-b.X(0,f)),9,Green);
                Arrow(b.X(0,at),z+10,180,10,18,c);Label(b.X(0,at)+16,z+9,"CG",1,c,-1);
            }
            else
            {
                int x=b.X(-HalfFloor,lo)-6,z=b.X(HalfFloor,lo)+9;
                for(int s=5;s<=60;s+=5){bool ten=s%10==0;Box(x-(ten?9:5),b.Y(0,s)-1,ten?9:5,2,Dim);if(ten)Value(x-13,b.Y(0,s)-11,s,1,Dim,1);}
                Box(z+3,b.Y(0,hi),3,b.Y(0,lo)-b.Y(0,hi),Rim);Box(z,b.Y(0,a),9,Math.Max(3,b.Y(0,f)-b.Y(0,a)),Green);
                Arrow(z+10,b.Y(0,at),270,10,18,c);Label(z+30,b.Y(0,at)-11,"CG",1,c,-1);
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
            // One size of type for the whole list. A narrow list leaves the tonnes out: names say more.
            int cut=2;bool tonnes=w>400;int room=w-(tonnes?130:48);
            for(int i=0;i<n;i++)if(First(i)){kinds++;if(Measure(r.items[i].name.AsSpan(),2)>room)cut=1;}
            for(int i=0;i<n;i++)
            {
                if(!First(i))continue;
                if(row==rows-1 && kinds>rows){Value(x+34,y-row*step,kinds-row,2,Dim,1);Label(x+48,y-row*step,"MORE KINDS",2,Dim,-1);return;}
                int left=0;bool next=false;
                for(int j=i;j<n;j++)if(r.items[j].name==r.items[i].name && !r.items[j].gone){left++;next|=j==r.nextItem;}
                var c=left==0?Dim:next?White:Green;
                int v=y-row*step;
                Value(x+34,v,left,2,c,1);
                Fit(x+48,v+(cut<2?1:0),r.items[i].name,cut,c,room,-1,cut);
                if(tonnes)ValueFit(x+w,v,Round(r.items[i].mass*.01f),2,left==0?Dim:Text,74,1,2,1);
                row++;
            }
        }

        /// <summary>Points of an open line, station and height, as far as they lie between two stations.</summary>
        void Contour(float[] a,float x,float y,float k,float from,float to,float weight,Color32 c)
        {
            for(int i=2;i<a.Length;i+=2)
            {
                float s=a[i-2],z=a[i-1],t=a[i],q=a[i+1];
                if(t<=from || s>=to || t<=s)continue;
                float d=(q-z)/(t-s);
                if(s<from){z+=d*(from-s);s=from;}
                if(t>to){q=z+d*(to-s);t=to;}
                Stroke(x+(s-from)*k,y+z*k,x+(t-from)*k,y+q*k,weight,c);
            }
        }
        /// <summary>Body from the left with nose, ramps and doors as they stand now and the load as bars on the floor. x = pixel of station from,
        /// y = ground, k = pixels per metre.</summary>
        void Profile(Readings r,int x,int y,float k,float from,float to)
        {
            float X(float s)=>x+(s-from)*k;
            float Y(float h)=>y+h*k;
            Contour(Crown,x,y,k,from,to,2,Text);Contour(Belly,x,y,k,from,r.rampState=="LOST"||r.ramp>.02f?Hinge:to,2,Text);Contour(Cone,x,y,k,from,to,2,Text);
            // Ground and wheels.
            bool ground=r.agl<8;
            if(ground)for(int g=x;g<X(to)-6;g+=22)Box(g,y-2,12,2,Dim);
            if(r.gear!="UP")
            {
                var tyre=GearTone(r);
                if(NoseAxle>from)Arc(X(NoseAxle),Y(NoseTyre),NoseTyre*k-1,0,360,2,tyre);
                for(int i=0;i<7;i++)if(AxleS+i*AxleStep>from)Arc(X(AxleS+i*AxleStep),Y(Tyre),Tyre*k-1,0,360,2,tyre);
            }
            // The frame that the lifting nose shuts against.
            if(from<1 && (r.nose>.02f || r.noseState=="LOST"))
                for(int i=NoseJoint;i<NoseJoint+10;i++)Stroke(X(Visor[2*i]),Y(Visor[2*i+1]),X(Visor[2*i+2]),Y(Visor[2*i+3]),2,Text);
            float a=MathF.Max(from,FloorFrom);
            Stroke(X(a),Y(FloorHeight),X(Hinge),Y(FloorHeight),3,Green);
            for(int i=0;i<Math.Min(r.itemCount,r.items.Length);i++)
            {
                ref var it=ref r.items[i];
                float half=Clamp(it.length,.2f,60)*.5f-.08f,s0=MathF.Max(from,it.station-half),s1=MathF.Min(to,it.station+half);
                if(!it.gone && s1>s0)Box(Round(X(s0)),Round(Y(FloorHeight))+4,Math.Max(2,Round((s1-s0)*k)),Math.Max(5,Round(.6f*k)),i==r.nextItem?White:Edge);
            }
            if(from<1)Lifting(r,x-from*k,y,k);
            // Ramp: level with the floor in the air, down to the ground on the wheels.
            var c=RampTone(r);
            if(r.rampState!="LOST")
            {
                float t=(RampShut-(RampShut+(r.agl<5?RampGround:0))*Clamp(r.ramp,0,1))*Rad;
                Stroke(X(Hinge),Y(FloorHeight),X(Hinge+RampLength*MathF.Cos(t)),Y(FloorHeight+RampLength*MathF.Sin(t)),5,c);Disc(X(Hinge),Y(FloorHeight),4,c);
            }
            else Label(Round(X(Hinge+3)),Round(Y(FloorHeight))-10,"X",2,Fire);
            // Clamshell doors: hinged on their upper edge, the free edge swings out and up. Pressure door: from the ramp end up under the roof.
            float d=Clamp(r.aftDoor,0,1);
            var door=r.aftDoor>.02f?White:Green;
            float fold=MathF.Cos(ClamTurn*d*Rad);
            float Edge_(float s)=>ClamH0+(ClamH1-ClamH0)*(s-ClamS0)/(ClamS1-ClamS0);
            if(ClamS0>=from && ClamS1<=to)
            {
                float px=0,py=0;
                for(int i=0;i<Clam.Length;i+=2)
                {
                    float s=Clam[i],top=Edge_(s),low=top-(top-Clam[i+1])*fold,u=X(s),v=Y(low);
                    if(i>0)Stroke(px,py,u,v,2.4f,door);else Stroke(u,Y(top),u,v,2,door);
                    if(i==Clam.Length-2)Stroke(u,Y(top),u,v,2,door);
                    px=u;py=v;
                }
                Stroke(X(Clam[0]),Y(Edge_(Clam[0])),X(Clam[Clam.Length-2]),Y(Edge_(Clam[Clam.Length-2])),2.4f,door);
            }
            float turn=d*90*Rad;
            Stroke(X(PressS),Y(PressH),X(PressS+PressLength*MathF.Sin(turn)),Y(PressH-PressLength*MathF.Cos(turn)),4,door);Disc(X(PressS),Y(PressH),3.4f,door);
        }
        const int NoseJoint=11;                             // first point of the joint in Visor, see planform.py
        /// <summary>Lifting nose and front ramp from the side.</summary>
        void Lifting(Readings r,float x,float y,float k)
        {
            float X(float s)=>x+s*k;
            float Y(float h)=>y+h*k;
            var c=NoseTone(r);
            if(c.g==234)c=Text;
            float turn=NoseUp*Clamp(r.nose,0,1)*Rad,sin=MathF.Sin(turn),cos=MathF.Cos(turn),px=0,py=0;
            int n=Visor.Length/2;bool lost=r.noseState=="LOST";
            for(int i=0;i<=n;i++)
            {
                float s=Visor[2*(i%n)]-NoseS,z=Visor[2*(i%n)+1]-NoseH;
                float u=X(NoseS+s*cos+z*sin),v=Y(NoseH-s*sin+z*cos);
                if(i>0 && !(lost && i%2==0))Stroke(px,py,u,v,2.4f,c);
                px=u;py=v;
            }
            if(lost)return;
            float t=Clamp(r.noseRamp,0,1),down=-MathF.Asin(FrontH/FrontLength),a=(1-t)*90*Rad+t*down,l=FrontFold+(FrontLength-FrontFold)*t;
            Stroke(X(FrontS),Y(FrontH),X(FrontS-l*MathF.Cos(a)),Y(FrontH+l*MathF.Sin(a)),4,FrontTone(r));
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
            else if(r.parked){text="CLEAR TO UNLOAD";level=1;}
            else if(r.dropKind==0){text="CLEAR TO DROP";level=1;}
            else if(r.OnPoint){text="RELEASE NOW";level=3;}
            else if(!(r.along>0)){text="PASSED";level=1;}
            else if(MathF.Abs(r.across)>MathF.Max(400,r.along)){text="OFF TRACK";level=1;}
            else{text="RELEASE IN";level=1;clock=r.releaseIn<3600;}
            var c=level==3?Green:level==2?Amber:level==1?White:Dim;
            if(level==3)Box(x,y,w,h,c);else Frame(x,y,w,h,level==0?2:3,level==0?Rim:c);
            var ink=level==3?Ink:c;
            bool stacked=clock && h>=80;                            // name above the time where the box is high
            int side=clock && !stacked?5*(letters[Index('0',size)].advance+1)+26:0;
            while(size>0 && Measure(text.AsSpan(),size)>w-20-side)size--;
            int v=y+(h-caps[size])/2;
            if(stacked){Label(x+w/2,y+h-36,text,2,ink);Clock(x+w/2+2*(letters[Index('0',4)].advance+1),y+7,r.releaseIn,4,ink);}
            else if(!clock)Fit(x+w/2,v,text,size,ink,w-16,0);
            else{Label(x+14,v,text,size,ink,-1);Clock(x+w-14,v,r.releaseIn,size,ink);}
        }

        /// <summary>Load page: the whole hold with stations and centre of gravity, masses, the load by kinds, nose, ramps and doors.</summary>
        internal void Cargo(Readings r)
        {
            var b=new Bay(112,898,13.1f,false);
            Deck(r,b);Scale(r,b);
            const int X=248,W=460,H=222;
            Label(X,872,LoadWord(r),2,Text,-1);Label(X+W,874,"T",1,Dim,1);
            ValueFit(X+W,816,Round(r.cargo*.01f),6,r.cargo>r.cargoLimit?Fire:Green,216,1,2,1);
            Label(X,826,"LEFT",2,Text,-1);Count(X+206,820,r.itemsLeft,r.itemCount,4,r.itemsLeft>0?Green:Dim);
            Meter(X,788,W,16,r.cargoLimit>0?r.cargo/r.cargoLimit:0,r.cargo>r.cargoLimit?Fire:Green);
            for(int j=1;j<10;j++)Box(X+j*W/10,788,3,16,Ink);
            bool heavy=r.mass>Placard.MaxKg;
            Line(X,744,W,"LIMIT",Round(r.cargoLimit*.01f),1,"T",3,Green);
            Line(X,706,W,"GROSS",Round(r.mass*.01f),1,"T",3,heavy?Fire:Green);
            Line(X,668,W,"MARGIN",Round((Placard.MaxKg-r.mass)*.01f),1,"T",3,heavy?Fire:Green);
            Rule(X,654,W);
            Label(X,618,"ON BOARD",1,Dim,-1);Label(X+W,618,"T EACH",1,Dim,1);
            if(r.itemCount>0)LoadList(r,X,582,W,5,36);else Label(X,582,"NOTHING LOADED",2,Dim,-1);
            Rule(X,422,W);
            // Centre of gravity in numbers. Where it is stands beside the floor.
            bool ok=r.cgMac>=r.cgFore && r.cgMac<=r.cgAft;
            Label(X,382,"CG",2,Text,-1);Value(X+150,376,Round(r.cgMac*10),4,ok?Green:Fire,1,2,1);Label(X+158,382,"% MAC",1,Dim,-1);
            Fit(X+W,382,ok?"IN LIMITS":r.cgMac<r.cgFore?"NOSE HEAVY":"TAIL HEAVY",2,ok?Green:Fire,W-250,1);
            Rule(X,362,W);
            Line(X,324,H,"NOSE",NoseWord(r),2,NoseTone(r));Line(X+W-H,324,H,"RAMP",RampWord(r),2,RampTone(r));
            Line(X,290,H,"F RAMP",FrontWord(r),2,FrontTone(r));Line(X+W-H,290,H,"DOORS",DoorWord(r),2,r.aftDoor>.02f?White:Green);
            bool can=r.holdFitted && r.rampState!="LOST",free=NoseFree(r);
            Key(X,192,H,90,"NOSE",NoseShuts(r)?"SHUT IT":"OPEN IT",free?0:-1,Touch.Nose);
            Key(X+W-H,192,H,90,"RAMP",r.rampState=="OPEN"||r.rampState=="OPENING"?"SHUT IT":"OPEN IT",can?0:-1,Touch.Ramp);
            // Why the nose stays shut, else the rule.
            if(!free && r.noseRefusal!=null){Label(X,160,"NOSE",1,Dim,-1);Fit(X+76,160,r.noseRefusal,1,Text,W-76);}
            else Label(X,160,"NOSE: PARKED, GEAR DOWN ONLY",1,Dim,-1);
            Cue(r,X,74,W,70,4);
            Head("LOAD",r);
            Tabs(TallTabs,4,Touch.Pfd);
        }

        /// <summary>HOLD side window: the same plan, what leaves next, state of nose, ramps, doors and release.</summary>
        internal void HoldStrip(Readings r)
        {
            var b=new Bay(112,898,13.1f,false);
            Deck(r,b);Scale(r,b);
            const int X=238,W=308;
            Label(X,868,"LEFT",2,Text,-1);Count(X+W,852,r.itemsLeft,r.itemCount,5,r.itemsLeft>0?Green:Dim);
            Line(X,800,W,"MASS",Round(r.cargo*.01f),1,"T",4,r.cargo>r.cargoLimit?Fire:Green);
            Rule(X,786,W);
            Label(X,746,"NEXT",2,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)
            {
                ref var it=ref r.items[r.nextItem];
                Value(X+W,744,r.nextItem+1,3,White,1);Fit(X,708,it.name,2,White,W);
            }
            else Label(X+W,744,"---",3,Dim,1);
            Rule(X,692,W);
            Line(X,650,W,"NOSE",NoseWord(r),3,NoseTone(r));
            Line(X,610,W,"F RAMP",FrontWord(r),3,FrontTone(r));
            Line(X,570,W,"RAMP",RampWord(r),3,RampTone(r));
            Line(X,530,W,"DOORS",DoorWord(r),3,r.aftDoor>.02f?White:Green);
            Line(X,490,W,"HOLD",r.holdSelected?"ARMED":"SAFE",3,r.holdSelected?White:Green);
            Rule(X,476,W);
            if(r.itemCount>0)LoadList(r,X,438,W,4,35);else Label(X,438,"NOTHING LOADED",2,Dim,-1);
            Rule(X,318,W);
            bool any=r.itemsLeft>0 && !r.parked && r.load!='P';
            Line(X,280,W,"FALL",any?Round(r.fallTime*10):int.MinValue,1,"S",3,any?Green:Dim);
            Line(X,244,W,"THROW",any?Round(Height_(r,r.throwRange)):int.MinValue,0,HeightUnit(r),3,any?Green:Dim);
            Line(X,208,W,"BELOW",Round(Height_(r,r.agl)),0,HeightUnit(r),3,r.holdSelected&&!r.parked&&r.agl<r.dropLow?Amber:Green);
            Line(X,172,W,"SPEED",Round(r.speed*Knots),0,"KT",3,r.holdSelected&&r.speed>r.dropFast?Amber:Green);
            Cue(r,X,72,W,86,4);
            Head("HOLD",r);
            Tabs(WideTabs,2,Touch.Cam);
        }

        /// <summary>Left screen of the loadmaster: the body from the side with nose, ramps and doors, the hold from above under it at the same
        /// scale, the states below. Nothing to press.</summary>
        internal void LoadPlan(Readings r)
        {
            const float K=11.4f;const int X0=18;
            Profile(r,X0,352,K,0,77.7f);
            var b=new Bay(X0,268,K,true);
            Deck(r,b);Scale(r,b);
            Rule(8,188,Width-16);
            Label(20,154,LoadWord(r),2,Text,-1);
            Label(20,122,"LEFT",2,Text,-1);Count(280,120,r.itemsLeft,r.itemCount,3,r.itemsLeft>0?Green:Dim);
            Line(20,86,260,"MASS",Round(r.cargo*.01f),1,"T",3,r.cargo>r.cargoLimit?Fire:Green);
            Box(298,84,2,96,Rim);
            Label(316,154,"NEXT",2,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)
            {
                ref var it=ref r.items[r.nextItem];
                Value(592,152,r.nextItem+1,3,White,1);Fit(316,122,it.name,2,White,276);
                Line(316,86,276,"MASS",Round(it.mass*.01f),1,"T",3,Green);
            }
            else Label(592,152,"---",3,Dim,1);
            Box(610,84,2,96,Rim);
            Line(628,154,252,"NOSE",NoseWord(r),2,NoseTone(r));
            Line(628,120,252,"RAMP",RampWord(r),2,RampTone(r));
            Line(628,86,252,"DOORS",DoorWord(r),2,r.aftDoor>.02f?White:Green);
            Cue(r,16,12,Width-32,60,5);
            Head("HOLD",r);
        }
    }
}
