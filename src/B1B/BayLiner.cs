using UnityEngine;

namespace B1B
{
    /// <summary>
    /// The movable bulkhead between bays A and B. Walls, roof and doors belong to the art; if the art puts nothing on the
    /// bulkhead node, a plain stiffened panel stands in so that the two bays are really separated.
    /// </summary>
    internal static class BayLiner
    {
        internal static void Install(Aircraft a)
        {
            var node = StoreBay.Find(a.transform, "B1B_Bulkhead");
            if (node.GetComponentsInChildren<Renderer>(true).Length > 0) return;
            Debug.LogWarning("[B-1B] B1B_Bulkhead has no art: plain panel used.");
            // Clear section of the bay: floor -1.08, shoulder .52, roof 1.08 from the launcher axis, half width 1.20.
            var panel = RackMesh.Attach(node, "B1B_Bulkhead_Plain", new short[] {
                0, 0, 1, 0, -270, 0, 2370, 1560, 40, 0,
                0, 0, 1, 0, 770, 0, 1590, 560, 40, 0,
                0, 1, 1, 0, -1035, 0, 2370, 60, 90, 0,
                0, 1, 1, 0, 505, 0, 2370, 60, 90, 0,
                0, 1, 1, -600, -270, 0, 50, 1500, 90, 0,
                0, 1, 1, 0, -270, 0, 50, 1500, 90, 0,
                0, 1, 1, 600, -270, 0, 50, 1500, 90, 0 });
            panel.transform.rotation = a.transform.rotation;
        }
    }
}
