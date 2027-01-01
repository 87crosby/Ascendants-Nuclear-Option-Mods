using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BSO1
{
    /// <summary>
    /// The AEW radar fin: a weapon mount for the dorsal station, built from the stock "Radome1" (its AeroPart, joint and Radar) with the fin art of this aircraft.
    /// The game does the rest: the mount becomes the radar of the aircraft, sees all round and shares its tracks with the faction.
    /// Radar tracks are aircraft and missiles only, as for every radar of the game. The surface picture uses the detector's second search
    /// (line of sight, slow units), which the stock radomes leave switched off.
    /// </summary>
    internal static class RadarFin
    {
        internal const string Key = "BSO1_RADARFIN", Title = "Dorsal AEW radar";
        internal const float LimitMach = 1.3f, Mass = 3000f, DragArea = .9f;
        // Stock: fighters 40-50 km, Radome1 100 km, the array of the CargoJet1 150 km.
        internal const float AirRange = 160000f, SurfaceRange = 60000f;
        internal const float NoseRange = 70000f, NoseCone = 60f;
        /// <summary>What comes off with the fin. The rest of the mass is power supply, coolant and consoles inside.</summary>
        internal const float FinMass = 900f;
        // A vehicle is visible at 5-6 km to a plain observer, a ship at 15-50 km. Times 8: vehicles at 40-48 km, ships at the full range.
        const float SurfaceGain = 8f, SurfaceSpeed = 80f;
        const float Echo = .18f, Joint = 260000f;

        /// <summary>A fin was loaded for this flight. Stays true when it is shot off, so that a display can say so.</summary>
        internal static bool Fitted(Aircraft a) => a && a.TryGetComponent<RadarFinLink>(out var l) && l.loaded;
        /// <summary>The fin still stands on the back. For drag and limits.</summary>
        internal static bool Attached(Aircraft a) => a && a.TryGetComponent<RadarFinLink>(out var l) && l.loaded && l.fin && !l.fin.off;
        /// <summary>Its radar can work. Switched off by the pilot is still alive.</summary>
        internal static bool Alive(Aircraft a) => Attached(a) && Set(a);
        internal static float Range(Aircraft a) => Alive(a) ? Set(a).GetRadarRange() : 0f;
        static Radar Set(Aircraft a) => a.GetComponent<RadarFinLink>().fin.radar;

        /// <summary>The attack radar in the nose: more reach and a wider sweep than the donor fighter, and it goes with the nose.</summary>
        internal static void Nose(Aircraft a, UnitPart nose)
        {
            var set = a.GetComponentsInChildren<Radar>(true).FirstOrDefault();
            if (!set) { Debug.LogError("[BSO-1] The donor has no nose radar."); return; }
            var p = set.RadarParameters;
            p.maxRange = NoseRange; p.clutterFactor = .12f;
            set.RadarParameters = p;
            Fields.Set(set, "radarCone", NoseCone);
            Fields.Set(set, "jamTolerance", .75f);
            Fields.Set(set, "powerDraw", 5f);
            Fields.Set(set, "part", nose);
            a.gameObject.AddComponent<RadarFinLink>().nose = set;
        }

        /// <summary>Builds the mount and puts it into the book. Runs before the game indexes its mounts.</summary>
        internal static WeaponMount Register(Encyclopedia book, Transform library, UnitPart fin)
        {
            var known = book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == Key);
            if (known) return known;
            var native = book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == "Radome1");
            if (!native || !native.prefab || !native.info) throw new InvalidOperationException("stock mount Radome1 is missing");
            var root = Object.Instantiate(native.prefab, library, false);           // the library is inactive: nothing wakes up
            root.name = Key;
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var part = root.GetComponent<AeroPart>();
            var radar = root.GetComponentInChildren<Radar>(true);
            if (!part || !radar) throw new InvalidOperationException("Radome1 has no AeroPart or no Radar");
            var scanner = Fields.Get<Transform>(radar, "scanner");
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<Renderer>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<ColorableMount>(true)) Object.DestroyImmediate(c);   // painted like the aircraft
            // Everything of the donor but the scan point goes, the turning dome with it.
            foreach (var child in root.transform.Cast<Transform>().Where(c => c != scanner && !scanner.IsChildOf(c)).ToArray()) Object.DestroyImmediate(child.gameObject);
            scanner.SetParent(root.transform, false);
            scanner.SetLocalPositionAndRotation(new Vector3(0, PayloadCatalog.FinScan, 0), Quaternion.identity);

            var station = Station;
            var view = Object.Instantiate(Model.Option("radarfin"), root.transform, false);     // drawn and hulled in aircraft coordinates
            view.name = "BSO1_RadarFin_Art";
            view.transform.SetLocalPositionAndRotation(-station, Quaternion.identity);
            view.SetActive(true);
            // Hits only count on the object that carries the part, so the hull moves there.
            var drawn = view.GetComponentInChildren<MeshCollider>(true);
            if (!drawn || !drawn.sharedMesh) throw new InvalidOperationException("the radar fin has no hull");
            var hull = root.AddComponent<MeshCollider>();
            hull.sharedMaterial = drawn.sharedMaterial;
            hull.convex = true;
            hull.sharedMesh = Moved(drawn.sharedMesh, root.transform.worldToLocalMatrix * drawn.transform.localToWorldMatrix);
            root.layer = drawn.gameObject.layer;
            foreach (var c in view.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

            // Middle of the fin: centre of its mass and point where the air takes hold. Flight.ApplyMass reads this name.
            var middle = new GameObject("BSO1_MassFrame") { layer = root.layer }.transform;
            middle.SetParent(root.transform, false);
            middle.localPosition = new Vector3(0, PayloadCatalog.FinMiddle, -PayloadCatalog.FinAft);
            part.mass = FinMass;
            part.dragArea = 0;                                      // Flight counts DragArea while the fin is on, with its share of wave drag
            Fields.Set(part, "wingArea", 0f);
            Fields.Set(part, "centerOfMass", middle);
            Fields.Set(part, "liftNormal", middle);
            Fields.Set(part, "armorProperties", Fields.Get<ArmorProperties>(fin, "armorProperties"));       // skin like that of the tail fin
            Fields.Set(part, "impactDamage", Fields.Get<ImpactDamage>(fin, "impactDamage"));
            // The list still names the renderers of the dome that are gone, and the game reads every entry when the part breaks off. The skin of the fin
            // shows damage like that of the airframe: only a material with _HitPoints belongs here, on the Lit route none.
            var look = Fields.Get<DamageMaterial>(part, "damageMaterial");
            if (look == null) Fields.Set(part, "damageMaterial", look = new DamageMaterial());
            look.indices = Array.Empty<byte>();
            look.renderers = view.GetComponentsInChildren<Renderer>(true).Where(v => v.sharedMaterial && v.sharedMaterial.HasProperty("_HitPoints")).ToList();
            var joint = part.Joints[0];
            joint.connectedPart = null;                             // the game takes the part under the station
            joint.solverIterations = 6; joint.breakForce = joint.breakTorque = Joint;
            part.Joints = new[] { joint };

            var sees = radar.RadarParameters;
            sees.maxRange = AirRange;
            radar.RadarParameters = sees;                           // sensitivity, clutter and Doppler stay those of Radome1
            Fields.Set(radar, "part", part);
            Fields.Set(radar, "powerDraw", 12f);
            Fields.Set(radar, "visualRange", SurfaceRange);
            Fields.Set(radar, "magnification", SurfaceGain);
            Fields.Set(radar, "maxSpeed", SurfaceSpeed);
            var turning = AccessTools.Field(typeof(Radar), "rotators") ?? throw new MissingFieldException("Radar", "rotators");
            turning.SetValue(radar, Array.CreateInstance(turning.FieldType.GetElementType(), 0));

            var link = root.AddComponent<RadarFinPart>();
            link.part = part; link.radar = radar; link.hull = hull;

            var mount = Object.Instantiate(native);
            mount.name = mount.jsonKey = Key;
            mount.prefab = root;
            mount.info = Object.Instantiate(native.info);
            mount.info.name = Key;
            mount.info.weaponName = mount.mountName = Title;
            mount.info.description = mount.description = "Side-looking arrays in a fin on the back. Finds aircraft all round at up to 160 km and ships and vehicles in line of sight at up to 60 km, and shares every track with the faction. Limits the aircraft to Mach 1.3. All bays stay in use.";
            mount.emptyMass = mount.mass = Mass;
            mount.emptyDrag = mount.drag = 0;
            mount.emptyRCS = mount.RCS = Echo;
            mount.emptyCost = 25f;
            mount.colorable = false;
            Fields.Set(mount, "disabled", false);
            Fields.Set(mount, "isEventContent", false);
            book.weaponMounts.Add(mount);
            return mount;
        }

        internal static Vector3 Station => new Vector3(0, PayloadCatalog.StationH[Fit.Dorsal], Rig.Datum - PayloadCatalog.StationS[Fit.Dorsal]);
        static Mesh Moved(Mesh from, Matrix4x4 by)
        {
            var mesh = new Mesh { name = "BSO1_RadarFin_Hull" };
            mesh.SetVertices(from.vertices.Select(v => by.MultiplyPoint3x4(v)).ToList());
            mesh.SetTriangles(from.triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>On every BSO-1: the nose radar and, when loaded, the fin.</summary>
    public sealed class RadarFinLink : MonoBehaviour
    {
        public Radar nose;
        internal RadarFinPart fin;
        internal bool loaded;
    }

    /// <summary>
    /// On the mounted fin. The stock radome keeps looking after it was shot off, because its radar never hears about damage. This one stops with its part and
    /// gives the job back to the nose radar. It also keeps the weight right: the game books the whole mount on the hub and the part a second time.
    /// </summary>
    public sealed class RadarFinPart : MonoBehaviour
    {
        public AeroPart part;
        public Radar radar;
        public MeshCollider hull;
        internal bool off;
        UnitPart hub;
        Aircraft aircraft;
        RadarFinLink link;
        bool booked;

        void Awake()
        {
            var under = transform.parent ? transform.parent.parent : null;
            hub = under ? under.GetComponent<UnitPart>() : null;
            aircraft = hub ? hub.parentUnit as Aircraft : null;
            if (!aircraft || !aircraft.TryGetComponent(out link)) { Debug.LogError("[BSO-1] The radar fin hangs on something that is not a BSO-1."); return; }
            name = "radarfin";
            link.fin = this; link.loaded = true;
            if (hub.rb) { hub.ModifyMass(-RadarFin.FinMass); booked = true; }
            part.onApplyDamage += Hit;
            part.OnDetach += Off;
        }
        void Start()
        {
            if (!aircraft) return;
            // Loose, the fin stands inside the hulls of its neighbours. It must not be thrown off by them.
            foreach (var other in aircraft.GetComponentsInChildren<Collider>(true).Concat(aircraft.partLookup.Where(p => p).SelectMany(p => p.GetComponents<Collider>())).Distinct())
                if (other != hull && other.enabled && other.gameObject.activeInHierarchy && !other.isTrigger) Physics.IgnoreCollision(hull, other);
            var body = part.rb;
            if (!body || body.gameObject != gameObject) return;
            body.solverIterations = Flight.PositionPasses; body.solverVelocityIterations = Flight.VelocityPasses;
        }
        void Hit(UnitPart.OnApplyDamage e) { if (e.detached || e.hitPoints <= 0) Stop(); }
        void Off(UnitPart _)
        {
            if (off) return;
            off = true;
            Stop();
            // The boxes inside the body stay with the numbers of the mount: all of it leaves, so that the aircraft weighs what it did without the fin.
            float rest = RadarFin.Mass - RadarFin.FinMass;
            if (booked && hub && hub.rb) { hub.ModifyMass(-rest); part.ModifyMass(rest); }
            part.dragArea = 2 * RadarFin.DragArea;                  // the game halves it
            var mount = aircraft.weaponManager.hardpointSets[Fit.Dorsal].mount.WeaponMount;
            if (mount) aircraft.ModifyRCS(-mount.emptyRCS);
            aircraft.weaponManager.InvokeOnStationFired();
        }
        void Stop()
        {
            if (!radar) return;
            bool on = radar.activated && (!aircraft.radar || aircraft.radar == radar);
            var set = radar;
            radar = null;
            if (link.nose) link.nose.activated = on;                // the game switched it off when the fin took over
            AccessTools.Method(typeof(TargetDetector), "DisableTargetDetector").Invoke(set, null);
        }
        void OnDestroy()
        {
            if (!link || link.fin != this) return;
            link.fin = null;
            if (off) return;
            link.loaded = false;
            if (booked && hub && hub.rb) hub.ModifyMass(RadarFin.FinMass);      // the game takes the whole mount off
        }
    }
}
