using System;
using UnityEngine;

namespace PALA36Runtime
{
    // Applied once to each owned aircraft when its controller attaches, including simple physics.
    internal static class PALA36Airframe
    {
        static readonly string[] PrimaryStructure =
        {
            PALA36Names.Forebody, PALA36Names.KeelF, PALA36Names.Keel, PALA36Names.RoofA,
            PALA36Names.Tailcone, PALA36Names.WingInnerL, PALA36Names.WingInnerR,
            PALA36Names.WingMidL, PALA36Names.WingMidR, PALA36Names.WingOuterL, PALA36Names.WingOuterR
        };

        internal static void Configure(PALA36PartMap parts)
        {
            try { LevelAxle(parts.Find(PALA36Names.Forebody)); }
            catch (Exception e) { PALA36Log.WarnOnce("gear:axis", "nose steering setup failed: " + e.Message); }

            // The root object's scene name can carry a clone suffix. Resolve its own part directly.
            // ArmorProperties is serialized inline on each UnitPart. Preserve the native damage path,
            // including fuel leaks, fire, impact damage, joint weakening, detachment and repair.
            try
            {
                SetTolerances(parts.Aircraft.GetComponent<AeroPart>(), PALA36Names.Root, 30f, 10f);
                foreach (string name in PrimaryStructure)
                    SetTolerances(parts.FindAero(name), name, 24f, 8f);
            }
            catch (Exception e) { PALA36Log.WarnOnce("airframe:damage", "structure setup failed: " + e.Message); }
        }

        static void SetTolerances(AeroPart part, string name, float pierce, float blast)
        {
            var armor = part == null ? null : part.GetArmorProperties();
            if (armor == null)
            {
                PALA36Log.WarnOnce("airframe:" + name, "missing structure or armor on " + name);
                return;
            }
            armor.pierceTolerance = pierce;
            armor.blastTolerance = blast;
        }

        static void LevelAxle(UnitPart forebody)
        {
            const string leg = PALA36Names.NoseGear;
            var hinge = forebody == null ? null : forebody.transform.Find(leg);
            // New editor builds already put the native steering and suspension frame under the hinge.
            if (hinge != null && hinge.Find(leg + "_Unsprung") != null) return;
            var collar = hinge == null ? null : hinge.Find(leg + "_Steer");
            var axle = collar == null ? null : collar.Find(leg + "_Unsprung");
            if (axle == null || axle.Find(leg + "_Oleo") == null)
            {
                PALA36Log.WarnOnce("gear:missing", "nose gear hierarchy missing, steering unchanged");
                return;
            }

            // 0.4.0 has the axle under the tilted art collar. Move its rest tilt below native yaw.
            // Preserve the axle centre, current steering input, wheel spin and folded hinge pose.
            Quaternion rake = collar.localRotation;
            Quaternion steering = axle.localRotation;
            axle.SetParent(hinge, true);
            axle.localRotation = steering;
            for (int i = 0; i < axle.childCount; ++i)
            {
                Transform child = axle.GetChild(i);
                child.localPosition = rake * child.localPosition;
                child.localRotation = rake * child.localRotation;
            }
        }
    }
}
