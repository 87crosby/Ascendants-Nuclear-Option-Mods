using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Follows the health of every part and shows one of four shared finishes on its hardware, lettering and glass
    /// (clean, under 82, 55, 24 hp). Outside skin on the native route is driven by the game through damageMaterial; here
    /// it only gets its clean shared material back after a repair, because Repair does not write _HitPoints.
    /// Unity remaps the flat reference arrays on each clone. Physics may unlink a part before Start; its renderers stay listed.
    /// </summary>
    public sealed class Weathering:MonoBehaviour
    {
        public UnitPart[] regions;
        public MeshRenderer[] renderers;    // sorted by region
        public int[] first,kind;            // renderers of region i are first[i] .. first[i+1]-1
        public Material skin;               // set on the native route only
        public Material[] paint,mech,palette,glass,lamps,polished;
        const int NativeSkin=0,LitSkin=1,Hardware=2,Lettering=3,Pane=4,Lens=5,Metal=6;
        int[] stage;
        bool[] hit;

        internal static void Install(Aircraft a,Paintwork look,Dictionary<UnitPart,List<MeshRenderer>> worn)
        {
            var w=a.gameObject.AddComponent<Weathering>();
            w.skin=look.Native?look.Skin:null;
            w.paint=look.Paint;w.mech=look.Mech;w.palette=look.Palette;w.glass=look.Glass;w.lamps=look.Lamps;w.polished=look.Polished;
            w.regions=worn.Keys.ToArray();
            w.first=new int[w.regions.Length+1];
            var all=new List<MeshRenderer>();
            for(int i=0;i<w.regions.Length;i++){all.AddRange(worn[w.regions[i]]);w.first[i+1]=all.Count;}
            w.renderers=all.ToArray();
            w.kind=all.Select(r=>r.sharedMaterial==look.Skin?look.Native?NativeSkin:LitSkin:
                r.sharedMaterial==look.Mech[0]?Hardware:r.sharedMaterial==look.Palette[0]?Lettering:r.sharedMaterial==look.Lamps[0]?Lens:
                r.sharedMaterial==look.Polished[0]?Metal:Pane).ToArray();
        }

        // Emission of the lettering by day and by night. Night is the value measured in game on the sibling aircraft
        // (104 of 255 on the switch captions); the old fixed .41 gave about half of that.
        internal const float Day=.3f,Night=1.6f;
        /// <summary>0 by day, 1 by night, from the hour of the mission.</summary>
        internal static float Dark(float hour)=>Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour));
        /// <summary>The same for the hour of the running mission. Noon where there is none (menu).</summary>
        internal static float DarkNow=>Dark(HourNow);
        static float HourNow{get{var world=NetworkSceneSingleton<LevelInfo>.i;return world ? Mathf.Repeat(world.timeOfDay,24f) : 12f;}}
        static Material lettered;static float shown;
        /// <summary>The crew turns the panel lamps up as the light goes, without power they are out. One shared material set, so the An-225 whose
        /// cockpit the camera is in sets it for all (StandbyInstruments).</summary>
        internal void Backlight(float hour)
        {
            dark=!Powered;
            Light(dark ? 0f : Mathf.Lerp(Day,Night,Dark(hour)));
        }
        Aircraft plane;
        bool dark;                          // this aircraft holds the shared lettering dark
        /// <summary>Electrical power of the flight deck, the condition of Displays.online.</summary>
        bool Powered=>plane && plane.cockpit && !plane.cockpit.IsDetached() && plane.cockpit.hitPoints>0;
        /// <summary>StandbyInstruments stops at a torn cockpit, so a dead one is watched here. The other An-225s get their light back as soon as
        /// the camera has left it.</summary>
        void Deck()
        {
            bool dead=!Powered;
            if(!dead && !dark)return;
            var eye=Camera.main;
            bool near=dead && eye && plane && plane.cockpit && (eye.transform.position-plane.cockpit.transform.position).sqrMagnitude<=400f;
            if(near)Backlight(HourNow);
            else if(dark)Relight();
        }
        void Relight(){dark=false;Light(Mathf.Lerp(Day,Night,DarkNow));}
        void Light(float level)
        {
            if(palette==null || !palette[0] || lettered==palette[0] && Mathf.Abs(level-shown)<.004f)return;
            lettered=palette[0];shown=level;
            for(int i=0;i<palette.Length;i++)palette[i].SetColor("_EmissionColor",Color.white*(level*DamageFinishes.Backlight[i]));
        }

        internal static int Stage(float hp,bool detached)=>hp<24f?3:hp<55f?2:hp<82f||detached?1:0;

        void Start()
        {
            stage=new int[regions.Length];hit=new bool[regions.Length];plane=GetComponent<Aircraft>();
            InvokeRepeating(nameof(Refresh),Random.Range(.05f,.30f),.25f);
        }
        void Refresh()
        {
            Deck();
            for(int i=0;i<regions.Length;i++)
            {
                var part=regions[i];
                if(!part)continue;
                float hp=part.hitPoints;
                bool hurt=hp<99.99f;
                int next=Stage(hp,part.IsDetached());
                if(next!=stage[i]){stage[i]=next;Show(i,next);}
                if(hit[i] && !hurt)Clean(i);
                hit[i]=hurt;
            }
        }
        void Show(int region,int level)
        {
            for(int k=first[region];k<first[region+1];k++)
            {
                if(!renderers[k] || kind[k]==NativeSkin)continue;
                var set=kind[k]==LitSkin?paint:kind[k]==Hardware?mech:kind[k]==Lettering?palette:kind[k]==Lens?lamps:kind[k]==Metal?polished:glass;
                renderers[k].sharedMaterial=set[Mathf.Min(level,set.Length-1)];
            }
        }
        void OnDestroy()
        {
            if(dark)Relight();
            if(hit!=null)for(int i=0;i<regions.Length;i++)if(hit[i])Clean(i);
        }
        void Clean(int region)
        {
            if(!skin)return;
            for(int k=first[region];k<first[region+1];k++)
            {
                if(!renderers[k] || kind[k]!=NativeSkin)continue;
                var own=renderers[k].sharedMaterial;
                if(own==skin)continue;
                renderers[k].sharedMaterial=skin;
                Destroy(own);               // the private copy that ApplyDamage made
            }
        }
    }
}
