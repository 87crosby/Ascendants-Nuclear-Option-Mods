using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Leaves out what nobody can see, about a third of the near meshes. Legs and wheels behind shut doors and the frames behind the skin are drawn
    /// only while a door is open or the airframe is damaged; levers, lamps and the mission cabin only for a camera close to the flight deck.
    /// Stores behind shut bay doors are the business of BayController.
    /// </summary>
    public sealed class Unseen : MonoBehaviour
    {
        const float Near = 45f;                                      // metres from the eyes of the pilot to the camera
        Aircraft aircraft;
        GearLeg[] legs;
        BayController bays;
        UnitPart[] parts;
        Transform eye;
        Renderer[] shut = Array.Empty<Renderer>(), small = Array.Empty<Renderer>();
        internal bool shutHidden, smallHidden;                       // read by the tests
        int at, sound;                                               // next part to look at, whole parts in a row

        // Everything is still below the root here; the game separates the parts later.
        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            bays = GetComponent<BayController>();
            legs = GetComponentsInChildren<GearLeg>(true);
            parts = GetComponentsInChildren<UnitPart>(true);
            eye = aircraft.cockpitViewPoint;
            var hidden = new HashSet<Renderer>();
            foreach (var leg in legs) leg.Carried(hidden);
            var flightDeck = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                string name = r.name;
                if (name.StartsWith("cockpit_BSO1", StringComparison.Ordinal))
                {
                    char next = name.Length > 12 ? name[12] : '_';
                    if (next != '_') flightDeck.Add(r);              // cockpit_BSO1Pedal.., not cockpit_BSO1_Door..
                }
                else if (name.Contains("_BSO1In")) hidden.Add(r);
            }
            shut = hidden.ToArray(); small = flightDeck.ToArray();
            foreach (var p in parts) { p.onApplyDamage += Hit; p.OnDetach += Lost; }
        }
        void OnDestroy()
        {
            if (parts == null) return;
            foreach (var p in parts) if (p) { p.onApplyDamage -= Hit; p.OnDetach -= Lost; }
        }
        void Hit(UnitPart.OnApplyDamage _) => sound = 0;
        void Lost(UnitPart _) => sound = 0;

        void LateUpdate()
        {
            if (parts.Length == 0) return;
            // One part a frame: a repair is seen by this alone, a hit also by the events.
            var p = parts[at]; at = (at + 1) % parts.Length;
            if (!p || p.IsDetached() || p.hitPoints < 99.9f) sound = 0; else if (sound < parts.Length) sound++;
            bool closed = sound >= parts.Length;
            for (int i = 0; closed && i < legs.Length; i++) closed = legs[i] && legs[i].fraction == 1f;
            for (int b = 0; closed && b < StoreBay.Count; b++) { float k = bays ? bays.Openness(b) : -1f; closed = k >= 0f && k < .002f; }
            if (closed != shutHidden) Set(shut, shutHidden = closed);

            var view = SceneSingleton<CameraStateManager>.i;
            bool far = view && eye && (view.transform.position - eye.position).sqrMagnitude > Near * Near;
            if (far != smallHidden) Set(small, smallHidden = far);
        }
        static void Set(Renderer[] list, bool off)
        {
            for (int i = 0; i < list.Length; i++) if (list[i]) list[i].forceRenderingOff = off;
        }
    }
}
