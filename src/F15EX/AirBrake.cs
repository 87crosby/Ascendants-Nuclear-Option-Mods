using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// The one speed brake: a panel on the back, hinged at its front edge (R23). The native Airbrake (throttle closed) turns the panel node
    /// and gives the drag. This component aims the ram at the panel, keeps the angle for the pages and opens the pit for Interior.
    /// Badly hit, the panel stays where it is and keeps its drag until the hub is repaired. The hub carries everything, so nothing tears it off.
    /// It may open in the flare of the AI (throttle closed): 1 m/s slower and .06 m/s more sink at contact, no other change (offline).
    /// </summary>
    public sealed class AirBrake : MonoBehaviour
    {
        const string PanelNode = "F15EX_Brake", RamNode = "F15EX_BrakeRam", RodNode = "F15EX_BrakeRod";
        internal const float OpenSpeed = .5f, DragAmount = 1.2f;    // share per second; drag = DragAmount * density * V^2 at full angle
        // Upper pin of the ram on the closed panel (station, height): BRAKE_HEAD of Source/Art/rig.py.
        const float HeadStation = 9.940f, HeadHeight = .9909f;
        public Transform panel, ram, rod;
        public Airbrake native;
        public UnitPart owner;
        public Interior interior;
        public float full;                                          // degrees
        public Vector3 head, aim, stroke;                           // pin in panel axes; pin seen from the ram, frame of the ram; way of the rod
        const float JamPoints = 25f;                                // hit points of the hub, as FlightControlHealth
        static readonly AccessTools.FieldRef<Airbrake, float> Speed = AccessTools.FieldRefAccess<Airbrake, float>("openSpeed");
        float written = -1f;
        /// <summary>The ram is shot: the panel does not move.</summary>
        public bool Jammed { get; private set; }
        /// <summary>0 closed, 1 fully open: from the panel itself, so a jammed panel reads true.</summary>
        public float Open { get; private set; }

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var hub = parts["F15EX"];
            var own = a.gameObject.AddComponent<AirBrake>();
            own.owner = hub;
            own.panel = Rigging.Node(PanelNode); own.ram = Rigging.Node(RamNode); own.rod = Rigging.Node(RodNode);
            own.full = RigFrames.Row(PanelNode).full;
            var pin = a.transform.TransformPoint(Flight.Point(0f, HeadStation, HeadHeight));
            own.head = own.panel.InverseTransformPoint(pin);
            own.aim = own.ram.parent.InverseTransformPoint(pin);
            own.stroke = RigFrames.Slide(a.transform, own.rod, RodNode).normalized;
            var brake = own.native = hub.gameObject.AddComponent<Airbrake>();
            Fields.Set(brake, "transforms", new[] { own.panel });
            // Never null: Airbrake.Update walks through the list.
            Fields.Set(brake, "constraints", Array.CreateInstance(AccessTools.Field(typeof(Airbrake), "constraints").FieldType.GetElementType(), 0));
            Fields.Set(brake, "part", hub);
            Fields.Set(brake, "aircraft", a);
            Fields.Set(brake, "maxAngle", own.full);
            Fields.Set(brake, "openSpeed", OpenSpeed);
            Fields.Set(brake, "dragAmount", DragAmount);
            Voice(brake, hub.gameObject);
        }
        // The KR-67 has no speed brake and so no sound for one: rush of air of the FS-12, copied to our panel.
        static void Voice(Airbrake brake, GameObject hub)
        {
            var stock = Plugin.Book.aircraft.FirstOrDefault(d => d && d.jsonKey == "Fighter1" && d.unitPrefab);
            var from = stock ? stock.unitPrefab.GetComponentInChildren<Airbrake>(true) : null;
            var source = from ? Fields.Get<AudioSource>(from, "airbrakeSound") : null;
            if (!source) { Log.Warn("No stock speed brake sound found, ours is silent"); return; }
            var own = EngineSound035.Copy(source, hub);
            own.playOnAwake = false;
            Fields.Set(brake, "airbrakeSound", own);
            foreach (var name in new[] { "volumeMultiplier", "maxVolumeSpeed", "pitchMin", "pitchMax" })
                Fields.Set(brake, name, Fields.Get<float>(from, name));
        }
        void Start()
        {
            owner.onApplyDamage += Struck;
            InvokeRepeating(nameof(Check), 1f, 1f);                 // a repair raises no event
        }
        void OnDestroy() { if (owner) owner.onApplyDamage -= Struck; }
        void Struck(UnitPart.OnApplyDamage blow) => Check();
        void Check()
        {
            bool stuck = owner.hitPoints <= JamPoints;
            if (stuck == Jammed || !native) return;
            Jammed = stuck;
            Speed(native) = stuck ? 0f : OpenSpeed;
        }
        // After Airbrake.Update, before the picture.
        void LateUpdate()
        {
            if (!panel) { enabled = false; return; }
            float angle = Quaternion.Angle(Quaternion.identity, panel.localRotation);
            if (Mathf.Abs(angle - written) < .01f) return;
            written = angle;
            Open = Mathf.Clamp01(angle / Mathf.Abs(full));
            if (interior) interior.Show(Interior.Brake, angle > .05f);
            if (!ram || !rod) return;
            // The three nodes hang on the hub, so their distance only follows the panel.
            var now = ram.parent.InverseTransformPoint(panel.TransformPoint(head));
            ram.localRotation = Quaternion.Euler(Vector3.SignedAngle(aim, now, Vector3.right), 0f, 0f);
            rod.localPosition = stroke * (now.magnitude - aim.magnitude);
        }
    }
}
