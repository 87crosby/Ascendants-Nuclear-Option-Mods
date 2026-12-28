using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    // A section whose link has gone counts as lost once it is .5 m from its place. That was the rule of the game up to 0.34.6. Since 0.35 AeroPart.CheckAttachment
    // also wants 10 degrees between its nose and that of its carrier: a section that falls away level never counts, keeps its lift, its lamps and its fuel, and stays in the
    // mass of the aircraft. This class asks only for sections that really hang on nothing any more, so a springy joint cannot set it off, and then
    // takes the way of the game (Unit.BreakPart). It sleeps until a link breaks. Copies of other machines have no links and get the order over the network.
    public sealed class TornParts : MonoBehaviour
    {
        const float Gap = .5f;
        const int Patience = 60;                            // steps that a link without strength, or one that is not cleared away yet, may still be there
        static readonly FieldInfo Attached = AccessTools.Field(typeof(UnitPart), "attachInfo"), Broken = AccessTools.Field(Attached.FieldType, "Broken");
        static readonly AccessTools.FieldRef<AeroPart, float> Streamlining = AccessTools.FieldRefAccess<AeroPart, float>("streamlining");

        public Aircraft aircraft;
        public AeroPart[] parts, carriers;                  // side by side
        readonly List<int> loose = new List<int>(), age = new List<int>();
        AeroPart ramp;                                      // the one section on a hinge and no fixed link
        Vector3[] seats;                                    // place of each section in its carrier when the link broke

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> all)
        {
            var c = a.gameObject.AddComponent<TornParts>();
            var parts = new List<AeroPart>(); var carriers = new List<AeroPart>();
            foreach (var p in all.Values)
                if (p.transform.parent && p.transform.parent.TryGetComponent<AeroPart>(out var carrier)) { parts.Add((AeroPart)p); carriers.Add(carrier); }
            c.aircraft = a; c.parts = parts.ToArray(); c.carriers = carriers.ToArray();
        }
        void Awake()
        {
            enabled = false;
            seats = new Vector3[parts.Length];
            foreach (var p in parts) p.onJointBroken += Watch;
            ramp = System.Array.Find(parts, p => p.Joints.Length == 0);
            if (ramp) ramp.onApplyDamage += Hinge;
        }
        void OnDestroy()
        {
            foreach (var p in parts) if (p) p.onJointBroken -= Watch;
            if (ramp) ramp.onApplyDamage -= Hinge;
        }
        void Hinge(UnitPart.OnApplyDamage hit) { if (aircraft.LocalSim && !aircraft.simplePhysics) Ramp.Weaken(ramp); }
        /// <summary>Second links of other sections (Flight.Tie) must not hold a section that has lost its own.</summary>
        internal static void Untie(AeroPart[] all, UnitPart lost)
        {
            foreach (var p in all)
            {
                if (!p) continue;
                foreach (var link in p.Joints)
                    if (link.tensor && link.joint && link.connectedPart == lost) { link.joint.breakForce = 0f; link.joint.breakTorque = 0f; }
            }
        }
        // From OnJointBreak, inside the physics step, and from SpawnFragments, which only takes the strength of the link: then the link breaks one step later and calls again.
        void Watch(UnitPart part)
        {
            int i = System.Array.IndexOf(parts, part);
            if (i < 0 || aircraft.simplePhysics || !carriers[i] || loose.Contains(i)) return;
            Untie(parts, part);
            seats[i] = carriers[i].transform.InverseTransformPoint(part.transform.position);
            loose.Add(i); age.Add(0);
            enabled = true;
        }
        void FixedUpdate()
        {
            for (int k = loose.Count - 1; k >= 0; k--)
            {
                int i = loose[k];
                var p = parts[i];
                if (p && carriers[i] && p.rb && !aircraft.simplePhysics && !(bool)Broken.GetValue(Attached.GetValue(p)))
                {
                    if (p.TryGetComponent<Joint>(out _))
                    {
                        if (++age[k] < Patience) continue;
                        loose.RemoveAt(k); age.RemoveAt(k);
                        continue;
                    }
                    if ((carriers[i].transform.InverseTransformPoint(p.transform.position) - seats[i]).sqrMagnitude < Gap * Gap) continue;
                    if (Streamlining(p) > 0f) carriers[i].ModifyDrag(Streamlining(p));
                    aircraft.BreakPart(p.id, p.rb.velocity, p.transform.position - aircraft.transform.position);
                }
                loose.RemoveAt(k); age.RemoveAt(k);
            }
            if (loose.Count == 0) enabled = false;
        }
    }
}
