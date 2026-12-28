using System;
using System.Collections.Generic;

namespace AerialRefuel
{
    /// <summary>One tank as the ledger sees it. Use(+) draws, Use(-) adds. Sound = attached, not leaking, capacity over zero.</summary>
    public interface IFuelCell { float Mass { get; } float Capacity { get; } bool Sound { get; } void Use(float kg); }

    /// <summary>Metered transfer between two tank sets (L45): draw, measure what really left, add exactly that, give the rest back. No game type here.</summary>
    public sealed class FuelTransfer
    {
        public const float Tick=.1f,RampTime=2f,FighterRate=40f,HeavyRate=60f,HeavyFrom=10000f;
        public readonly List<IFuelCell> Donor=new List<IFuelCell>(16),Receiver=new List<IFuelCell>(16);
        public float Reserve=8000f,Factor=1f;
        public double Given { get; private set; }
        public double Taken { get; private set; }
        /// <summary>kg/s moved in the last tick.</summary>
        public float Rate { get; private set; }
        float ramp,clock; double carry;                         // carry: left the donor, not yet booked in the receiver (below float resolution of a tank)

        static bool Usable(IFuelCell c)=>c!=null&&c.Sound&&c.Capacity>0f;
        static double Mass(List<IFuelCell> set){ double m=0; for(int i=0;i<set.Count;i++) if(Usable(set[i])) m+=set[i].Mass; return m; }
        static double Free(IFuelCell c)=>Math.Max(0d,(double)c.Capacity-c.Mass);
        public static float Givable(List<IFuelCell> donor,float reserve)=>(float)Math.Max(0d,Mass(donor)-reserve);
        public float Givable()=>Givable(Donor,Reserve);
        /// <summary>Free room in the sound tanks of the receiver.</summary>
        public float Room(){ double r=0; for(int i=0;i<Receiver.Count;i++) if(Usable(Receiver[i])) r+=Free(Receiver[i]); return (float)r; }
        public float SoundCapacity(){ double r=0; for(int i=0;i<Receiver.Count;i++) if(Usable(Receiver[i])) r+=Receiver[i].Capacity; return (float)r; }
        /// <summary>Flow at full ramp for this receiver, kg/s.</summary>
        public float FullRate(){ double c=0; for(int i=0;i<Receiver.Count;i++) if(Receiver[i]!=null) c+=Receiver[i].Capacity; return (c>HeavyFrom?HeavyRate:FighterRate)*Clean(Factor); }
        static float Clean(float f)=>float.IsNaN(f)?1f:Math.Min(4f,Math.Max(0f,f));
        /// <summary>Flow ends; the next contact ramps up again. A rest in the pipe goes back to the donor.</summary>
        public void Stop(){ Return(); Rate=0f; ramp=0f; clock=0f; }
        public void Reset(){ Stop(); Given=Taken=0; carry=0; Donor.Clear(); Receiver.Clear(); }

        /// <summary>Call every physics step; works in .1 s ticks. None = keep flowing, else Full, Reserve or Leak (no sound tank left).</summary>
        public EndReason Step(float dt)
        {
            if(!(dt>0f)) return EndReason.None;
            clock+=dt; ramp=Math.Min(1f,ramp+dt/RampTime);
            if(clock<Tick-1e-4f) return EndReason.None;
            float span=Math.Min(clock,.5f); clock=0f;
            return Move(span);
        }
        EndReason Move(float span)
        {
            double cap=SoundCapacity(); if(cap<=0d){ Rate=0f; return EndReason.Leak; }
            double room=Room(),small=Math.Max(.5d,cap*2e-4);
            if(room<=small){ Rate=0f; return EndReason.Full; }
            double stock=Mass(Donor),give=stock-Reserve; if(give<=.5d){ Rate=0f; return EndReason.Reserve; }
            double want=Math.Min(Math.Min((double)FullRate()*ramp*span,room),give)-carry; if(want<0d) want=0d;
            double drawn=want>0d?Draw(want,stock):0d; Given+=drawn; carry+=drawn;
            double added=Add(Math.Min(carry,Room())); Taken+=added; carry-=added;
            Return();
            Rate=(float)(added/span);
            return EndReason.None;
        }
        // Each tank in proportion to its content, so the donor's centre of gravity moves slowly. A tank lost during the call reads as empty: then the asked amount counts.
        double Draw(double want,double stock)
        {
            double got=0;
            for(int i=0;i<Donor.Count;i++)
            {
                var c=Donor[i]; if(!Usable(c)) continue; float before=c.Mass; if(before<=0f) continue;
                float part=(float)Math.Min(before,want*before/stock); c.Use(part); got+=Usable(c)?(double)before-c.Mass:part;
            }
            return got;
        }
        // Each tank in proportion to its free room: all are full at the same time. Never above capacity.
        double Add(double kg)
        {
            double got=0,room=Room(); if(kg<=0d||room<=0d) return 0d;
            for(int i=0;i<Receiver.Count;i++)
            {
                var c=Receiver[i]; if(!Usable(c)) continue; double free=Free(c); if(free<=0d) continue;
                float before=c.Mass,part=(float)Math.Min(free,kg*free/room);
                while(part>0f&&(float)(before+part)>c.Capacity) part=Math.Min(part*.9999f,c.Capacity-before)*.99999f;
                if(!(part>0f)) continue;
                c.Use(-part); got+=Usable(c)?(double)c.Mass-before:part;
            }
            return got;
        }
        // Rest over 50 g goes back; smaller rests wait in carry for the next tick.
        void Return()
        {
            if(carry<=.05d) return;
            for(int i=0;i<Donor.Count&&carry>.001d;i++)
            {
                var c=Donor[i]; if(!Usable(c)) continue; float before=c.Mass,back=(float)Math.Min(carry,Free(c)); if(back<=0f) continue;
                c.Use(-back); double done=Usable(c)?(double)c.Mass-before:back; carry-=done; Given-=done;
            }
        }
    }
}
