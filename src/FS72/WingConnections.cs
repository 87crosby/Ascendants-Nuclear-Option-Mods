using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace FS72
{
    // Preserve the native Awake registration order and all 84 joint slots.
    // Build the physical connections on the inactive prefab, before Awake
    // subscribes tensor callbacks and before the game creates rigidbodies.
    public sealed class WingConnections : MonoBehaviour
    {
        public AeroPart device, carrier;
        public Vector3 rest;
        public Quaternion orientation;

        internal static void Configure(Dictionary<string,UnitPart> parts, string side)
        {
            AeroPart Part(string group) => (AeroPart)parts[group + side];
            var inner = Part("wing1_");
            var outer = Part("wing2_");
            var tip = Part("wingtip_");
            void Attach(AeroPart panel, AeroPart support, params (AeroPart link, AeroPart tensor)[] links)
            {
                if (panel.Joints.Length != links.Length)
                    throw new InvalidOperationException("Unexpected FS72 joint count on " + panel.name);
                for (int i=0; i<links.Length; i++)
                {
                    panel.Joints[i].connectedPart = links[i].link;
                    panel.Joints[i].tensor = links[i].tensor;
                }
                var binding = panel.gameObject.AddComponent<WingConnections>();
                binding.device = panel;
                binding.carrier = support;
                binding.rest = support.transform.InverseTransformPoint(panel.transform.position);
                binding.orientation = Quaternion.Inverse(support.transform.rotation) * panel.transform.rotation;
            }
            Attach(Part("flap_"), outer, (outer,null));
            // Keep the gearbay brace under load. It releases with the outer
            // panel. A lost tip must also be able to shed its short brace.
            Attach(Part("tail_"), outer, (outer,null), (tip,tip), (Part("gearbay_"),outer));
            Attach(Part("elevator_"), inner, (inner,null), (Part("engine_"),inner));
        }

        void Awake() => device.parentUnit.onInitialize += BindCarrier;

        void BindCarrier()
        {
            device.parentUnit.onInitialize -= BindCarrier;
            // UnitPart.Awake registered the original transform parent. The
            // simulation may already have unparented all complex bodies.
            // Keep the native strength, registration and detached state.
            var info = Fields.Get<object>(device,"attachInfo");
            var old = Fields.Get<UnitPart>(info,"ParentPart");
            var handler = (Action<UnitPart>)Delegate.CreateDelegate(typeof(Action<UnitPart>),device,
                AccessTools.Method(typeof(AeroPart),"UnitPart_OnParentDetach"));
            old.OnDetach -= handler;
            Fields.Set(info,"ParentPart",carrier);
            Fields.Set(info,"LocalPosition",rest);
            Fields.Set(info,"LocalRotation",orientation);
            Fields.Set(device,"attachInfo",info);        // a struct in 0.35: write the changed copy back
            carrier.OnDetach += handler;
            if (device.transform.parent == old.transform)
                device.transform.SetParent(carrier.transform, true);
        }
    }
}
