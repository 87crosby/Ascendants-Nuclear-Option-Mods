using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Server side: which AI aircraft goes to which tanker, called tankers and their supply. Never runs on a pure client.</summary>
    public static class Director
    {
        public const string HostOnly="Refueling works in single player and for the host";
        const float LossPause=600f,TryPause=180f,FailPause=600f,AskTime=240f,BaseTime=900f;

        sealed class Call { public Aircraft Tanker;public FactionHQ HQ;public TrackPlan Plan;public bool Back; }
        sealed class Ask { public Aircraft Receiver;public float Left;public string What; }
        sealed class Memory { public float Next; }

        static readonly List<Call> calls=new List<Call>();
        static readonly List<Ask> asks=new List<Ask>();
        static readonly Dictionary<FactionHQ,float> pause=new Dictionary<FactionHQ,float>();      // mission time at which the next tanker may come
        static readonly ConditionalWeakTable<Aircraft,Memory> tried=new ConditionalWeakTable<Aircraft,Memory>();
        static readonly FormationController playerAssist=new FormationController();
        static readonly FieldInfo modeField=AccessTools.Field(typeof(AIPilotCombatModes),"attackMode"),searchField=AccessTools.Field(typeof(AIPilotCombatModes),"targetSearchResults");
        static readonly Dictionary<FactionHQ,float> rolled=new Dictionary<FactionHQ,float>();     // last tanker ordered from a base: it needs a while to appear
        const string Busy="TANKER BUSY",Rolls="TANKER TAKES OFF";
        static float clock;static int turn;
        static float Now=>Time.timeSinceLevelLoad;

        /// <summary>From the plugin's FixedUpdate.</summary>
        public static void Tick(float dt)
        {
            if(!Tankers.Authority){if(calls.Count+asks.Count>0)Clear();return;}
            if(AarSettings.PlayerAssist>0f)Assist(dt);
            if((clock-=dt)>0f)return;clock=1f;
            TrackHold.Sweep();
            try{Landed();}catch(Exception e){AarLog.Once("landed receivers",e);}
            try{Calls();}catch(Exception e){AarLog.Once("called tankers",e);}
            try{Asks();}catch(Exception e){AarLog.Once("tanker requests",e);}
            var active=Tankers.Active;
            for(int i=0;i<active.Count;i++)try{TankerTrackState.Watch(active[i].Tanker,active[i].Spec);}catch(Exception e){AarLog.Once("landing watch",e);}
            if(AarSettings.AiRefuel&&active.Count>0)try{Demand();}catch(Exception e){AarLog.Once("refuel demand",e);}
        }

        public static void Clear(){calls.Clear();asks.Clear();pause.Clear();rolled.Clear();clock=0f;TrackHold.Clear();}

        static void Assist(float dt)
        {
            try
            {
                if(!GameManager.GetLocalAircraft(out var a)||a==null)return;
                var s=Tankers.SessionOf(a);if(s!=null&&s.Place==0&&a.LocalSim)playerAssist.AssistOnly(s,Mathf.Min(1.5f,AarSettings.PlayerAssist),dt);
            }
            catch(Exception e){AarLog.Once("player assist",e);}
        }

        // A player who has landed gives the boom free; an AI would wait for it until its time is up.
        static void Landed()
        {
            var active=Tankers.Active;
            for(int i=0;i<active.Count;i++)for(int k=0;k<active[i].Sessions.Count;k++)
            {
                var s=active[i].Sessions[k];var a=s.Receiver;if(!s.PlayerFlown||!s.Alive||a==null)continue;
                s.Parked=CallRules.Down(a.radarAlt,a.speed)?s.Parked+1f:0f;
                if(s.Parked>CallRules.ParkTime){s.End(EndReason.PilotBreak);AarText.Show(a,"You are on the ground, the tanker is free for others");}
            }
        }

        // ---- tankers ----
        /// <summary>What the player who flies this tanker has to change before a receiver comes: CLIMB 2000M, TOO LOW, SLOW DOWN or SPEED UP. null = nothing, or an AI flies it. The boom order is not looked at.</summary>
        public static string ServiceBlock(BoomStation st)
        {
            var a=st!=null?st.Tanker:null;if(a==null||a.Player==null)return null;
            return CallRules.Service(a.radarAlt,a.transform.position.GlobalY(),a.speed,st.Spec.MinSpeed);
        }
        /// <summary>The limits of ServiceBlock in the player's units, rounded to the safe side.</summary>
        internal static string FastText=>UnitConverter.SpeedReading(Mathf.Floor(CallRules.ServiceFast*.36f)/.36f);
        internal static string SlowText(TankerSpec spec)=>UnitConverter.SpeedReading(Mathf.Ceil((spec.MinSpeed-CallRules.ServiceSlack)*.36f)/.36f);
        internal static string HeightText=>UnitConverter.AltitudeReading(CallRules.ServiceHeight);
        static bool Works(BoomStation st)
        {
            if(st==null||!st.Alive||!st.BoomAlive||st.Tanker.rb==null)return false;
            var a=st.Tanker;
            if(a.Player!=null)return st.WantOut&&ServiceBlock(st)==null;
            var p=a.pilots!=null&&a.pilots.Length>0?a.pilots[0]:null;
            return p!=null&&p.currentState is TankerTrackState t&&!t.GoingHome&&(t.Mode==TankerMode.Track||t.Mode==TankerMode.Transit);
        }

        // The boom comes out on the track only; an AI receiver would sit behind a climbing tanker until its time is up.
        static bool OnTrack(BoomStation st)=>st.Tanker.Player!=null||st.Tanker.pilots[0].currentState is TankerTrackState t&&t.Mode==TankerMode.Track;

        /// <summary>Nearest own tanker that can serve now, null when there is none.</summary>
        public static BoomStation NearestTanker(Aircraft receiver)
        {
            if(receiver==null||receiver.NetworkHQ==null)return null;
            BoomStation best=null;float far=float.MaxValue;var active=Tankers.Active;
            for(int i=0;i<active.Count;i++)
            {
                var st=active[i];if(st.Tanker==null||st.Tanker==receiver||st.Tanker.NetworkHQ!=receiver.NetworkHQ||!Works(st))continue;
                float d=FastMath.SquareDistance(st.Tanker.GlobalPosition(),receiver.GlobalPosition());
                if(d<far){far=d;best=st;}
            }
            return best;
        }

        /// <summary>Highest level speed of a type, m/s; 0 = unknown. The card is in km/h and is the lower and truer figure for props.</summary>
        internal static float TopSpeed(Aircraft a,ReceiverSpec spec)
        {
            if(spec!=null&&spec.MaxSpeed>0f)return spec.MaxSpeed;
            if(a==null||a.definition==null)return 0f;
            var p=a.definition.aircraftParameters;var info=a.definition.aircraftInfo;
            float top=p!=null?p.maxSpeed:0f,card=info!=null?info.maxSpeed/3.6f:0f;
            return card>30f&&(top<=0f||card<top)?card:top;
        }

        internal static void Announce(Aircraft tanker,string text)
        {
            if(tanker!=null&&GameManager.GetLocalAircraft(out var a)&&a!=null&&a.NetworkHQ==tanker.NetworkHQ)AarText.Show(a,text);
        }
        static string Where(Aircraft from,Aircraft tanker)
        {
            Vector3 to=tanker.GlobalPosition()-from.GlobalPosition();float b=TrackLaw.Course(to);if(b<0f)b+=360f;
            return $"bearing {b:000}, "+UnitConverter.DistanceReading(new Vector2(to.x,to.z).magnitude)+", "+UnitConverter.AltitudeReading(tanker.transform.position.GlobalY());
        }

        // ---- player ----
        public static bool Pending(Aircraft receiver){for(int i=0;i<asks.Count;i++)if(ReferenceEquals(asks[i].Receiver,receiver))return true;return false;}
        /// <summary>What the player waits for (short, for the panel), null when nothing is asked. on: seconds left until the request runs out.</summary>
        public static string Awaited(Aircraft receiver,out float left)
        {
            for(int i=0;i<asks.Count;i++)if(ReferenceEquals(asks[i].Receiver,receiver)){left=asks[i].Left;return asks[i].What;}
            left=0f;return null;
        }
        public static void Cancel(Aircraft receiver)
        {
            for(int i=asks.Count-1;i>=0;i--)if(ReferenceEquals(asks[i].Receiver,receiver))asks.RemoveAt(i);
            Tankers.SessionOf(receiver)?.End(EndReason.PilotBreak);
        }

        /// <summary>Request of a player: the nearest tanker answers, else one is called (config Arrival).</summary>
        public static bool Request(Aircraft receiver,out string text)
        {
            text="No tanker available";
            try
            {
                if(receiver==null||receiver.disabled)return false;
                if(!Tankers.Authority||!receiver.LocalSim){text=HostOnly;return false;}
                if(!ReceiverCatalog.TryGet(receiver,out var spec)){text=ReceiverCatalog.Refusal(receiver);return false;}
                var hq=receiver.NetworkHQ;if(hq==null)return false;
                if(Tankers.SessionOf(receiver)!=null||Pending(receiver)){text="Tanker is already called";return true;}
                string stay=CallRules.Refuse(receiver.radarAlt,receiver.speed,receiver.GetFuelLevel());if(stay!=null){text=stay;return false;}
                var st=NearestTanker(receiver);
                Count(hq,out int serving,out int returning);
                if(st!=null&&(serving>0||FastMath.InRange(st.Tanker.GlobalPosition(),receiver.GlobalPosition(),DemandRules.Range)))return Join(receiver,st,out text);
                if(receiver.Player==null)return false;                     // D16: only a player puts a new tanker into the air
                float wait=pause.TryGetValue(hq,out float until)?until-Now:0f;string no=CallRules.Against(serving,returning,wait);
                if(no=="serving")
                {
                    // It evades, climbs away from its base or still stands there: the request waits for it.
                    asks.Add(new Ask{Receiver=receiver,Left=Up(hq)?AskTime:BaseTime,What=Busy});text="Tanker cannot serve right now, your request waits";return true;
                }
                if(AarSettings.Arrival==ArrivalMode.Off)return false;
                if(no=="pause"){text=$"Tanker lost, the next one is ready in {Mathf.CeilToInt(wait/60f)} min";return false;}
                if(no!=null){text="Two tankers are on their way home, ask again later";return false;}
                if(!Tanker(hq,out var def,out var tanker))return false;
                bool ground=AarSettings.Arrival==ArrivalMode.Base,ordered=ground&&rolled.TryGetValue(hq,out float at)&&Now-at<60f;
                if(!ordered&&(ground?!FromBase(hq,def,receiver):!InAir(receiver,spec,def,tanker))){if(ground)text="No airbase can send a tanker";return false;}
                if(ground&&!ordered)rolled[hq]=Now;
                asks.Add(new Ask{Receiver=receiver,Left=ground?BaseTime:AskTime,What=ground?Rolls:"TANKER ON CALL"});
                text=ground?"Tanker takes off from base":"Tanker is on its way to the track";return true;
            }
            catch(Exception e){AarLog.Once("tanker request",e);text="No tanker available";return false;}
        }
        static bool Join(Aircraft receiver,BoomStation st,out string text)
        {
            var s=st.Open(receiver,true,out text);if(s==null){text??="No tanker available";return false;}
            text=(s.Place>0?$"Number {s.Place+1} at the tanker, wait to its right: ":"Tanker: ")+Where(receiver,st.Tanker);return true;
        }
        static void Asks()
        {
            for(int i=asks.Count-1;i>=0;i--)
            {
                var q=asks[i];var a=q.Receiver;
                if(a==null||a.disabled||a.Player==null){asks.RemoveAt(i);continue;}
                var st=NearestTanker(a);
                if(st!=null&&!CallRules.Down(a.radarAlt,a.speed)){asks.RemoveAt(i);Join(a,st,out string text);AarText.Show(a,text);continue;}
                // The busy tanker went home instead: ask again, a new one may come now (D14).
                if(q.What==Busy&&a.NetworkHQ!=null){Count(a.NetworkHQ,out int serving,out _);if(serving==0){asks.RemoveAt(i);Request(a,out string next);AarText.Show(a,next);continue;}}
                if((q.Left-=1f)<=0f){asks.RemoveAt(i);AarText.Show(a,"No tanker available");}
            }
        }

        // ---- called tankers (L50) ----
        /// <summary>True for a tanker that this director put into the air.</summary>
        internal static bool Called(Aircraft a)=>Find(a)!=null;
        internal static void Returned(Aircraft a){var c=Find(a);if(c!=null)c.Back=true;}
        static Call Find(Aircraft a){for(int i=0;i<calls.Count;i++)if(ReferenceEquals(calls[i].Tanker,a))return calls[i];return null;}
        internal static bool TrackFor(Aircraft a,out TrackPlan plan){var c=Find(a);plan=c!=null?c.Plan:default;return c!=null;}
        static void Calls()
        {
            for(int i=calls.Count-1;i>=0;i--)
            {
                var c=calls[i];if(c.Tanker!=null&&!c.Tanker.disabled)continue;
                bool back=c.Back||c.Tanker!=null&&c.Tanker.unitState==Unit.UnitState.Returned;calls.RemoveAt(i);
                if(back||c.HQ==null)continue;
                pause[c.HQ]=Now+LossPause;Count(c.HQ,out int serving,out _);if(serving>0)continue;      // the next one is already up
                for(int k=0;k<asks.Count;k++)if(asks[k].Receiver!=null&&asks[k].Receiver.NetworkHQ==c.HQ)asks[k].Left=0f;
            }
        }
        // D14: one AI tanker at work per side, whoever bought it. One that only stands on an apron (mission scenery, selection preview) does not count;
        // of those on the way home only called ones do, so that no more than two called tankers are up.
        static void Count(FactionHQ hq,out int serving,out int returning)
        {
            serving=returning=0;
            for(int i=0;i<calls.Count;i++)if(calls[i].HQ==hq)Add(calls[i].Tanker,true,ref serving,ref returning);
            var active=Tankers.Active;
            for(int i=0;i<active.Count;i++){var a=active[i].Tanker;if(a!=null&&a.NetworkHQ==hq&&Find(a)==null)Add(a,false,ref serving,ref returning);}
        }
        static void Add(Aircraft a,bool called,ref int serving,ref int returning)
        {
            if(a==null)return;var p=a.pilots!=null&&a.pilots.Length>0?a.pilots[0]:null;
            var duty=CallRules.Duty(!a.disabled&&(called||Manned(a)),a.Player!=null,TankerTrackState.Homeward(p),p!=null&&p.currentState is AIPilotLandingState);
            if(duty==TankerDuty.Serving)serving++;else if(duty==TankerDuty.Returning&&called)returning++;
        }
        static bool Up(FactionHQ hq)
        {
            var active=Tankers.Active;
            for(int i=0;i<active.Count;i++){var a=active[i].Tanker;if(a!=null&&!a.disabled&&a.Player==null&&a.NetworkHQ==hq&&a.radarAlt>300f)return true;}
            return false;
        }
        static bool Manned(Aircraft a){var p=a.pilots!=null&&a.pilots.Length>0?a.pilots[0]:null;return p!=null&&p.currentState!=null&&!(p.currentState is PilotParkedState);}
        static bool Tanker(FactionHQ hq,out AircraftDefinition def,out TankerSpec spec)
        {
            def=null;spec=null;var all=Encyclopedia.i!=null?Encyclopedia.i.aircraft:null;if(all==null)return false;
            for(int i=0;i<all.Count;i++)
            {
                var d=all[i];if(d==null||d.unitPrefab==null||hq.restrictedAircraft!=null&&hq.restrictedAircraft.Contains(d.jsonKey))continue;
                var s=Tankers.SpecOf(d.unitPrefab.GetComponent<Aircraft>());if(s==null)continue;
                def=d;spec=s;return true;
            }
            return false;
        }
        static void Fit(AircraftDefinition def,FactionHQ hq,out Loadout loadout,out float fuel,out LiveryKey livery)
        {
            var p=def.aircraftParameters;loadout=null;fuel=Mathf.Clamp01(Mathf.Max(p.DefaultFuelLevel,.75f));livery=default;
            // Without a loadout the game itself takes DefaultPlayerLoadout (Aircraft.OnStartClient).
            try{var l=p.GetRandomStandardLoadout(def,hq);if(l!=null)loadout=l.loadout;}catch(Exception e){AarLog.Once("tanker loadout",e);}
            try{livery=new LiveryKey(p.GetRandomLiveryForFaction(hq.faction));}catch(Exception e){AarLog.Once("tanker livery",e);}
        }

        static bool InAir(Aircraft caller,ReceiverSpec spec,AircraftDefinition def,TankerSpec tanker)
        {
            var spawner=NetworkSceneSingleton<Spawner>.i;if(spawner==null)return false;
            var hq=caller.NetworkHQ;GlobalPosition from=caller.GlobalPosition();
            Vector3 v=caller.rb!=null?caller.rb.linearVelocity:Vector3.zero;v.y=0f;
            if(v.magnitude<20f){v=caller.transform.forward;v.y=0f;}
            // Rather behind the caller and on the side of the own base, on a track that stays 8 km inside the map.
            Vector3 home=Vector3.zero;var b=hq.GetNearestAirbase(caller.transform.position);
            if(b!=null&&b.center!=null){home=b.center.position-caller.transform.position;home.y=0f;if(home.magnitude<3000f)home=Vector3.zero;}
            float top=TopSpeed(caller,spec);Vector2 half=TrackHold.MapHalf();
            var plan=TrackPlanner.Call(from.x,from.z,v,home,top,TrackLaw.SpeedFor(top,tanker.MinSpeed,tanker.TrackSpeed),half.x,half.y);
            float speed=plan.Speed,height=TrackLaw.HeightFor(speed,tanker.TrackAltitude);var at=new GlobalPosition(plan.StartX,0f,plan.StartZ);
            Vector3 above=new GlobalPosition(at.x,9000f,at.z).ToLocalPosition();
            if(Physics.Raycast(above,Vector3.down,out var hit,9000f,(int)PhysicsLayers.StaticsMask,QueryTriggerInteraction.Ignore))height=Mathf.Max(height,hit.point.GlobalY()+1500f);
            float course=plan.Axis*Mathf.Deg2Rad;Vector3 leg=new Vector3(Mathf.Sin(course),0f,Mathf.Cos(course));
            Fit(def,hq,out var loadout,out float fuel,out var livery);
            var a=spawner.SpawnAircraft(null,def.unitPrefab,loadout,fuel,livery,new GlobalPosition(at.x,height,at.z),Quaternion.LookRotation(leg,Vector3.up),leg*speed,null,hq,null,1f,.5f);
            if(a==null)return false;
            calls.Add(new Call{Tanker=a,HQ=hq,Plan=plan});
            AarLog.Info($"tanker {def.jsonKey} called, {new Vector2(at.x-from.x,at.z-from.z).magnitude/1000f:0} km from the caller at {height:0} m, course {plan.Axis:0}, legs {plan.Leg/1000f:0} km");return true;
        }

        static bool FromBase(FactionHQ hq,AircraftDefinition def,Aircraft caller)
        {
            // Comes out of the faction's own stock like any other aircraft, so it is not in the list of called tankers.
            if(hq.GetUnitSupply(def)<=0)return false;
            Airbase best=null;float far=float.MaxValue;
            foreach(var b in hq.GetAirbases())
            {
                if(b==null||b.center==null||!b.CanSpawnAircraft(def))continue;
                float d=FastMath.SquareDistance(b.center.position,caller.transform.position);if(d<far){far=d;best=b;}
            }
            if(best==null)return false;
            Fit(def,hq,out var loadout,out float fuel,out var livery);
            return best.TrySpawnAircraft(null,def,livery,loadout,null,fuel).Allowed;
        }

        // ---- AI receivers (L51) ----
        // Looks at up to 8 aircraft a second and sends at most one of them.
        static void Demand()
        {
            var all=UnitRegistry.allAircraft;int n=Mathf.Min(8,all.Count);
            for(int i=0;i<n;i++)
            {
                if(++turn>=all.Count)turn=0;
                var a=all[turn];if(a==null||a.disabled||a.Player!=null||!a.LocalSim||a.NetworkHQ==null)continue;
                try{if(Send(a))return;}catch(Exception e){AarLog.Once("refuel demand "+(a.definition!=null?a.definition.jsonKey:"?"),e);}
            }
        }
        /// <summary>This AI aircraft gave up on its way or at the boom: it is not sent again for ten minutes from now.</summary>
        internal static void Rest(Aircraft a){if(a!=null)tried.GetOrCreateValue(a).Next=Now+FailPause;}
        static bool Send(Aircraft a)
        {
            var p=a.pilots!=null&&a.pilots.Length>0?a.pilots[0]:null;
            // Exact type: states of other mods keep their aircraft. A drone does not go to a tanker by itself.
            if(p==null||p.category==Pilot.Category.Mechanical||p.dead||p.ejected||p.pilotType!=Pilot.PilotType.Plane||p.currentState==null||p.currentState.GetType()!=typeof(AIPilotCombatModes))return false;
            float level=a.GetFuelLevel();if(level>=AarSettings.AiFuelTrigger||Tankers.SpecOf(a)!=null)return false;
            var m=tried.GetOrCreateValue(a);if(Now<m.Next)return false;
            var st=NearestTanker(a);if(st==null)return false;
            float far=FastMath.Distance(st.Tanker.GlobalPosition(),a.GlobalPosition()),quantity=a.GetFuelQuantity(),top;
            int mode=modeField!=null?Convert.ToInt32(modeField.GetValue(p.currentState)):0;
            var f=new DemandFacts
            {
                Plane=true,Combat=true,Eligible=ReceiverCatalog.TryGet(a,out var spec),Level=level,Trigger=AarSettings.AiFuelTrigger,Threat=CrewDuties.Threat(a),
                Attacking=mode!=0&&mode!=3,             // FlyingToTarget and NoTarget are free
                OutOfAmmo=searchField!=null&&searchField.GetValue(p.currentState) is CombatAI.TargetSearchResults r&&r.outOfAmmo,
                TankerWorks=OnTrack(st),QueueFull=st.Sessions.Count>=BoomStation.MaxSessions,Distance=far,TopSpeed=top=TopSpeed(a,spec),
                TrackSpeed=DemandRules.Pace(st.Tanker.Player!=null,st.Tanker.speed,top,st.Spec.MinSpeed,st.Spec.TrackSpeed),Room=level>.01f?quantity/level-quantity:0f,Givable=st.Givable,
                FuelNeeded=DemandRules.Trip(far,Mathf.Max(a.speed,200f)),
            };
            string no=DemandRules.Against(f);if(no!=null){if(no!="attack"&&no!="missile")m.Next=Now+15f;return false;}
            m.Next=Now+TryPause;
            var s=st.Open(a,false,out _);if(s==null)return false;
            p.SwitchState(new ReceiverRefuelState(s));return true;
        }
    }
}
