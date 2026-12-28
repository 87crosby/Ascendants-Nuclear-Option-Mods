// HC74RoleRouterLogic: pure routing decision of the HC-74 AI role router (lane runtime-B2, R4). System only.
//
// Order [V design.json dc-1.7 functional.ai.router.priority, order_ruling = DECISIONS S2-37 / DV-11 option a]:
//   Transport (cargo station with ammo whose next item can leave its rail) -> PalletStrike (pallet station with ammo, runtime
//   guard on) -> native combat AI. With the release guard off (runtime off for pallets) the native combat AI flies pallet presets
//   itself (native lip release) [V order_ruling]; the router then keeps the pilot native.
// Gates before any route (MC-36 router basis, AI/HC74RoleRouter.cs): switch RoleRouter on, agent not failed / handing back,
// no routing suppression, no inbound missile, fuel above the mission minimum.
// Config [V RT/Config/HC74.runtime.json ai]: role_recheck_s 2.0 (design functional.ai.router.recheck_s), pallet_strike true.
// The 2 s tick is Pilot.On2sCheck; the re-check runs when now - last >= role_recheck_s x RecheckFraction (0.9, so a tick that
// arrives a frame early is not skipped [I MC-36 HC74Config.AI.RouteRecheckFraction]).
using System;
using System.Collections.Generic;

namespace HC74Runtime.Logic
{
    public enum HC74Route { Native, Transport, PalletStrike }

    public static class HC74RoleRouterLogic
    {
        public sealed class Settings
        {
            public float RoleRecheckS = 2f;
            public float RecheckFraction = 0.9f;
            public bool PalletStrike = true;
            /// <summary>Config paths absent from the instance (the feature logs each once; dc-1.7 fallback used).</summary>
            public readonly List<string> Missing = new List<string>();

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) { s.Missing.Add("ai"); return s; }
                if (HC74Json.At(raw, "ai.role_recheck_s") is double r && r > 0) s.RoleRecheckS = (float)r; else s.Missing.Add("ai.role_recheck_s");
                if (HC74Json.At(raw, "ai.pallet_strike") is bool b) s.PalletStrike = b; else s.Missing.Add("ai.pallet_strike");
                return s;
            }
        }

        public struct Inputs
        {
            /// <summary>[AI] RoleRouter / TransportAI / PalletStrike switches.</summary>
            public bool RouterOn, TransportOn, PalletStrikeOn;
            public bool AgentFailed, HandingBack, Suppressed, MissileInbound, LowFuel;
            /// <summary>Cargo station with ammo and the per-loadout dead-rail flag clear.</summary>
            public bool CargoReady;
            /// <summary>At least one pallet station (mount_key_prefix match) with ammo.</summary>
            public bool PalletReady;
            /// <summary>The S2-5 / S2-27 release guard is active on this aircraft (runtime on for pallets).</summary>
            public bool GuardActive;
        }

        /// <summary>The route for this tick and a short reason (for the log / telemetry).</summary>
        public static HC74Route Decide(Settings s, in Inputs i, out string reason)
        {
            if (!i.RouterOn) { reason = "RoleRouter off"; return HC74Route.Native; }
            if (i.AgentFailed) { reason = "HC-74 AI failed"; return HC74Route.Native; }
            if (i.HandingBack) { reason = "hand-back in progress"; return HC74Route.Native; }
            if (i.Suppressed) { reason = "routing suppressed"; return HC74Route.Native; }
            if (i.MissileInbound) { reason = "missile inbound"; return HC74Route.Native; }
            if (i.LowFuel) { reason = "low fuel"; return HC74Route.Native; }
            if (i.TransportOn && i.CargoReady) { reason = "cargo with ammo"; return HC74Route.Transport; }
            if (i.PalletReady)
            {
                if (!s.PalletStrike) { reason = "ai.pallet_strike false: native combat AI"; return HC74Route.Native; }
                if (!i.PalletStrikeOn) { reason = "PalletStrike switch off: native combat AI"; return HC74Route.Native; }
                if (!i.GuardActive) { reason = "release guard off: native combat AI (native lip release, S2-37)"; return HC74Route.Native; }
                reason = "pallet preset (S2-37)";
                return HC74Route.PalletStrike;
            }
            reason = "no HC-74 mission applies";
            return HC74Route.Native;
        }

        /// <summary>True when the 2 s tick should re-run the routing.</summary>
        public static bool RecheckDue(Settings s, float now, float lastCheck) => now - lastCheck >= s.RoleRecheckS * s.RecheckFraction;
    }
}
