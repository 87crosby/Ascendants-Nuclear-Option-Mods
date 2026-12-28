using System.Collections.Generic;
using UnityEngine;

namespace B1B
{
    /// <summary>The external stations: pylon nodes of the art, shown only with a store, and the drag of an exposed load.</summary>
    internal static class PylonRack
    {
        internal static readonly string[] Codes = { "F", "M" };

        internal static void Exposure(WeaponMount mount)
        {
            // Pylon with adapter, then every round. Native pair of ARMs: .02 / .2.
            mount.emptyDrag = .03f;
            mount.drag = .03f + (mount.ammo > 1 ? .10f * mount.ammo : .19f);
            mount.emptyRCS = .003f;
            mount.RCS = .003f + .006f * mount.ammo;
        }

        /// <summary>The pylon node of the rig. If the art has nothing on it, a plain fairing stands in.</summary>
        internal static Transform Node(Aircraft a, UnitPart owner, int station, int side)
        {
            string name = "B1B_Pylon_" + Codes[station] + (side < 0 ? "_L" : "_R");
            var node = StoreBay.Find(owner.transform, name);
            if (node.GetComponentsInChildren<Renderer>(true).Length == 0)
            {
                Debug.LogWarning("[B-1B] " + name + " has no art: plain pylon used.");
                // Foot to 60 mm inside the skin: belly line at x 2.05 is H 3.45 at the front station and 3.03 at the rear one.
                int top = station == 0 ? -80 : -500, foot = Mathf.RoundToInt(PayloadCatalog.FootH * 1000);
                var origin = a.transform.InverseTransformPoint(node.position);
                short y = (short)((top + foot) / 2 - Mathf.RoundToInt(origin.y * 1000)), h = (short)(top - foot);
                var stand = RackMesh.Attach(node, name + "_Plain", new short[] {
                    0, RackMesh.Grey, 1, 0, y, 0, 120, h, 1700, 0,
                    2, RackMesh.Grey, 1, 0, y, 850, 60, 60, h, 0,
                    2, RackMesh.Grey, 1, 0, y, -850, 60, 60, h, 0 });
                stand.transform.rotation = a.transform.rotation;
            }
            return node;
        }
    }
}
