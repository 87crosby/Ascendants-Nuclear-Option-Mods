// J20Names: identity strings, the part-key rule and the root inertia tensor of the J-20 runtime.
// Rule (skill damage-ready-aircraft.md "Runtime companion"): the runtime binds by part KEY and role only. No part-name list and no
// part count is generated here; features find parts through Aircraft.partLookup and derive each key with KeyOf().
using System;

namespace J20Runtime
{
    public static class J20Names
    {
        /// <summary>UnitDefinition.jsonKey (identity.key). Every runtime feature is gated on it.</summary>
        public const string DefinitionKey = "J20";
        public const string DisplayName = "J-20";
        /// <summary>Unit root GameObject (identity.rootGo); its part key is RootKey (identity.rootKey).</summary>
        public const string Root = "J20";
        public const string RootKey = "BodyMid";
        /// <summary>GameObject prefix of every non-root part: go = GoPrefix + key (identity.goPrefix).</summary>
        public const string GoPrefix = "J20_";
        /// <summary>Mass-centre child frame of each part: MassCenterPrefix + key (parts[].mass.massCenter.name).</summary>
        public const string MassCenterPrefix = "J20_MassCenter_";
        /// <summary>Parts whose GameObject keeps a donor name (identity.engineGoNames): AliasGo[i] has the key AliasKey[i].</summary>
        public static readonly string[] AliasGo = { "engine_L", "engine_R" };
        public static readonly string[] AliasKey = { "EngineBay_L", "EngineBay_R" };

        // Provisional values inherited from the twin-engine donor in Unity root axes (pitch, yaw, roll).
        public const string RootInertiaMode = "explicit";
        public const bool RootInertiaExplicit = true;
        public const float RootInertiaPitch = 26100.0f;
        public const float RootInertiaYaw = 28700.0f;
        public const float RootInertiaRoll = 6800.0f;
        public const float RootInertiaRotX = 0.0f;
        public const float RootInertiaRotY = 0.0f;
        public const float RootInertiaRotZ = 0.0f;
        public const float RootInertiaRotW = 1.0f;
        public const bool RootInertiaProvisional = true;

        // The native graph keeps its stable keys. Use the new functions of the surfaces on the SYS page.
        public static string DisplayPart(string key)
        {
            if (key == null) return null;
            if (key.StartsWith("LEVCON_", StringComparison.Ordinal)) return "CANARD_" + key.Substring(7);
            if (key.StartsWith("Stabilator_", StringComparison.Ordinal)) return "IN_ELEVON_" + key.Substring(11);
            return key;
        }

        /// <summary>Part key of a part GameObject name: the root GameObject gives RootKey, GoPrefix + key gives key, anything
        /// else gives the identity.engineGoNames alias key or null. Unit.Awake renames the unit root to the prefab name, which is Root.</summary>
        public static string KeyOf(string goName)
        {
            if (goName == null) return null;
            if (string.Equals(goName, Root, StringComparison.Ordinal)) return RootKey;
            if (goName.Length > GoPrefix.Length && goName.StartsWith(GoPrefix, StringComparison.Ordinal)) return goName.Substring(GoPrefix.Length);
            for (int i = 0; i < AliasGo.Length; i++) if (string.Equals(goName, AliasGo[i], StringComparison.Ordinal)) return AliasKey[i];
            return null;
        }
    }
}
