using System;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// The two store pylons (rig nodes B58_Pylon_L and _R) are fitted only for a pylon load and stay until the next one, spent or not. A node is a child of
    /// wing1_, so a pylon leaves with its wing. Weight, drag and radar signature of rack and stores are those of the mount.
    /// </summary>
    public sealed class PylonRack : MonoBehaviour
    {
        static readonly string[] Nodes = { "B58_Pylon_L", "B58_Pylon_R" };
        public Aircraft aircraft;
        public GameObject[] pylons;
        WeaponManager manager;

        internal static void Install(Aircraft a)
        {
            var rack = a.gameObject.AddComponent<PylonRack>();
            rack.aircraft = a;
            rack.pylons = Array.ConvertAll(Nodes, name => Rigging.Node(name).gameObject);
        }
        void OnEnable() { manager = aircraft.weaponManager; manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { if (manager) manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();
        void Loaded()
        {
            bool used = manager.hardpointSets[Fit.Pylons].mount.WeaponMount;
            foreach (var p in pylons)
                if (p && p.activeSelf != used) p.SetActive(used);         // gone for good with a wing that the game has already removed
        }
    }
}
