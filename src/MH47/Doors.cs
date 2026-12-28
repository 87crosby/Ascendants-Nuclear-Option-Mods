using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Everything that opens: upper half of the crew door, the three gun windows, cargo ramp with its upper door, skirt and extensions, the folding side seats and the hook.
    ///   Crew door, windows and ramp are open while their gun is loaded, at every speed: the gun stands in the opening. The crew door also opens on the ground: with troops aboard, stopped engines,
    ///   when the crew leaves, or at the crew's command (key in the settings file; a local picture, like the light switch of the game).
    ///   The ramp is the native CargoRamp. The cargo system of the game opens it for a load; here it is also opened for the ramp gun and for troops after a landing. In the air
    ///   it stops a little below level, standing on the ground it goes down to the soil. It waits for the upper door, which slides into it first and comes out last.
    /// Everything but the key comes from replicated state (loadout, ignition, position, orders to the ramp), so other players see the same.
    /// Leaves on a torn-off or wrecked part keep their place.
    /// </summary>
    public sealed class Doors : MonoBehaviour
    {
        const float SafeSpeed=77f,Again=72f;                        // m/s: 150 and 140 kt, close and open again
        const float Still=1.5f,Rolling=2.5f;                        // m/s on the ground: open below, close above
        const float Landed=1f,Flown=8f;                             // metres above the ground
        const float Keep=2f,Linger=8f;                              // seconds the ramp stays open after the last reason has gone; after a load
        const int Crew=0,Front=1,AftL=2,AftR=3,Upper=4,Flaps=5,Seats=6,Ramp0=7,Swing=8,Channels=9;
        // Controls of the rig rows (Source/Art/hold_rig.py) and seconds for the whole way. Skirt and hook follow at once.
        static readonly string[] Controls={"crewdoor","windowFL","windowAL","windowAR","cargodoor","rampflap","seats","ramp","hookswing"};
        static readonly float[] Seconds={2.2f,1.6f,1.4f,1.4f,1.6f,1.8f,3f,0f,0f};
        const string RampNode="MH47_Pivot_ramp";                    // stays as built: the part itself is turned by the native ramp
        static readonly int[] Voices={Crew,Front,AftL,AftR,Upper};

        public Aircraft aircraft;
        public Transform[] nodes=Array.Empty<Transform>();
        public Vector3[] slides=Array.Empty<Vector3>();
        public int[] channel=Array.Empty<int>();
        public UnitPart[] owners=Array.Empty<UnitPart>();
        public Transform[] jacks=Array.Empty<Transform>();          // pairs: end on the airframe, end on the ramp
        public Vector3[] pins=Array.Empty<Vector3>();               // direction to the other end with the ramp shut, axes of the hinge frame
        public UnitPart[] ports=Array.Empty<UnitPart>();            // part of each gun port, by channel
        public UnitPart rampPart;
        public CargoRamp ramp;
        public Transform hook;
        public AudioSource[] voices=Array.Empty<AudioSource>();
        public AudioClip openStart,openStop,closeStart,closeStop;
        static ConfigEntry<KeyboardShortcut> key;

        static readonly AccessTools.FieldRef<BayDoor,float> Hinge=AccessTools.FieldRefAccess<BayDoor,float>("hingeAngle"),Pace=AccessTools.FieldRefAccess<BayDoor,float>("openSpeed"),
            Timer=AccessTools.FieldRefAccess<BayDoor,float>("openTimer");
        static readonly AccessTools.FieldRef<CargoRamp,int> State=AccessTools.FieldRefAccess<CargoRamp,int>("rampState");      // a private enum, Harmony gives it as its number
        static readonly int Opening=Number("opening"),Opened=Number("open"),Closing=Number("closing");
        static int Number(string state)=>Convert.ToInt32(Enum.Parse(AccessTools.Inner(typeof(CargoRamp),"RampState"),state));
        static readonly AccessTools.FieldRef<Aircraft,Unit> Slung=AccessTools.FieldRefAccess<Aircraft,Unit>("slungUnit");

        readonly float[] place=new float[Channels],shown=new float[Channels];
        readonly int[] going=new int[Channels];                     // last direction, for the sounds
        RigRow[] rows=Array.Empty<RigRow>();
        float quick;                                                // opening speed of the native ramp
        bool slow=true,rest,commanded,settled,flown;
        float awake;

        internal static Doors Of(Aircraft a)=>a?a.GetComponent<Doors>():null;
        /// <summary>Gun port of a station of PayloadCatalog.</summary>
        internal static int Port(string station)=>station=="GunFR"?Crew:station=="GunFL"?Front:station=="GunAL"?AftL:station=="GunAR"?AftR:station=="GunRamp"?Ramp0:-1;
        /// <summary>Whether a gun in this port has its field of fire.</summary>
        internal bool Clear(int port)
        {
            if(port<0)return true;
            var part=port==Ramp0?rampPart:ports[port];
            if(!part || part.IsDetached())return false;
            return port==Ramp0?Slope<=PayloadCatalog.RampAir+2f:place[port]>=.98f;
        }
        /// <summary>Slope of the ramp in degrees, plus = toe up.</summary>
        internal float Slope=>PayloadCatalog.RampShut+(PayloadCatalog.RampGround-PayloadCatalog.RampShut)*Ramp.Opening(aircraft);
        /// <summary>A door through which people come and go stands open.</summary>
        internal bool Way=>place[Crew]>.02f || Ramp.Opening(aircraft)>.6f;

        internal static void Install(Aircraft a)
        {
            var c=a.gameObject.AddComponent<Doors>();
            c.aircraft=a;
            if(key==null)key=Plugin.Instance.Config.Bind("Cabin","DoorKey",new KeyboardShortcut(KeyCode.O,KeyCode.LeftAlt),
                "Opens and closes the crew door and the ramp of your own MH-47 on the ground. Only you see it; guns, troops, cargo and stopped engines open them for everybody.");
            var root=a.transform;
            var nodes=new List<Transform>();var slides=new List<Vector3>();var channel=new List<int>();var owners=new List<UnitPart>();
            var found=new bool[Channels];
            c.ports=new UnitPart[Channels];
            foreach(var row in Rig.Rows)
            {
                int k=Array.IndexOf(Controls,row.control);
                if(k<0 || row.name==RampNode)continue;
                var node=Rigging.Node(row.name);var part=Rigging.Part(row.owner);
                nodes.Add(node);slides.Add(RigFrames.Slide(root,node,row.name));channel.Add(k);owners.Add(part);
                found[k]=true;
                if(!c.ports[k])c.ports[k]=part;
                if(k==Swing)c.hook=node;
            }
            string missing="";
            for(int k=0;k<Channels;k++)if(!found[k])missing+=" "+Controls[k];
            if(missing!="")Log.Error("doors without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.slides=slides.ToArray();c.channel=channel.ToArray();c.owners=owners.ToArray();
            c.ports[Crew]=c.ports[Front]=Rigging.Part("cabin_F");c.ports[AftL]=Rigging.Part("gunbay_L");c.ports[AftR]=Rigging.Part("gunbay_R");
            c.rampPart=Rigging.Part("ramp");c.ramp=a.GetComponentInChildren<CargoRamp>(true);
            if(!c.ramp)throw new InvalidOperationException("MH-47 has no cargo ramp");
            c.Jacks(root);
            c.Sounds();
            a.gameObject.AddComponent<CargoWay>().aircraft=a;
        }
        void Jacks(Transform root)
        {
            var ends=new List<Transform>();var way=new List<Vector3>();
            foreach(string k in PylonRack.Sides)
            {
                string n="MH47_RampJack_"+k;
                if(!Rigging.IsRow(n+"0") || !Rigging.IsRow(n+"1")){Log.Warn("ramp jack "+k+" is missing in the rig");continue;}
                Transform up=Rigging.Node(n+"0"),low=Rigging.Node(n+"1");
                ends.Add(up);way.Add(up.parent.InverseTransformDirection(low.position-up.position));
                ends.Add(low);way.Add(low.parent.InverseTransformDirection(up.position-low.position));
            }
            jacks=ends.ToArray();pins=way.ToArray();
        }
        void Sounds()
        {
            var hatch=StockParts.First<BayDoor>(StockParts.Tiltwing,d=>!(d is CargoRamp) && d.name=="ramp_upper_hinge");
            var big=StockParts.First<CargoRamp>(StockParts.Tiltwing);
            AudioSource pattern=null;
            if(hatch)
            {
                pattern=Fields.Get<AudioSource>(hatch,"doorAudioSource");
                openStart=Fields.Get<AudioClip>(hatch,"openStartSound");closeStart=Fields.Get<AudioClip>(hatch,"closeStartSound");
            }
            if(big){openStop=Fields.Get<AudioClip>(big,"openStopSound");closeStop=Fields.Get<AudioClip>(big,"closeStopSound");}
            voices=new AudioSource[Channels];
            if(!pattern)return;
            foreach(int k in Voices)
            {
                int i=Array.IndexOf(channel,k);
                if(i>=0)voices[k]=EngineAudio.Copy(pattern,nodes[i].parent,"MH47_DoorSound_"+Controls[k],openStart,false,4f,90f);
            }
        }

        void Awake()
        {
            rows=new RigRow[nodes.Length];
            for(int i=0;i<nodes.Length;i++)rows[i]=RigFrames.Row(nodes[i].name);
            for(int k=0;k<Channels;k++)shown[k]=-9f;
            awake=Time.time;
            if(ramp)quick=Pace(ramp);
        }

        bool Loaded(int set)
        {
            var sets=aircraft.weaponManager?aircraft.weaponManager.hardpointSets:null;
            return sets!=null && set<sets.Length && sets[set]!=null && sets[set].mount.WeaponMount;
        }

        /// <summary>The gun on the ramp keeps it open: nobody waits for it to shut.</summary>
        internal bool RampStays=>Loaded(Fit.RampGun);

        void Update()
        {
            if(!aircraft || aircraft.disabled)return;                // a wreck keeps its doors as they are
            if(GameManager.IsLocalAircraft(aircraft) && key.Value.IsDown())commanded=!commanded;
            float speed=aircraft.speed,height=aircraft.radarAlt;
            slow=speed<(slow?SafeSpeed:Again);
            rest=height<Landed && speed<(rest?Rolling:Still);
            flown|=height>Flown;
            if(!rest)commanded=false;                                // the next landing starts with shut doors
            bool troops=Loaded(Fit.HoldFront) || Loaded(Fit.HoldRear),landed=rest && flown && troops && aircraft.Ignition;

            bool down=Tail(landed || rest && commanded || Loaded(Fit.RampGun));
            float turned=Ramp.Opening(aircraft);
            bool forward=Loaded(Fit.FwdGuns),aft=Loaded(Fit.AftGuns);     // at every speed: the gun stands in the opening
            // An aircraft that appears stands with its doors where they belong.
            bool jump=!settled;
            if(Time.time>awake+1f)settled=true;
            Go(Crew,forward || rest && (commanded || troops || !aircraft.Ignition || aircraft.HasEjected()),jump);
            Go(Front,forward,jump);Go(AftL,aft,jump);Go(AftR,aft,jump);
            Go(Upper,down || turned>.02f,jump);
            Go(Flaps,rest && Slope<PayloadCatalog.RampGround+1.5f,false);
            Go(Seats,Loaded(Fit.Hold),jump);
            place[Ramp0]=turned;
            place[Swing]=Hang();
            for(int i=0;i<nodes.Length;i++)
            {
                int k=channel[i];
                if(place[k]==shown[k] || !nodes[i] || !owners[i] || owners[i].IsDetached())continue;
                RigFrames.Set(nodes[i],rows[i],slides[i],k==Ramp0 || k==Swing?place[k]:Mathf.SmoothStep(0f,1f,place[k]));
            }
            Array.Copy(place,shown,Channels);
        }

        /// <summary>Orders to the native ramp. Returns whether it is open or on its way there.</summary>
        bool Tail(bool wanted)
        {
            if(!ramp)return false;                                   // torn off: the game takes the component away
            float goal=(rest?PayloadCatalog.RampGround:PayloadCatalog.RampAir)-PayloadCatalog.RampShut;
            if(Mathf.Abs(Hinge(ramp)-goal)>.05f)
            {
                Hinge(ramp)=goal;
                if(ramp.enabled && State(ramp)==Opened)State(ramp)=Opening;
            }
            if(wanted)
            {
                if(!ramp.enabled || State(ramp)==Closing)ramp.OpenDoor(Keep);
                else if(Timer(ramp)<Keep)Timer(ramp)=Keep;
            }
            // The game leaves it open in the air until the pilot pulls full power. Here it shuts a while after the last load, and at once above the safe airspeed.
            else if(aircraft.networked && ramp.enabled && State(ramp)==Opened && Timer(ramp)<(slow?-Linger:0f))State(ramp)=Closing;
            bool open=ramp.enabled && State(ramp)!=Closing;
            Pace(ramp)=place[Upper]>=1f?quick:0f;                   // the upper door goes first
            return open;
        }

        void Go(int k,bool open,bool jump)
        {
            float want=open?1f:0f,was=place[k];
            if(was==want)return;
            place[k]=jump?want:Mathf.MoveTowards(was,want,Time.deltaTime/Seconds[k]);
            if(jump)return;
            int way=want>was?1:-1;
            if(way!=going[k]){going[k]=way;Say(k,way>0?openStart:closeStart,.7f);}
            if(place[k]==want){going[k]=0;Say(k,way>0?openStop:closeStop,.6f);}
        }
        void Say(int k,AudioClip clip,float volume)
        {
            var s=voices[k];
            if(!s || !clip || aircraft.displayDetail<8f || !s.isActiveAndEnabled)return;
            s.Stop();s.clip=clip;s.volume=volume;s.pitch=1.08f-.03f*k;s.Play();
        }

        // The hook looks at its load, up to 40 degrees fore and aft.
        float Hang()
        {
            var load=Slung(aircraft);
            if(!load || !hook)return Mathf.MoveTowards(place[Swing],0f,Time.deltaTime);
            var to=hook.parent.InverseTransformDirection(load.transform.position-hook.position);
            var up=hook.parent.InverseTransformDirection(aircraft.transform.up);var ahead=hook.parent.InverseTransformDirection(aircraft.transform.forward);
            float aftwards=Mathf.Atan2(-Vector3.Dot(to,ahead),Mathf.Max(.1f,-Vector3.Dot(to,up)))*Mathf.Rad2Deg;
            return Mathf.MoveTowards(place[Swing],Mathf.Clamp(aftwards/40f,-1f,1f),2f*Time.deltaTime);
        }

        // Jacks between airframe and ramp: they follow the part, which has its own body near the player.
        void LateUpdate()
        {
            if(!aircraft || aircraft.displayDetail<2f)return;
            for(int i=0;i<jacks.Length;i++)
            {
                var me=jacks[i];var other=jacks[i^1];
                if(!me || !other)continue;
                Vector3 from=pins[i],to=me.parent.InverseTransformDirection(other.position-me.position);
                from.x=to.x=0f;
                me.localRotation=Quaternion.Euler(Vector3.SignedAngle(from,to,Vector3.right),0f,0f);
            }
        }
    }

    /// <summary>
    /// Way of the cargo out of the aircraft. The game slides a load level along the floor until it lies behind the hold, then makes the real unit where the load is, with its
    /// attitude. Behind this hold the floor ends at the hinge of the ramp and the tail comes down to .86 m: a level load would go through it. So a leaving load tips about the edge
    /// of the floor onto the ramp (numbers and proof: Source/pack_payloads.py). The game reads and writes only the way aft, height and attitude are free.
    /// Loads that the game carries a hand above the floor are set down on it.
    /// </summary>
    public sealed class CargoWay : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<UnitCargo,List<CarriedUnit>> Units=AccessTools.FieldRefAccess<UnitCargo,List<CarriedUnit>>("carriedUnits");
        static readonly AccessTools.FieldRef<UnitCargo,CarriedUnit> Leaving=AccessTools.FieldRefAccess<UnitCargo,CarriedUnit>("currentlyDeployingUnit");
        public Aircraft aircraft;
        UnitCargo hold;
        WeaponManager manager;
        int seen;
        float next;
        void Awake()
        {
            manager=aircraft?aircraft.weaponManager:null;
            if(manager)manager.OnWeaponsLoaded+=Find;
        }
        void Start()=>Find();
        void OnDestroy(){if(manager)manager.OnWeaponsLoaded-=Find;}
        void Find()
        {
            seen=-1;hold=null;
            if(!manager || manager.hardpointSets.Length<=Fit.Hold)return;
            var item=manager.hardpointSets[Fit.Hold].hardpoints[0].GetSpawnedPrefab();
            if(item)item.TryGetComponent(out hold);
        }
        // A computer pilot pulls once at the end of an air drop and turns away: one vehicle would go and the rest come home, because the stock transports have one hold for each vehicle.
        // For it the others follow the first one out. On the ground it pulls every second by itself.
        void Follow()
        {
            float now=Time.timeSinceLevelLoad;
            if(now<next || !aircraft.IsServer || aircraft.Player || aircraft.disabled || aircraft.radarAlt<30f)return;
            next=now+1f;
            var pilot=aircraft.pilots.Length>0?aircraft.pilots[0]:null;
            if(!pilot || pilot.playerControlled || pilot.flightInfo.LastCargoDelivery<=0f || now>pilot.flightInfo.LastCargoDelivery+20f)return;
            hold.ServerCargoDrop();
        }
        static float Height(CarriedUnit unit)
        {
            var kind=unit.GetDefinition();
            float h=kind.spawnOffset.y;
            foreach(var row in PayloadCatalog.Sink)if(row.key==kind.jsonKey)return h-row.down;
            return h;
        }
        void LateUpdate()
        {
            if(!hold)return;
            var list=Units(hold);
            if(list!=null && list.Count!=seen)
            {
                seen=list.Count;
                foreach(var unit in list)
                    if(unit){var p=unit.transform.localPosition;p.y=Height(unit);unit.transform.localPosition=p;}
            }
            var load=Leaving(hold);
            if(!load || !load.gameObject.activeSelf){if(list!=null && list.Count>0)Follow();return;}
            var at=load.transform.localPosition;
            float s=PayloadCatalog.Hold.S-at.z,y=Height(load);          // middle of the load, metres aft of the nose
            float t=PayloadCatalog.Tip*Mathf.Clamp01((s-PayloadCatalog.TipFrom)/(PayloadCatalog.TipTo-PayloadCatalog.TipFrom))*Mathf.Deg2Rad;
            float along=(s-PayloadCatalog.EdgeS-y*Mathf.Sin(t))/Mathf.Cos(t);
            at.y=PayloadCatalog.EdgeH-PayloadCatalog.Hold.H-along*Mathf.Sin(t)+y*Mathf.Cos(t);
            load.transform.localPosition=at;
            load.transform.localRotation=Quaternion.Euler(-t*Mathf.Rad2Deg,0f,0f);
        }
    }
}
