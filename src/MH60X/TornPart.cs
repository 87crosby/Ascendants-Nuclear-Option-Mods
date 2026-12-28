using System.Collections;
using UnityEngine;

namespace MH60X
{
    // Game 0.35 counts a part as lost only after it has moved half a metre and turned by ten degrees.
    // A part torn off cleanly can fall level and stay "attached", so it gets the small spin of a real break.
    public sealed class TornPart : MonoBehaviour
    {
        AeroPart part;
        Rigidbody carrier;
        bool waiting;

        internal static void Bind(Aircraft aircraft)
        {
            foreach (var unit in aircraft.partLookup)
            {
                if (!(unit is AeroPart part) || !part || part.IsDetached() || part.rb == aircraft.rb) continue;
                var torn = part.GetComponent<TornPart>();
                if (torn) continue;
                torn = part.gameObject.AddComponent<TornPart>();
                torn.part = part;
                torn.carrier = aircraft.rb;
                part.onJointBroken += torn.Broken;
            }
        }
        void OnDestroy() { if (part) part.onJointBroken -= Broken; }
        void Broken(UnitPart _) { if (!waiting && isActiveAndEnabled) StartCoroutine(Tumble()); }

        IEnumerator Tumble()
        {
            waiting = true;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            waiting = false;
            if (!part || !part.rb || !carrier || part.rb == carrier || part.IsDetached()) yield break;
            foreach (var joint in part.Joints) if (joint != null && joint.joint) yield break;
            float side = carrier.transform.InverseTransformPoint(part.transform.position).x < 0f ? -1f : 1f;
            part.rb.angularVelocity += carrier.transform.TransformDirection(new Vector3(1f, side * .4f, side * .3f)) * (part.rb.mass < 150f ? 1.6f : .5f);
        }
    }
}
