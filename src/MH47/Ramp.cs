using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// The ramp is a part of its own, turned by the native CargoRamp through a hinge on floor_R (tables of Donor.cs, places of shape.RAMP). Two things are ours:
    /// the solver passes, which AeroPart.SetHingeJoint cuts to 8 on both bodies when it makes the hinge, so a loaded floor would swing; and the opening as a
    /// number for the art that moves with the ramp. The game weakens only fixed links of a section that is hit, never this hinge: a wrecked ramp would hang on for ever.
    /// </summary>
    internal static class Ramp
    {
        static readonly AccessTools.FieldRef<CargoRamp,float> Angle=AccessTools.FieldRefAccess<CargoRamp,float>("currentAngle"),
            Strength=AccessTools.FieldRefAccess<CargoRamp,float>("hingeStrength");
        static readonly ConditionalWeakTable<Aircraft,CargoRamp> known=new ConditionalWeakTable<Aircraft,CargoRamp>();
        static bool patched;
        static float full;                                          // degrees from shut to open, negative

        internal static void Install(Harmony h,Aircraft prefab)
        {
            var ramp=prefab.GetComponentInChildren<CargoRamp>(true);
            full=Fields.Get<float>(ramp,"hingeAngle");
            if(full>-1f)throw new System.InvalidOperationException("MH-47: the ramp opens by "+full+" degrees");
            if(patched)return;                                      // a registration that failed is tried again with a new prefab
            patched=true;
            h.Patch(AccessTools.Method(typeof(AeroPart),nameof(AeroPart.SetHingeJoint)),postfix:new HarmonyMethod(typeof(Ramp),nameof(Stiffen)));
        }
        // Called every physics step while a ramp moves: two comparisons, then nothing.
        static void Stiffen(AeroPart __instance,AeroPart connectedPart)
        {
            if(!Plugin.Definition || !__instance.parentUnit || __instance.parentUnit.definition!=Plugin.Definition)return;
            Raise(__instance);Raise(connectedPart);
            if(__instance.hitPoints<100f)Weaken(__instance);         // made new after a time as one body
        }
        /// <summary>The rule of AeroPart.ApplyDamage for the hinge: full strength at 100 hit points, none at the structural threshold.</summary>
        internal static void Weaken(AeroPart part)
        {
            var ramp=Of(part.parentUnit as Aircraft);
            if(!ramp || !part.TryGetComponent<HingeJoint>(out var hinge))return;
            float floor=part.GetStructuralThreshold();
            hinge.breakForce=hinge.breakTorque=Strength(ramp)*Mathf.Clamp01((part.hitPoints-floor)/(100f-floor));
        }
        static CargoRamp Of(Aircraft a)
        {
            if(!a)return null;
            if(!known.TryGetValue(a,out var ramp)){ramp=a.GetComponentInChildren<CargoRamp>(true);if(ramp)known.Add(a,ramp);}
            return ramp;
        }
        static void Raise(AeroPart part)
        {
            if(!part || !part.rb || part.rb.solverIterations>=Flight.PositionPasses)return;
            part.rb.solverIterations=Flight.PositionPasses;part.rb.solverVelocityIterations=Flight.VelocityPasses;
        }
        /// <summary>0 = shut, 1 = on the ground. The same on every client: the native ramp moves from replicated orders. A torn-off ramp reads 0.</summary>
        internal static float Opening(Aircraft a)
        {
            var ramp=Of(a);
            return ramp && full<0f?Mathf.Clamp01(Angle(ramp)/full):0f;
        }
    }
}
