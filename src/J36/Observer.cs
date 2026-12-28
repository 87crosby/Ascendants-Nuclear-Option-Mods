using System;
using System.Linq;
using UnityEngine;

namespace J36
{
    // Second crew member in the starboard seat. A copy of the native figure without any of its game logic:
    // it cannot be hit, counted, ejected or controlled, and it is shown exactly as long as the pilot is aboard.
    public sealed class Observer : MonoBehaviour
    {
        public Pilot pilot;
        public Renderer lead;
        public Renderer[] body;
        bool shown = true;

        internal static void Install(Aircraft a, Pilot first, float across)
        {
            // The aircraft has its own seats. The one that flies out belongs to the native ejection prefab.
            var stock = first.transform.Find("EjectionSeat");
            if (!stock) throw new InvalidOperationException("J36 donor seat is missing");
            stock.gameObject.SetActive(false);
            var copy = Instantiate(first.gameObject, first.transform.parent, false);
            copy.name = "J36_Observer";
            copy.transform.position += a.transform.right * across;
            // Dependent components go first, so repeat until nothing is left.
            for (int pass = 0; pass < 6; pass++)
                foreach (var c in copy.GetComponentsInChildren<Component>(true).Reverse())
                    if (c is MonoBehaviour || c is Joint || c is Collider || c is Rigidbody || c is AudioSource || c is Camera || c is Light)
                        DestroyImmediate(c);
            var left = copy.GetComponentsInChildren<Component>(true).FirstOrDefault(c => c is MonoBehaviour || c is Collider || c is Rigidbody);
            if (left) throw new InvalidOperationException("J36 observer kept " + left.GetType().Name);
            var watch = first.gameObject.AddComponent<Observer>();
            watch.pilot = first;
            watch.body = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            watch.lead = first.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault();
            if (!watch.lead || watch.body.Length == 0) throw new InvalidOperationException("J36 donor figure is missing");
        }

        void LateUpdate()
        {
            bool aboard = pilot && !pilot.ejected;
            if (aboard == shown) return;
            shown = aboard;
            foreach (var r in body) if (r) r.enabled = aboard;
        }
    }
}
