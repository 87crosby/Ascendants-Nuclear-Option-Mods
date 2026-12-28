using HarmonyLib;
using UnityEngine;

namespace Z11
{
    // Native fuel tanks, drivetrain and structural joints retain their own failure
    // rules. The mast and the main gearbox both carry the drive to the one rotor, so the worse of the two sets its
    // condition. The gearbox part held the second engine of the donor.
    public sealed class Z11DamageSystems : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart mast, engine, gearbox, fuelL, fuelR, forward;
        public RotorShaft shaft;
        float nextFx;
        int smoke = -1;
        float worst = 1f;
        bool reported;

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AeroPart),nameof(AeroPart.Repair)),
                postfix:new HarmonyMethod(typeof(Z11DamageSystems),nameof(AfterRepair)));
            harmony.Patch(AccessTools.Method(typeof(Cockpit),"Cockpit_OnAircraftInitialize"),
                prefix:new HarmonyMethod(typeof(Z11DamageSystems),nameof(CustomDisplays)));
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
            if (ac.TryGetComponent<Z11DamageSystems>(out var sys) && (sys.mast == __instance || sys.gearbox == __instance) && sys.shaft)
            {
                sys.reported = false;
                sys.worst = 1f;
                Fields.Set(sys.shaft,"condition",1f);
                Fields.Set(sys.shaft,"damageReported",false);
            }
        }

        void Start()
        {
            mast.onApplyDamage += Hit;
            mast.OnDetach += Gone;
            gearbox.onApplyDamage += GearHit;
            gearbox.OnDetach += GearGone;
        }

        void OnDestroy()
        {
            if (mast) { mast.onApplyDamage -= Hit; mast.OnDetach -= Gone; }
            if (gearbox) { gearbox.onApplyDamage -= GearHit; gearbox.OnDetach -= GearGone; }
        }

        void Hit(UnitPart.OnApplyDamage e) => Drive(e.detached ? 0 : e.hitPoints,.55f);
        void Gone(UnitPart p) => Drive(0f,0f);
        // A holed gearbox loses its oil: less power reaches the mast, and none once it is destroyed.
        void GearHit(UnitPart.OnApplyDamage e) => Drive(e.detached ? 0 : e.hitPoints,.35f);
        void GearGone(UnitPart p) => Drive(0f,0f);

        void Drive(float hp, float floor)
        {
            if (!shaft) return;
            float ratio = hp <= 0f ? 0f : Mathf.Lerp(floor,1f,Mathf.Clamp01(hp/75f));
            worst = Mathf.Min(worst,ratio);
            if (worst < Fields.Get<float>(shaft,"condition")) Fields.Set(shaft,"condition",worst);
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
            float drive = !mast || mast.IsDetached() || !gearbox || gearbox.IsDetached() ? 100f : Mathf.Min(mast.hitPoints,gearbox.hitPoints);
            if (shaft && drive < 75f && shaft.GetRPMRatio() > .35f && GameManager.IsLocalAircraft(aircraft))
                aircraft.ShakeAircraft(Mathf.Clamp01(1f - drive/75f) * .014f,0f);
            if (aircraft.displayDetail < 1f || transform.position.y < Datum.LocalSeaY) return;
            var manager = SceneSingleton<ParticleEffectManager>.i;
            if (!manager) return;
            if (smoke == -1) smoke = manager.GetSystemID("ContactSmoke");
            if (smoke < 0) return;
            Emit(engine,1.1f); Emit(gearbox,.85f);
            Emit(fuelL,.7f); Emit(fuelR,.7f);
            Emit(mast,.8f); Emit(forward,.55f);

            void Emit(UnitPart p, float size)
            {
                if (!p || p.IsDetached() || p.hitPoints > 60f || !p.rb) return;
                Vector3 origin = p.transform.position;
                if (p == mast) origin -= transform.up * .55f;
                manager.EmitParticles(smoke,1,origin.ToGlobalPosition(),p.rb.velocity+Vector3.up*.8f,
                    0f,1.8f,.35f,size,.35f,1.2f,.25f,.22f);
            }
        }
    }
}
