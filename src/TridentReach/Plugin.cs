using BepInEx;
using HarmonyLib;

namespace TridentReach.Runtime
{
    [BepInPlugin("local.tridentreach.runtime", "Trident Reach", "0.25.1")]
    [BepInDependency("com.javoski.custommaps", "1.5.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            new Harmony("local.tridentreach.runtime").PatchAll(typeof(Plugin).Assembly);
        }
    }
}
