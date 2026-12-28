using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Passes hits on the lowered boom to its aircraft part (L37). The game looks for IDamageable on the object of the collider
    /// that was hit, and the hull of the part stays in the stowed pose. So the moving node carries a capsule with this relay.
    /// Stowed in flight: the part hull is live. Lowered, or standing on the ground: only the capsule is, on the layer that
    /// collides with nothing. Broken off: the part hull again.
    /// Blast needs help: the game traces it with a ray that leaves this layer out, so Blast repeats that trace for the capsule.
    /// </summary>
    public sealed class BoomHit : MonoBehaviour, IDamageable
    {
        internal const float Radius = .22f, LoweredFrom = -6f;      // m; degrees below which the boom counts as stowed
        public Aircraft aircraft;
        public UnitPart boom;
        public Collider[] hulls;                                    // all shapes of the part, stowed pose
        public CapsuleCollider capsule;                             // on this object, a child of the moving node

        /// <summary>node = the elevation node of the boom, drawn stowed. axis = direction from its hinge to the nozzle in the aircraft frame.</summary>
        internal static BoomHit Install(Aircraft a, UnitPart boom, Transform node, Vector3 axis, float length)
        {
            var holder = new GameObject("KC46_BoomHit");
            holder.transform.SetParent(node, false);
            holder.transform.rotation = a.transform.rotation * Quaternion.LookRotation(-axis, Vector3.up);
            var hit = holder.AddComponent<BoomHit>();
            hit.aircraft = a; hit.boom = boom;
            hit.capsule = holder.AddComponent<CapsuleCollider>();
            hit.capsule.direction = 2;
            hit.capsule.radius = Radius;
            hit.capsule.height = length;
            hit.capsule.center = Vector3.back * (length * .5f);
            hit.capsule.enabled = false;
            holder.layer = PhysicsLayers.IgnoreCollisions;      // bullets and missiles meet it, bodies do not
            return hit;
        }

        // The part hull is bound after this component, so it is looked up on the live aircraft.
        void Awake()
        {
            // The part may still carry a dead collider of the donor in front of its hulls.
            if (boom && (hulls == null || hulls.Length == 0)) hulls = boom.GetComponents<Collider>().Where(c => c.enabled && !c.isTrigger).ToArray();
            if (boom) boom.OnDetach += Lost;
            Pose(-90f);
        }
        void OnEnable() => live.Add(this);
        void OnDisable() => live.Remove(this);
        void OnDestroy() { if (boom) boom.OnDetach -= Lost; }
        // The game calls this for the boom itself and for every carrier that goes, so it may come twice.
        void Lost(UnitPart part)
        {
            // Lost while lowered or on the ground: the hull was off and has forgotten its ignored pairs, and it stands inside the tail cone.
            // HullContacts lets the two meet again as soon as they are apart.
            HullContacts contacts = null;
            foreach (var hull in hulls)
            {
                if (!hull || hull.enabled) continue;
                hull.enabled = true;
                if (contacts || aircraft && aircraft.TryGetComponent(out contacts)) contacts.Release(hull);
            }
            if (capsule) capsule.enabled = false;
            enabled = false;
        }

        /// <summary>Called with every drawn pose. Elevation in degrees, positive down.</summary>
        internal void Pose(float elevation)
        {
            if (!enabled || !boom || boom.IsDetached()) return;
            bool ground = aircraft && aircraft.gearDeployed && aircraft.radarAlt < 3f;
            bool moving = elevation > LoweredFrom || ground;
            // The capsule comes on before the hull goes off, so the body never stands without a shape.
            if (capsule && moving && !capsule.enabled) capsule.enabled = true;
            HullContacts contacts = null;
            foreach (var hull in hulls)
            {
                if (!hull || hull.enabled != moving) continue;
                hull.enabled = !moving;
                // A collider forgets its ignored pairs while it is off. It stands inside the tail cone, so not one step may pass.
                if (!moving && (contacts || aircraft.TryGetComponent(out contacts))) contacts.Release(hull);
            }
            if (capsule && capsule.enabled != moving) capsule.enabled = moving;
        }

        // ---- blast ----
        static readonly List<BoomHit> live = new List<BoomHit>();
        /// <summary>After every blast of the game (Plugin). Costs nothing while no boom is lowered or parked nearby.</summary>
        internal static void Blast(float blastYield, Vector3 at, PersistentID dealer)
        {
            if (blastYield <= 0f || live.Count == 0) return;
            float power = Mathf.Pow(blastYield, .3333f);
            // A hit can take this boom or another one off the list.
            for (int i = live.Count - 1; i >= 0; i--) if (i < live.Count) live[i].Burst(power, at, dealer);
        }
        // DamageEffects.FragTrace with the capsule as its target: same reach, same armour on the way, same share and shock. Only the aim
        // differs. The game aims at the pivot of a part, here it is the nearest point of a tube of 13 m.
        void Burst(float power, Vector3 at, PersistentID dealer)
        {
            if (!capsule || !capsule.enabled || !boom || boom.IsDetached() || !boom.rb) return;
            var aim = capsule.ClosestPoint(at);
            var way = aim - at;
            float far = way.magnitude, pad = 0f;
            if (far > 20f * power) return;
            var armour = boom.GetArmorProperties();
            if (armour == null) return;
            if (far > .01f)
            {
                var from = at;
                way /= far;
                for (int n = 0; Physics.Linecast(from, aim, out var hit, ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.IgnoreCollisionsMask | (int)PhysicsLayers.MusicAreaMask)); n++)
                {
                    if (n == 9) return;
                    if (hit.collider.TryGetComponent<IDamageable>(out var part)) pad += (part.GetArmorProperties()?.blastArmor ?? 0f) * .1f;
                    else if (!hit.collider.sharedMaterial || hit.collider.sharedMaterial == GameAssets.i.terrainMaterial) return;
                    from = hit.point + way * .1f;
                    if (Vector3.Dot(aim - from, way) <= 0f) break;
                }
            }
            float near = Mathf.Max((far + pad) / power, 1f), pressure = 25000f / (near * near * near);
            var size = capsule.bounds.extents;
            float mean = (size.x + size.y + size.z) * .3333f;
            float share = Mathf.Clamp(Mathf.Max(far * far, power * power) / (mean * mean), 0f, 10f) / (1f + armour.blastArmor * .05f);
            if (power >= .5f) boom.TakeShockwave(at, pressure, power);
            float damage = pressure * Mathf.Clamp01((power * 500f - armour.blastArmor) / (armour.blastArmor * 2f)) - armour.blastArmor;
            if (damage > 0f && aircraft.IsServer) boom.TakeDamage(0f, damage, Mathf.Clamp01(share), 0f, 0f, dealer);
        }

        // ---- measure for test flights: no body and no probe ray meets this layer, so a boom that passes through a receiver leaves no trace otherwise ----
        /// <summary>On = every lowered boom measures, five times a second, how much room is left between its tube and the receiver that it serves. Off in normal play.</summary>
        public static bool MeasureReceiver;
        /// <summary>Metres between the drawn tube and the nearest collider of the receiver, negative = the tube is inside it. +infinity while nothing is measured.</summary>
        public float ReceiverGap { get; private set; } = float.PositiveInfinity;
        /// <summary>Smallest ReceiverGap of this receiver so far.</summary>
        public float ReceiverGapLeast { get; private set; } = float.PositiveInfinity;
        public bool ReceiverOverlap => ReceiverGap < 0f;
        /// <summary>Name of the nearest collider's object, empty while nothing is measured.</summary>
        public string ReceiverGapPart { get; private set; } = "";
        // Radii of the drawn fixed and sliding tube (shape.py BOOM). The nozzle has to touch, so the last metres before it do not count,
        // nor does the shoulder in the tail cone.
        internal const float FixedRadius = 0.215f, SlidingRadius = 0.15f, NozzleFree = .90f, HingeFree = 1f;
        const float MeasureEvery = .2f, MeasureStep = .15f, Far = 25f;
        readonly List<Collider> shapes = new List<Collider>();
        Aircraft measured;
        float nextMeasure;
        /// <summary>Called in every drawn frame while the switch is on. A cast needs no layer here: every collider is asked for its nearest point.</summary>
        internal void Measure(float extension)
        {
            if (Time.time < nextMeasure) return;
            nextMeasure = Time.time + MeasureEvery;
            Aircraft receiver = null;
#if AERIALREFUEL
            receiver = AerialRefuel.AAR.Station(aircraft)?.Session?.Receiver;
#endif
            if (receiver != measured) { measured = receiver; ReceiverGapLeast = float.PositiveInfinity; }
            ReceiverGap = float.PositiveInfinity; ReceiverGapPart = "";
            if (!receiver || !capsule || !capsule.enabled || !boom || boom.IsDetached()) return;
            Vector3 hinge = transform.position, way = -transform.forward;
            float end = capsule.height + extension - NozzleFree, least = Far;
            receiver.GetComponentsInChildren(false, shapes);
            foreach (var shape in shapes)
            {
                // The game answers for these only; the hulls of aircraft are convex.
                if (!shape.enabled || shape.isTrigger || !(shape is BoxCollider || shape is SphereCollider || shape is CapsuleCollider || shape is MeshCollider mesh && mesh.convex)) continue;
                var at = shape.transform;
                var bounds = shape.bounds;
                for (float r = HingeFree; r < end; r += MeasureStep)
                {
                    var p = hinge + way * r;
                    float skin = r < capsule.height - NozzleFree ? FixedRadius : SlidingRadius, room = least + skin + .5f;
                    if (bounds.SqrDistance(p) > room * room) continue;      // .5 m: the bounds are those of the last physics step
                    float gap = (Physics.ClosestPoint(p, shape, at.position, at.rotation) - p).magnitude - skin;
                    if (gap < least) { least = gap; ReceiverGapPart = shape.name; }
                }
            }
            if (least >= Far) return;
            ReceiverGap = least;
            if (least < ReceiverGapLeast) ReceiverGapLeast = least;
        }

        public void TakeDamage(float pierceDamage, float blastDamage, float amountAffected, float fireDamage, float impactDamage, PersistentID dealerID)
        { if (boom) boom.TakeDamage(pierceDamage, blastDamage, amountAffected, fireDamage, impactDamage, dealerID); }
        public void ApplyDamage(float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        { if (boom) boom.ApplyDamage(pierceDamage, blastDamage, fireDamage, impactDamage); }
        public void TakeShockwave(Vector3 origin, float overpressure, float blastPower)
        { if (boom) boom.TakeShockwave(origin, overpressure, blastPower); }
        public void Break(Vector3 velocity, Vector3 relativePos) { if (boom) boom.Break(velocity, relativePos); }
        public ArmorProperties GetArmorProperties() => boom.GetArmorProperties();
        public Unit GetUnit() => aircraft;
        public float GetMass() => boom ? boom.GetMass() : 0f;
        public Transform GetTransform() => transform;
    }
}
