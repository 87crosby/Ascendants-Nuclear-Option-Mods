using HarmonyLib;
using UnityEngine;

namespace AH64E
{
    // Native fuel tanks, drivetrain and structural joints retain their own failure
    // rules. The custom mast condition and the damaged skin follow their owners.
    public sealed class AH64EDamageSystems : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart mast, engineL, engineR, fuelL, fuelR, forward;
        public RotorShaft shaft;
        float nextFx;
        int smoke = -1;
        bool reported;

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AeroPart),nameof(AeroPart.Repair)),
                postfix:new HarmonyMethod(typeof(AH64EDamageSystems),nameof(AfterRepair)));
            harmony.Patch(AccessTools.Method(typeof(Cockpit),"Cockpit_OnAircraftInitialize"),
                prefix:new HarmonyMethod(typeof(AH64EDamageSystems),nameof(CustomDisplays)));
            harmony.Patch(AccessTools.Method(typeof(AeroPart),nameof(AeroPart.CheckAttachment)),
                postfix:new HarmonyMethod(typeof(AH64EDamageSystems),nameof(AfterCheck)));
            TailLeg.Patch(harmony);
        }

        // The game counts a part as lost only when it is half a metre off its place and has also turned by ten degrees. A part
        // of this aircraft gets no turning force and falls straight beside a steady aircraft. Its wheel would stay in the air
        // and its weapons would still fire. With every joint of its own broken, the distance alone decides.
        static void AfterCheck(AeroPart __instance)
        {
            if (!__instance || __instance.IsDetached() || __instance.HasSimplePhysics()) return;
            var ac = __instance.parentUnit as Aircraft;
            if (!ac || !Plugin.Definition || ac.definition != Plugin.Definition) return;
            var joints = __instance.Joints;
            if (joints == null || joints.Length == 0) return;
            foreach (var link in joints) if (link.joint) return;
            var place = Fields.Get<object>(__instance,"attachInfo");
            var carrier = Fields.Get<UnitPart>(place,"ParentPart");
            var frame = Fields.Get<Transform>(place,"ParentTransform");
            if (!carrier || !frame) return;
            Transform part = __instance.transform;
            if (Vector3.Angle(part.forward,carrier.transform.forward) > 10f) return;   // the game sees this one itself
            var offset = frame.InverseTransformPoint(part.position) - Fields.Get<Vector3>(place,"LocalPosition");
            if (offset.sqrMagnitude <= .25f) return;
            float bare = Fields.Get<float>(__instance,"streamlining");
            if (bare > 0f) carrier.ModifyDrag(bare);
            ac.BreakPart(__instance.id,__instance.rb.linearVelocity,part.position - ac.transform.position);
        }

        static bool CustomDisplays(Cockpit __instance)
        {
            var ac = Fields.Get<Aircraft>(__instance,"aircraft");
            if (!ac || !Plugin.Definition || ac.definition != Plugin.Definition) return true;
            __instance.enabled = false;
            return false;
        }

        static void AfterRepair(AeroPart __instance)
        {
            if (!__instance) return;
            var ac = __instance.parentUnit as Aircraft;
            if (!ac || !Plugin.Definition || ac.definition != Plugin.Definition) return;
            if (__instance.TryGetComponent<PartDamageVisual>(out var state)) state.OnRepaired();
            if (ac.TryGetComponent<AH64EDamageSystems>(out var sys) && sys.mast == __instance && sys.shaft)
            {
                sys.reported = false;
                Fields.Set(sys.shaft,"condition",1f);
                Fields.Set(sys.shaft,"damageReported",false);
            }
        }

        void Start()
        {
            mast.onApplyDamage += Hit;
            mast.OnDetach += Gone;
        }

        void OnDestroy()
        {
            if (!mast) return;
            mast.onApplyDamage -= Hit;
            mast.OnDetach -= Gone;
        }

        const float LeastPower = .85f, FullPowerAt = 75f, WarnAt = 65f;

        /// <summary>
        /// Shaft condition for the hit points of an attached hub. A worn gearbox costs at most 15 percent of the power. The game
        /// multiplies by the condition twice (RotorShaft.SendPower and its torque), so this is the root of the wanted share.
        /// All power goes only when the hub breaks off, and the native detach event does that by itself.
        /// </summary>
        internal static float ShaftCondition(float hp) =>
            Mathf.Sqrt(Mathf.Lerp(LeastPower,1f,Mathf.Clamp01(hp/FullPowerAt)));

        void Hit(UnitPart.OnApplyDamage e)
        {
            if (!shaft) return;
            float condition = ShaftCondition(e.hitPoints);
            // Never raise it: blade strikes and a lost hub write lower values of their own.
            if (condition < Fields.Get<float>(shaft,"condition")) Fields.Set(shaft,"condition",condition);
            if (e.hitPoints < WarnAt) Report();
        }
        void Gone(UnitPart p) => Report();

        void Report()
        {
            if (reported || !shaft) return;
            reported = true;
            shaft.ReportDamage();
        }

        void Update()
        {
            if (!aircraft || aircraft.disabled || Time.timeScale <= 0f || Time.unscaledTime < nextFx) return;
            nextFx = Time.unscaledTime + .18f;
            if (shaft && mast && !mast.IsDetached() && mast.hitPoints < 75f &&
                shaft.GetRPMRatio() > .35f && GameManager.IsLocalAircraft(aircraft))
                aircraft.ShakeAircraft(Mathf.Clamp01(1f - mast.hitPoints/75f) * .014f,0f);
            if (aircraft.displayDetail < 1f || transform.position.y < Datum.LocalSeaY) return;
            var manager = SceneSingleton<ParticleEffectManager>.i;
            if (!manager) return;
            if (smoke == -1) smoke = manager.GetSystemID("ContactSmoke");
            if (smoke < 0) return;
            Emit(engineL,1.35f); Emit(engineR,1.35f);
            Emit(fuelL,.85f); Emit(fuelR,.85f);
            Emit(mast,.95f); Emit(forward,.62f);

            void Emit(UnitPart p, float size)
            {
                if (!p || p.IsDetached() || p.hitPoints > 60f || !p.rb) return;
                Vector3 origin = p.transform.position;
                if (p == mast) origin -= transform.up * .62f;
                manager.EmitParticles(smoke,1,origin.ToGlobalPosition(),p.rb.linearVelocity+Vector3.up*.8f,
                    0f,1.8f,.35f,size,.35f,1.2f,.25f,.22f);
            }
        }
    }

    /// <summary>
    /// The tail leg stays on the aft boom when that part leaves the aircraft. The native code would drop it as a second piece.
    /// FixedGear breaks the main legs with their shoulder bays.
    /// </summary>
    public sealed class TailLeg : MonoBehaviour
    {
        public LandingGear gear;
        bool released;

        internal static void Patch(Harmony harmony) =>
            harmony.Patch(AccessTools.Method(typeof(LandingGear), "LandingGear_OnPartDetached"),
                prefix: new HarmonyMethod(typeof(TailLeg), nameof(StayOnTail)));

        /// <summary>Called on the prefab after the gear is configured, with the native hinge of the tail leg.</summary>
        internal static void Install(Aircraft aircraft, Transform hinge)
        {
            foreach (var leg in aircraft.GetComponentsInChildren<LandingGear>(true))
                if (Fields.Get<Transform>(leg, "gearHinge") == hinge) { aircraft.gameObject.AddComponent<TailLeg>().gear = leg; return; }
            throw new System.IO.InvalidDataException("AH-64E has no tail landing gear");
        }

        static bool StayOnTail(LandingGear __instance)
        {
            var aircraft = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!aircraft || !aircraft.TryGetComponent<TailLeg>(out var own) || !ReferenceEquals(own.gear, __instance)) return true;
            // The aft boom reports its loss once with the forward boom and again when it breaks from it. The leg is gone by then.
            if (own.released) return false;
            own.released = true;
            // The leg keeps hanging on its bearing below the boom. Its box joins the falling body, the suspension stops.
            var box = Fields.Get<Collider>(__instance, "gearCollider");
            if (box) box.enabled = true;
            foreach (var name in new[] { "foldSoundSource", "tireNoiseSound", "tireSkidSound" })
            {
                var sound = Fields.Get<AudioSource>(__instance, name);
                if (sound) sound.Stop();
            }
            var dust = Fields.Get<ParticleSystem>(__instance, "dust");
            if (dust) dust.Stop();
            __instance.enabled = false;
            Destroy(__instance);
            return false;
        }
    }
}
