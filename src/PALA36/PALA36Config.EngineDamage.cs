// PALA36Config.EngineDamage: tunables of the engine damage pool (DECISIONS P19 / D7, r013 code lane).
//
// Source: design.json runtime.components.PALA36EngineDamage (.pool / .detach / .native_fallback), runtime.constants["engine onset"]
// and runtime.harmony_patches[TurbineEngine.TurbineEngine_OnDamage]. The pool reproduces the MC-260 Turbofan damage pool (native
// Turbofan.InvokeDamage / Turbofan.CriticalPart, Assembly-CSharp read through game_api): damageThreshold 50, critical parts with
// threshold 50 and weights 1 (own nacelle) / 0.5 (cockpit), a detached critical part costs 100 x weight. The PALA36 core part carries
// the Turbofan armour (parts[core_*].damage.note), so core damage enters the pool 1:1 through the core's own UnitPart.hitPoints.
// tools/sync_check.py compares every value here with the numbers in those design strings.
namespace PALA36Runtime
{
    public static partial class PALA36Config
    {
        public static class EngineDamage
        {
            /// <summary>Full pool (core UnitPart.hitPoints when undamaged; parts[core_*].damage.hitPoints_runtime).</summary>
            public const float PoolFull = 100f;            // parts[core_*].damage.hitPoints_runtime
            /// <summary>Onset: no loss while the pool is above it; condition = clamp01(pool / Onset) (MC-260 Turbofan damageThreshold).</summary>
            public const float Onset = 50f;                // runtime.constants["engine onset"], .pool "clamp01(hp_engine / 50)"
            /// <summary>Own nacelle: counts below this hit-point level ...</summary>
            public const float NacelleThreshold = 50f;     // .pool "max(0, 50 - hp_nacelle)"
            /// <summary>... with this weight.</summary>
            public const float NacelleWeight = 1f;         // .pool "nacelle weight 1"
            /// <summary>Cockpit (shared by all four engines): counts below this hit-point level ...</summary>
            public const float CockpitThreshold = 50f;     // .pool "max(0, 50 - hp_cockpit)"
            /// <summary>... with this weight.</summary>
            public const float CockpitWeight = 0.5f;       // .pool "0.5 max(0, 50 - hp_cockpit)"
            /// <summary>Cockpit detached: every engine pool loses 100 x CockpitWeight (MC-260 CriticalPart_OnPartDetached).</summary>
            public const float CockpitDetachedPenalty = 50f; // .detach "+50 to every engine pool"
        }
    }
}
