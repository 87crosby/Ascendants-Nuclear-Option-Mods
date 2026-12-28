using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Registry of tanker types and of the live stations. Does nothing on a pure client (D12).</summary>
    public static class Tankers
    {
        struct Entry { public TankerSpec Spec; public Func<Aircraft,ITankerVisual> Visual; }
        static readonly Dictionary<string,Entry> types=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly List<BoomStation> active=new List<BoomStation>(4);
        static float scan;
        /// <summary>Stations of all living registered tankers, any side. A station appears within a second after its aircraft.</summary>
        public static IReadOnlyList<BoomStation> Active=>active;

        /// <summary>Server or host with a running mission: the only machine on which refuelling exists.</summary>
        public static bool Authority
        {
            get
            {
                var g=GameManager.gameState; if(g!=GameState.SinglePlayer&&g!=GameState.Multiplayer) return false;
                var n=NetworkManagerNuclearOption.i; return n!=null&&n.Server!=null&&n.Server.Active;
            }
        }

        /// <summary>One call per type, a second call for the same key replaces the first.</summary>
        public static void Register(TankerSpec spec,Func<Aircraft,ITankerVisual> visual)
        {
            if(spec==null||string.IsNullOrEmpty(spec.Key)){ AarLog.Warn("tanker type without a key ignored"); return; }
            types[spec.Key]=new Entry{Spec=spec,Visual=visual};
        }
        static bool Find(Aircraft a,out Entry e){ e=default; if(types.Count==0||a==null) return false; var d=a.definition; return d!=null&&d.jsonKey!=null&&types.TryGetValue(d.jsonKey,out e); }
        /// <summary>null = this type is no tanker.</summary>
        public static TankerSpec SpecOf(Aircraft aircraft)=>Find(aircraft,out var e)?e.Spec:null;

        /// <summary>Station of a tanker, made at the first call. null for other aircraft, wrecks and on a pure client.</summary>
        public static BoomStation Station(Aircraft tanker)
        {
            if(tanker==null) return null;
            for(int i=0;i<active.Count;i++) if(ReferenceEquals(active[i].Tanker,tanker)) return active[i];
            if(!Find(tanker,out var e)||tanker.disabled||!Authority) return null;
            var s=new BoomStation(tanker,e.Spec,new GameWorld(tanker,e.Spec));
            try{ s.Visual=e.Visual?.Invoke(tanker); }catch(Exception x){ AarLog.Once("tanker visual "+e.Spec.Key,x); }
            active.Add(s); return s;
        }
        /// <summary>Running session in which this aircraft takes fuel or waits, else null.</summary>
        public static RefuelSession SessionOf(Aircraft receiver)
        {
            if(ReferenceEquals(receiver,null)) return null;
            for(int i=0;i<active.Count;i++){ var l=active[i].Sessions; for(int k=0;k<l.Count;k++) if(ReferenceEquals(l[k].Receiver,receiver)&&l[k].Alive) return l[k]; }
            return null;
        }

        public static void FixedTick(float dt)
        {
            if(!Authority){ if(active.Count>0) Clear(); return; }
            if((scan-=dt)<=0f){ scan=1f; Scan(); }
            for(int i=active.Count-1;i>=0;i--)
            {
                bool keep=true; var s=active[i];
                try{ keep=s.FixedTick(dt); }catch(Exception e){ AarLog.Once("boom "+s.Spec.Key,e); try{ s.Shut(EndReason.TankerBreak); }catch(Exception x){ AarLog.Once("boom close",x); } }
                if(!keep) active.RemoveAt(i);
            }
            try{ ReceiverCatalog.Tick(); }catch(Exception e){ AarLog.Once("receptacle search",e); }
        }
        // New tankers get their station, unknown receivers their receptacle search while they are still whole.
        static void Scan()
        {
            var all=UnitRegistry.allAircraft;
            for(int i=0;i<all.Count;i++)
            {
                var a=all[i]; if(a==null||a.disabled) continue;
                try{ if(Find(a,out _)) Station(a); else ReceiverCatalog.Prepare(a); }catch(Exception e){ AarLog.Once("scan "+GameWorld.KeyOf(a),e); }
            }
        }
        public static void LateTick(float dt)
        {
            for(int i=0;i<active.Count;i++) try{ active[i].LateTick(dt); }catch(Exception e){ AarLog.Once("boom picture "+active[i].Spec.Key,e); }
        }
        /// <summary>Mission end: closes sessions, forgets stations and searches. Type registrations and found points stay.</summary>
        public static void Clear()
        {
            for(int i=0;i<active.Count;i++) try{ active[i].Shut(EndReason.TankerLost); }catch(Exception e){ AarLog.Once("boom close",e); }
            active.Clear(); scan=0f; ReceiverCatalog.Clear();
        }
    }
}
