using HarmonyLib;
using UnityEngine;

namespace Z21
{
    // Native fuel tanks, drivetrain and structural joints retain their own failure
    // rules. The custom mast condition and the damaged skin follow their owners.
    // The cheek fairings (fuelL, fuelR) hold a fuel cell and mission computers each. Their loss
    // blanks a display through CockpitCondition, a holed cell leaks and burns by native rules.
    public sealed class Z21DamageSystems : MonoBehaviour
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
                postfix:new HarmonyMethod(typeof(Z21DamageSystems),nameof(AfterRepair)));
            harmony.Patch(AccessTools.Method(typeof(Cockpit),"Cockpit_OnAircraftInitialize"),
                prefix:new HarmonyMethod(typeof(Z21DamageSystems),nameof(CustomDisplays)));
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
            if (ac.TryGetComponent<Z21DamageSystems>(out var sys) && sys.mast == __instance && sys.shaft)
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

        void Hit(UnitPart.OnApplyDamage e) => MastHealth(e.detached ? 0 : e.hitPoints);
        void Gone(UnitPart p) => MastHealth(0);

        void MastHealth(float hp)
        {
            if (!shaft) return;
            // The drive applies this value twice, to the power it passes on and to the lift it holds.
            float ratio = hp <= 0f ? 0f : Mathf.Sqrt(Mathf.Lerp(.75f,1f,Mathf.Clamp01(hp/75f)));
            if (ratio < Fields.Get<float>(shaft,"condition")) Fields.Set(shaft,"condition",ratio);
            if (!reported && hp < 65f)
            {
                reported = true;
                shaft.ReportDamage();
            }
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
                // The hub stands .64 m above the mast deck, where the smoke comes out.
                if (p == mast) origin -= transform.up * .62f;
                manager.EmitParticles(smoke,1,origin.ToGlobalPosition(),p.rb.velocity+Vector3.up*.8f,
                    0f,1.8f,.35f,size,.35f,1.2f,.25f,.22f);
            }
        }
    }
}
