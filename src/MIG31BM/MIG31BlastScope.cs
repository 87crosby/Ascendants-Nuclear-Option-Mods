// Native blast assumes one convex collider per damageable part: BlastFrag runs
// one FragTrace per overlapped collider, and FragTrace sizes amountAffected
// from the struck collider's own AABB and charges occlusion per collider hit.
// A MiG-31 AeroPart is up to hundreds of convex hulls on one GameObject, so one
// burst traced a part once per hull, sized it from a 4-20 cm hull and let a
// hollow part occlude a frag line once per wall. Within one BlastFrag call a
// MiG part is traced once, any of its hulls counts as the part, its union
// bounds size the damage and it occludes a line once. Native FragTrace still
// runs every trace; a line without MiG parts computes exactly as before.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    // BEGIN BLAST SCOPE
    internal static class BlastFragScope
    {
        internal sealed class Invocation
        {
            internal Invocation parent, spare;
            internal bool open;
            // Per BlastFrag call: collider -> owning MiG part (null if none),
            // AeroPart -> MiG-owned, and the MiG parts already traced.
            internal readonly Dictionary<int, Component> owners = new Dictionary<int, Component>();
            internal readonly Dictionary<int, bool> owned = new Dictionary<int, bool>();
            internal readonly HashSet<int> traced = new HashSet<int>();
            // Per FragTrace: fragTarget's MiG part (null if none), its union
            // bounds once read, and the MiG parts that already occluded.
            internal Component target;
            internal bool boundsReady;
            internal Bounds bounds;
            internal readonly HashSet<int> occluders = new HashSet<int>();

            internal void BeginTrace(Component part)
            {
                target = part;
                boundsReady = false;
                occluders.Clear();
            }

            internal void Release()
            {
                // Pooled: drop every Unity reference, keep the capacity.
                owners.Clear();
                owned.Clear();
                traced.Clear();
                occluders.Clear();
                target = null;
                boundsReady = false;
            }
        }
        [ThreadStatic] static Invocation current;
        [ThreadStatic] static Invocation spares;

        internal static Invocation Current => current;

        internal static Invocation Begin()
        {
            // Cannon HE can burst many times a frame. Reuse closed scopes
            // rather than allocate four collections per BlastFrag.
            var scope = spares;
            if (scope != null) spares = scope.spare;
            else scope = new Invocation();
            scope.spare = null;
            scope.parent = current;
            scope.open = true;
            current = scope;
            return scope;
        }

        internal static void End(Invocation scope)
        {
            if (scope == null || !scope.open) return;
            // Harmony finalizers unwind synchronously, including exceptional
            // and nested BlastFrag calls (a damaged part can detonate). Never
            // leave a part marked traced past its own burst. A scope still
            // open above this one (not expected) is closed and never pooled,
            // so a late End on it cannot pop a reused scope.
            for (var inner = current; inner != null && inner != scope; inner = inner.parent)
                inner.open = false;
            current = scope.parent;
            scope.open = false;
            scope.parent = null;
            scope.Release();
            scope.spare = spares;
            spares = scope;
        }
    }
    // END BLAST SCOPE

    internal static class BlastRouting
    {
        static class Native
        {
            internal static readonly Type Part = AccessTools.TypeByName("AeroPart");
            internal static readonly FieldInfo ParentUnit = AccessTools.Field(Part, "parentUnit");
            internal static readonly FieldInfo Definition = AccessTools.Field(AccessTools.TypeByName("Unit"), "definition");
            internal static readonly FieldInfo Key = AccessTools.Field(AccessTools.TypeByName("UnitDefinition"), "jsonKey");
        }

        // DamageRouting.OwnedPart, unchanged.
        static bool OwnedPart(Component part)
        {
            if (!part || !part.gameObject.scene.IsValid() || Native.Part == null ||
                !Native.Part.IsInstanceOfType(part) || Native.ParentUnit == null ||
                Native.Definition == null || Native.Key == null) return false;
            var aircraft = Native.ParentUnit.GetValue(part) as Component;
            if (!aircraft || aircraft.GetType().Name != "Aircraft") return false;
            var definition = Native.Definition.GetValue(aircraft);
            return definition != null && Native.Key.GetValue(definition) as string == "MIG31BM";
        }

        // A MiG part is the AeroPart on a collider's own GameObject; for MiG
        // hulls that is the IDamageable native TryGetComponent resolves. A
        // burst meets the same hull on many lines: resolve each collider and
        // part once per call (OwnedPart reflects three fields).
        static Component MiGPart(BlastFragScope.Invocation scope, Collider collider)
        {
            if (!collider) return null;
            int id = collider.GetInstanceID();
            if (scope.owners.TryGetValue(id, out var part)) return part;
            part = collider.GetComponent(Native.Part);
            if (part)
            {
                int partID = part.GetInstanceID();
                if (!scope.owned.TryGetValue(partID, out bool mig))
                    scope.owned[partID] = mig = OwnedPart(part);
                if (!mig) part = null;
            }
            else part = null;
            scope.owners[id] = part;
            return part;
        }

        // IL_00FC: hit.collider == fragTarget. Any hull of fragTarget's MiG
        // part is the part.
        internal static bool ReachedTarget(Collider hit, Collider fragTarget)
        {
            if (hit == fragTarget) return true;
            var scope = BlastFragScope.Current;
            return scope != null && !ReferenceEquals(scope.target, null) &&
                ReferenceEquals(MiGPart(scope, hit), scope.target);
        }

        // IL_010D/0127/0142: hit.collider.bounds, read once per axis for the
        // mean half-extent m. A MiG part is sized as the whole part.
        internal static Bounds TargetBounds(Collider hit)
        {
            var scope = BlastFragScope.Current;
            if (scope == null || ReferenceEquals(scope.target, null) ||
                !ReferenceEquals(MiGPart(scope, hit), scope.target)) return hit.bounds;
            // A part is traced once per BlastFrag, so once per trace is once
            // per part per call.
            if (!scope.boundsReady)
            {
                scope.bounds = PartBounds(scope.target, hit);
                scope.boundsReady = true;
            }
            return scope.bounds;
        }

        // IL_02C9-02D8: occlusion += blastArmor * 0.1 for a damageable
        // collider that is not the target. A convex part occludes a line once;
        // a hollow MiG part's further walls are the same part.
        internal static float Occlude(float occlusion, ArmorProperties armor, Collider hit)
        {
            var scope = BlastFragScope.Current;
            if (scope != null)
            {
                var part = MiGPart(scope, hit);
                if (!ReferenceEquals(part, null) && !scope.occluders.Add(part.GetInstanceID())) return occlusion;
            }
            return occlusion + armor.blastArmor * 0.1f;
        }

        static readonly List<Collider> hulls = new List<Collider>();

        // Union of the world AABBs of the hulls a frag line can strike: the
        // same filter Linecast applies (enabled; triggers only if queried).
        static Bounds PartBounds(Component part, Collider hit)
        {
            if (!part) return hit.bounds;
            bool triggers = Physics.queriesHitTriggers;
            part.GetComponents(hulls);
            var union = default(Bounds);
            bool any = false;
            for (int i = 0; i < hulls.Count; i++)
            {
                var hull = hulls[i];
                if (!hull || !hull.enabled || (hull.isTrigger && !triggers)) continue;
                if (any) union.Encapsulate(hull.bounds);
                else { union = hull.bounds; any = true; }
            }
            hulls.Clear();
            return any ? union : hit.bounds;
        }

        static MethodInfo FragTraceMethod() =>
            AccessTools.Method(typeof(DamageEffects), "FragTrace", new[] {
                typeof(Vector3), typeof(Vector3), typeof(float), typeof(float),
                typeof(Collider), typeof(PersistentID), typeof(Transform) });

        static MethodInfo BlastFragMethod() =>
            AccessTools.Method(typeof(DamageEffects), "BlastFrag", new[] {
                typeof(float), typeof(Vector3), typeof(PersistentID), typeof(PersistentID) });

        // Shape validation, shared by both patch classes. It reads the
        // original IL of both methods once, and caches either the FragTrace
        // sites to rewrite or the reason for refusing. Each class's Prepare
        // asks the same cached verdict, so both classes apply or neither does,
        // and a refusal never throws out of the runtime PatchAll: the other MiG
        // patch classes still apply and DamageEffects blast stays native.
        internal sealed class FragSites
        {
            internal int equal, occlusion;
            internal int[] reads;
        }

        static readonly object gate = new object();
        static bool settled, refusalLogged, boundLogged;
        static FragSites approved;
        static string refusal;

        static FragSites Validate()
        {
            lock (gate)
            {
                if (!settled) Settle(null, null);
                if (refusal != null) throw new InvalidOperationException(refusal);
                return approved;
            }
        }

        // Null code means the method's original IL. Every check runs here,
        // before any patch is applied.
        static void Settle(List<CodeInstruction> fragCode, List<CodeInstruction> blastCode)
        {
            lock (gate)
            {
                try
                {
                    var frag = FragTraceMethod() ?? throw new MissingMethodException("DamageEffects.FragTrace");
                    var blast = BlastFragMethod() ?? throw new MissingMethodException("DamageEffects.BlastFrag");
                    // A missing ownership binding would make every part non-MiG:
                    // a silent native fallback. Refuse instead.
                    if (Native.Part == null || Native.ParentUnit == null || Native.Definition == null || Native.Key == null)
                        throw new MissingMemberException("AeroPart.parentUnit / Unit.definition / UnitDefinition.jsonKey");
                    var sites = MatchFragTrace(frag, fragCode ?? Original(frag));
                    MatchBlastFrag(blast, blastCode ?? Original(blast), frag);
                    approved = sites;
                    refusal = null;
                }
                catch (Exception e)
                {
                    approved = null;
                    refusal = Reason(e);
                }
                settled = true;
            }
        }

        static List<CodeInstruction> Original(MethodBase method) =>
            new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(method));

        // Runs inside catch blocks, so it must not throw itself.
        static string Reason(Exception e)
        {
            try
            {
                string message = e?.Message ?? "";
                if (message.Length > 0 && message[message.Length - 1] == '.') message = message.Substring(0, message.Length - 1);
                return e is InvalidOperationException || e is AmbiguousMatchException ? message : e?.GetType().Name + ": " + message;
            }
            catch
            {
                return "shape validation failed";
            }
        }

        // Harmony's Prepare for both classes (called with null, then with the
        // target). Never throws; a refusal is logged once per process.
        static bool Approve()
        {
            try
            {
                Validate();
                return true;
            }
            catch (Exception e)
            {
                try
                {
                    if (!refusalLogged)
                    {
                        refusalLogged = true;
                        Plugin.Log?.LogError("MiG-31 blast scope refused: " + (refusal ?? Reason(e)) +
                            "; DamageEffects blast stays native");
                    }
                }
                catch { }
                return false;
            }
        }

        [HarmonyPatch]
        static class NativeBlastFrag
        {
            static bool Prepare(MethodBase original) => Approve();
            static MethodBase TargetMethod() =>
                BlastFragMethod() ?? throw new MissingMethodException("DamageEffects.BlastFrag");
            // First, so the scope is open before any foreign BlastFrag prefix
            // can reach FragTrace.
            [HarmonyPriority(Priority.First)]
            static void Prefix(out BlastFragScope.Invocation __state) => __state = BlastFragScope.Begin();
            static Exception Finalizer(Exception __exception, BlastFragScope.Invocation __state)
            {
                BlastFragScope.End(__state);
                return __exception;
            }
        }

        [HarmonyPatch]
        static class NativeFragTrace
        {
            static bool Prepare(MethodBase original) => Approve();
            static MethodBase TargetMethod() =>
                FragTraceMethod() ?? throw new MissingMethodException("DamageEffects.FragTrace");

            // Last, and only when native will run: a foreign prefix that skips
            // native must not use up the part's one trace.
            [HarmonyPriority(Priority.Last)]
            static bool Prefix(bool __runOriginal, Collider fragTarget)
            {
                if (!__runOriginal) return false;
                var scope = BlastFragScope.Current;
                if (scope == null) return true;
                var part = MiGPart(scope, fragTarget);
                return Admit(scope, part, ReferenceEquals(part, null) ? 0 : part.GetInstanceID());
            }

            // Every hull of a part shares the frag line (one transform) and
            // ReachedTarget accepts any of them: a later hull would repeat the
            // first one's damage and shockwave.
            static bool Admit(BlastFragScope.Invocation scope, Component part, int partID)
            {
                if (!ReferenceEquals(part, null) && !scope.traced.Add(partID)) return false;
                scope.BeginTrace(part);
                return true;
            }

            // Harmony re-runs this whenever anyone patches FragTrace. The match
            // is the one Prepare approved on the original IL, so it fails only
            // over a foreign transpiler that altered a matched site; every
            // check runs before the first instruction is changed.
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
            {
                Validate();
                var code = new List<CodeInstruction>(instructions);
                FragSites sites;
                try { sites = MatchFragTrace(__originalMethod, code); }
                catch (Exception e)
                {
                    throw new InvalidOperationException(
                        "MiG-31 blast transpiler refused a FragTrace already altered by another patch: " + Reason(e), e);
                }
                Rewrite(code, sites);
                if (!boundLogged)
                {
                    boundLogged = true;
                    Plugin.Log?.LogInfo("MiG-31 blast scope bound FragTrace: target equality, 3 bounds reads, occlusion.");
                }
                return code;
            }
        }

        static FragSites MatchFragTrace(MethodBase method, List<CodeInstruction> code)
        {
            var body = method.GetMethodBody();
            var args = method.GetParameters();
            if (body == null || !method.IsStatic || body.LocalVariables.Count != 14 || args.Length != 7 ||
                body.LocalVariables[2].LocalType != typeof(float) ||
                body.LocalVariables[4].LocalType != typeof(RaycastHit) ||
                body.LocalVariables[6].LocalType != typeof(ArmorProperties) ||
                body.LocalVariables[12].LocalType != typeof(Bounds) ||
                args[4].ParameterType != typeof(Collider))
                throw Changed("FragTrace locals/signature");

            var collider = Member(AccessTools.PropertyGetter(typeof(RaycastHit), "collider"));
            var point = Member(AccessTools.PropertyGetter(typeof(RaycastHit), "point"));
            var equality = Member(AccessTools.Method(typeof(UnityEngine.Object), "op_Equality",
                new[] { typeof(UnityEngine.Object), typeof(UnityEngine.Object) }));
            var bounds = Member(AccessTools.PropertyGetter(typeof(Collider), "bounds"));
            var extents = Member(AccessTools.PropertyGetter(typeof(Bounds), "extents"));
            var armor = Member(AccessTools.Field(typeof(ArmorProperties), "blastArmor"));
            var axes = new[] {
                Member(AccessTools.Field(typeof(Vector3), "x")),
                Member(AccessTools.Field(typeof(Vector3), "y")),
                Member(AccessTools.Field(typeof(Vector3), "z")) };
            Member(AccessTools.Method(typeof(BlastRouting), nameof(ReachedTarget)));
            Member(AccessTools.Method(typeof(BlastRouting), nameof(TargetBounds)));
            Member(AccessTools.Method(typeof(BlastRouting), nameof(Occlude)));

            // IL_00F3-0101: ldloca.s 4; get_collider; ldarg.s 4; op_Equality; brfalse miss.
            int equal = Only(code, i => Calls(code[i], equality), "FragTrace target equality");
            if (equal < 3 || equal + 1 >= code.Count || !Address(code[equal - 3], 4) ||
                !Calls(code[equal - 2], collider) || !Arg(code[equal - 1], 4) ||
                (code[equal + 1].opcode != OpCodes.Brfalse && code[equal + 1].opcode != OpCodes.Brfalse_S) ||
                !(code[equal + 1].operand is Label miss))
                throw Changed("FragTrace target equality");
            // The rule-2 dedupe is lossless only while that is the one place
            // FragTrace reads fragTarget: no other ldarg, no ldarga, no starg.
            if (Only(code, i => TouchesArg(code[i], 4), "FragTrace fragTarget reads") != equal - 1)
                throw Changed("FragTrace fragTarget reads");

            // IL_02C8-02E0: the reach branch returns, then the miss branch
            // lands on ldloc.2; ldloc.s 6; ldfld blastArmor; ldc.r4 0.1;
            // mul; add; stloc.2; ldloca.s 4; get_point.
            int occlusion = Only(code, i => code[i].labels.Contains(miss), "FragTrace miss branch");
            if (occlusion < 1 || occlusion + 8 >= code.Count || code[occlusion - 1].opcode != OpCodes.Ret ||
                LocalSlot(code[occlusion], true) != 2 || LocalSlot(code[occlusion + 1], true) != 6 ||
                code[occlusion + 2].opcode != OpCodes.Ldfld || !Same(code[occlusion + 2].operand, armor) ||
                code[occlusion + 3].opcode != OpCodes.Ldc_R4 || !(code[occlusion + 3].operand is float tenth) || tenth != 0.1f ||
                code[occlusion + 4].opcode != OpCodes.Mul || code[occlusion + 5].opcode != OpCodes.Add ||
                LocalSlot(code[occlusion + 6], false) != 2 || !Address(code[occlusion + 7], 4) ||
                !Calls(code[occlusion + 8], point))
                throw Changed("FragTrace occlusion accumulation");
            for (int i = occlusion + 2; i <= occlusion + 5; i++)
                if (code[i].labels.Count != 0 || code[i].blocks.Count != 0)
                    throw Changed("FragTrace occlusion labels");
            // Occlusion is written by its initializer and this site only.
            int stores = 0;
            foreach (var instruction in code)
                if (LocalSlot(instruction, false) == 2) stores++;
            if (stores != 2) throw Changed("FragTrace occlusion stores");

            // IL_0106-0150, three times: ldloca.s 4; get_collider;
            // get_bounds; stloc.s 12; ldloca.s 12; get_extents; ldfld x|y|z.
            var reads = new List<int>();
            for (int i = 0; i < code.Count; i++)
                if (Calls(code[i], bounds)) reads.Add(i);
            if (reads.Count != 3) throw Changed("FragTrace target bounds count");
            for (int k = 0; k < 3; k++)
            {
                int b = reads[k];
                if (b <= equal + 1 || b + 4 >= occlusion || !Address(code[b - 2], 4) ||
                    !Calls(code[b - 1], collider) || LocalSlot(code[b + 1], false) != 12 ||
                    !Address(code[b + 2], 12) || !Calls(code[b + 3], extents) ||
                    code[b + 4].opcode != OpCodes.Ldfld || !Same(code[b + 4].operand, axes[k]))
                    throw Changed("FragTrace target bounds " + "xyz"[k]);
            }
            return new FragSites { equal = equal, occlusion = occlusion, reads = reads.ToArray() };
        }

        // Every site matched; rewrite. Calls are swapped in place so labels
        // and blocks stay where native put them.
        static void Rewrite(List<CodeInstruction> code, FragSites sites)
        {
            var collider = Member(AccessTools.PropertyGetter(typeof(RaycastHit), "collider"));
            var reached = Member(AccessTools.Method(typeof(BlastRouting), nameof(ReachedTarget)));
            var sized = Member(AccessTools.Method(typeof(BlastRouting), nameof(TargetBounds)));
            var occlude = Member(AccessTools.Method(typeof(BlastRouting), nameof(Occlude)));
            code[sites.equal].opcode = OpCodes.Call;
            code[sites.equal].operand = reached;
            foreach (int b in sites.reads)
            {
                code[b].opcode = OpCodes.Call;
                code[b].operand = sized;
            }
            // ldloc.2; ldloc.s 6; [ldloca.s 4; get_collider; Occlude]; stloc.2
            var hitAddress = new CodeInstruction(code[sites.equal - 3].opcode, code[sites.equal - 3].operand);
            code.RemoveRange(sites.occlusion + 2, 4);
            code.InsertRange(sites.occlusion + 2, new[] {
                hitAddress,
                new CodeInstruction(OpCodes.Call, collider),
                new CodeInstruction(OpCodes.Call, occlude) });
        }

        // No IL change to BlastFrag. Skipping a part's later hulls is lossless
        // only because BlastFrag gives each overlapped collider one FragTrace
        // whose arguments other than fragTarget are the same for every hull of
        // a part: origin, the normalized aim at the collider's transform
        // (shared by all hulls on the GameObject), and loop-invariant power,
        // radius and debug transform. Refuse any other fan-out.
        static void MatchBlastFrag(MethodBase method, List<CodeInstruction> code, MethodBase frag)
        {
            var body = method.GetMethodBody();
            if (body == null || !method.IsStatic) throw Changed("BlastFrag signature");
            var buffer = Member(AccessTools.Field(typeof(DamageEffects), "hitColliders"));
            var overlap = Member(AccessTools.Method(typeof(Physics), "OverlapSphereNonAlloc",
                new[] { typeof(Vector3), typeof(float), typeof(Collider[]) }));
            var transform = Member(AccessTools.PropertyGetter(typeof(Component), "transform"));
            var position = Member(AccessTools.PropertyGetter(typeof(Transform), "position"));
            var subtract = Member(AccessTools.Method(typeof(Vector3), "op_Subtraction", new[] { typeof(Vector3), typeof(Vector3) }));
            var normalized = Member(AccessTools.PropertyGetter(typeof(Vector3), "normalized"));
            var scale = Member(AccessTools.Method(typeof(Vector3), "op_Multiply", new[] { typeof(Vector3), typeof(float) }));
            var trace = Member(frag);
            int call = Only(code, i => Calls(code[i], trace), "BlastFrag FragTrace call");
            int sphere = Only(code, i => Calls(code[i], overlap), "BlastFrag overlap");
            int w = call - 16;
            int target = w >= 0 ? LocalSlot(code[w], true) : -1;
            if (sphere < 1 || !LoadsStatic(code[sphere - 1], buffer) ||
                target < 0 || target >= body.LocalVariables.Count ||
                body.LocalVariables[target].LocalType != typeof(Collider))
                throw Changed("BlastFrag FragTrace target");

            // IL_00EE-0116: ldloc T; get_transform; get_position; ldarg.1;
            // op_Subtraction; stloc V; ldarg.1; ldloca V; get_normalized;
            // ldloc.1; op_Multiply; ldarg.0; ldloc.0; ldloc T; ldarg.2;
            // ldloc.2; call FragTrace.
            int aim = LocalSlot(code[w + 5], false);
            if (!Calls(code[w + 1], transform) || !Calls(code[w + 2], position) || !Arg(code[w + 3], 1) ||
                !Calls(code[w + 4], subtract) || aim < 0 || aim >= body.LocalVariables.Count ||
                body.LocalVariables[aim].LocalType != typeof(Vector3) || !Arg(code[w + 6], 1) ||
                !Address(code[w + 7], aim) || !Calls(code[w + 8], normalized) || LocalSlot(code[w + 9], true) != 1 ||
                !Calls(code[w + 10], scale) || !Arg(code[w + 11], 0) || LocalSlot(code[w + 12], true) != 0 ||
                LocalSlot(code[w + 13], true) != target || !Arg(code[w + 14], 2) || LocalSlot(code[w + 15], true) != 2)
                throw Changed("BlastFrag FragTrace arguments");
            for (int i = w + 1; i <= call; i++)
                if (code[i].labels.Count != 0) throw Changed("BlastFrag FragTrace argument labels");
            // V is the aim vector of this window only.
            if (Only(code, i => LocalSlot(code[i], false) == aim, "BlastFrag aim store") != w + 5 ||
                Only(code, i => Address(code[i], aim), "BlastFrag aim address") != w + 7)
                throw Changed("BlastFrag aim local");

            int store = Only(code, i => LocalSlot(code[i], false) == target, "BlastFrag target store");
            if (store < 3 || !LoadsStatic(code[store - 3], buffer) || code[store - 1].opcode != OpCodes.Ldelem_Ref)
                throw Changed("BlastFrag target element");
            int aimed = Only(code, i => i + 2 < code.Count && LocalSlot(code[i], true) == target &&
                Calls(code[i + 1], transform) && Calls(code[i + 2], position), "BlastFrag aim");
            if (aimed != w || !(sphere < store && store < w))
                throw Changed("BlastFrag loop order");

            // Power (V_0), radius (V_1), debug transform (V_2) and the
            // arguments stay loop-invariant after the overlap.
            for (int i = sphere + 1; i < code.Count; i++)
            {
                int slot = LocalSlot(code[i], false);
                if ((slot >= 0 && slot <= 2) || Address(code[i], 0) || Address(code[i], 1) || Address(code[i], 2) ||
                    WritesArg(code[i], 0) || WritesArg(code[i], 1) || WritesArg(code[i], 2))
                    throw Changed("BlastFrag loop invariants");
            }
        }

        static Exception Changed(string site) => new InvalidOperationException("Native " + site + " shape changed.");

        static MemberInfo Member(MemberInfo member) =>
            member ?? throw new MissingMemberException("MiG-31 blast scope binding");

        static int Only(List<CodeInstruction> code, Func<int, bool> match, string site)
        {
            int found = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (!match(i)) continue;
                if (found >= 0) throw new AmbiguousMatchException("Native " + site + " is not unique.");
                found = i;
            }
            if (found < 0) throw Changed(site);
            return found;
        }

        // Harmony may hand a member back with another ReflectedType; the
        // definition token is what identifies the native call site.
        static bool Same(object operand, MemberInfo member) =>
            operand is MemberInfo actual && (Equals(actual, member) ||
                (actual.MetadataToken == member.MetadataToken && actual.Module == member.Module));

        static bool Calls(CodeInstruction instruction, MemberInfo method) =>
            (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) && Same(instruction.operand, method);

        static bool LoadsStatic(CodeInstruction instruction, MemberInfo field) =>
            instruction.opcode == OpCodes.Ldsfld && Same(instruction.operand, field);

        static int Index(object operand)
        {
            switch (operand)
            {
                case LocalVariableInfo local: return local.LocalIndex;
                case ParameterInfo parameter: return parameter.Position;
                case byte value: return value;
                case sbyte value: return value;
                case short value: return value;
                case ushort value: return value;
                case int value: return value;
                default: return -1;
            }
        }

        static int LocalSlot(CodeInstruction instruction, bool load)
        {
            var op = instruction.opcode;
            if (load)
            {
                if (op == OpCodes.Ldloc_0) return 0;
                if (op == OpCodes.Ldloc_1) return 1;
                if (op == OpCodes.Ldloc_2) return 2;
                if (op == OpCodes.Ldloc_3) return 3;
                return op == OpCodes.Ldloc_S || op == OpCodes.Ldloc ? Index(instruction.operand) : -1;
            }
            if (op == OpCodes.Stloc_0) return 0;
            if (op == OpCodes.Stloc_1) return 1;
            if (op == OpCodes.Stloc_2) return 2;
            if (op == OpCodes.Stloc_3) return 3;
            return op == OpCodes.Stloc_S || op == OpCodes.Stloc ? Index(instruction.operand) : -1;
        }

        static bool Address(CodeInstruction instruction, int local) =>
            (instruction.opcode == OpCodes.Ldloca_S || instruction.opcode == OpCodes.Ldloca) &&
            Index(instruction.operand) == local;

        // FragTrace and BlastFrag are static: argument slot n is parameter n.
        static bool Arg(CodeInstruction instruction, int slot)
        {
            var op = instruction.opcode;
            if (op == OpCodes.Ldarg_0) return slot == 0;
            if (op == OpCodes.Ldarg_1) return slot == 1;
            if (op == OpCodes.Ldarg_2) return slot == 2;
            if (op == OpCodes.Ldarg_3) return slot == 3;
            return (op == OpCodes.Ldarg_S || op == OpCodes.Ldarg) && Index(instruction.operand) == slot;
        }

        // starg, or ldarga (an address can be written through).
        static bool WritesArg(CodeInstruction instruction, int slot)
        {
            var op = instruction.opcode;
            return (op == OpCodes.Starg_S || op == OpCodes.Starg || op == OpCodes.Ldarga_S || op == OpCodes.Ldarga) &&
                Index(instruction.operand) == slot;
        }

        static bool TouchesArg(CodeInstruction instruction, int slot) => Arg(instruction, slot) || WritesArg(instruction, slot);
    }
}
