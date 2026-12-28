using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Points the rod and the barrel of the two nose cylinders at each other while the nose moves. The rig rows (nose_struts.py) are only exact
    /// with the nose shut and fully open. Works on transforms alone, costs one comparison per frame while the nose stands still.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class NoseStruts : MonoBehaviour
    {
        public UnitPart nose, cockpit;
        public Transform visor;
        public Transform[] rods, barrels;
        public Vector3[] rodRest, barrelRest;           // direction to the other eye with the nose shut, in the frame of the hinge
        Quaternion seen = Quaternion.identity;

        internal static void Install(Aircraft a)
        {
            var s = a.gameObject.AddComponent<NoseStruts>();
            s.nose = Rigging.Part(RigFrames.Row("AN225_NoseStrutBarrel_L").owner);
            s.cockpit = Rigging.Part(RigFrames.Row("AN225_NoseStrutRod_L").owner);
            s.visor = Rigging.Node("AN225_Visor");
            s.rods = new[] { Rigging.Node("AN225_NoseStrutRod_L"), Rigging.Node("AN225_NoseStrutRod_R") };
            s.barrels = new[] { Rigging.Node("AN225_NoseStrutBarrel_L"), Rigging.Node("AN225_NoseStrutBarrel_R") };
            s.rodRest = new Vector3[2];
            s.barrelRest = new Vector3[2];
            for (int i = 0; i < 2; i++)
            {
                var way = s.barrels[i].position - s.rods[i].position;
                s.rodRest[i] = s.rods[i].parent.InverseTransformDirection(way);
                s.barrelRest[i] = s.barrels[i].parent.InverseTransformDirection(-way);
            }
        }

        void LateUpdate()
        {
            if (!visor || visor.localRotation == seen) return;
            if (!nose || nose.IsDetached() || !cockpit || cockpit.IsDetached()) { enabled = false; return; }
            seen = visor.localRotation;
            for (int i = 0; i < rods.Length; i++)
            {
                if (!rods[i] || !barrels[i]) continue;
                var way = barrels[i].position - rods[i].position;
                rods[i].localRotation = Quaternion.FromToRotation(rodRest[i], rods[i].parent.InverseTransformDirection(way));
                barrels[i].localRotation = Quaternion.FromToRotation(barrelRest[i], barrels[i].parent.InverseTransformDirection(-way));
            }
        }
    }
}
