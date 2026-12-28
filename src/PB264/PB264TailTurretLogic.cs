// Pure decision logic for the PB-264 1,500-round 20 mm tail turret upgrade (no Unity / game references; unit-tested in RuntimeLogicTest).
// Keeps the stock turret_20mm_rotary asset unchanged for every other aircraft while granting the PB-264's rear turret 1,500 rounds.
using System;

namespace PB264Runtime
{
    public static class PB264TailTurretLogic
    {
        public const int SetIndex = 5;
        public const string SetName = "20 mm Tail Turret";
        public const string MountKey = "turret_20mm_rotary";
        public const int AmmoCount = 1500;
        public const string MountLabel = "20mm Rotary Cannon (1500 rounds)";

        /// <summary>Refit-appended presets (indices 14+) that receive Armory dorsal/ventral lasers at runtime when Armory is installed.</summary>
        public static readonly string[] LaserRestorePresetNames =
        {
            "Heavy Bombing (24 x GPO-500)",
            "Tactical Nuclear (8 x GPO-N 1.5kt)",
            "Strategic Nuclear (8 x GPO-N 250kt)",
            "Nuclear Stand-off (4 x ALND-4 20kt)",
            "Nuclear Ballistic (2 x Piledriver 20kt)",
        };

        /// <summary>True when a preset name is a refit-appended preset that should have Armory dorsal/ventral lasers restored.</summary>
        public static bool ShouldRestoreRefitPresetLasers(string presetName)
        {
            if (string.IsNullOrEmpty(presetName)) return false;
            for (int i = 0; i < LaserRestorePresetNames.Length; i++)
                if (string.Equals(presetName, LaserRestorePresetNames[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>True when a hardpoint set matches the PB-264's tail-turret station (works in both flight and Mission Editor).</summary>
        public static bool IsTailTurretSet(string setName, int hardpointCount, string hostPartName, string expectedTailconePart)
        {
            return string.Equals(setName, SetName, StringComparison.Ordinal)
                && hardpointCount == 1
                && !string.IsNullOrEmpty(expectedTailconePart)
                && string.Equals(hostPartName, expectedTailconePart, StringComparison.Ordinal);
        }

        /// <summary>True when a Gun attaching to a hardpoint should receive the PB-264 1,500-round magazine override.</summary>
        public static bool ShouldOverrideGunAmmo(bool ownedAircraft, bool isRefit, bool isTailTurretHardpoint, string mountKey)
        {
            return ownedAircraft
                && isRefit
                && isTailTurretHardpoint
                && string.Equals(mountKey, MountKey, StringComparison.Ordinal);
        }

        /// <summary>Replaces the stock dropdown label with the PB-264 1,500-round label on the tail-turret selector only.</summary>
        public static string RewriteMountLabel(bool isTailTurretSet, string currentLabel, string stockMountName)
        {
            if (!isTailTurretSet || string.IsNullOrEmpty(stockMountName)) return currentLabel;
            return string.Equals(currentLabel, stockMountName, StringComparison.Ordinal) ? MountLabel : currentLabel;
        }

        /// <summary>True when a hovered dropdown label is the rewritten PB-264 1,500-round tail-turret entry.</summary>
        public static bool IsHoveredTailTurretLabel(bool isTailTurretSet, string hoveredLabel)
        {
            return isTailTurretSet && string.Equals(hoveredLabel, MountLabel, StringComparison.Ordinal);
        }
    }
}
