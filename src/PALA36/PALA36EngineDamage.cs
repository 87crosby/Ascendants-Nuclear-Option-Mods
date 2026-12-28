// PALA36EngineDamage: the MC-260 Turbofan engine damage pool for the four PALA-36 TurbineEngines (DECISIONS P19 / D7; design.json
// runtime.components.PALA36EngineDamage; r013 code lane). The MC-36 design lists the same patch but its runtime never implemented it
// (MC-36 Source/Runtime/README.md "Not implemented from the 16:14 design"); this is a justified difference for damage fidelity (U2).
//
// Native facts (Assembly-CSharp 0.34.6, read with game_api, nothing copied):
//   * TurbineEngine.OnEnable subscribes TurbineEngine_OnDamage (private) to onApplyDamage and TurbineEngine_OnDetach to onPartDetached
//     of each criticalParts entry (PALA36: [core, nacelle], criticalDamageThreshold 0). TurbineEngine_OnDamage, while operable, raises
//     OnEngineDamage, sets condition = Clamp((hp - thr) / (100 - thr), 0, condition) (never rises) and calls KillEngine (private) when
//     e.detached or condition <= 0. Update drives the RPM to maxRPM x (0.5 + 0.5 condition).
//   * KillEngine: failure message, OnEngineDisable, IR source re-parented to the aircraft, operable = false, critical-part handlers
//     removed, heat haze stopped, failure effect spawned. It is permanent (no relight).
//   * UnitPart.InvokeDamage raises onApplyDamage with hitPoints = the part's current hit points; UnitPart_OnParentDetached raises
//     onParentDetached (a wing panel loss), which TurbineEngine never subscribes ("native misses it").
//   * MC-260 Turbofan (the target): its own 100 HP pool with the Turbofan armour; CriticalPart (threshold 50, weight w) adds
//     min(damage, 50 - hp) x w once the part is below 50, a detached critical part adds 100 x w; condition = clamp01(1 - (50 - hp) / 50)
//     once hp <= 50 (OnEngineDamage is raised only there); KillEngine at condition 0.
// Pool (design .pool): hp_engine = hp_core - NacelleWeight max(0, 50 - hp_nacelle) - CockpitWeight max(0, 50 - hp_cockpit)
//   - (cockpit detached ? 50 : 0); condition = clamp01(hp_engine / 50), never rising (native rule); KillEngine at hp_engine <= 0.
//   The part hit points are read live, so the pool equals the MC-260's accumulated sum without keeping a second ledger.
// Hooks (owned PALA-36 only, PALA36Plugin.IsOwned; every other aircraft, and the spawn-menu preview, takes the native path):
//   * Harmony prefix on TurbineEngine.TurbineEngine_OnDamage: replaces the native linear law with the pool for a registered PALA-36
//     engine; a detached critical part (e.detached) still takes the native kill path.
//   * Cockpit onApplyDamage / onPartDetached / onParentDetached: re-evaluate all four pools (the cockpit is no native critical part).
//   * Core and nacelle onParentDetached: kill that engine (native TurbineEngine_OnDetach semantics).
// Switch: [Damage] EngineDamagePool (default on, D7); off = native TurbineEngine law (linear droop from the first hit, death at core or
//   nacelle HP 0). Read on every event, so toggling in game takes effect at the next hit; condition never rises in either law.
// Failure policy: a missing native member logs once and leaves the engines native; an exception in a handler logs once and that event
//   falls back to the native handler.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    /// <summary>Engine damage pool for owned PALA-36 aircraft (P19 / D7). See the file header.</summary>
    public static class PALA36EngineDamage
    {
        /// <summary>[Damage] EngineDamagePool. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> PoolSwitch;

        /// <summary>True when the switch is on (default) and the native members the pool needs were found.</summary>
        public static bool Active => PALA36Plugin.On(PoolSwitch) && NativeOk;

        /// <summary>Engines killed by the pool or by a parent detach this session (QA counter).</summary>
        public static int KillCount { get; private set; }

        // ---- native access (guarded; null = stay native) -----------------------------------------------------------------
        static AccessTools.FieldRef<TurbineEngine, bool> operableRef;
        static AccessTools.FieldRef<TurbineEngine, float> conditionRef;
        static AccessTools.FieldRef<TurbineEngine, Action> onEngineDamageRef;
        static Action<TurbineEngine> killEngine;
        static bool NativeOk => operableRef != null && conditionRef != null && killEngine != null;

        static bool initialized;
        static readonly Dictionary<Aircraft, Binding> bindings = new Dictionary<Aircraft, Binding>();
        static readonly Dictionary<TurbineEngine, Slot> slots = new Dictionary<TurbineEngine, Slot>();

        sealed class Slot
        {
            public Binding Owner;
            public int Index;            // 0..3 = engine 1..4 (PALA36Names.EngineCores order)
            public TurbineEngine Engine;
            public UnitPart Core;
            public UnitPart Nacelle;
            public Action<UnitPart> ParentDetached;
        }

        sealed class Binding
        {
            public PALA36AircraftController Controller;
            public Aircraft Aircraft;
            public UnitPart Cockpit;
            public readonly Slot[] Slots = new Slot[4];
            public Action<UnitPart.OnApplyDamage> CockpitDamaged;
            public Action<UnitPart> CockpitDetached;
        }

        /// <summary>Called from the patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            PoolSwitch = PALA36Plugin.BindSwitch("Damage", "EngineDamagePool", true,
                "MC-31 only: MC-260 Turbofan engine damage pool. An engine loses nothing until its pool (core hit points, minus own-nacelle " +
                "damage below 50 HP, minus half the cockpit damage below 50 HP, minus 50 when the cockpit is gone) falls below 50, then " +
                "loses power down to engine death at 0; losing the wing panel that carries an engine kills it. Off = native TurbineEngine " +
                "law (linear loss from the first hit, death at core or nacelle HP 0).");
            operableRef = PALA36Reflect.Field<TurbineEngine, bool>("operable");
            conditionRef = PALA36Reflect.Field<TurbineEngine, float>("condition");
            onEngineDamageRef = PALA36Reflect.Field<TurbineEngine, Action>("OnEngineDamage");   // field-like event backing field (optional)
            try
            {
                var mi = AccessTools.Method(typeof(TurbineEngine), "KillEngine", Type.EmptyTypes);
                if (mi != null) killEngine = AccessTools.MethodDelegate<Action<TurbineEngine>>(mi);
            }
            catch (Exception e) { PALA36Log.WarnOnce("engdmg:kill", "TurbineEngine.KillEngine not bindable (" + e.Message + ")"); }
            if (!NativeOk)
                PALA36Log.WarnOnce("engdmg:native", "engine damage pool off: native TurbineEngine members missing (operable / condition / KillEngine); engines stay native.");
            PALA36AircraftController.OnSpawn += Attach;
            PALA36AircraftController.OnDespawn += Detach;
        }

        // ---- pool law (pure; mirrored by the offline check) ----------------------------------------------------------------
        /// <summary>Pool hit points from the live part hit points (design .pool and .detach).</summary>
        public static float PoolHitPoints(float hpCore, float hpNacelle, float hpCockpit, bool cockpitDetached)
        {
            const float nT = PALA36Config.EngineDamage.NacelleThreshold, cT = PALA36Config.EngineDamage.CockpitThreshold;
            float hp = PALA36Config.EngineDamage.PoolFull - (PALA36Config.EngineDamage.PoolFull - hpCore);
            hp -= PALA36Config.EngineDamage.NacelleWeight * Math.Max(0f, nT - hpNacelle);
            hp -= PALA36Config.EngineDamage.CockpitWeight * Math.Max(0f, cT - hpCockpit);
            if (cockpitDetached) hp -= PALA36Config.EngineDamage.CockpitDetachedPenalty;
            return hp;
        }

        /// <summary>Engine condition for a pool value: 1 above the onset, linear to 0 at pool 0 (before the never-rise clamp).</summary>
        public static float PoolCondition(float poolHitPoints) => Math.Min(1f, Math.Max(0f, poolHitPoints / PALA36Config.EngineDamage.Onset));

        /// <summary>QA read-out: pool hit points and native condition of engine <paramref name="index"/> (0..3), false when not registered.</summary>
        public static bool TryGetState(Aircraft aircraft, int index, out float poolHitPoints, out float condition, out bool operable)
        {
            poolHitPoints = 0f; condition = 0f; operable = false;
            if (aircraft == null || index < 0 || index > 3 || !bindings.TryGetValue(aircraft, out var b)) return false;
            var s = b.Slots[index];
            if (s == null || s.Engine == null || !NativeOk) return false;
            poolHitPoints = Pool(s);
            condition = conditionRef(s.Engine);
            operable = operableRef(s.Engine);
            return true;
        }

        // ---- lifecycle -----------------------------------------------------------------------------------------------------
        static void Attach(PALA36AircraftController c)
        {
            try
            {
                var a = c != null ? c.Aircraft : null;
                if (a == null || !a.networked || bindings.ContainsKey(a) || !NativeOk || !PrefixInstalled()) return;   // preview: native
                var b = new Binding { Controller = c, Aircraft = a, Cockpit = c.Parts.Find(PALA36Names.Cockpit) };
                int n = 0;
                for (int i = 0; i < 4; i++)
                {
                    var core = c.Parts.Find(PALA36Names.EngineCores[i]);
                    var nacelle = c.Parts.Find(PALA36Names.EngineNacelles[i]);
                    var te = c.Parts.FindComponent<TurbineEngine>(PALA36Names.EngineCores[i]);
                    if (core == null || nacelle == null || te == null)
                    {
                        PALA36Log.WarnOnce("engdmg:missing:" + i, $"engine {i + 1}: core '{PALA36Names.EngineCores[i]}', nacelle '{PALA36Names.EngineNacelles[i]}' " +
                            "or its TurbineEngine not found; that engine keeps the native damage law.");
                        continue;
                    }
                    var s = new Slot { Owner = b, Index = i, Engine = te, Core = core, Nacelle = nacelle };
                    s.ParentDetached = p => OnParentDetached(s);
                    core.OnDetach += s.ParentDetached;
                    nacelle.OnDetach += s.ParentDetached;
                    b.Slots[i] = s;
                    slots[te] = s;
                    n++;
                }
                if (b.Cockpit == null)
                    PALA36Log.WarnOnce("engdmg:cockpit", $"cockpit part '{PALA36Names.Cockpit}' not found; the pools ignore cockpit damage.");
                else
                {
                    b.CockpitDamaged = e => EvaluateAll(b);
                    b.CockpitDetached = p => EvaluateAll(b);
                    b.Cockpit.onApplyDamage += b.CockpitDamaged;
                    b.Cockpit.OnDetach += b.CockpitDetached;
                }
                bindings[a] = b;
                PALA36Log.InfoOnce("engdmg:active", $"engine damage pool active ({n} of 4 engines on {c.DisplayName}; switch [Damage] EngineDamagePool).");
                PALA36Log.Verbose($"engine damage pool bound on {c.DisplayName}: {n} engines, cockpit {(b.Cockpit != null)}.");
            }
            catch (Exception e) { PALA36Feature.WarnFull("engdmg:attach", "engine damage pool attach failed; engines stay native", e); }
        }

        /// <summary>True when the TurbineEngine_OnDamage prefix of this assembly is installed (checked once, at the first spawn, after the
        /// plugin's Awake patched everything). Without it the pool is never bound, so the cockpit / parent-detach hooks never mix with the
        /// native law.</summary>
        static bool PrefixInstalled()
        {
            if (prefixInstalled.HasValue) return prefixInstalled.Value;
            bool ok = false;
            try
            {
                var mi = AccessTools.Method(typeof(TurbineEngine), "TurbineEngine_OnDamage");
                var info = mi != null ? Harmony.GetPatchInfo(mi) : null;
                if (info != null) foreach (var p in info.Prefixes) if (p.owner == PALA36Config.HarmonyId) { ok = true; break; }
            }
            catch (Exception e) { PALA36Log.WarnOnce("engdmg:patchinfo", "engine damage pool: patch state unreadable (" + e.Message + ")"); }
            if (!ok) PALA36Log.WarnOnce("engdmg:noprefix", "engine damage pool off: the TurbineEngine_OnDamage prefix is not installed; engines stay native.");
            prefixInstalled = ok;
            return ok;
        }
        static bool? prefixInstalled;

        static void Detach(PALA36AircraftController c)
        {
            Binding b = null;
            foreach (var kv in bindings) if (ReferenceEquals(kv.Value.Controller, c)) { b = kv.Value; break; }
            if (b == null) return;
            bindings.Remove(b.Aircraft);
            for (int i = 0; i < 4; i++)
            {
                var s = b.Slots[i];
                if (s == null) continue;
                if (s.Engine != null) slots.Remove(s.Engine);
                else Prune();
                try { if (s.Core != null) s.Core.OnDetach -= s.ParentDetached; } catch { /* torn down */ }
                try { if (s.Nacelle != null) s.Nacelle.OnDetach -= s.ParentDetached; } catch { /* torn down */ }
            }
            try
            {
                if (b.Cockpit != null)
                {
                    b.Cockpit.onApplyDamage -= b.CockpitDamaged;
                    b.Cockpit.OnDetach -= b.CockpitDetached;
                }
            }
            catch { /* torn down */ }
        }

        static readonly List<TurbineEngine> pruneScratch = new List<TurbineEngine>();
        static void Prune()
        {
            pruneScratch.Clear();
            foreach (var kv in slots) if (kv.Key == null) pruneScratch.Add(kv.Key);
            for (int i = 0; i < pruneScratch.Count; i++) slots.Remove(pruneScratch[i]);
            pruneScratch.Clear();
        }

        // ---- evaluation ------------------------------------------------------------------------------------------------------
        static float Pool(Slot s)
        {
            var ck = s.Owner.Cockpit;
            bool ckGone = ck == null ? false : ck.IsDetached();
            float ckHp = ck == null ? PALA36Config.EngineDamage.PoolFull : ck.hitPoints;
            return PoolHitPoints(s.Core.hitPoints, s.Nacelle.hitPoints, ckHp, ckGone);
        }

        /// <summary>Prefix body: true = handled (skip the native law), false = run the native handler.</summary>
        internal static bool HandleNativeDamage(TurbineEngine te, UnitPart.OnApplyDamage e)
        {
            if (te == null || !Active || e.detached) return false;          // detached critical part: native kill path
            if (!slots.TryGetValue(te, out var s) || s.Engine == null) return false;
            if (!PALA36Plugin.IsOwned(s.Owner.Aircraft)) return false;
            Evaluate(s);
            return true;
        }

        static void EvaluateAll(Binding b)
        {
            try
            {
                if (!Active || b == null) return;
                for (int i = 0; i < 4; i++) if (b.Slots[i] != null) Evaluate(b.Slots[i]);
            }
            catch (Exception e) { PALA36Feature.WarnFull("engdmg:cockpit-eval", "engine damage pool cockpit evaluation failed", e); }
        }

        static void Evaluate(Slot s)
        {
            var te = s.Engine;
            if (te == null || s.Core == null || s.Nacelle == null || !operableRef(te)) return;
            float pool = Pool(s);
            float cond = Math.Min(PoolCondition(pool), conditionRef(te));   // native rule: condition never rises
            conditionRef(te) = cond;
            if (pool <= PALA36Config.EngineDamage.Onset) RaiseEngineDamage(te);   // MC-260: raised only at or below the onset
            if (cond <= 0f) Kill(s, "pool " + pool.ToString("0.0"));
        }

        static void OnParentDetached(Slot s)
        {
            try
            {
                if (!Active || s.Engine == null || !operableRef(s.Engine)) return;
                RaiseEngineDamage(s.Engine);
                conditionRef(s.Engine) = 0f;
                Kill(s, "parent part detached");
            }
            catch (Exception e) { PALA36Feature.WarnFull("engdmg:parent", "engine damage pool parent-detach kill failed", e); }
        }

        static void RaiseEngineDamage(TurbineEngine te)
        {
            if (onEngineDamageRef == null) return;
            onEngineDamageRef(te)?.Invoke();
        }

        static void Kill(Slot s, string why)
        {
            killEngine(s.Engine);
            KillCount++;
            PALA36Log.Verbose($"engine {s.Index + 1} killed by the damage pool ({why}).");
        }
    }

    /// <summary>TurbineEngine.TurbineEngine_OnDamage (private, critical-part onApplyDamage handler): MC-260 pool for PALA-36 engines.</summary>
    [HarmonyPatch(typeof(TurbineEngine), "TurbineEngine_OnDamage")]
    static class PALA36Patch_TurbineEngineOnDamage
    {
        // Always applied: the EngineDamagePool switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare()
        {
            PALA36EngineDamage.EnsureInitialized();
            return true;
        }

        static bool Prefix(TurbineEngine __instance, UnitPart.OnApplyDamage e)
        {
            try { return !PALA36EngineDamage.HandleNativeDamage(__instance, e); }
            catch (Exception ex)
            {
                PALA36Feature.WarnFull("engdmg:prefix", "engine damage pool failed on a hit; native TurbineEngine law used for it", ex);
                return true;
            }
        }
    }
}
