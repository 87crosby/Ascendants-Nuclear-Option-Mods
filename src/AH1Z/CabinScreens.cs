using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AH1Z
{
    // The material of a live display, and the readings of its pages. Everything here runs on the main thread.
    internal sealed class CabinScreens
    {
        // The player strips unlit variants, so a copy of the material already
        // on the face is given the two keywords the native displays use.
        internal static Material Material(Renderer face,Texture2D texture,float glow)
        {
            var mat=new Material(face.sharedMaterial);
            // A low-reflectance base retains contrast against a bright sky.
            var tint=glow>.5f?new Color(.28f,.28f,.28f):Color.white;
            mat.color=tint;mat.mainTexture=texture;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",texture);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(mat.HasProperty("_EmissionMap") && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                if(mat.HasProperty("_SpecularHighlights"))
                {
                    mat.SetFloat("_SpecularHighlights",0);
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                mat.SetTexture("_EmissionMap",texture);
                mat.SetColor("_EmissionColor",new Color(glow,glow,glow));
            }
            face.sharedMaterial=mat;
            return mat;
        }
        internal static void Glow(Material mat,float glow){if(mat && mat.HasProperty("_EmissionColor"))mat.SetColor("_EmissionColor",new Color(glow,glow,glow));}
        // The displays are dimmed at night: full from seven to five, four tenths in the dark.
        internal static float Daylight(float hour)=>Mathf.Lerp(.4f,1,Mathf.Clamp01(Mathf.Min((hour-5.2f)/1.6f,(18.8f-hour)/1.6f)));

        internal static void Attitude(Transform frame,out float pitch,out float sine,out float cosine)
        {
            float x=frame.right.y,y=frame.up.y,h=Mathf.Sqrt(x*x+y*y);
            sine=h>.0001f?x/h:0;cosine=h>.0001f?y/h:1;
            pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
        }

        static readonly AccessTools.FieldRef<FuelTank,bool> Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        readonly NavLights lights;
        readonly Aircraft aircraft;
        readonly RotorShaft[] shafts;
        readonly TurbineEngine[] turbines=new TurbineEngine[2];
        readonly UnitPart[] owners=new UnitPart[2];
        readonly DuctedFan tail;
        readonly FuelTank[] tanks;
        readonly Countermeasure[] counters;
        readonly bool[] ran=new bool[2];
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextMap,nextBases,nextSlow,burn,lastBurn;
        internal float Minutes { get; private set; }
        internal float Hour { get; private set; }=12;
        int minute=-1;

        internal CabinScreens(Aircraft plane,RotorShaft[] shafts,TurbineEngine[] engines,DuctedFan fan)
        {
            lights=plane.GetComponentInChildren<NavLights>(true);
            aircraft=plane;this.shafts=shafts;tail=fan;
            foreach(var e in engines)
            {
                if(!e)continue;
                int i=e.name=="engine_R"?1:0;turbines[i]=e;owners[i]=e.GetComponentInParent<UnitPart>();
            }
            // Physics detaches connected AeroParts from the root hierarchy on spawn.
            // Resolve once against the aircraft's part table, including both side cells.
            var cells=new HashSet<FuelTank>(plane.GetComponentsInChildren<FuelTank>(true));
            foreach(var part in plane.partLookup)
                if(part && part.TryGetComponent<FuelTank>(out var cell))cells.Add(cell);
            tanks=new FuelTank[cells.Count];cells.CopyTo(tanks);
            counters=plane.GetComponentsInChildren<Countermeasure>(true);
        }

        internal void Read(Readings r,float now)
        {
            r.imperial=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Imperial;
            var level=NetworkSceneSingleton<LevelInfo>.i;
            if(level)
            {
                Hour=Mathf.Repeat(level.timeOfDay,24);Minutes=Hour*60;
                int m=(int)Minutes%1440;
                if(m!=minute){minute=m;r.clock=(m/60).ToString("00")+":"+(m%60).ToString("00");}
            }
            Flight(r);Drive(r);Arms(r);Targets(r);
            if(now>=nextSlow){nextSlow=now+.5f;Fuel(r,now);}
            if(now>=nextMap){nextMap=now+.2f;Map(r,now);}
            Carry(r);
        }

        void Flight(Readings r)
        {
            var filter=aircraft.GetControlsFilter();
            r.hoverHold=filter && filter.IsAutoHoverEnabled();
            r.navLights=lights && LampsOn(lights);
            r.armed=aircraft.gearState==LandingGear.GearState.LockedRetracted;
            var inputs=aircraft.GetInputs();
            if(inputs!=null){r.cyclicX=inputs.roll;r.cyclicY=inputs.pitch;r.collective=inputs.throttle;r.pedal=inputs.yaw;}
            var frame=aircraft.transform;
            Attitude(frame,out r.pitch,out r.sine,out r.cosine);
            r.heading=frame.eulerAngles.y;
            var v=aircraft.rb?aircraft.rb.linearVelocity:Vector3.zero;
            r.speed=aircraft.speed;r.msl=frame.GlobalPosition().y;r.agl=Mathf.Max(0,aircraft.radarAlt);
            r.climb=v.y;r.ground=Mathf.Sqrt(v.x*v.x+v.z*v.z);
            r.track=r.ground>1?Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360):r.heading;
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            float sn=Mathf.Sin(r.heading*Mathf.Deg2Rad),cs=Mathf.Cos(r.heading*Mathf.Deg2Rad);
            r.ahead=v.x*sn+v.z*cs;r.right=v.x*cs-v.z*sn;
            var wind=aircraft.GetWindVelocity();
            r.wind=Mathf.Sqrt(wind.x*wind.x+wind.z*wind.z);
            r.windFrom=r.wind>.01f?Mathf.Repeat(Mathf.Atan2(-wind.x,-wind.z)*Mathf.Rad2Deg,360):0;
        }

        void Drive(Readings r)
        {
            r.main=shafts!=null && shafts.Length>0 && shafts[0]?Mathf.Max(0,shafts[0].GetRPM()):0;
            r.nr=r.main/Airframe.MainRpm;r.tail=tail?tail.GetRPM():0;r.flow=0;
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];var turbine=turbines[i];var part=owners[i];float old=e.tgt;
                if(!turbine || !part || part.IsDetached()){e=new Readings.Engine{gone=true};continue;}
                byte own=r.levels[i==0?CockpitCondition.Engine1:CockpitCondition.Engine2];
                bool runs=turbine.IsOperable() && aircraft.Ignition;ran[i]|=runs;
                e.gone=false;e.failed=own>=(byte)CockpitCondition.Severity.Out;e.damaged=own>=(byte)CockpitCondition.Severity.Damaged;
                // An air spawn gives the engines their first fuel about a second late. That is no engine failure.
                e.off=!runs && (ran[i] || !aircraft.Ignition);
                e.gas=Mathf.Clamp01(turbine.GetRPMRatio());
                float share=runs && turbine.maxPower>0?Mathf.Max(0,turbine.currentPower)/turbine.maxPower:0;
                // Torque of one engine is its share of the power at the present rotor speed.
                e.torque=r.nr>.2f?share/Mathf.Max(.5f,r.nr):0;
                // The game has no gas temperature. The page marks this estimate from speed, power and wear.
                float heat=runs?380+190*e.gas+270*share+(e.damaged?70:0):15;
                e.tgt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(4,Mathf.Abs(heat-old)*.10f));
                e.flow=runs?share*.105f+.018f*e.gas:0;           // kg a second, T700 class
                r.flow+=e.flow;
            }
        }

        void Fuel(Readings r,float now)
        {
            r.fuelKg=r.fuelMax=0;r.leak=false;
            for(int i=0;i<r.cells.Length;i++){r.cells[i]=r.capacity[i]=0;r.leaking[i]=false;}
            foreach(var t in tanks)
            {
                if(!t)continue;
                var part=t.GetComponentInParent<UnitPart>();
                if(!part || part.IsDetached())continue;
                int slot=part.name=="weaponbay_L"?0:part.name=="weaponbay_R"?2:1;
                float cap=t.GetCapacity();
                r.capacity[slot]+=cap;r.cells[slot]+=t.fuelMass;
                bool leak=t.fuelMass>0 && (Leaking(t) || Burning(t));
                r.fuelKg+=t.fuelMass;r.fuelMax+=cap;r.leak|=leak;r.leaking[slot]|=leak;
            }
            r.fuel=r.fuelMax>0?r.fuelKg/r.fuelMax:0;
            // Time left from the fuel that has really gone, smoothed over half a minute.
            if(lastBurn>0 && now>lastBurn+.1f)
            {
                float used=Mathf.Max(0,previous-r.fuelKg)/(now-lastBurn);burn=Mathf.Lerp(burn,used,burn<=0?1:.03f);
            }
            previous=r.fuelKg;lastBurn=now;r.endurance=burn>.004f?r.fuelKg/burn/60:0;
        }
        float previous;

        void Arms(Readings r)
        {
            var arms=aircraft.weaponManager;var station=arms?arms.currentWeaponStation:null;var info=station?.WeaponInfo;
            r.weapon=null;r.weaponLeft=0;r.weaponRange=0;
            if(info)
            {
                r.weapon=Name(string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName);r.weaponLeft=station.Ammo;r.weaponRange=info.targetRequirements.maxRange;
            }
            var active=aircraft.countermeasureManager?.GetActiveCountermeasure();
            r.counterCount=0;
            foreach(var c in counters)
            {
                if(!c || string.IsNullOrEmpty(c.displayName))continue;
                string n=Name(c.displayName);int at=0;while(at<r.counterCount && r.counters[at].name!=n)at++;
                if(at==r.counters.Length)continue;
                if(at==r.counterCount){r.counters[r.counterCount++]=new Readings.Counter{name=n};}
                r.counters[at].left+=c.ammo;r.counters[at].active|=c==active || active && active.displayName==c.displayName;
            }
            r.radarFitted=aircraft.radar;r.radarOn=aircraft.radar && aircraft.radar.activated;
            r.jammed=r.radarOn && aircraft.radar is Radar own && own.IsJammed();
            r.missiles=r.threats=0;
            var warning=aircraft.GetMissileWarningSystem();if(!warning)return;
            var here=aircraft.transform.position;
            foreach(var m in warning.knownMissiles)
            {
                if(!m || m.disabled)continue;
                r.missiles++;if(r.threats==r.threat.Length)continue;
                var d=m.transform.position-here;
                r.threat[r.threats]=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360);r.threatRange[r.threats++]=d.magnitude;
            }
        }

        // The page alphabet holds plain capitals and figures. Names are converted once.
        readonly Dictionary<string,string> names=new Dictionary<string,string>();
        string Name(string text)
        {
            if(string.IsNullOrEmpty(text))return null;
            if(names.TryGetValue(text,out var kept))return kept;
            var b=new System.Text.StringBuilder(20);
            foreach(char c in text.ToUpperInvariant())if(b.Length<20 && (c>='A' && c<='Z' || c>='0' && c<='9' || c=='-' || c=='.' || c==' ' && b.Length>0))b.Append(c);
            return names[text]=b.Length>0?b.ToString().TrimEnd():"---";
        }

        void Targets(Readings r)
        {
            r.targetCount=0;r.targetTotal=0;
            var hq=aircraft.NetworkHQ;var list=aircraft.weaponManager?aircraft.weaponManager.GetTargetList():null;
            if(list==null || !hq)return;
            r.targetTotal=list.Count;
            var own=aircraft.transform.GlobalPosition();
            foreach(var unit in list)
            {
                if(r.targetCount==r.targets.Length)break;
                if(!unit || !hq.TryGetKnownPosition(unit,out var spot))continue;
                var d=spot-own;
                r.targets[r.targetCount++]=new Readings.Target{name=Name(unit.definition?unit.definition.unitName:null),fresh=hq.IsTargetPositionAccurate(unit,20f),
                    bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=Mathf.Sqrt(d.x*d.x+d.y*d.y+d.z*d.z)};
            }
        }

        GlobalPosition charted;                     // where the aircraft was when the marks were last moved
        // Between two scans the map glides on: the marks move by the way that the aircraft has flown since.
        void Carry(Readings r)
        {
            var own=aircraft.transform.GlobalPosition();
            float east=own.x-charted.x,north=own.z-charted.z;
            charted=own;
            for(int i=0;i<r.markCount;i++){r.marks[i].x-=east;r.marks[i].z-=north;}
        }
        void Map(Readings r,float now)
        {
            r.markCount=r.friends=r.hostiles=0;
            var hq=aircraft.NetworkHQ;if(!hq)return;
            var own=aircraft.transform.GlobalPosition();
            charted=own;
            if(now>=nextBases)
            {
                nextBases=now+10;home.Clear();fields.Clear();
                foreach(var b in hq.GetAirbases())if(b && b.center)home.Add(b);
                foreach(var b in FactionRegistry.airbaseLookup.Values)if(b && b.center && !home.Contains(b))fields.Add(b);
                // Nearest first, as the list of the link page shows them.
                home.Sort((a,b)=>!a || !b?0:(a.center.GlobalPosition()-own).sqrMagnitude.CompareTo((b.center.GlobalPosition()-own).sqrMagnitude));
                MissionPosition.GetAllPositionsResults(hq,own,false,goals);
            }
            foreach(var b in home)Base(r,b,own,Readings.Kind.Base);
            foreach(var b in fields)Base(r,b,own,Readings.Kind.Field);
            for(int i=0;i<goals.Count && i<16;i++){var d=goals[i].Position-own;Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=Readings.Kind.Waypoint});}
            var targets=aircraft.weaponManager?aircraft.weaponManager.GetTargetList():null;
            foreach(var pair in hq.trackingDatabase)
            {
                var track=pair.Value;
                if(!track.TryGetUnit(out var unit) || !unit || unit.disabled || unit.NetworkHQ==hq || !Kind(unit,out var kind))continue;
                r.hostiles++;
                var d=track.GetPosition()-own;bool ground=kind==Readings.Kind.Ground || kind==Readings.Kind.Ship;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=kind,heading=unit.transform.eulerAngles.y,stale=!track.Observed(),selected=targets!=null && targets.Contains(unit),weapon=ground?Reach(unit):0});
            }
            foreach(var unit in UnitRegistry.allUnits)
            {
                if(!unit || unit.disabled || unit==aircraft || unit.NetworkHQ!=hq || !Kind(unit,out var kind))continue;
                r.friends++;if(kind==Readings.Kind.Missile)continue;
                var d=unit.transform.GlobalPosition()-own;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=Readings.Kind.Friend,heading=unit.transform.eulerAngles.y});
            }
        }
        static void Mark(Readings r,in Readings.Mark m){if(r.markCount<r.marks.Length)r.marks[r.markCount++]=m;}
        void Base(Readings r,Airbase b,GlobalPosition own,Readings.Kind kind)
        {
            if(!b || !b.center)return;
            var d=b.center.GlobalPosition()-own;float heading=0;
            if(b.runways!=null && b.runways.Length>0 && b.runways[0].Start && b.runways[0].End)
            {
                var line=b.runways[0].End.position-b.runways[0].Start.position;heading=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
            }
            Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=kind,heading=heading,name=Name(b.SavedAirbase?.DisplayName)});
        }
        static bool Kind(Unit unit,out Readings.Kind kind)
        {
            kind=unit is Aircraft?Readings.Kind.Air:unit is Missile?Readings.Kind.Missile:unit is Ship?Readings.Kind.Ship:Readings.Kind.Ground;
            return kind!=Readings.Kind.Ground || unit is GroundVehicle;
        }
        // Longest anti-air weapon of this type of unit, metres. Counted once per type.
        float Reach(Unit unit)
        {
            if(!unit.definition)return 0;
            if(reach.TryGetValue(unit.definition,out float far))return far;
            foreach(var s in unit.weaponStations)
                if(s.WeaponInfo && s.WeaponInfo.effectiveness.antiAir>.2f)far=Mathf.Max(far,s.WeaponInfo.targetRequirements.maxRange);
            if(unit.weaponStations.Count>0)reach.Add(unit.definition,far);
            return far;
        }
    }
}
