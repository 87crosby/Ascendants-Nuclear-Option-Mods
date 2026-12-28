using System.Collections.Generic;
using UnityEngine;

namespace F35A
{
    /// <summary>The external stations: pylon nodes of the art, shown only with a store. Stores, drag and radar signature are those of the stock and Armory mounts.</summary>
    internal static class PylonRack
    {
        internal static readonly string[] Codes = { "I", "M", "O" }, Owners = { "wing1_", "wing2_", "wing2_" };

        /// <summary>The pylon node of the rig. If the art has nothing on it, a plain fairing stands in.</summary>
        internal static Transform Node(Aircraft a, Dictionary<string, UnitPart> parts, int station, int side)
        {
            string name = "F35A_Pylon_" + Codes[station] + (side < 0 ? "_L" : "_R");
            var node = StoreBay.Find(parts[Owners[station] + (side < 0 ? "L" : "R")].transform, name);
            if (node.GetComponentsInChildren<Renderer>(true).Length == 0)
            {
                Log.Warn(name + " has no art: plain pylon used");
                // Foot to 30 mm inside the lower wing skin (H 1.93).
                int top = 40, foot = Mathf.RoundToInt(PayloadCatalog.FootH * 1000);
                var origin = a.transform.InverseTransformPoint(node.position);
                short y = (short)((top + foot) / 2 - Mathf.RoundToInt(origin.y * 1000)), h = (short)(top - foot);
                var stand = RackMesh.Attach(node, name + "_Plain", new short[] {
                    0, RackMesh.Grey, 1, 0, y, 0, 110, h, 1700, 0,
                    2, RackMesh.Grey, 1, 0, y, 850, 55, 55, h, 0,
                    2, RackMesh.Grey, 1, 0, y, -850, 55, 55, h, 0 });
                stand.transform.rotation = a.transform.rotation;
            }
            return node;
        }
    }
}
