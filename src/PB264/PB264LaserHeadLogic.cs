// PB-264 laser-head status, pure decision (round r9, P4-4). No UnityEngine / game types in this file: it is compiled into
// PB264.Runtime AND into the offline unit test (tools/runtime-logic-test, `dotnet run`), so the test exercises the exact code the
// plugin runs. The native reads are PB264LaserHeads (PB264Lasers.cs); the page is UI/PB264LaserDefenceApp.cs.
//
// P4-4 (pass 4 run 11): the page read `!Turret.isActiveAndEnabled` as DAMAGED, so the intact UNSELECTED head showed DAMAGED. The
// native Turret.enabled is not a health signal (decompile game-api/full-BABDD626):
//   * WeaponManager.SetActiveStation -> WeaponStation.SetStationActive -> Turret.SetManual(selected && aircraft.Player != null)
//     (WeaponManager.cs:266-272, WeaponStation.cs:62-71); SetManual sets manual and enabled = true (Turret.cs:673-677);
//   * Turret.FixedUpdate then switches an auto (not manual) turret off on every step while it has no target (Turret.cs:833-836);
//     Turret.SetTarget switches it on again when the datalink search finds one (enabled = target != null || manual, Turret.cs:624;
//     the PB-264 heads use targetAcquisitionMode 3 = datalink, onlyDefensive, lasers_spec mounts.*.Turret).
// So an intact unselected head is enabled only while it tracks a threat (pass 3 LZ-06: the unselected dorsal head engaged and fired at
// 27.2-29.7 s while the ventral was selected; pass 4 run 11: "on" false for the unselected head all run, "dis" false).
// The native "out of action" signals are: the Turret component destroyed (DestroyTurret on unit disable, Turret.cs:593-615), the
// private Turret.disabled flag (host hp < 0 or host detached through the bound critical part, Turret.cs:561-574; pass 4 run 8: dorsal
// host hp -0.09 at 27.95 s -> disabled 28.16 s), the bound host detached (also the parent-detach path, UnitPart.cs:222-226, which raises
// no onPartDetached), and the head's weapon no longer attached (Weapon.IsAttached = its hardpoint part not detached, Weapon.cs:104-111).
// Precedence (first match): NOT FITTED, DAMAGED, BAY SAFE (L27), FIRING, HOLD, CHARGING, then READY (selected: native "Turret under
// pilot control", WeaponStation.cs:74) or AUTO (not selected: the native datalink auto-defence, "engage at will").
// HOLD = not selected while the native hold fire is on for this aircraft (CombatHUD.turretAutoControl false: Turret.FixedUpdate never
// auto-fires the player's turrets then, Turret.cs:851; pass 3 LZ-09: the ventral head tracked 6.89-10.0 s and fired only after the
// toggle). A selected head ignores hold fire (the pilot's own Fire path does not read it).
namespace PB264Runtime
{
    public enum PB264LaserHeadState { NotFitted, Damaged, BaySafe, Firing, Hold, Charging, Ready, Auto }

    public static class PB264LaserHeadLogic
    {
        /// <summary>The head is out of action by native damage (see the file header). Turret.enabled is deliberately not an input.</summary>
        public static bool OutOfAction(bool turretAlive, bool nativeDisabled, bool hostDetached) => !turretAlive || nativeDisabled || hostDetached;

        /// <summary>Native Turret.disabled when it can be read; when the member is missing (<paramref name="flag"/> null), the native rule
        /// that sets it on a bound host (Turret_OnPartDamage: hitPoints &lt; 0, Turret.cs:561-568). Unbound host: false (native never
        /// disables the head then).</summary>
        public static bool NativeDisabled(bool? flag, bool hostBound, float hostHitPoints) => flag ?? (hostBound && hostHitPoints < 0f);

        /// <summary>State of one head, first match of the file-header precedence.</summary>
        public static PB264LaserHeadState Decide(bool fitted, bool weaponAttached, bool turretAlive, bool nativeDisabled, bool hostDetached,
                                                 bool baySafe, bool firedRecently, bool pilotControl, bool holdFire, bool fullPower)
        {
            if (!fitted) return PB264LaserHeadState.NotFitted;
            if (!weaponAttached || OutOfAction(turretAlive, nativeDisabled, hostDetached)) return PB264LaserHeadState.Damaged;
            if (baySafe) return PB264LaserHeadState.BaySafe;
            if (firedRecently) return PB264LaserHeadState.Firing;
            if (!pilotControl && holdFire) return PB264LaserHeadState.Hold;
            if (!fullPower) return PB264LaserHeadState.Charging;
            return pilotControl ? PB264LaserHeadState.Ready : PB264LaserHeadState.Auto;
        }
    }
}
