using System;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// The outer wing pylons and the centre-line pylon (rig nodes with the control "pylon") are shown only while their set is loaded, spent or not.
    /// The inner wing pylons F15EX_Pylon_I_* belong to the aircraft and are always there, as on the real one. A node is a child of its carrier
    /// part (wing2_, hub), so a pylon leaves with the part it stands on. Weight, drag and radar signature of the stores are those of their mounts.
    /// </summary>
    public sealed class PylonRack : MonoBehaviour
    {
        // Node and the hardpoint set that needs it: a set always loads both sides.
        static readonly (string node, int set)[] Table = {
            ("F15EX_Pylon_O_L", Fit.OuterRails), ("F15EX_Pylon_O_R", Fit.OuterRails), ("F15EX_Pylon_C", Fit.CentreLine) };
        public Aircraft aircraft;
        public GameObject[] pylons;
        WeaponManager manager;

        internal static void Install(Aircraft a)
        {
            var rack = a.gameObject.AddComponent<PylonRack>();
            rack.aircraft = a;
            rack.pylons = Array.ConvertAll(Table, row => Rigging.Node(row.node).gameObject);
        }
        void OnEnable() { manager = aircraft.weaponManager; manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { if (manager) manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();
        void Loaded()
        {
            var sets = manager.hardpointSets;
            for (int i = 0; i < Table.Length; i++)
            {
                // Gone for good with a wing that the game has already removed.
                if (!pylons[i]) continue;
                bool used = sets[Table[i].set].mount.WeaponMount;
                if (pylons[i].activeSelf != used) pylons[i].SetActive(used);
            }
        }
    }
}
