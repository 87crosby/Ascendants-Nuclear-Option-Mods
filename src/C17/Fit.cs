using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// What the C-17 can carry: one cargo hold on the whole floor (native UnitCargo) and, instead of it, eight rails for missile pallets.
    /// Radar, flare dispenser and radar jammer of the donor stay as they are: plain components on the root with a power supply of their own.
    /// All load hangs on the hub, whose mass centre is that of the hold.
    /// </summary>
    internal static class Fit
    {
        internal const float PayloadKg = 77500f;
        internal const float Width = 2f * Rig.HoldHalf, Length = Rig.HoldSill - Rig.HoldFront;
        internal const int Sets = 1 + PalletPlan.Rails;
        const float DoorTime = 12f;                 // s that the native code keeps the ramp open after a release
        static readonly Vector3 Room = new Vector3(Width, Rig.HoldHeight, Length);

        internal static Transform Node(Transform parent, string name, Aircraft a, Vector3 place)
        {
            var node = new GameObject(name) { layer = parent.gameObject.layer }.transform;
            node.SetParent(parent, false);
            node.SetPositionAndRotation(a.transform.TransformPoint(place), a.transform.rotation);
            return node;
        }
        internal static Hardpoint Point(UnitPart part, Transform at, Transform camera, BayDoor door, int index)
        {
            var point = new Hardpoint { part = part, transform = at, HardpointIndex = index, editorCameraPoint = camera, bayDoors = new[] { door },
                                        doorOpenDuration = DoorTime, BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
            var pylons = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            pylons.SetValue(point, Array.CreateInstance(pylons.FieldType.GetElementType(), 0));
            return point;
        }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            a.weaponStations.Clear();
            // The eight bay doors of the donor would answer to no hardpoint and turn invisible metal.
            var doors = a.GetComponentsInChildren<BayDoor>(true).Where(d => !(d is RampDoor)).ToArray();
            foreach (var door in doors) UnityEngine.Object.DestroyImmediate(door);
            // Weapons and turrets register through a hardpoint or by themselves. The gun of the donor goes.
            var guns = a.GetComponentsInChildren<Weapon>(true).Cast<Component>().Concat(a.GetComponentsInChildren<Turret>(true)).ToArray();
            foreach (var gun in guns) UnityEngine.Object.DestroyImmediate(gun);
            var ramp = a.GetComponent<RampDoor>();
            if (!ramp) throw new InvalidOperationException("RampDoor.Install has to run before the hold is fitted");

            var hub = parts["C17"];
            var floor = Node(hub.transform, "C17_HoldFloor", a, Flight.Point(0f, (Rig.HoldFront + Rig.HoldSill) * .5f, Rig.HoldFloor));
            var camera = Node(hub.transform, "C17_HoldEditor", a, Flight.Point(0f, Rig.HoldSill - .6f, Rig.HoldFloor + 3.3f));
            camera.rotation = a.transform.rotation * Quaternion.Euler(12f, 0f, 0f);
            var cargo = book.weaponMounts.Single(m => m && m.jsonKey == "UnitCargo" && m.Cargo);
            var hold = new HardpointSet { name = "Cargo hold", dimensions = Room, massLimit = PayloadKg, precludingHardpointSets = new List<byte>(),
                                          weaponOptions = new List<WeaponMount> { null, cargo } };
            hold.hardpoints.Add(Point(hub, floor, camera, ramp, 0));
            var sets = new List<HardpointSet> { hold };
            Pallets.AddRails(a, sets, hub, floor, camera, ramp);
            a.weaponManager.hardpointSets = sets.ToArray();
            Presets.Configure(book, a, cargo);
            // The AI orders and rates it as the transport of the game.
            var transport = book.aircraft.FirstOrDefault(d => d && d.jsonKey == "CargoJet1");
            if (transport) { a.definition.roleIdentity = transport.roleIdentity; a.definition.typeIdentity = transport.typeIdentity; }
            else Rigging.Log("CargoJet1 not found, role of the aircraft not set");
            Rigging.Log("hold " + Width.ToString("F2") + " x " + Length.ToString("F2") + " x " + Rig.HoldHeight.ToString("F2") + " m, " + PayloadKg + " kg; removed " + doors.Length + " bay doors and " + guns.Length + " weapons of the donor");
        }

        // ---- after the Armory. Its mounts reach the book in a late patch of Blueprinter; without either mod the aircraft flies with cargo only.

        internal static void LateContent(Harmony h)
        {
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            var last = new HarmonyMethod(typeof(Fit), apply != null ? nameof(AfterContent) : nameof(Standalone)) { priority = Priority.Last, after = new[] { "local.armory" } };
            h.Patch(apply ?? AccessTools.DeclaredMethod(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes), postfix: last);
        }
        static void Standalone(Encyclopedia __instance) => AfterContent(__instance);
        static void AfterContent(Encyclopedia __0)
        {
            if (!Plugin.Definition) return;
            try
            {
                var mounts = Encyclopedia.WeaponLookup != null ? Encyclopedia.WeaponLookup.Values : Enumerable.Empty<WeaponMount>();
                Pallets.Bind(Plugin.Definition, mounts);
            }
            catch (Exception e) { Debug.LogError("[C-17] pallets not offered: " + e); }
        }
    }
}
