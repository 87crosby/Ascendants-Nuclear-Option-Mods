using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>What a station needs from the game. GameWorld in play, a fake in the tests.</summary>
    internal interface IStationWorld
    {
        void Begin(float dt);                                   // once per physics step, first
        bool Gone { get; }                                      // the aircraft object no longer exists
        bool Alive { get; }                                     // flies and has a crew
        bool Own { get; }                                       // simulated on this machine
        bool BoomAlive { get; }
        bool GearUp { get; }
        float RadarAltitude { get; }
        float Axis { get; set; }                                // customAxis1
        /// <summary>Receptacle of the receiver minus the contact point, tanker root frame, and its rate. A reason other than None ends the session.</summary>
        EndReason Look(RefuelSession s,Vector3 contactPoint,out Vector3 error,out Vector3 rate);
        int TankCount { get; }
        void DonorCells(List<IFuelCell> into);
        void ReceiverCells(RefuelSession s,List<IFuelCell> into);
        void Refuelled(RefuelSession s);
    }

    /// <summary>Boom of one spawned tanker: feeds BoomLaw from the game, runs the queue and the fuel flow. Only Tankers creates and ticks it.</summary>
    public sealed class BoomStation
    {
        public Aircraft Tanker { get; }
        public TankerSpec Spec { get; }
        public ITankerVisual Visual { get; internal set; }
        public BoomState State=>law.State;
        public float Elevation=>law.Pose.Elevation;
        public float Azimuth=>law.Pose.Azimuth;
        public float Extension=>law.Pose.Extension;
        /// <summary>Session that holds the boom (Place 0), null when nobody is called.</summary>
        public RefuelSession Session=>sessions.Count>0?sessions[0]:null;
        /// <summary>All open sessions in queue order; index 0 is Session.</summary>
        public IReadOnlyList<RefuelSession> Sessions=>sessions;
        public const int MaxSessions=3;                         // one served, two waiting (L51)
        /// <summary>Boom out order. The setter works on the simulating machine only and mirrors to customAxis1 (.75 out, 0 in); others read the band .70-.80.</summary>
        public bool WantOut { get=>world.Own?want:!world.Gone&&BoomLaw.AxisOut(world.Axis); set{ if(!world.Own||want==value) return; want=value; WriteAxis(); } }
        /// <summary>Order, gear up, height and boom part all agree.</summary>
        public bool MayDeploy=>BoomLaw.MayDeploy(Spec,input);
        /// <summary>Boom and the part that carries it are attached and not shot dead.</summary>
        public bool BoomAlive=>world.BoomAlive;
        /// <summary>Tanker flies and has a crew.</summary>
        public bool Alive=>!world.Gone&&world.Alive;
        /// <summary>Nominal contact point, tanker root frame.</summary>
        public Vector3 ContactPoint { get; }
        /// <summary>kg this tanker can still give, reserve taken off.</summary>
        public float Givable { get; private set; }
        /// <summary>kg given to all receivers so far.</summary>
        public float Given=>(float)(givenBefore+fuel.Given);
        /// <summary>kg/s now.</summary>
        public float Rate=>fuel.Rate;

        readonly List<RefuelSession> sessions=new List<RefuelSession>(MaxSessions+1);
        readonly BoomLaw law; readonly FuelTransfer fuel=new FuelTransfer();
        readonly IStationWorld world;
        BoomInput input; bool want,onStation,flowing; double givenBefore; float offTrack,stockClock,takenBefore;
        BoomPose drawn,residual; BoomState drawnState; bool drawnOnce; Vector2 fins; DirectorCue lastCue;

        internal BoomStation(Aircraft tanker,TankerSpec spec,IStationWorld world){ Tanker=tanker; Spec=spec; this.world=world; law=new BoomLaw(spec); ContactPoint=BoomMath.Nominal(spec); }
        internal BoomLaw Law=>law;
        void WriteAxis()=>world.Axis=want?BoomLaw.AxisValue:0f;

        // ---- queue ----
        /// <summary>Opens a session or joins the queue. null with a player text when refused. An aircraft holds one session at most; asking twice returns the running one.</summary>
        public RefuelSession Open(Aircraft receiver,bool playerFlown,out string text)
        {
            text=null;
            if(receiver==null||receiver.disabled){ text="No aircraft"; return null; }
            var old=Tankers.SessionOf(receiver); if(old!=null&&old.Alive) return old;
            if(!Tankers.Authority||!receiver.LocalSim||!world.Own){ text=Director.HostOnly; return null; }
            if(!Alive||!BoomAlive){ text="Tanker cannot refuel: boom out of service"; return null; }
            if(receiver==Tanker||Tankers.SpecOf(receiver)!=null){ text="A tanker cannot take fuel in flight"; return null; }
            if(receiver.NetworkHQ!=Tanker.NetworkHQ){ text="No friendly tanker"; return null; }
            if(!ReceiverCatalog.TryGet(receiver,out var spec)){ text=ReceiverCatalog.Refusal(receiver); return null; }
            Stock(); if(Givable<50f){ text="Tanker has no fuel to give"; return null; }
            if(!Room(playerFlown)){ text="Tanker is busy: two aircraft are waiting"; return null; }
            return Add(receiver,spec,playerFlown);
        }
        /// <summary>Players come before AI: a player stands behind other players and behind an AI at the boom, but in front of every AI that waits or is still on its way.</summary>
        internal RefuelSession Add(Aircraft receiver,ReceiverSpec spec,bool playerFlown)
        {
            int at=sessions.Count; if(playerFlown) for(at=0;at<sessions.Count&&(sessions[at].PlayerFlown||at==0&&AtBoom(sessions[at]));) at++;
            var s=new RefuelSession{Station=this,Receiver=receiver,Spec=spec,PlayerFlown=playerFlown,Phase=ReceiverPhase.Called,Place=at};
            sessions.Insert(at,s); for(int i=at+1;i<sessions.Count;i++) sessions[i].Place=i;               // the AI goes back to its waiting place by itself (ReceiverRules.SlotLost)
            s.Say(RefuelSession.Joining); return s;
        }
        /// <summary>From this distance to the contact point, metres, an AI on its way from the waiting place keeps the boom.</summary>
        public const float KeepFrom=40f;
        static bool AtBoom(RefuelSession s)=>s.Contact||s.Phase==ReceiverPhase.Contact||s.Phase==ReceiverPhase.Close||s.Phase==ReceiverPhase.PreContact&&!(s.Measured&&s.Error.magnitude>KeepFrom);
        /// <summary>A place is free. For a player the last AI that is not at the boom gives up its own.</summary>
        internal bool Room(bool playerFlown)
        {
            if(sessions.Count<MaxSessions) return true; if(!playerFlown) return false;
            for(int i=sessions.Count-1;i>=0;i--) if(!sessions[i].PlayerFlown&&!(i==0&&AtBoom(sessions[i]))){ sessions[i].End(EndReason.PilotBreak); Sweep(); return sessions.Count<MaxSessions; }
            return false;
        }
        // Who gets the boom: a player, then an AI behind the tanker, then the nearest one on its way. Small = first.
        const float OnTheWay=1e6f;
        static float Rank(RefuelSession s)=>s.PlayerFlown?-1f:s.Phase>=ReceiverPhase.PreContact?0f:(s.Phase==ReceiverPhase.Wait?0f:OnTheWay)+(s.Measured?s.Error.magnitude:OnTheWay*.5f);
        // free: the boom has just become free. Else only an AI that is still on its way gives it to one that waits, and an AI not yet at the boom to a player.
        bool Prefer(bool free)
        {
            if(sessions.Count<2||sessions[0].PlayerFlown||AtBoom(sessions[0])) return false;
            int best=0; for(int i=1;i<sessions.Count;i++) if(Rank(sessions[i])<Rank(sessions[best])) best=i;
            var s=sessions[best]; if(best==0||!free&&!s.PlayerFlown&&!(Rank(sessions[0])>=OnTheWay&&Rank(s)<OnTheWay)) return false;
            sessions.RemoveAt(best); sessions.Insert(0,s); return true;
        }
        void Number(){ for(int i=0;i<sessions.Count;i++){ var s=sessions[i]; bool up=s.Place>i; s.Place=i; if(up) s.Say(RefuelSession.Queue(i)); } }
        /// <summary>Ends the served session.</summary>
        public void Break(EndReason why)=>Session?.End(why);
        /// <summary>Ends every session, e.g. before the tanker goes home.</summary>
        public void CloseAll(EndReason why){ for(int i=0;i<sessions.Count;i++) sessions[i].End(why); }
        /// <summary>Ends and forgets everything at once: mission end or tanker gone. Listeners are told.</summary>
        internal void Shut(EndReason why){ CloseAll(why); Sweep(); }

        // Takes ended sessions out, moves the queue up. The served one also takes the boom off.
        void Sweep()
        {
            bool free=false,gone=false;
            for(int i=0;i<sessions.Count;)
            {
                var s=sessions[i]; if(s.Alive){ i++; continue; }
                if(s.Place==0){ free=true; law.Release(s.Ended); StopFlow(s); lastCue=default; }
                var c=s.Cue; c.Flash=s.Ended==EndReason.Breakaway; c.Valid=false; s.Cue=c;
                s.Contact=false; s.Phase=ReceiverPhase.Leave; sessions.RemoveAt(i); gone=true;
                s.Say(RefuelSession.Text(s.Ended,s.Taken));
            }
            if(!gone) return; if(free) Prefer(true); Number();
        }

        // ---- physics ----
        /// <summary>False when the station can be forgotten.</summary>
        internal bool FixedTick(float dt)
        {
            if(world.Gone){ Shut(EndReason.TankerLost); return false; }
            world.Begin(dt); bool alive=world.Alive;
            // Native pilots write 0, .5 and 1 here and the player has a key for it: hold our value, and keep others out of the band.
            if(world.Own){ float axis=world.Axis; if(want?axis!=BoomLaw.AxisValue:BoomLaw.AxisOut(axis)) WriteAxis(); }
            input=new BoomInput{TankerAlive=alive,BoomAlive=world.BoomAlive,Order=WantOut,RadarAltitude=world.RadarAltitude,GearUp=world.GearUp};
            // A tanker that comes down after it was on station drops all requests and the boom order (L53 case 13).
            bool up=input.GearUp&&input.RadarAltitude>Spec.MinDeployAltitude;
            if(up){ onStation=true; offTrack=0f; } else if(onStation&&(offTrack+=dt)>2f){ onStation=false; WantOut=false; CloseAll(EndReason.Track); }
            if(!alive) CloseAll(EndReason.TankerLost); else if(!input.BoomAlive) CloseAll(EndReason.BoomLost);
            for(int i=0;i<sessions.Count;i++) if(sessions[i].Alive)
            {
                try{ Look(sessions[i],dt); }
                catch(Exception e){ AarLog.Once("receiver "+sessions[i].Spec?.Key,e); sessions[i].End(EndReason.ReceiverLost); }
            }
            Sweep();
            var s=Session;
            if(s!=null)
            {
                input.Served=s.Measured; input.ReceiverAlive=input.CrewAboard=input.PointAlive=true; input.Player=s.PlayerFlown;
                input.MayLatch=RefuelSession.MayLatch(s.Phase,s.Place,s.PlayerFlown); input.Point=ContactPoint+s.Error; input.Rate=s.ErrorRate;
            }
            law.BoxScale=AarSettings.BoxScale;
            bool held=law.Held; var end=law.Step(input,dt);
            if(s!=null)
            {
                s.End(end); bool contact=s.Alive&&law.State==BoomState.Contact;
                if(contact&&!s.Contact){ s.Contact=true; StartFlow(s); s.Phase=ReceiverPhase.Contact; s.Say("CONTACT"); }
                else if(!contact) s.Contact=false;
                if(contact) Flow(s,dt); else if(flowing) StopFlow(s);
                lastCue=law.Cue(input); s.Cue=lastCue; s.HeldOff=law.Held;
                if(law.Held&&!held&&s.Alive){ s.SaidCleared=false; s.Say(RefuelSession.TryAgain); }
                if(!s.SaidReady&&s.Alive&&law.State==BoomState.Trail&&s.Measured&&lastCue.Range<150f){ s.SaidReady=true; s.Say("READY: move to the contact point"); }
                if(!s.SaidCleared&&s.Alive&&law.State==BoomState.Track){ s.SaidCleared=true; s.Say("CLEARED CONTACT: hold position"); }
            }
            else { lastCue=law.Cue(input); if(flowing) StopFlow(null); }
            Sweep();
            if((stockClock-=dt)<=0f){ stockClock=.5f; Stock(); if(Prefer(false)) Number(); }
            return true;
        }

        void Look(RefuelSession s,float dt)
        {
            if(s.Phase==ReceiverPhase.Leave){ s.End(EndReason.PilotBreak); return; }
            var why=world.Look(s,ContactPoint,out var e,out var r); if(why!=EndReason.None){ s.End(why); return; }
            s.ErrorRate=s.Measured?Vector3.Lerp(s.ErrorRate,r,1f-(float)Math.Exp(-dt/.1f)):r; s.Error=e; s.Measured=true;
            float range=e.magnitude; if(s.PlayerFlown) s.Phase=RefuelSession.PlayerPhase(s.Place,s.Contact,s==Session&&law.InBox,range);
            if(s.Place>0) s.Cue=new DirectorCue{Valid=true,Range=range,Closure=s.ErrorRate.z};
        }

        // ---- fuel ----
        void Stock(){ if(world.Gone){ Givable=0f; return; } if(fuel.Donor.Count!=world.TankCount) world.DonorCells(fuel.Donor); Givable=FuelTransfer.Givable(fuel.Donor,Spec.Reserve); }
        void StartFlow(RefuelSession s)
        {
            givenBefore+=fuel.Given; fuel.Reset(); world.DonorCells(fuel.Donor); world.ReceiverCells(s,fuel.Receiver);
            fuel.Reserve=Spec.Reserve; takenBefore=s.Taken; flowing=true;
        }
        void StopFlow(RefuelSession s){ if(!flowing) return; flowing=false; fuel.Stop(); if(s!=null) s.Taken=takenBefore+(float)fuel.Taken; }
        void Flow(RefuelSession s,float dt)
        {
            if(!world.Own){ s.End(EndReason.Ineligible); return; }
            fuel.Factor=AarSettings.FuelRateFactor; double had=fuel.Taken;
            var end=fuel.Step(dt); s.Taken=takenBefore+(float)fuel.Taken;
            if(fuel.Taken!=had) world.Refuelled(s);
            if(end!=EndReason.None){ s.End(end); if(end==EndReason.Reserve) CloseAll(end); }
        }

        // ---- drawing ----
        /// <summary>Drawn poses only. In contact the tip is the receptacle; other states are drawn between the last two physics steps.</summary>
        internal void LateTick(float dt)
        {
            if(world.Gone||Visual==null) return; var hinge=Visual.Hinge; if(hinge==null) return;
            float step=Time.fixedDeltaTime,part=step>0f?Mathf.Clamp01((Time.time-Time.fixedTime)/step):1f;
            var pose=BoomPose.Lerp(law.Before,law.Pose,part); var s=Session; bool tied=false;
            if(State==BoomState.Contact&&s!=null&&s.Point.Alive){ pose=BoomMath.Solve(Spec,Quaternion.Inverse(hinge.rotation)*(s.Point.Drawn()-hinge.position)+Spec.Pivot); tied=true; }
            // The step when the boom ties on or lets go (up to .25 m) is worked off in about .2 s.
            if(drawnOnce&&State!=drawnState&&(tied||drawnState==BoomState.Contact)) residual=new BoomPose(drawn.Elevation-pose.Elevation,drawn.Azimuth-pose.Azimuth,drawn.Extension-pose.Extension);
            float keep=Mathf.Exp(-Mathf.Max(0f,dt)/.05f); residual=new BoomPose(residual.Elevation*keep,residual.Azimuth*keep,residual.Extension*keep);
            pose=new BoomPose(pose.Elevation+residual.Elevation,pose.Azimuth+residual.Azimuth,pose.Extension+residual.Extension);
            drawn=pose; drawnState=State; drawnOnce=true;
            bool free=State!=BoomState.Stowed&&State!=BoomState.Broken;
            fins=Vector2.Lerp(fins,free?BoomMath.Fins(pose,Spec.TrailElevation,law.Speed.Elevation,law.Speed.Azimuth):Vector2.zero,1f-Mathf.Exp(-Mathf.Max(0f,dt)/.2f));
            Visual.Draw(pose.Elevation,pose.Azimuth,Mathf.Clamp(pose.Extension,0f,Spec.Travel),fins,State);
            var cue=lastCue; cue.Flash=law.Flash; Visual.Lights(cue,State);
        }
    }

    /// <summary>The real aircraft behind a station.</summary>
    internal sealed class GameWorld : IStationWorld
    {
        readonly Aircraft tanker; readonly TankerSpec spec; UnitPart boom,carrier; bool hadBoom,hadCarrier,partsSeen; int tries; float clock; BodyPose root;
        public GameWorld(Aircraft a,TankerSpec s){ tanker=a; spec=s; }
        internal static string KeyOf(Aircraft a)=>a!=null&&a.definition!=null&&a.definition.jsonKey!=null?a.definition.jsonKey:"?";
        /// <summary>Only the first pilot flies: with him gone the game runs no pilot state any more, whoever else is aboard.</summary>
        internal static bool Crewed(Aircraft a)
        {
            var p=a.pilots; if(p==null) return true;
            for(int i=0;i<p.Length;i++) if(p[i]!=null) return !p[i].dead&&!p[i].ejected;
            return true;
        }
        internal static bool Attached(UnitPart p)=>p!=null&&!p.IsDetached()&&p.hitPoints>0f;
        public bool Gone=>tanker==null;
        public bool Alive=>!tanker.disabled&&Crewed(tanker);
        public bool Own=>tanker!=null&&tanker.LocalSim;
        public bool GearUp=>tanker.gearState==LandingGear.GearState.LockedRetracted||tanker.gearState==LandingGear.GearState.Uninitialized&&!tanker.gearDeployed;
        public float RadarAltitude=>tanker.radarAlt;
        public float Axis { get{ var c=tanker.GetInputs(); return c!=null?c.customAxis1:0f; } set{ var c=tanker!=null?tanker.GetInputs():null; if(c!=null) c.customAxis1=value; } }
        public bool BoomAlive=>(!hadBoom||Attached(boom))&&(!hadCarrier||carrier!=null&&!carrier.IsDetached());
        public void Begin(float dt)
        {
            root=new BodyPose(tanker); if(partsSeen||(clock-=dt)>0f) return; clock=.5f;
            // The boom may be a part of its own or, in the fallback build (D7), a rig node on its carrier: then only the carrier counts.
            if(boom==null) boom=ReceptaclePoint.FindPart(tanker,spec.BoomPart); if(carrier==null) carrier=ReceptaclePoint.FindPart(tanker,spec.CarrierPart);
            hadBoom|=boom!=null; hadCarrier|=carrier!=null; partsSeen=hadBoom&&hadCarrier||++tries>4;
            if(partsSeen&&!hadBoom) AarLog.Once("boom part "+spec.Key,$"{spec.Key}: no part '{spec.BoomPart}', the boom rides on '{spec.CarrierPart}'");
        }
        public EndReason Look(RefuelSession s,Vector3 contactPoint,out Vector3 error,out Vector3 rate)
        {
            error=rate=Vector3.zero; var a=s.Receiver;
            if(a==null||a.disabled||!Crewed(a)||s.PlayerFlown&&a.Player==null) return EndReason.ReceiverLost;
            if(!a.LocalSim) return EndReason.Ineligible;
            if(!s.Point.Bound||s.Point.Moved) s.Point.Bind(a,s.Spec);
            if(!s.Point.Alive) return EndReason.Ineligible;
            // Relative only: both bodies move with the floating origin. The tanker velocity at that point takes the turn rate in.
            s.Point.Physics(out var p,out var v); var inv=Quaternion.Inverse(root.Rotation);
            error=inv*(p-root.Position)-contactPoint; rate=inv*(v-root.VelocityAt(p)); return EndReason.None;
        }
        public int TankCount{ get{ var l=tanker.GetFuelTanks(); return l!=null?l.Count:0; } }
        public void DonorCells(List<IFuelCell> into)=>TankCell.Fill(into,tanker);
        public void ReceiverCells(RefuelSession s,List<IFuelCell> into)=>TankCell.Fill(into,s.Receiver);
        public void Refuelled(RefuelSession s)=>GroundRefuelPatch.ClearNeed(s.Receiver);
    }

    /// <summary>Physics pose of an aircraft root: its Rigidbody, not the drawn transform.</summary>
    internal readonly struct BodyPose
    {
        public readonly Vector3 Position; public readonly Quaternion Rotation; readonly Rigidbody body;
        public BodyPose(Aircraft a)
        {
            body=a.rb; var t=a.transform;
            if(body!=null&&body.transform==t){ Position=body.position; Rotation=body.rotation; } else { Position=t.position; Rotation=t.rotation; }
        }
        public Vector3 VelocityAt(Vector3 world)=>body!=null?body.GetPointVelocity(world):Vector3.zero;
    }

    /// <summary>Receptacle point fixed on the rigidbody of the part that owns the skin there.</summary>
    internal sealed class ReceptaclePoint
    {
        UnitPart part; Rigidbody body; Vector3 local; Aircraft owner; bool noPart;
        public bool Bound { get; private set; }
        public bool Alive=>Bound&&owner!=null&&body!=null&&(part==null?noPart:GameWorld.Attached(part)&&part.rb==body);
        /// <summary>The part is whole but rides on another body: far AI aircraft fly as one body and get a body per part near the camera, and back.</summary>
        public bool Moved=>Bound&&owner!=null&&part!=null&&GameWorld.Attached(part)&&part.rb!=null&&part.rb!=body;
        public void Bind(Aircraft a,ReceiverSpec spec)
        {
            owner=a; var root=new BodyPose(a); part=ReceiverCatalog.Owner(a,spec); noPart=part==null; body=part!=null&&part.rb!=null?part.rb:a.rb; Bound=true;
            if(body==null) return; var world=root.Position+root.Rotation*spec.Point; local=Quaternion.Inverse(body.rotation)*(world-body.position);
        }
        public void Physics(out Vector3 position,out Vector3 velocity){ position=body.position+body.rotation*local; velocity=body.GetPointVelocity(position); }
        public Vector3 Drawn(){ var t=body.transform; return t.position+t.rotation*local; }
        public static UnitPart FindPart(Aircraft a,string name)
        {
            var l=a!=null?a.partLookup:null; if(l==null||string.IsNullOrEmpty(name)) return null;
            for(int i=0;i<l.Count;i++) if(l[i]!=null&&string.Equals(l[i].name,name,StringComparison.OrdinalIgnoreCase)) return l[i];
            return null;
        }
    }

    /// <summary>Game tank behind the ledger's interface.</summary>
    internal sealed class TankCell : IFuelCell
    {
        static readonly AccessTools.FieldRef<FuelTank,float> leakRate=Ref<float>("leakRate"); static readonly AccessTools.FieldRef<FuelTank,bool> isLeaking=Ref<bool>("isLeaking"); static readonly AccessTools.FieldRef<FuelTank,UnitPart> partOf=Ref<UnitPart>("part");
        static AccessTools.FieldRef<FuelTank,T> Ref<T>(string name){ try{ return AccessTools.FieldRefAccess<FuelTank,T>(name); }catch(Exception e){ AarLog.Once("FuelTank."+name,e); return null; } }
        readonly FuelTank tank; readonly UnitPart part;
        TankCell(FuelTank t){ tank=t; part=partOf!=null?partOf(t):null; if(part==null) part=t.GetComponent<UnitPart>(); }
        public float Mass=>tank!=null?tank.fuelMass:0f;
        public float Capacity=>tank!=null?tank.FuelCapacity:0f;
        // isLeaking stays true after a holed tank ran dry; leakRate goes back to 0 then.
        public bool Sound=>tank!=null&&part!=null&&part.rb!=null&&!part.IsDetached()&&tank.FuelCapacity>0f&&(leakRate==null||leakRate(tank)<=0f)&&(isLeaking==null||!isLeaking(tank));
        public void Use(float kg)=>tank.UseFuel(kg);
        public static void Fill(List<IFuelCell> into,Aircraft a){ into.Clear(); var l=a!=null?a.GetFuelTanks():null; if(l==null) return; for(int i=0;i<l.Count;i++) if(l[i]!=null) into.Add(new TankCell(l[i])); }
    }
}
