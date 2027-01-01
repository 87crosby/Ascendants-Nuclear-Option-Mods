using HarmonyLib;
using UnityEngine;

namespace AH1Z
{
    // Native fuel tanks, drivetrain and structural joints retain their own failure
    // rules. The custom mast condition and the damaged skin follow their owners.
    public sealed class AH1ZDamageSystems : MonoBehaviour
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
                postfix:new HarmonyMethod(typeof(AH1ZDamageSystems),nameof(AfterRepair)));
            harmony.Patch(AccessTools.Method(typeof(Cockpit),"Cockpit_OnAircraftInitialize"),
                prefix:new HarmonyMethod(typeof(AH1ZDamageSystems),nameof(CustomDisplays)));
            harmony.Patch(AccessTools.Method(typeof(AeroPart),nameof(AeroPart.CheckAttachment)),
                postfix:new HarmonyMethod(typeof(AH1ZDamageSystems),nameof(AfterCheck)));
        }

        // The game counts a part as lost only when it is half a metre off its place and has also turned by ten degrees. A part
        // of this aircraft gets no turning force and falls straight beside a steady aircraft. Its hardpoints would stay active
        // and its weapons could still fire. With every joint of its own broken, the distance alone decides.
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
            if (ac.TryGetComponent<AH1ZDamageSystems>(out var sys) && sys.mast == __instance && sys.shaft)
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

}
